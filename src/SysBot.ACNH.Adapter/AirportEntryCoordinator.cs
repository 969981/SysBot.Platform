namespace SysBot.ACNH.Adapter;

public sealed record AirportEntryExecution(OrderCheckpointRecord Record,AirportMonitorResult? Transition,bool ReadyForReconciliation);
/// <summary>One bounded attempt under caller-owned exclusive device lifecycle.
/// No automatic release on exception, timeout, cancellation, or Dispose.</summary>
public sealed class AirportEntryCoordinator(OrderCheckpointStore store,FreezePauseLease freeze)
{
    private readonly SemaphoreSlim gate=new(1,1);
    public async Task<AirportEntryExecution> EnterAsync(OrderCheckpointRecord order,
        DeviceLifecycleCoordinator.DeviceLifecycleLease device,
        Func<CancellationToken,Task<ulong>> readVerifiedGeneration,
        Func<CancellationToken,Task> requireOutside,
        Func<CancellationToken,Task<AirportMonitorResult>> enterOnce,
        Func<ulong,CancellationToken,Task> verifyResumedGeneration,
        CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(order);ArgumentNullException.ThrowIfNull(device);
        await gate.WaitAsync(token).ConfigureAwait(false);
        try{
            device.RequireOrder(order.OrderId);
            if(order.Checkpoint!=DeliveryCheckpoint.BeforeMutation||order.Freeze.State!=FreezeLeaseState.None||store.Load(order.OrderId)!=order)
                throw new InvalidOperationException("Fresh airport intent required; reconcile existing order.");
            ulong before=await readVerifiedGeneration(token).ConfigureAwait(false);
            if(before==0||before>ulong.MaxValue-2)throw new IOException("Invalid generation.");
            await requireOutside(token).ConfigureAwait(false);
            if(await readVerifiedGeneration(token).ConfigureAwait(false)!=before)throw new IOException("Source generation changed.");
            var owned=await freeze.AcquireAsync(order,token).ConfigureAwait(false);
            if(owned.Freeze.State!=FreezeLeaseState.OwnedPaused)return new(owned,null,false);
            ulong paused=await readVerifiedGeneration(token).ConfigureAwait(false);
            if(paused!=before+1||await freeze.ObserveAsync(owned,token).ConfigureAwait(false)!=VerifiedFreezeState.PausedByThisToken)
                throw new IOException("Airport pause not verified.");
            device.RequireOrder(order.OrderId);
            var pending=store.Advance(owned.OrderId,owned.DeviceIdentity,owned.Revision,DeliveryCheckpoint.MutationInFlight,"Native airport movement intent");
            token.ThrowIfCancellationRequested();
            var result=await enterOnce(token).ConfigureAwait(false);
            device.RequireOrder(order.OrderId);token.ThrowIfCancellationRequested();
            if(await readVerifiedGeneration(token).ConfigureAwait(false)!=paused||store.Load(order.OrderId)!=pending)
                throw new IOException("Airport generation/checkpoint changed.");
            var evidence=result.Snapshot;
            if(result.Outcome!=AirportMonitorOutcome.Completed||evidence.Direction!=AirportDirection.Enter||
                evidence.Phase!=AirportTransitionPhase.Completed||!evidence.SawTransition||
                evidence.ConsecutiveStable<2||evidence.LastScene!=AcnhSceneState.Overworld||evidence.Destination!=DestinationEvidence.Match)
                return new(pending,result,false);
            if(await freeze.ObserveAsync(pending,token).ConfigureAwait(false)!=VerifiedFreezeState.PausedByThisToken||
                await readVerifiedGeneration(token).ConfigureAwait(false)!=paused)
                throw new IOException("Airport ownership changed; retain pause.");
            device.RequireOrder(order.OrderId);token.ThrowIfCancellationRequested();
            var released=await freeze.ReleaseAsync(pending,token).ConfigureAwait(false);
            if(released.Freeze.State!=FreezeLeaseState.Released)return new(released,result,false);
            await verifyResumedGeneration(paused+1,token).ConfigureAwait(false);
            device.RequireOrder(order.OrderId);token.ThrowIfCancellationRequested();
            if(store.Load(order.OrderId)!=released||await readVerifiedGeneration(token).ConfigureAwait(false)!=paused+1)
                throw new IOException("Resumed generation/checkpoint changed.");
            return new(released,result,true); // movement remains in-flight, not delivery authorization
        }finally{gate.Release();}
    }
}
