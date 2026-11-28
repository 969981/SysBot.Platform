namespace SysBot.ACNH.Adapter;

public sealed record AirportEntryExecution(OrderCheckpointRecord Record,AirportMonitorResult? Transition,bool Ready);

/// <summary>Candidate boundary for CrossBot.EnterAirport and CloseGate, not a drop-in
/// replacement. Caller holds the device lifecycle lease across all bot operations,
/// stops/drains old I/O and supplies an actual transition driver with bounded inputs.
/// An unsuccessful transition retains freeze ownership and the durable reservation.
/// Never releases from finally and never retries the movement callback.</summary>
public sealed class AcnhLegacyRecoveryBridge(OrderCheckpointStore store,FreezePauseLease freeze,OrderRecoveryCoordinator recovery)
{
    private readonly SemaphoreSlim gate=new(1,1);
    public async Task<AirportEntryExecution> EnterAirportAsync(DeviceLifecycleCoordinator.DeviceLifecycleLease device,
        OrderCheckpointRecord expected,Func<CancellationToken,Task<AirportMonitorResult>> transition,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(device);ArgumentNullException.ThrowIfNull(expected);ArgumentNullException.ThrowIfNull(transition);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
            device.RequireOrder(expected.OrderId);
            if(store.Load(expected.OrderId)!=expected||expected.Checkpoint==DeliveryCheckpoint.DeliveryCommitted||
                expected.Freeze.State is not (FreezeLeaseState.None or FreezeLeaseState.Released))
                throw new InvalidOperationException("Current clean order checkpoint required.");
            // For safety, this first entry boundary accepts only a pre-mutation order;
            // existing side effects must be reconciled explicitly by the caller.
            if(expected.Checkpoint!=DeliveryCheckpoint.BeforeMutation)throw new InvalidOperationException("Existing side effects need reconciliation.");
            var owned=await freeze.AcquireAsync(expected,ct).ConfigureAwait(false);
            if(owned.Freeze.State!=FreezeLeaseState.OwnedPaused)return new(owned,null,false);
            device.RequireOrder(owned.OrderId);
            // Movement/HID is a side effect. Persist before callback, no automatic rewind.
            var inFlight=store.Advance(owned.OrderId,owned.DeviceIdentity,owned.Revision,DeliveryCheckpoint.MutationInFlight,"Airport movement intent");
            var result=await transition(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();device.RequireOrder(inFlight.OrderId);
            if(result.Outcome!=AirportMonitorOutcome.Completed||result.Snapshot.Direction!=AirportDirection.Enter||result.Snapshot.Phase!=AirportTransitionPhase.Completed||
                !result.Snapshot.SawTransition||result.Snapshot.ConsecutiveStable<2||
                result.Snapshot.Destination!=DestinationEvidence.Match||result.Snapshot.LastScene!=AcnhSceneState.Overworld)
                return new(inFlight,result,false);
            // Native backend rechecks identity and token before release; no unconditional unpause.
            var released=await freeze.ReleaseAsync(inFlight,ct).ConfigureAwait(false);
            return new(released,result,released.Freeze.State==FreezeLeaseState.Released);
        }finally{gate.Release();}
    }
    /// <summary>One bounded advisory Dodo restore assessment; no recursive restart,
    /// code publication or delivery replay. Post-mutation cases remain blocked.</summary>
    public async Task<OrderRecoveryAssessment> AssessDodoRestoreAsync(DeviceLifecycleCoordinator.DeviceLifecycleLease device,
        string identity,AirportMonitorResult? transition,string? expectedCode,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(device);await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
            device.RequireOrder(device.OrderId);
            return await recovery.AssessAsync(device.OrderId,identity,transition,expectedCode,ct).ConfigureAwait(false);
        }finally{gate.Release();}
    }
}
