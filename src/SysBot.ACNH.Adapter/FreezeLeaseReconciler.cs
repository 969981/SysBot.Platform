namespace SysBot.ACNH.Adapter;

public enum FreezeReconciliationResult { Clean, OwnedPauseVerified, ActiveVerified, OperatorRequired }
public sealed record FreezeReconciliation(OrderCheckpointRecord Record,FreezeReconciliationResult Result);

/// <summary>Explicit recovery under a caller-owned exclusive device lifecycle.
/// A read-only observation may repair the ledger but never releases freeze.
/// Caller must ensure no previous device mutation is still in flight.</summary>
public sealed class FreezeLeaseReconciler(OrderCheckpointStore store,FreezePauseLease lease)
{
    public async Task<FreezeReconciliation> ReconcileAsync(string orderId,string identity,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var r=store.Load(orderId)??throw new InvalidOperationException("Checkpoint missing.");
        if(r.DeviceIdentity!=identity)return new(r,FreezeReconciliationResult.OperatorRequired);
        if(r.Freeze.State is FreezeLeaseState.None or FreezeLeaseState.Released)return new(r,FreezeReconciliationResult.Clean);
        var state=await lease.ObserveAsync(r,ct).ConfigureAwait(false);
        if(state==VerifiedFreezeState.PausedByThisToken)
            return new(await lease.ReconcileOwnedAsync(r,ct).ConfigureAwait(false),FreezeReconciliationResult.OwnedPauseVerified);
        if(state==VerifiedFreezeState.Active&&r.Freeze.State is (FreezeLeaseState.AcquirePending or FreezeLeaseState.ReleasePending or FreezeLeaseState.Uncertain))
            return new(await lease.ReconcileActiveAsync(r,ct).ConfigureAwait(false),FreezeReconciliationResult.ActiveVerified);
        return new(r,FreezeReconciliationResult.OperatorRequired);
    }
}
