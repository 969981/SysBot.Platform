using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class OrvilleNormalDialogueTests
{
    private string root=null!;
    private OrderCheckpointStore orders=null!;
    private DeviceLifecycleCoordinator.DeviceLifecycleLease device=null!;
    private string Journal=>Path.Combine(root,"dialogue");
    private static readonly OrvilleNormalStep[] Plan=[
        new("ui.orville",OrvilleNormalInput.A,"ui.fixture-menu"),
        new("ui.fixture-menu",OrvilleNormalInput.Down,"ui.gate-active")];
    [SetUp] public void Setup(){
        root=Path.Combine(Path.GetTempPath(),"orville-"+Guid.NewGuid().ToString("N"));
        orders=new(Path.Combine(root,"orders"));
        device=new DeviceLifecycleCoordinator(Path.Combine(root,"devices")).Open("slot","order");
        var r=orders.Create("order","device");
        r=orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.MutationInFlight,"airport intent");
        orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.MutationConfirmed,"fixture airport verified");
    }
    [TearDown] public void Cleanup(){device.Dispose();Directory.Delete(root,true);}
    private OrvilleNormalDialogue Driver(OrvilleNormalStep[]? plan=null)=>new(Journal,orders,device,plan??Plan);
    private static OrvilleObservation At(string state,Guid? capture=null,bool verified=true,string identity="device")
        =>new(identity,state,capture??Guid.NewGuid(),verified);
    private static Func<CancellationToken,Task<OrvilleObservation>> Sequence(params OrvilleObservation[] values){
        var q=new Queue<OrvilleObservation>(values);return _=>Task.FromResult(q.Dequeue());
    }
    private static Task Never(OrvilleNormalInput input,Guid id,CancellationToken token)=>throw new AssertionException("Unexpected input.");
    [Test] public async Task StepsPersistBeforeInputAndCompleteWithoutOrderCommit(){
        var d=Driver();int sends=0;
        Task Execute(OrvilleNormalInput input,Guid id,CancellationToken ct){
            var saved=File.ReadAllText(Directory.GetFiles(Journal,"*.json").Single());
            Assert.That(saved,Does.Contain(id.ToString()).IgnoreCase);
            Assert.That(saved,Does.Contain("\"Outcome\":null"));
            Assert.That(input,Is.EqualTo(Plan[sends].Input));sends++;return Task.CompletedTask;
        }
        var first=await d.ExecuteNextAsync(Sequence(At("ui.orville"),At("ui.fixture-menu")),Execute);
        Assert.That(first.Steps.Single().Outcome,Is.EqualTo(OrvilleStepOutcome.Observed));
        var second=await Driver().ExecuteNextAsync(Sequence(At("ui.fixture-menu"),At("ui.gate-active")),Execute);
        Assert.That(second.Steps.Length,Is.EqualTo(2));Assert.That(sends,Is.EqualTo(2));
        Assert.That(orders.Load("order")!.Checkpoint,Is.EqualTo(DeliveryCheckpoint.MutationConfirmed));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
    }
    [Test] public async Task LostAckBlocksReplayAndAllowsReadOnlyReconciliation(){
        int sends=0;
        Assert.ThrowsAsync<IOException>(async()=>{await Driver().ExecuteNextAsync(Sequence(At("ui.orville")),(b,id,t)=>{
            sends++;throw new IOException("ACK lost");});});
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ReconcilePendingAsync(Sequence(At("ui.orville")));});
        var j=await Driver().ReconcilePendingAsync(Sequence(At("ui.fixture-menu")));
        Assert.That(j.Steps.Single().Outcome,Is.EqualTo(OrvilleStepOutcome.Reconciled));
        Assert.That(sends,Is.EqualTo(1));
    }
    [TestCase("ui.local-play",true,"device")]
    [TestCase("ui.orville",false,"device")]
    [TestCase("ui.orville",true,"other-device")]
    public void InvalidPreObservationNeverSends(string boundary,bool verified,string identity){
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ExecuteNextAsync(Sequence(At(boundary,verified:verified,identity:identity)),Never);});
        Assert.That(Directory.GetFiles(Journal,"*.json"),Is.Empty);
    }
    [Test] public void StaleCaptureCannotConfirm(){
        var id=Guid.NewGuid();
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ExecuteNextAsync(
            Sequence(At("ui.orville",id),At("ui.fixture-menu",id)),(b,o,t)=>Task.CompletedTask);});
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
    }
    [Test] public void CancellationAfterIntentPreventsReplay(){
        using var cts=new CancellationTokenSource();
        Assert.ThrowsAsync<OperationCanceledException>(async()=>{await Driver().ExecuteNextAsync(Sequence(At("ui.orville")),
            (b,id,t)=>{cts.Cancel();return Task.CompletedTask;},cts.Token);});
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
    }
    [Test] public async Task PlanOrOrderRevisionChangeInvalidatesJournal(){
        await Driver().ExecuteNextAsync(Sequence(At("ui.orville"),At("ui.fixture-menu")),(b,id,t)=>Task.CompletedTask);
        var alternate=new[]{Plan[0] with{Input=OrvilleNormalInput.B},Plan[1]};
        Assert.ThrowsAsync<InvalidDataException>(async()=>{await Driver(alternate).ExecuteNextAsync(Sequence(),Never);});
        var r=orders.Load("order")!;
        orders.CountRecovery(r.OrderId,r.DeviceIdentity,r.Revision,3,"other recovery");
        Assert.ThrowsAsync<InvalidDataException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
    }
    [Test] public void RejectsCyclicOrUnboundedPlan(){
        Assert.Throws<ArgumentException>(()=>Driver([new("ui.orville",OrvilleNormalInput.A,"ui.orville"),Plan[0],Plan[1]]));
        Assert.Throws<ArgumentException>(()=>Driver(Enumerable.Repeat(Plan[0],65).ToArray()));
    }
    [Test] public async Task CommittedOrderCannotExecute(){
        var r=orders.Load("order")!;
        r=orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"fixture");
        orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryCommitted,"fixture");
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
        await Task.CompletedTask;
    }
    [Test] public void CorruptJournalCannotBeRecreated(){
        var d=Driver();var key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("order")));
        File.WriteAllText(Path.Combine(Journal,key+".json"),"{");
        Assert.ThrowsAsync<System.Text.Json.JsonException>(async()=>{await d.ExecuteNextAsync(Sequence(),Never);});
    }
}
