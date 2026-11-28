using System.Diagnostics;

namespace SysBot.ACNH.Adapter;

public enum AirportMonitorOutcome { Completed, ObservationLimit, DeadlineReached }
public sealed record AirportMonitorResult(AirportMonitorOutcome Outcome,AirportTransitionSnapshot Snapshot,TimeSpan Elapsed);

/// <summary>Read-only observation coordinator. Callbacks must be read-only and honor cancellation.
/// Each call owns a new transition; only one call per monitor can be active.
/// No movement, freeze change, reconnect, order replay or restart is performed.</summary>
public sealed class AirportTransitionMonitor
{
    private readonly Func<CancellationToken,Task<SceneReadResult>> readScene;
    private readonly Func<CancellationToken,Task<bool?>> readLoadingScreen;
    private readonly Func<AirportDirection,CancellationToken,Task<DestinationEvidence>> verifyDestination;
    private readonly int stableRequired,maxObservations;
    private readonly TimeSpan interval,timeout;
    private int active;
    public AirportTransitionMonitor(Func<CancellationToken,Task<SceneReadResult>> readScene,
        Func<CancellationToken,Task<bool?>> readLoadingScreen,
        Func<AirportDirection,CancellationToken,Task<DestinationEvidence>> verifyDestination,
        int stableRequired=2,int maxObservations=30,TimeSpan? interval=null,TimeSpan? timeout=null)
    {
        this.readScene=readScene??throw new ArgumentNullException(nameof(readScene));
        this.readLoadingScreen=readLoadingScreen??throw new ArgumentNullException(nameof(readLoadingScreen));
        this.verifyDestination=verifyDestination??throw new ArgumentNullException(nameof(verifyDestination));
        _=new SceneStateMachine(AirportDirection.Enter,stableRequired,maxObservations);
        this.stableRequired=stableRequired;this.maxObservations=maxObservations;
        this.interval=interval??TimeSpan.FromMilliseconds(500);
        this.timeout=timeout??TimeSpan.FromSeconds(45);
        if(this.interval<TimeSpan.Zero||this.interval>TimeSpan.FromSeconds(5))throw new ArgumentOutOfRangeException(nameof(interval));
        if(this.timeout<=TimeSpan.Zero||this.timeout>TimeSpan.FromMinutes(3))throw new ArgumentOutOfRangeException(nameof(timeout));
    }
    public async Task<AirportMonitorResult> ObserveAsync(AirportDirection direction,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var machine=new SceneStateMachine(direction,stableRequired,maxObservations);
        if(Interlocked.CompareExchange(ref active,1,0)!=0)throw new InvalidOperationException("Airport monitor is already active.");
        var timer=Stopwatch.StartNew();
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(timeout);
        var ct=budget.Token;
        AirportMonitorResult Finish(AirportMonitorOutcome outcome)=>new(outcome,machine.Snapshot,timer.Elapsed);
        try{
            while(true){
                token.ThrowIfCancellationRequested();
                if(budget.IsCancellationRequested||timer.Elapsed>=timeout)return Finish(AirportMonitorOutcome.DeadlineReached);
                // Do not hide an I/O deadline as a harmless polling timeout. In-flight
                // cancellations propagate as a TimeoutException and require transport reconciliation.
                SceneReadResult scene;bool? loading;DestinationEvidence destination=DestinationEvidence.Unknown;
                try{
                    scene=await readScene(ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    loading=await readLoadingScreen(ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if(scene.State==AcnhSceneState.Overworld&&loading==false)
                        destination=await verifyDestination(direction,ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                }catch(OperationCanceledException ex) when(!token.IsCancellationRequested&&budget.IsCancellationRequested){
                    throw new TimeoutException("Airport observation deadline expired during I/O; reconcile connection before resuming.",ex);
                }
                if(timer.Elapsed>=timeout)return Finish(AirportMonitorOutcome.DeadlineReached);
                var s=machine.Observe(new(scene,loading,destination));
                if(s.Phase==AirportTransitionPhase.Completed)return Finish(AirportMonitorOutcome.Completed);
                if(s.Phase==AirportTransitionPhase.ObservationLimit)return Finish(AirportMonitorOutcome.ObservationLimit);
                try{await Task.Delay(interval,ct).ConfigureAwait(false);}
                catch(OperationCanceledException) when(!token.IsCancellationRequested&&budget.IsCancellationRequested){
                    return Finish(AirportMonitorOutcome.DeadlineReached);
                }
            }
        }finally{Volatile.Write(ref active,0);}
    }
}
