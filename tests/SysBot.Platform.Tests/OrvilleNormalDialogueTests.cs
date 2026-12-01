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
        Assert.Throws<InvalidOperationException>(()=>orders.CountRecovery(r.OrderId,r.DeviceIdentity,r.Revision,3,"other recovery"));
        Assert.Throws<InvalidOperationException>(()=>orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass"));
        Assert.That(orders.Load("order"),Is.EqualTo(r));
    }
    private static DodoSessionVerifier Verifier(byte online=1,string code="AB123")=>new(
        _=>Task.FromResult<string?>("device"),_=>Task.FromResult(new[]{online}),_=>Task.FromResult(System.Text.Encoding.ASCII.GetBytes(code)));
    [Test] public async Task CompleteJournalRequiresFreshDodoBeforeCheckpointAdvance(){
        await Driver().ExecuteNextAsync(Sequence(At("ui.orville"),At("ui.fixture-menu")),(b,id,t)=>Task.CompletedTask);
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().VerifyCompletionAsync(Sequence(),Verifier(),"AB123");});
        await Driver().ExecuteNextAsync(Sequence(At("ui.fixture-menu"),At("ui.gate-active")),(b,id,t)=>Task.CompletedTask);
        var r=orders.Load("order")!;
        Assert.Throws<InvalidOperationException>(()=>orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass"));
        var wrong=await Driver().VerifyCompletionAsync(Sequence(At("ui.gate-active")),Verifier(code:"ZZ999"),"AB123");
        Assert.That(wrong.Verified,Is.False);
        Assert.Throws<InvalidOperationException>(()=>new OrderCheckpointStore(Path.Combine(root,"orders")).Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass"));
        var inactive=await Driver().VerifyCompletionAsync(Sequence(At("ui.gate-active")),Verifier(0),"AB123");
        Assert.That(inactive.Verified,Is.False);
        var ok=await Driver().VerifyCompletionAsync(Sequence(At("ui.gate-active")),Verifier(),"AB123");
        Assert.That(ok.Verified,Is.True);
        Assert.That(orders.Load("order"),Is.EqualTo(r));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
        var next=orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"verified by caller");
        Assert.That(next.Checkpoint,Is.EqualTo(DeliveryCheckpoint.DeliveryInProgress));
    }
    [Test] public void ActiveGuardSurvivesLostAckAndMissingJournal(){
        Assert.ThrowsAsync<IOException>(async()=>{await Driver().ExecuteNextAsync(Sequence(At("ui.orville")),(b,id,t)=>throw new IOException("lost"));});
        var r=orders.Load("order")!;
        File.Delete(Directory.GetFiles(Journal,"*.json").Single());
        Assert.ThrowsAsync<InvalidDataException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
        Assert.ThrowsAsync<InvalidDataException>(async()=>{await Driver().ReconcilePendingAsync(Sequence());});
        var alternate=new OrvilleNormalDialogue(Path.Combine(root,"alternate"),orders,device,Plan);
        Assert.ThrowsAsync<InvalidDataException>(async()=>{await alternate.ExecuteNextAsync(Sequence(),Never);});
        Assert.Throws<InvalidOperationException>(()=>orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass"));
    }
    [Test] public void CorruptGuardBlocksOrdinaryCheckpointMutation(){
        Assert.ThrowsAsync<IOException>(async()=>{await Driver().ExecuteNextAsync(Sequence(At("ui.orville")),(b,id,t)=>throw new IOException("lost"));});
        File.WriteAllText(Directory.GetFiles(Path.Combine(root,"orders"),"*.dialogue").Single(),"{");
        var r=orders.Load("order")!;
        Assert.Throws<System.Text.Json.JsonException>(()=>orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass"));
        Assert.ThrowsAsync<System.Text.Json.JsonException>(async()=>{await Driver().ExecuteNextAsync(Sequence(),Never);});
    }
    private async Task FinishDialogue(){
        await Driver().ExecuteNextAsync(Sequence(At("ui.orville"),At("ui.fixture-menu")),(b,id,t)=>Task.CompletedTask);
        await Driver().ExecuteNextAsync(Sequence(At("ui.fixture-menu"),At("ui.gate-active")),(b,id,t)=>Task.CompletedTask);
    }
    [Test] public async Task DiscoveryPublicationPersistsIntentBeforeSendAndNeverLogsCode(){
        await FinishDialogue();var recipient=Guid.NewGuid();int calls=0;
        var result=await Driver().PublishDiscoveredCodeAsync(Sequence(At("ui.gate-active")),Verifier(),recipient,(intent,code,t)=>{
            calls++;Assert.That(code,Is.EqualTo("AB123"));
            var data=File.ReadAllText(Directory.GetFiles(Path.Combine(root,"orders"),"*.dialogue").Single());
            Assert.That(data,Does.Contain(intent.OperationId.ToString()).IgnoreCase);
            Assert.That(data,Does.Not.Contain(code));
            return Task.FromResult<DodoPublicationReceipt?>(new(intent,true));
        });
        Assert.That(result.Confirmed,Is.True);Assert.That(calls,Is.EqualTo(1));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(result),Does.Not.Contain("AB123"));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().PublishDiscoveredCodeAsync(Sequence(),Verifier(),recipient,(i,c,t)=>throw new AssertionException("Replay"));});
    }
    [Test] public async Task PublicationAckLossBlocksReplayAndKnownCodeBypass(){
        await FinishDialogue();var recipient=Guid.NewGuid();DodoPublicationIntent? saved=null;int calls=0;
        Assert.ThrowsAsync<IOException>(async()=>{await Driver().PublishDiscoveredCodeAsync(Sequence(At("ui.gate-active")),Verifier(),recipient,(i,c,t)=>{
            saved=i;calls++;throw new IOException("ACK lost");});});
        var r=orders.Load("order")!;
        Assert.Throws<InvalidOperationException>(()=>orders.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass"));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().VerifyCompletionAsync(Sequence(),Verifier(),"AB123");});
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().PublishDiscoveredCodeAsync(Sequence(),Verifier(),recipient,(i,c,t)=>throw new AssertionException("Replay"));});
        Assert.ThrowsAsync<InvalidOperationException>(async()=>{await Driver().ReconcilePublicationAsync(Sequence(),Verifier(),Guid.NewGuid(),(i,c,t)=>throw new AssertionException("Wrong recipient"));});
        var unknown=await Driver().ReconcilePublicationAsync(Sequence(At("ui.gate-active")),Verifier(),recipient,(i,c,t)=>Task.FromResult<DodoPublicationReceipt?>(null));
        Assert.That(unknown.Confirmed,Is.False);
        var ok=await Driver().ReconcilePublicationAsync(Sequence(At("ui.gate-active")),Verifier(),recipient,(i,c,t)=>{
            Assert.That(i,Is.EqualTo(saved));Assert.That(c,Is.EqualTo("AB123"));
            return Task.FromResult<DodoPublicationReceipt?>(new(i,true));
        });
        Assert.That(ok.Confirmed,Is.True);Assert.That(calls,Is.EqualTo(1));
    }
    [Test] public async Task InactiveDiscoveryDoesNotCreatePublicationIntent(){
        await FinishDialogue();var recipient=Guid.NewGuid();
        var r=await Driver().PublishDiscoveredCodeAsync(Sequence(At("ui.gate-active")),Verifier(0),recipient,(i,c,t)=>throw new AssertionException("Inactive send"));
        Assert.That(r.Confirmed,Is.False);Assert.That(r.OperationId,Is.Null);
    }
    [Test] public async Task CodeChangeAfterNotificationRetainsGuard(){
        await FinishDialogue();int reads=0;var recipient=Guid.NewGuid();
        var v=new DodoSessionVerifier(_=>Task.FromResult<string?>("device"),_=>Task.FromResult(new byte[]{1}),
            _=>Task.FromResult(System.Text.Encoding.ASCII.GetBytes(++reads<=2?"AB123":"ZZ999")));
        var r=await Driver().PublishDiscoveredCodeAsync(Sequence(At("ui.gate-active")),v,recipient,(i,c,t)=>Task.FromResult<DodoPublicationReceipt?>(new(i,true)));
        Assert.That(r.Confirmed,Is.False);Assert.That(r.Evidence.Code,Is.EqualTo(DodoCodeEvidence.Mismatch));
        var order=orders.Load("order")!;
        Assert.Throws<InvalidOperationException>(()=>orders.Advance(order.OrderId,order.DeviceIdentity,order.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass"));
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
