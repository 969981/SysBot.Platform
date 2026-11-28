namespace SysBot.ACNH.Adapter;

public sealed record OrderRecoveryAssessment(OrderCheckpointRecord Record,DodoRecoveryDecision Decision,DodoSessionEvidence? Session);
/// <summary>Persistent, advisory recovery orchestration. Never creates orders, writes game data,
/// changes freeze state, reconnects, replays, restarts or publishes a code. Every actual observation
/// consumes a durable attempt before I/O. Caller owns exclusive device lifecycle, supplies current
/// transition evidence from that lifecycle, and must revalidate any later action independently.</summary>
public sealed class OrderRecoveryCoordinator
{
    private readonly OrderCheckpointStore store;
    private readonly DodoSessionVerifier verifier;
    private readonly DodoRestoreRecoveryPolicy policy;
    private readonly int maximum;
    public OrderRecoveryCoordinator(OrderCheckpointStore store,DodoSessionVerifier verifier,int maximum=3)
    {
        this.store=store??throw new ArgumentNullException(nameof(store));
        this.verifier=verifier??throw new ArgumentNullException(nameof(verifier));
        policy=new(maximum);this.maximum=maximum;
    }
    public async Task<OrderRecoveryAssessment> AssessAsync(string orderId,string deviceIdentity,
        AirportMonitorResult? transition,string? expectedCode,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceIdentity);
        if(expectedCode is not null&&!DodoSessionVerifier.IsValidCode(expectedCode))
            throw new ArgumentException("Invalid expected Dodo code.",nameof(expectedCode));
        var r=store.Load(orderId)??throw new InvalidOperationException("Existing order checkpoint required.");
        bool clean=r.Freeze.State is FreezeLeaseState.None or FreezeLeaseState.Released;
        OrderRecoveryAssessment Stop(DodoRecoveryAction action,string reason,FreezeRecoveryAction freeze=FreezeRecoveryAction.None)
            =>new(r,new(r.OrderId,action,freeze,reason),null);
        if(r.Checkpoint==DeliveryCheckpoint.DeliveryCommitted)
            return Stop(DodoRecoveryAction.StopCommitted,"Committed order must not be replayed.",clean?FreezeRecoveryAction.None:FreezeRecoveryAction.VerifyCurrentState);
        if(r.DeviceIdentity!=deviceIdentity)
            return Stop(DodoRecoveryAction.RequireOperator,"Persisted device identity mismatch.",clean?FreezeRecoveryAction.None:FreezeRecoveryAction.VerifyCurrentState);
        if(r.Checkpoint!=DeliveryCheckpoint.BeforeMutation)
            return Stop(DodoRecoveryAction.RequireReconciliation,"Existing side effects require independent reconciliation.",clean?FreezeRecoveryAction.None:FreezeRecoveryAction.VerifyCurrentState);
        if(!clean)return Stop(DodoRecoveryAction.RequireOperator,"Persisted freeze ownership must be explicitly reconciled.",FreezeRecoveryAction.VerifyCurrentState);
        if(r.RecoveryAttempts>=maximum)return Stop(DodoRecoveryAction.RequireOperator,"Recovery budget exhausted.");
        // Validate caller transition evidence before spending a recovery attempt.
        var prior=policy.Decide(new(r.OrderId,r.Checkpoint,DeviceObservation.Healthy,FreezeOwnership.NotOwned,transition,SessionObservation.Unknown,false,r.RecoveryAttempts));
        if(prior.Action!=DodoRecoveryAction.VerifyExistingSession)return new(r,prior,null);
        int previousAttempts=r.RecoveryAttempts;
        r=store.CountRecovery(r.OrderId,r.DeviceIdentity,r.Revision,maximum,"Read-only Dodo session verification intent");
        DodoSessionEvidence evidence;
        try{evidence=await verifier.VerifyAsync(r.DeviceIdentity,expectedCode,token).ConfigureAwait(false);}
        catch(IOException){evidence=new(DeviceObservation.TransportFault,SessionObservation.Unknown,DodoCodeEvidence.Unknown);}
        catch(TimeoutException){evidence=new(DeviceObservation.TransportFault,SessionObservation.Unknown,DodoCodeEvidence.Unknown);}
        token.ThrowIfCancellationRequested();
        if(store.Load(orderId)!=r)throw new InvalidOperationException("Checkpoint changed during observation; discard evidence.");
        // The reserved final attempt is allowed to produce evidence; the next call is blocked.
        var decision=policy.Decide(new(r.OrderId,r.Checkpoint,evidence.Device,FreezeOwnership.NotOwned,transition,evidence.Session,evidence.Verified,previousAttempts));
        return new(r,decision,evidence);
    }
}
