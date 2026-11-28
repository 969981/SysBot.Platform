using NUnit.Framework;
using SysBot.ACNH.Adapter;
using SysBot.Base;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class AirportTransitionTests
{
    private static SceneReadResult Scene(AcnhSceneState state)=>state switch{
        AcnhSceneState.Unavailable=>new(state,null,3,SceneUnavailableReason.LegacyEmptyResponse),
        AcnhSceneState.Null=>new(state,0,1,SceneUnavailableReason.None),
        AcnhSceneState.Loading=>new(state,0x1234C906,1,SceneUnavailableReason.None),
        AcnhSceneState.Overworld=>new(state,0xC0066666,1,SceneUnavailableReason.None),
        AcnhSceneState.UserArriveLeaving=>new(state,0xBE200000,1,SceneUnavailableReason.None),
        _=>new(state,0x12345678,1,SceneUnavailableReason.None)
    };
    private static AirportObservation Sample(AcnhSceneState state,bool? loading=false,DestinationEvidence destination=DestinationEvidence.Unknown)
        =>new(Scene(state),loading,destination);
    [Test]
    public void MissingReadsAndVisitorArrivalAreNotAirportTransitionEvidence()
    {
        var m=new SceneStateMachine(AirportDirection.Enter,2,5);
        foreach(var state in new[]{AcnhSceneState.Overworld,AcnhSceneState.Unavailable,AcnhSceneState.UserArriveLeaving,AcnhSceneState.Null,AcnhSceneState.Overworld})
            m.Observe(Sample(state,false,DestinationEvidence.Match));
        Assert.That(m.Snapshot.SawTransition,Is.False);
        Assert.That(m.Snapshot.Phase,Is.EqualTo(AirportTransitionPhase.ObservationLimit));
    }
    [TestCase(AirportDirection.Enter)]
    [TestCase(AirportDirection.Exit)]
    public void StableDestinationRequiresFreshConsecutiveEvidence(AirportDirection direction)
    {
        var m=new SceneStateMachine(direction,2,12);
        m.Observe(Sample(AcnhSceneState.Loading));
        Assert.That(m.Snapshot.Phase,Is.EqualTo(AirportTransitionPhase.Transitioning));
        m.Observe(Sample(AcnhSceneState.Overworld,false,DestinationEvidence.Mismatch));
        Assert.That(m.Snapshot.Phase,Is.EqualTo(AirportTransitionPhase.AwaitingDestination));
        m.Observe(Sample(AcnhSceneState.Overworld,false,DestinationEvidence.Match));
        Assert.That(m.Snapshot.ConsecutiveStable,Is.EqualTo(1));
        m.Observe(Sample(AcnhSceneState.Unavailable));
        Assert.That(m.Snapshot.ConsecutiveStable,Is.Zero);
        m.Observe(Sample(AcnhSceneState.Overworld,null,DestinationEvidence.Match));
        Assert.That(m.Snapshot.ConsecutiveStable,Is.Zero);
        m.Observe(Sample(AcnhSceneState.Overworld,false,DestinationEvidence.Match));
        m.Observe(Sample(AcnhSceneState.Overworld,false,DestinationEvidence.Match));
        Assert.That(m.Snapshot.Phase,Is.EqualTo(AirportTransitionPhase.Completed));
        Assert.Throws<InvalidOperationException>(()=>m.Observe(Sample(AcnhSceneState.Overworld)));
    }
    [Test]
    public void InvalidObservationFailsClosed()
    {
        var m=new SceneStateMachine(AirportDirection.Enter);
        Assert.Throws<ArgumentException>(()=>m.Observe(new(new(AcnhSceneState.Overworld,0,1,SceneUnavailableReason.None),false,DestinationEvidence.Match)));
        Assert.That(m.Snapshot.Observations,Is.Zero);
    }
    [Test]
    public async Task MonitorUsesIndependentLoadingAndDestinationEvidence()
    {
        var samples=new Queue<AirportObservation>(new[]{
            Sample(AcnhSceneState.Overworld,false,DestinationEvidence.Mismatch),
            Sample(AcnhSceneState.Unavailable,true),
            Sample(AcnhSceneState.Loading,true),
            Sample(AcnhSceneState.Overworld,false,DestinationEvidence.Match),
            Sample(AcnhSceneState.Overworld,false,DestinationEvidence.Match)});
        AirportObservation current=default;int destinationCalls=0;
        var monitor=new AirportTransitionMonitor(
            _=>{current=samples.Dequeue();return Task.FromResult(current.Scene);},
            _=>Task.FromResult(current.LoadingScreen),
            (direction,_)=>{Assert.That(direction,Is.EqualTo(AirportDirection.Exit));destinationCalls++;return Task.FromResult(current.Destination);},
            interval:TimeSpan.Zero);
        var result=await monitor.ObserveAsync(AirportDirection.Exit);
        Assert.That(result.Outcome,Is.EqualTo(AirportMonitorOutcome.Completed));
        Assert.That(result.Snapshot.Observations,Is.EqualTo(5));
        Assert.That(destinationCalls,Is.EqualTo(3));Assert.That(samples,Is.Empty);
    }
    [Test]
    public async Task MonitorBoundsObservationsAndNeverInventsDestination()
    {
        int count=0;
        var monitor=new AirportTransitionMonitor(
            _=>Task.FromResult(Scene(++count==1?AcnhSceneState.Loading:AcnhSceneState.Overworld)),
            _=>Task.FromResult<bool?>(false),(_,_)=>Task.FromResult(DestinationEvidence.Unknown),
            maxObservations:3,interval:TimeSpan.Zero);
        var result=await monitor.ObserveAsync(AirportDirection.Enter);
        Assert.That(result.Outcome,Is.EqualTo(AirportMonitorOutcome.ObservationLimit));
        Assert.That(count,Is.EqualTo(3));Assert.That(result.Snapshot.SawTransition,Is.True);
    }
    [Test]
    public async Task MonitorDoesNotSwallowTransportOrCancelAndCanBeReused()
    {
        int calls=0;
        var monitor=new AirportTransitionMonitor(_=>{calls++;throw new IOException("Injected link failure");},
            _=>throw new AssertionException("Unexpected screenshot"),
            (_,_)=>throw new AssertionException("Unexpected destination"),interval:TimeSpan.Zero);
        Assert.ThrowsAsync<IOException>(async()=>await monitor.ObserveAsync(AirportDirection.Enter));
        using var canceled=new CancellationTokenSource();canceled.Cancel();
        Assert.CatchAsync<OperationCanceledException>(async()=>await monitor.ObserveAsync(AirportDirection.Enter,canceled.Token));
        Assert.ThrowsAsync<IOException>(async()=>await monitor.ObserveAsync(AirportDirection.Enter));
        Assert.That(calls,Is.EqualTo(2));await Task.CompletedTask;
    }
    [Test]
    public async Task MonitorRejectsConcurrentObservation()
    {
        var entered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource<SceneReadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var monitor=new AirportTransitionMonitor(async token=>{entered.TrySetResult(true);return await release.Task.WaitAsync(token);},
            _=>Task.FromResult<bool?>(false),(_,_)=>Task.FromResult(DestinationEvidence.Unknown),
            maxObservations:3,interval:TimeSpan.Zero);
        var active=monitor.ObserveAsync(AirportDirection.Enter);
        try{
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.ThrowsAsync<InvalidOperationException>(async()=>await monitor.ObserveAsync(AirportDirection.Exit));
        }finally{release.TrySetResult(Scene(AcnhSceneState.Unavailable));}
        Assert.That((await active).Outcome,Is.EqualTo(AirportMonitorOutcome.ObservationLimit));
    }
    [Test]
    public async Task MonitorDeadlineDuringIoRequiresReconciliation()
    {
        var monitor=new AirportTransitionMonitor(async token=>{await Task.Delay(Timeout.InfiniteTimeSpan,token);return Scene(AcnhSceneState.Overworld);},
            _=>Task.FromResult<bool?>(false),(_,_)=>Task.FromResult(DestinationEvidence.Match),
            timeout:TimeSpan.FromMilliseconds(100));
        var ex=Assert.ThrowsAsync<TimeoutException>(async()=>await monitor.ObserveAsync(AirportDirection.Enter));
        Assert.That(ex!.Message,Does.Contain("reconcile connection"));await Task.CompletedTask;
    }
    [Test]
    public async Task ActualTcpSceneReaderFeedsAirportMonitorWithoutInvalidPointerRead()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        (string Command,string Reply)[] script=[
            ("pointerAll 256 8","0000000000000000\n"),
            ("pointerAll 256 8","0000000000001000\n"),
            ("peekAbsolute 0x0000000000001020 4","\n"),
            ("pointerAll 256 8","0000000000002000\n"),
            ("peekAbsolute 0x0000000000002020 4","06C93412\n"),
            ("pointerAll 256 8","0000000000003000\n"),
            ("peekAbsolute 0x0000000000003020 4","666606C0\n"),
            ("pointerAll 256 8","0000000000004000\n"),
            ("peekAbsolute 0x0000000000004020 4","666606C0\n")];
        var server=Task.Run(async()=>{
            using var peer=await listener.AcceptTcpClientAsync(stop.Token);
            using var stream=peer.GetStream();using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
            foreach(var step in script){
                Assert.That(await reader.ReadLineAsync(stop.Token),Is.EqualTo(step.Command));
                await stream.WriteAsync(Encoding.ASCII.GetBytes(step.Reply),stop.Token);
            }
            Assert.That(await reader.ReadLineAsync(stop.Token),Is.Null);
        });
        try{
            using(var c=new SwitchClient(new SwitchConnectionConfig{IP="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port,Protocol=SwitchProtocol.WiFi},BotbaseProfile.PlatformTcp1)){
                c.Connect();
                var reader=new SceneStateReader(c,new long[]{256,8},maxAttempts:3,pollDelay:TimeSpan.Zero);
                int screens=0;
                var monitor=new AirportTransitionMonitor(reader.ReadAsync,
                    _=>Task.FromResult<bool?>(++screens==1),(_,_)=>Task.FromResult(DestinationEvidence.Match),interval:TimeSpan.Zero);
                var result=await monitor.ObserveAsync(AirportDirection.Enter,stop.Token);
                Assert.That(result.Outcome,Is.EqualTo(AirportMonitorOutcome.Completed));
                Assert.That(result.Snapshot.Observations,Is.EqualTo(3));
            }
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }finally{stop.Cancel();listener.Stop();}
    }
}
