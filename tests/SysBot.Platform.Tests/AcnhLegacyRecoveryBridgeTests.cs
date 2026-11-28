using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class AcnhLegacyRecoveryBridgeTests
{
    private string root=null!;
    [SetUp] public void Setup()=>root=Path.Combine(Path.GetTempPath(),"acnh-bridge-"+Guid.NewGuid().ToString("N"));
    [TearDown] public void Cleanup(){if(Directory.Exists(root))Directory.Delete(root,true);}
    private sealed class Backend:IVerifiedFreezeBackend
    {
        public int Acquires,Releases;
        public Task<VerifiedFreezeState> AcquireAsync(string d,string t,CancellationToken ct){Acquires++;return Task.FromResult(VerifiedFreezeState.PausedByThisToken);}
        public Task<VerifiedFreezeState> ReleaseAsync(string d,string t,CancellationToken ct){Releases++;return Task.FromResult(VerifiedFreezeState.Active);}
        public Task<VerifiedFreezeState> ObserveAsync(string d,string t,CancellationToken ct)=>Task.FromResult(VerifiedFreezeState.PausedByThisToken);
    }
    private static AcnhLegacyRecoveryBridge Bridge(OrderCheckpointStore store,Backend backend)=>new(store,new FreezePauseLease(store,backend),
        new OrderRecoveryCoordinator(store,new DodoSessionVerifier(_=>throw new AssertionException("Unexpected Dodo read"),_=>throw new AssertionException("Unexpected flag read"),_=>throw new AssertionException("Unexpected code read"))));
    [TestCase(AirportDirection.Enter,AirportMonitorOutcome.Completed,true)]
    [TestCase(AirportDirection.Exit,AirportMonitorOutcome.Completed,false)]
    [TestCase(AirportDirection.Enter,AirportMonitorOutcome.DeadlineReached,false)]
    public async Task OnlyVerifiedEntryReleases(AirportDirection direction,AirportMonitorOutcome outcome,bool ready)
    {
        var store=new OrderCheckpointStore(Path.Combine(root,"orders"));
        var r=store.Create("order","identity");var backend=new Backend();var bridge=Bridge(store,backend);
        using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"locks")).Open("switch","order");
        var result=await bridge.EnterAirportAsync(device,r,_=>{
            var current=store.Load("order")!;
            Assert.That(current.Checkpoint,Is.EqualTo(DeliveryCheckpoint.MutationInFlight));
            Assert.That(current.Freeze.State,Is.EqualTo(FreezeLeaseState.OwnedPaused));
            var phase=outcome==AirportMonitorOutcome.Completed?AirportTransitionPhase.Completed:AirportTransitionPhase.Transitioning;
            return Task.FromResult(new AirportMonitorResult(outcome,new(direction,phase,3,2,true,AcnhSceneState.Overworld,DestinationEvidence.Match),TimeSpan.Zero));
        });
        Assert.That(result.Ready,Is.EqualTo(ready));Assert.That(backend.Releases,Is.EqualTo(ready?1:0));
        Assert.That(result.Record.Checkpoint,Is.EqualTo(DeliveryCheckpoint.MutationInFlight));
        Assert.That(result.Record.Freeze.State,Is.EqualTo(ready?FreezeLeaseState.Released:FreezeLeaseState.OwnedPaused));
        var assessment=await bridge.AssessDodoRestoreAsync(device,"identity",null,null);
        Assert.That(assessment.Decision.Action,Is.EqualTo(DodoRecoveryAction.RequireReconciliation));
    }
    [Test] public void TransitionExceptionRetainsPauseAndBlocksReplay()
    {
        var store=new OrderCheckpointStore(Path.Combine(root,"orders"));
        var r=store.Create("order","identity");var backend=new Backend();var bridge=Bridge(store,backend);
        using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"locks")).Open("switch","order");
        Assert.ThrowsAsync<IOException>(async()=>await bridge.EnterAirportAsync(device,r,_=>throw new IOException("lost connection")));
        var current=store.Load("order")!;
        Assert.That(current.Freeze.State,Is.EqualTo(FreezeLeaseState.OwnedPaused));
        Assert.That(current.Checkpoint,Is.EqualTo(DeliveryCheckpoint.MutationInFlight));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>await bridge.EnterAirportAsync(device,current,_=>throw new AssertionException("Replay")));
        Assert.That(backend.Acquires,Is.EqualTo(1));Assert.That(backend.Releases,Is.Zero);
    }
}
