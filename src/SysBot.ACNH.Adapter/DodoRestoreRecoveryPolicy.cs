namespace SysBot.ACNH.Adapter;

public enum DeliveryCheckpoint { BeforeMutation, MutationInFlight, MutationConfirmed, DeliveryInProgress, DeliveryCommitted }
public enum DeviceObservation { Healthy, TransportFault, IdentityMismatch, Unknown }
public enum DodoRecoveryAction { WaitForScene, VerifyDestination, VerifyExistingSession, RequireReconciliation, RequireReconnect, RequireOperator, StopCommitted }
public enum FreezeOwnership { NotOwned, OwnedPaused, Unknown }
public enum FreezeRecoveryAction { None, VerifyCurrentState, ReviewOwnedPause }
public enum SessionObservation { Unknown, Active, Inactive }
public sealed record DodoRecoveryContext(string OrderId,DeliveryCheckpoint Checkpoint,
    DeviceObservation Device,FreezeOwnership Freeze,AirportMonitorResult? Transition,
    SessionObservation Session,bool DodoCodeVerified,int RecoveryAttempts);
public sealed record DodoRecoveryDecision(string OrderId,DodoRecoveryAction Action,
    FreezeRecoveryAction FreezeAction,string Reason);

/// <summary>Pure advisory policy. The caller persists the order checkpoint and recovery count,
/// verifies identity and session state, and executes any approved actions outside this class.
/// Never returns an instruction to replay an order, write, HID, restart or publish a code.</summary>
public sealed class DodoRestoreRecoveryPolicy
{
    private readonly int maxRecoveryAttempts;
    public DodoRestoreRecoveryPolicy(int maxRecoveryAttempts=3)
    {
        if(maxRecoveryAttempts is <1 or >10)throw new ArgumentOutOfRangeException(nameof(maxRecoveryAttempts));
        this.maxRecoveryAttempts=maxRecoveryAttempts;
    }
    public DodoRecoveryDecision Decide(DodoRecoveryContext c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if(string.IsNullOrWhiteSpace(c.OrderId)||c.OrderId.Length>256)throw new ArgumentException("Stable order ID required.");
        if(!Enum.IsDefined(c.Checkpoint)||!Enum.IsDefined(c.Device)||!Enum.IsDefined(c.Freeze)||!Enum.IsDefined(c.Session)||c.RecoveryAttempts<0)
            throw new ArgumentException("Invalid recovery context.");
        if(c.Transition is { } t && (!Enum.IsDefined(t.Outcome)||!Enum.IsDefined(t.Snapshot.Phase)||
            (t.Outcome==AirportMonitorOutcome.Completed)!=(t.Snapshot.Phase==AirportTransitionPhase.Completed)||
            (t.Outcome==AirportMonitorOutcome.ObservationLimit)!=(t.Snapshot.Phase==AirportTransitionPhase.ObservationLimit)||
            (t.Outcome==AirportMonitorOutcome.Completed&&(!t.Snapshot.SawTransition||t.Snapshot.ConsecutiveStable<2||t.Snapshot.Destination!=DestinationEvidence.Match||t.Snapshot.LastScene!=AcnhSceneState.Overworld))))
            throw new ArgumentException("Inconsistent transition result.");
        var freeze=c.Freeze switch{
            FreezeOwnership.NotOwned=>FreezeRecoveryAction.None,
            FreezeOwnership.OwnedPaused when c.Device==DeviceObservation.Healthy=>FreezeRecoveryAction.ReviewOwnedPause,
            _=>FreezeRecoveryAction.VerifyCurrentState
        };
        DodoRecoveryDecision Decision(DodoRecoveryAction action,string why)=>new(c.OrderId,action,freeze,why);
        if(c.Checkpoint==DeliveryCheckpoint.DeliveryCommitted)return Decision(DodoRecoveryAction.StopCommitted,"Committed order must not be replayed.");
        if(c.Checkpoint is DeliveryCheckpoint.MutationInFlight or DeliveryCheckpoint.MutationConfirmed or DeliveryCheckpoint.DeliveryInProgress)
            return Decision(DodoRecoveryAction.RequireReconciliation,"Existing order side effects must be reconciled before any continuation.");
        if(c.Device==DeviceObservation.IdentityMismatch)return Decision(DodoRecoveryAction.RequireOperator,"Device/game identity mismatch.");
        if(c.Device==DeviceObservation.TransportFault)return Decision(DodoRecoveryAction.RequireReconnect,"Transport fault; explicit reconnection and identity check required.");
        if(c.Device!=DeviceObservation.Healthy)return Decision(DodoRecoveryAction.RequireOperator,"Device identity or connection not verified.");
        if(c.RecoveryAttempts>=maxRecoveryAttempts)return Decision(DodoRecoveryAction.RequireOperator,"Recovery budget exhausted.");
        if(c.Transition==null)return Decision(DodoRecoveryAction.WaitForScene,"No current transition evidence.");
        if(c.Transition.Outcome!=AirportMonitorOutcome.Completed)
            return Decision(c.Transition.Snapshot.SawTransition?DodoRecoveryAction.VerifyDestination:DodoRecoveryAction.WaitForScene,
                "Airport transition not confirmed; do not advance order.");
        return Decision(DodoRecoveryAction.VerifyExistingSession,
            c.Session==SessionObservation.Active&&c.DodoCodeVerified
                ?"Existing session and code observed; caller must reconcile checkpoint before continuing."
                :"Verify live session and Dodo code; no automatic restart or code publication.");
    }
}
