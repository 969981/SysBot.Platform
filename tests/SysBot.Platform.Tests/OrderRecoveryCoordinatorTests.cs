using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class OrderRecoveryCoordinatorTests
{
    private string directory=null!;
    [SetUp] public void Setup()=>directory=Path.Combine(Path.GetTempPath(),"acnh-recovery-"+Guid.NewGuid().ToString("N"));
    [TearDown] public void Cleanup(){if(Directory.Exists(directory))Directory.Delete(directory,true);}
    private static AirportMonitorResult Completed()=>new(AirportMonitorOutcome.Completed,
        new(AirportDirection.Exit,AirportTransitionPhase.Completed,3,2,true,AcnhSceneState.Overworld,DestinationEvidence.Match),TimeSpan.Zero);
    private static DodoSessionVerifier Verifier(Func<CancellationToken,Task<string?>>? identity=null)=>new(
        identity??(_=>Task.FromResult<string?>("device")),_=>Task.FromResult(new byte[]{1}),_=>Task.FromResult("AB123"u8.ToArray()));
    [Test]
    public async Task ExistingSideEffectsNeverProbeOrReplay()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device");
        s.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.MutationInFlight,"intent");
        var c=new OrderRecoveryCoordinator(s,Verifier(_=>throw new AssertionException("Unexpected probe")));
        Assert.That((await c.AssessAsync("order","device",Completed(),"AB123")).Decision.Action,Is.EqualTo(DodoRecoveryAction.RequireReconciliation));
    }
    [Test]
    public async Task AttemptIsPersistedBeforeProbeAndBudgetSurvivesRestart()
    {
        var s=new OrderCheckpointStore(directory);s.Create("order","device");
        var c=new OrderRecoveryCoordinator(s,Verifier(_=>{
            Assert.That(s.Load("order")!.RecoveryAttempts,Is.EqualTo(1));return Task.FromResult<string?>("device");}),1);
        var a=await c.AssessAsync("order","device",Completed(),"AB123");
        Assert.That(a.Session!.Verified,Is.True);
        Assert.That(a.Record.Checkpoint,Is.EqualTo(DeliveryCheckpoint.BeforeMutation));
        var b=new OrderRecoveryCoordinator(new(directory),Verifier(_=>throw new AssertionException("Unexpected probe")),1);
        Assert.That((await b.AssessAsync("order","device",Completed(),"AB123")).Decision.Action,Is.EqualTo(DodoRecoveryAction.RequireOperator));
    }
    [Test]
    public async Task TransportFaultConsumesAttemptWithoutChangingStage()
    {
        var s=new OrderCheckpointStore(directory);s.Create("order","device");
        var c=new OrderRecoveryCoordinator(s,Verifier(_=>throw new IOException("offline")));
        var a=await c.AssessAsync("order","device",Completed(),"AB123");
        Assert.That(a.Decision.Action,Is.EqualTo(DodoRecoveryAction.RequireReconnect));
        Assert.That(s.Load("order")!.RecoveryAttempts,Is.EqualTo(1));
    }
    [Test]
    public void MissingOrderIsNeverCreated()
    {
        var s=new OrderCheckpointStore(directory);var c=new OrderRecoveryCoordinator(s,Verifier());
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await c.AssessAsync("missing","device",Completed(),"AB123");});
        Assert.That(s.Load("missing"),Is.Null);
    }
    [Test]
    public void ConcurrentRevisionInvalidatesEvidence()
    {
        var s=new OrderCheckpointStore(directory);s.Create("order","device");bool changed=false;
        var c=new OrderRecoveryCoordinator(s,Verifier(_=>{
            if(!changed){changed=true;var r=s.Load("order")!;s.CountRecovery(r.OrderId,r.DeviceIdentity,r.Revision,3,"other attempt");}
            return Task.FromResult<string?>("device");}));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await c.AssessAsync("order","device",Completed(),"AB123");});
    }
    [Test]
    public async Task WaitingForSceneDoesNotConsumeSessionBudget()
    {
        var s=new OrderCheckpointStore(directory);s.Create("order","device");
        var c=new OrderRecoveryCoordinator(s,Verifier(_=>throw new AssertionException("Unexpected probe")));
        var a=await c.AssessAsync("order","device",null,"AB123");
        Assert.That(a.Decision.Action,Is.EqualTo(DodoRecoveryAction.WaitForScene));
        Assert.That(a.Record.RecoveryAttempts,Is.Zero);
    }
}
