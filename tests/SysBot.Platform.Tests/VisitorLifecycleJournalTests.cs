using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class VisitorLifecycleJournalTests
{
    private string root=null!;
    private OrderCheckpointStore store=null!;
    private DeviceLifecycleCoordinator.DeviceLifecycleLease device=null!;
    private Guid session,recipient;
    private OrderCheckpointRecord order=null!;
    [SetUp] public async Task Setup(){
        root=Path.Combine(Path.GetTempPath(),"visitor-journal-"+Guid.NewGuid().ToString("N"));
        store=new(Path.Combine(root,"orders"));device=new DeviceLifecycleCoordinator(Path.Combine(root,"device")).Open("slot","order");
        order=store.Create("order","device");
        foreach(var next in new[]{DeliveryCheckpoint.MutationInFlight,DeliveryCheckpoint.MutationConfirmed})
            order=store.Advance(order.OrderId,order.DeviceIdentity,order.Revision,next,"fixture");
        session=Guid.NewGuid();recipient=Guid.NewGuid();
        var d=new OrvilleNormalDialogue(Path.Combine(root,"dialogue"),store,device,
            new[]{new OrvilleNormalStep("ui.orville",OrvilleNormalInput.A,"ui.gate-active")});
        int reads=0;
        await d.ExecuteNextAsync(_=>Task.FromResult(new OrvilleObservation("device",++reads==1?"ui.orville":"ui.gate-active",Guid.NewGuid(),true)),
            (b,id,t)=>Task.CompletedTask);
        var v=new DodoSessionVerifier(_=>Task.FromResult<string?>("device"),_=>Task.FromResult(new byte[]{1}),_=>Task.FromResult("AB123"u8.ToArray()));
        var pub=await d.PublishDiscoveredCodeAsync(_=>Task.FromResult(new OrvilleObservation("device","ui.gate-active",Guid.NewGuid(),true)),
            v,recipient,(i,c,t)=>Task.FromResult<DodoPublicationReceipt?>(new(i,true)));
        Assert.That(pub.Confirmed,Is.True);
    }
    [TearDown] public void Cleanup(){device.Dispose();Directory.Delete(root,true);}
    private OrderCheckpointRecord Begin()=>order=store.BeginTrackedDelivery(order,recipient,session);
    private void Sample(int guests,bool transition=false){
        order=store.ReserveVisitorObservation(order,session);
        order=store.RecordVisitorObservation(order,session,order.Visitor!.PendingObservation!.Value,
            new(VisitorRosterOutcome.Stable,transition?AcnhSceneState.UserArriveLeaving:AcnhSceneState.Overworld,guests));
    }
    private void Depart(){Begin();Sample(0);Sample(0,true);Sample(1);Sample(1,true);Sample(0);}
    private VisitorCompletionReceipt Receipt()=>new(Guid.NewGuid(),order.Visitor!.TrackingId,order.Visitor.PublicationId,recipient,true,true,true);
    [Test] public void PublicationRecipientMustMatch(){
        Assert.Throws<InvalidOperationException>(()=>store.BeginTrackedDelivery(order,Guid.NewGuid(),session));
        Assert.That(store.Load("order"),Is.EqualTo(order));
    }
    [Test] public void DurableSampleIntentBlocksRestartAndOrdinaryAdvance(){
        Begin();Sample(0);order=store.ReserveVisitorObservation(order,session);
        var reopened=new OrderCheckpointStore(Path.Combine(root,"orders"));Assert.That(reopened.Load("order"),Is.EqualTo(order));
        Assert.Throws<InvalidOperationException>(()=>reopened.ReserveVisitorObservation(order,Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(()=>reopened.ReserveVisitorObservation(order,session));
        Assert.Throws<InvalidOperationException>(()=>reopened.Advance(order.OrderId,order.DeviceIdentity,order.Revision,DeliveryCheckpoint.DeliveryCommitted,"bypass"));
        order=reopened.QuarantineTrackedDelivery(order);
        Assert.That(order.Visitor!.Phase,Is.EqualTo(VisitorLifecyclePhase.ReconciliationRequired));
        Assert.Throws<InvalidOperationException>(()=>reopened.RecordVisitorObservation(order,session,order.Visitor.PendingObservation!.Value,new(VisitorRosterOutcome.Stable,AcnhSceneState.Overworld,0)));
    }
    [Test] public void StaleRevisionAndWrongObservationCannotAdvance(){
        Begin();var before=order;order=store.ReserveVisitorObservation(order,session);
        var evidence=new VisitorRosterEvidence(VisitorRosterOutcome.Stable,AcnhSceneState.Overworld,0);
        Assert.Throws<InvalidOperationException>(()=>store.RecordVisitorObservation(before,session,order.Visitor!.PendingObservation!.Value,evidence));
        Assert.Throws<InvalidOperationException>(()=>store.RecordVisitorObservation(order,session,Guid.NewGuid(),evidence));
        Assert.That(store.Load("order"),Is.EqualTo(order));
    }
    [Test] public void DepartureIsNotCollectionOrCompletion(){
        Depart();Assert.That(order.Visitor!.Phase,Is.EqualTo(VisitorLifecyclePhase.DepartureObserved));
        Assert.That(order.Visitor.Observations,Is.EqualTo(5));
        Assert.Throws<InvalidOperationException>(()=>store.Advance(order.OrderId,order.DeviceIdentity,order.Revision,DeliveryCheckpoint.DeliveryCommitted,"bypass"));
        var receipt=Receipt();
        Assert.Throws<InvalidOperationException>(()=>store.CommitTrackedDelivery(order,session,receipt with{CollectionVerified=false}));
        Assert.Throws<InvalidOperationException>(()=>store.CommitTrackedDelivery(order,session,receipt with{IdentityVerified=false}));
        Assert.Throws<InvalidOperationException>(()=>store.CommitTrackedDelivery(order,session,receipt with{CompletionNotificationConfirmed=false}));
        Assert.Throws<InvalidOperationException>(()=>store.CommitTrackedDelivery(order,session,receipt with{RecipientId=Guid.NewGuid()}));
        Assert.Throws<InvalidOperationException>(()=>store.CommitTrackedDelivery(order,Guid.NewGuid(),receipt));
        order=store.CommitTrackedDelivery(order,session,receipt);
        Assert.That(order.Checkpoint,Is.EqualTo(DeliveryCheckpoint.DeliveryCommitted));
        Assert.That(order.Visitor!.CompletionReceiptId,Is.EqualTo(receipt.ReceiptId));
        Assert.Throws<InvalidOperationException>(()=>store.CommitTrackedDelivery(order,session,receipt));
    }
    [Test] public void UnexpectedSecondGuestBlocksCompletion(){
        Begin();Sample(0);Sample(0,true);Sample(1);Sample(1,true);Sample(2);
        Assert.That(order.Visitor!.Phase,Is.EqualTo(VisitorLifecyclePhase.ReconciliationRequired));
        Assert.Throws<InvalidOperationException>(()=>store.CommitTrackedDelivery(order,session,Receipt()));
    }
    [Test] public void RestartBetweenObservationsCannotResumeOldSession(){
        Begin();Sample(0);var reopened=new OrderCheckpointStore(Path.Combine(root,"orders"));
        Assert.Throws<InvalidOperationException>(()=>reopened.ReserveVisitorObservation(order,Guid.NewGuid()));
        order=reopened.QuarantineTrackedDelivery(order);
        Assert.That(order.Visitor!.Phase,Is.EqualTo(VisitorLifecyclePhase.ReconciliationRequired));
    }
}
