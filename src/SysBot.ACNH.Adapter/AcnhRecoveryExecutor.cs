namespace SysBot.ACNH.Adapter;

/// <summary>Initial execution boundary: explicit freeze reconciliation/release and read-only
/// order assessment. Not an automatic order replay engine. Instantiate once per exclusively
/// managed device; the local gate cannot exclude other processes or direct transport callers.</summary>
public sealed class AcnhRecoveryExecutor(FreezeLeaseReconciler reconciler,FreezePauseLease lease,OrderCheckpointStore store,OrderRecoveryCoordinator coordinator)
{
    private readonly SemaphoreSlim gate=new(1,1);
    public async Task<FreezeReconciliation> ReconcileFreezeAsync(string orderId,string identity,CancellationToken ct=default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{return await reconciler.ReconcileAsync(orderId,identity,ct).ConfigureAwait(false);}
        finally{gate.Release();}
    }
    public async Task<OrderCheckpointRecord> ReleaseVerifiedFreezeAsync(OrderCheckpointRecord expected,CancellationToken ct=default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
            if(store.Load(expected.OrderId)!=expected||expected.Freeze.State!=FreezeLeaseState.OwnedPaused)
                throw new InvalidOperationException("Current verified owned checkpoint required.");
            return await lease.ReleaseAsync(expected,ct).ConfigureAwait(false);
        }finally{gate.Release();}
    }
    public async Task<OrderRecoveryAssessment> AssessAsync(string orderId,string identity,AirportMonitorResult? transition,string? expectedCode,CancellationToken ct=default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{return await coordinator.AssessAsync(orderId,identity,transition,expectedCode,ct).ConfigureAwait(false);}
        finally{gate.Release();}
    }
}
