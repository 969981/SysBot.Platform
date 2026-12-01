namespace SysBot.ACNH.Adapter;

public enum AirportTransitionPhase { AwaitingTransition, Transitioning, AwaitingDestination, Stabilizing, Completed, ObservationLimit }
public enum AirportDirection { Enter, Exit }
public enum DestinationEvidence { Unknown, Mismatch, Match }

/// <summary>One observation from the current transition. Destination evidence must be
/// independently verified by the caller for the expected direction, not inferred from Overworld.</summary>
public readonly record struct AirportObservation(SceneReadResult Scene,bool? LoadingScreen,DestinationEvidence Destination);
public sealed record AirportTransitionSnapshot(AirportDirection Direction,AirportTransitionPhase Phase,
    int Observations,int ConsecutiveStable,bool SawTransition,AcnhSceneState? LastScene,
    DestinationEvidence Destination);

/// <summary>Pure, per-transition state machine. Not a game controller; not thread-safe.
/// Missing observations are not proof of a transition, and Overworld does not prove location.</summary>
public sealed class SceneStateMachine
{
    private readonly AirportDirection direction;
    private readonly int stableRequired,maxObservations;
    private int observations,stable;
    private bool sawTransition;
    private AirportTransitionPhase phase=AirportTransitionPhase.AwaitingTransition;
    private AcnhSceneState? last;
    private DestinationEvidence destination;
    public SceneStateMachine(AirportDirection direction,int stableRequired=2,int maxObservations=30)
    {
        if(!Enum.IsDefined(direction))throw new ArgumentOutOfRangeException(nameof(direction));
        if(stableRequired is <2 or >5)throw new ArgumentOutOfRangeException(nameof(stableRequired));
        if(maxObservations<stableRequired+1||maxObservations>120)throw new ArgumentOutOfRangeException(nameof(maxObservations));
        this.direction=direction;this.stableRequired=stableRequired;this.maxObservations=maxObservations;
    }
    public AirportTransitionSnapshot Snapshot=>new(direction,phase,observations,stable,sawTransition,last,destination);
    public AirportTransitionSnapshot Observe(AirportObservation observation)
    {
        if(phase is AirportTransitionPhase.Completed or AirportTransitionPhase.ObservationLimit)
            throw new InvalidOperationException("Transition is terminal; start a new monitor for new evidence.");
        ArgumentNullException.ThrowIfNull(observation.Scene);
        var scene=observation.Scene;
        if(!Enum.IsDefined(scene.State)||!Enum.IsDefined(observation.Destination)||
            (scene.State==AcnhSceneState.Unavailable)!=(!scene.RawValue.HasValue)||
            (scene.State==AcnhSceneState.Unavailable)!=(scene.UnavailableReason!=SceneUnavailableReason.None)||
            (scene.RawValue.HasValue&&SceneStateReader.Decode(scene.RawValue.Value)!=scene.State))
            throw new ArgumentException("Inconsistent scene observation.",nameof(observation));
        observations++;last=scene.State;destination=observation.Destination;
        // Arrival/leaving may mean a remote visitor; it is not evidence of airport entry.
        bool loading=scene.State==AcnhSceneState.Loading||observation.LoadingScreen==true;
        if(loading){sawTransition=true;stable=0;phase=AirportTransitionPhase.Transitioning;}
        else if(!sawTransition){stable=0;phase=AirportTransitionPhase.AwaitingTransition;}
        else if(scene.State==AcnhSceneState.Overworld&&observation.LoadingScreen==false&&destination==DestinationEvidence.Match){
            stable++;phase=stable>=stableRequired?AirportTransitionPhase.Completed:AirportTransitionPhase.Stabilizing;
        }else{
            stable=0;
            phase=scene.State==AcnhSceneState.Unavailable||scene.State==AcnhSceneState.Null||scene.State==AcnhSceneState.UserArriveLeaving
                ?AirportTransitionPhase.Transitioning:AirportTransitionPhase.AwaitingDestination;
        }
        if(phase!=AirportTransitionPhase.Completed&&observations>=maxObservations)phase=AirportTransitionPhase.ObservationLimit;
        return Snapshot;
    }
}
