namespace SysBot.ACNH.Adapter;

public enum VerifiedFreezeState { Active, PausedByThisToken, PausedByOther, Unknown }
/// <summary>Contract for an independently verified, atomic, device-side ownership backend.
/// Acquire must change Active to PausedByThisToken only if identity matches; Release must
/// change PausedByThisToken to Active only for the same token and identity. Both return
/// verified post-state, not transport send completion. Legacy freezePause/unpause cannot implement
/// this contract; native SBP/2 candidate backend is implemented separately.</summary>
public interface IVerifiedFreezeBackend
{
    Task<VerifiedFreezeState> AcquireAsync(string deviceIdentity,string token,CancellationToken cancellation);
    Task<VerifiedFreezeState> ReleaseAsync(string deviceIdentity,string token,CancellationToken cancellation);
    Task<VerifiedFreezeState> ObserveAsync(string deviceIdentity,string token,CancellationToken cancellation);
}

/// <summary>Explicit lease lifecycle with persisted intent before each external call.
/// No Dispose/expiry auto-unpause. Pending or uncertain records require verification.
/// A failed checkpoint write after a device action leaves pending intent; never replay blindly.</summary>
public sealed class FreezePauseLease(OrderCheckpointStore store,IVerifiedFreezeBackend backend)
{
    private readonly OrderCheckpointStore store=store??throw new ArgumentNullException(nameof(store));
    private readonly IVerifiedFreezeBackend backend=backend??throw new ArgumentNullException(nameof(backend));
    public async Task<OrderCheckpointRecord> AcquireAsync(OrderCheckpointRecord expected,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(expected);token.ThrowIfCancellationRequested();
        string owner=Guid.NewGuid().ToString("N");
        var pending=store.ChangeFreeze(expected,new(FreezeLeaseState.AcquirePending,owner),"Freeze acquire intent");
        try{
            var observed=await backend.AcquireAsync(pending.DeviceIdentity,owner,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return store.ChangeFreeze(pending,new(observed==VerifiedFreezeState.PausedByThisToken?FreezeLeaseState.OwnedPaused:FreezeLeaseState.Uncertain,owner),
                observed==VerifiedFreezeState.PausedByThisToken?"Verified owned pause":"Pause ownership not verified");
        }catch{
            // Pending intent already survives a crash; a best-effort uncertain marker
            // must not replace the primary exception or overwrite a concurrent revision.
            MarkUncertain(pending);throw;
        }
    }
    public async Task<OrderCheckpointRecord> ReleaseAsync(OrderCheckpointRecord expected,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(expected);token.ThrowIfCancellationRequested();
        if(expected.Freeze.State!=FreezeLeaseState.OwnedPaused)throw new InvalidOperationException("No verified owned pause; no release.");
        string owner=expected.Freeze.Token!;
        var pending=store.ChangeFreeze(expected,new(FreezeLeaseState.ReleasePending,owner),"Freeze release intent");
        try{
            var observed=await backend.ReleaseAsync(pending.DeviceIdentity,owner,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return store.ChangeFreeze(pending,new(observed==VerifiedFreezeState.Active?FreezeLeaseState.Released:FreezeLeaseState.Uncertain,owner),
                observed==VerifiedFreezeState.Active?"Verified active freeze state":"Release not verified");
        }catch{MarkUncertain(pending);throw;}
    }
    private void MarkUncertain(OrderCheckpointRecord pending)
    {
        try{store.ChangeFreeze(pending,new(FreezeLeaseState.Uncertain,pending.Freeze.Token),"Freeze outcome unknown");}
        catch{/* Persisted pending intent is already fail-closed. */}
    }
    /// <summary>After restart or fault: read only. Does not acquire or release; never claims
    /// ownership based on an ambiguous observation. Caller reconciles under exclusive device control.</summary>
    public async Task<VerifiedFreezeState> ObserveAsync(OrderCheckpointRecord expected,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(expected);token.ThrowIfCancellationRequested();
        var actual=store.Load(expected.OrderId)??throw new InvalidOperationException("Checkpoint missing.");
        if(actual!=expected||actual.Freeze.Token is null)throw new InvalidOperationException("Stale or missing lease.");
        var state=await backend.ObserveAsync(actual.DeviceIdentity,actual.Freeze.Token,token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if(store.Load(actual.OrderId)!=actual)throw new InvalidOperationException("Lease changed during observation.");
        return state;
    }
    /// <summary>Read-only reconciliation of the same persisted owner token.
    /// Never performs a device mutation; caller must hold exclusive lifecycle and
    /// know that the previous request is no longer executing.</summary>
    public async Task<OrderCheckpointRecord> ReconcileOwnedAsync(OrderCheckpointRecord expected,CancellationToken token=default)
    {
        if(expected.Freeze.State is not (FreezeLeaseState.AcquirePending or FreezeLeaseState.ReleasePending or FreezeLeaseState.Uncertain or FreezeLeaseState.OwnedPaused))
            throw new InvalidOperationException("No outstanding freeze lease.");
        if(await ObserveAsync(expected,token).ConfigureAwait(false)!=VerifiedFreezeState.PausedByThisToken)
            throw new InvalidOperationException("Persisted owner not verified.");
        token.ThrowIfCancellationRequested();
        if(expected.Freeze.State==FreezeLeaseState.OwnedPaused)return expected;
        return store.ChangeFreeze(expected,new(FreezeLeaseState.OwnedPaused,expected.Freeze.Token),"Explicit reconciliation: persisted owner verified");
    }
    /// <summary>Explicitly reconcile a pending/uncertain intent only when backend confirms Active.
    /// No mutation. Caller must ensure no still-running acquire/release and exclusive lifecycle.</summary>
    public async Task<OrderCheckpointRecord> ReconcileActiveAsync(OrderCheckpointRecord expected,CancellationToken token=default)
    {
        if(expected.Freeze.State is not (FreezeLeaseState.AcquirePending or FreezeLeaseState.ReleasePending or FreezeLeaseState.Uncertain))
            throw new InvalidOperationException("No ambiguous intent.");
        if(await ObserveAsync(expected,token).ConfigureAwait(false)!=VerifiedFreezeState.Active)
            throw new InvalidOperationException("Freeze is not verified active; operator must reconcile.");
        token.ThrowIfCancellationRequested();
        var uncertain=expected.Freeze.State==FreezeLeaseState.Uncertain?expected:
            store.ChangeFreeze(expected,new(FreezeLeaseState.Uncertain,expected.Freeze.Token),"Reconcile pending intent");
        return store.ChangeFreeze(uncertain,new(FreezeLeaseState.Released,uncertain.Freeze.Token),"Verified active during explicit reconciliation");
    }
}
