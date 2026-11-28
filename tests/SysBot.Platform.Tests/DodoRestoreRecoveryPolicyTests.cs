using NUnit.Framework;
using SysBot.ACNH.Adapter;
namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class DodoRestoreRecoveryPolicyTests
{
    private static DodoRecoveryContext Context()=>new("order-42",DeliveryCheckpoint.BeforeMutation,DeviceObservation.Healthy,FreezeOwnership.NotOwned,null,SessionObservation.Unknown,false,0);
    [TestCase(DeliveryCheckpoint.MutationInFlight)]
    [TestCase(DeliveryCheckpoint.MutationConfirmed)]
    [TestCase(DeliveryCheckpoint.DeliveryInProgress)]
    public void ExistingSideEffectsRequireReconciliation(DeliveryCheckpoint checkpoint)
    {
        var decision=new DodoRestoreRecoveryPolicy().Decide(Context() with{Checkpoint=checkpoint,Device=DeviceObservation.TransportFault,Freeze=FreezeOwnership.OwnedPaused});
        Assert.That(decision.Action,Is.EqualTo(DodoRecoveryAction.RequireReconciliation));
        Assert.That(decision.FreezeAction,Is.EqualTo(FreezeRecoveryAction.VerifyCurrentState));
        Assert.That(decision.OrderId,Is.EqualTo("order-42"));
    }
    [Test]
    public void CommittedOrderCannotBeReplayed()
    {
        var decision=new DodoRestoreRecoveryPolicy().Decide(Context() with{Checkpoint=DeliveryCheckpoint.DeliveryCommitted});
        Assert.That(decision.Action,Is.EqualTo(DodoRecoveryAction.StopCommitted));
    }
    [Test]
    public void FaultAndBudgetRequireExplicitRecovery()
    {
        var p=new DodoRestoreRecoveryPolicy();
        Assert.That(p.Decide(Context() with{Device=DeviceObservation.TransportFault}).Action,Is.EqualTo(DodoRecoveryAction.RequireReconnect));
        Assert.That(p.Decide(Context() with{Device=DeviceObservation.IdentityMismatch}).Action,Is.EqualTo(DodoRecoveryAction.RequireOperator));
        Assert.That(p.Decide(Context() with{RecoveryAttempts=3}).Action,Is.EqualTo(DodoRecoveryAction.RequireOperator));
        Assert.That(p.Decide(Context() with{Freeze=FreezeOwnership.Unknown}).FreezeAction,Is.EqualTo(FreezeRecoveryAction.VerifyCurrentState));
    }
    [Test]
    public void IncompleteTransitionCannotAdvanceOrder()
    {
        var p=new DodoRestoreRecoveryPolicy();
        Assert.That(p.Decide(Context()).Action,Is.EqualTo(DodoRecoveryAction.WaitForScene));
        var transition=new AirportMonitorResult(AirportMonitorOutcome.ObservationLimit,
            new(AirportDirection.Enter,AirportTransitionPhase.ObservationLimit,30,0,true,AcnhSceneState.Unavailable,DestinationEvidence.Unknown),TimeSpan.FromSeconds(10));
        var decision=p.Decide(Context() with{Transition=transition,Freeze=FreezeOwnership.OwnedPaused});
        Assert.That(decision.Action,Is.EqualTo(DodoRecoveryAction.VerifyDestination));
        Assert.That(decision.FreezeAction,Is.EqualTo(FreezeRecoveryAction.ReviewOwnedPause));
    }
    [Test]
    public void ConfirmedTransitionStillRequiresSessionVerification()
    {
        var transition=new AirportMonitorResult(AirportMonitorOutcome.Completed,
            new(AirportDirection.Enter,AirportTransitionPhase.Completed,4,2,true,AcnhSceneState.Overworld,DestinationEvidence.Match),TimeSpan.FromSeconds(2));
        var p=new DodoRestoreRecoveryPolicy();
        Assert.That(p.Decide(Context() with{Transition=transition,Session=SessionObservation.Active,DodoCodeVerified=true}).Action,Is.EqualTo(DodoRecoveryAction.VerifyExistingSession));
        Assert.Throws<ArgumentException>(()=>p.Decide(Context() with{Transition=transition with{Snapshot=transition.Snapshot with{Destination=DestinationEvidence.Unknown}}}));
    }
}
