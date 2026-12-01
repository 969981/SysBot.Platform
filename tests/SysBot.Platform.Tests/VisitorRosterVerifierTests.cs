using System.Text;
using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class VisitorRosterVerifierTests
{
    const int Stride=28;
    private static byte[] Roster(params string[] names){
        var data=new byte[VisitorRosterVerifier.ReadLength(Stride)];
        for(int i=0;i<names.Length;i++)Encoding.Unicode.GetBytes(names[i]).CopyTo(data,i*Stride);
        return data;
    }
    private static DodoSessionVerifier Dodo(byte online=1,string code="AB123")=>new(
        _=>Task.FromResult<string?>("device"),_=>Task.FromResult(new[]{online}),_=>Task.FromResult(Encoding.ASCII.GetBytes(code)));
    private static VisitorRosterVerifier Reader(byte[] a,byte[] b,AcnhSceneState[]? states=null,DodoSessionVerifier? dodo=null){
        var snapshots=new Queue<byte[]>(new[]{a,b});
        var scenes=new Queue<AcnhSceneState>(states??Enumerable.Repeat(AcnhSceneState.Overworld,3));
        return new(Stride,_=>Task.FromResult(scenes.Dequeue()),_=>Task.FromResult(snapshots.Dequeue()),dodo??Dodo());
    }
    [Test] public async Task StableRosterReturnsCountWithoutNames(){
        var data=Roster("Guest","Host");
        var r=await Reader(data,data).ObserveAsync("device","AB123","Host");
        Assert.That(r.Stable,Is.True);Assert.That(r.GuestCount,Is.EqualTo(1));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(r),Does.Not.Contain("Host"));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(r),Does.Not.Contain("\"Guest\""));
    }
    [TestCase("Host","Host")]
    [TestCase("Guest","Other")]
    [TestCase("Host"," ")]
    public async Task AmbiguousNamesCannotEstablishRoster(string first,string second){
        var data=Roster(first,second);
        var r=await Reader(data,data).ObserveAsync("device","AB123","Host");
        Assert.That(r.Stable,Is.False);Assert.That(r.GuestCount,Is.Null);
    }
    [Test] public async Task ChangedRosterIsUnknown(){
        var r=await Reader(Roster("Host","Guest"),Roster("Host","Other")).ObserveAsync("device","AB123","Host");
        Assert.That(r.Stable,Is.False);
    }
    [Test] public async Task SceneChangesDuringSnapshotAreUnknown(){
        var a=Roster("Host");
        var r=await Reader(a,a,new[]{AcnhSceneState.Overworld,AcnhSceneState.UserArriveLeaving}).ObserveAsync("device","AB123","Host");
        Assert.That(r.Stable,Is.False);
    }
    [Test] public async Task InvalidUtf16IsUnknown(){
        var data=Roster("Host");data[Stride]=0;data[Stride+1]=0xD8;
        var r=await Reader(data,data).ObserveAsync("device","AB123","Host");
        Assert.That(r.Stable,Is.False);
    }
    [Test] public async Task InactiveDodoDoesNotReadRoster(){
        var reader=new VisitorRosterVerifier(Stride,_=>throw new AssertionException("scene"),_=>throw new AssertionException("roster"),Dodo(0));
        Assert.That((await reader.ObserveAsync("device","AB123","Host")).Stable,Is.False);
    }
    [Test] public async Task SessionChangeAfterRosterDiscardsEvidence(){
        int codes=0;var dodo=new DodoSessionVerifier(_=>Task.FromResult<string?>("device"),_=>Task.FromResult(new byte[]{1}),
            _=>Task.FromResult(Encoding.ASCII.GetBytes(++codes<=2?"AB123":"ZZ999")));
        var data=Roster("Host");
        Assert.That((await Reader(data,data,dodo:dodo).ObserveAsync("device","AB123","Host")).Stable,Is.False);
    }
    private static VisitorRosterEvidence State(int count,bool transition=false)=>new(VisitorRosterOutcome.Stable,
        transition?AcnhSceneState.UserArriveLeaving:AcnhSceneState.Overworld,count);
    [Test] public void SingleGuestArrivalAndDepartureRequiresBothTransitions(){
        var m=new VisitorLifecycleMonitor();
        Assert.That(m.Observe(State(0)),Is.EqualTo(VisitorLifecyclePhase.AwaitArrival));
        Assert.That(m.Observe(State(0,true)),Is.EqualTo(VisitorLifecyclePhase.ArrivalTransition));
        Assert.That(m.Observe(State(1)),Is.EqualTo(VisitorLifecyclePhase.GuestPresent));
        Assert.That(m.Observe(State(1,true)),Is.EqualTo(VisitorLifecyclePhase.DepartureTransition));
        Assert.That(m.Observe(State(0)),Is.EqualTo(VisitorLifecyclePhase.DepartureObserved));
    }
    [Test] public void SecondArrivalCannotBeTreatedAsDeparture(){
        var m=new VisitorLifecycleMonitor();m.Observe(State(0));m.Observe(State(0,true));m.Observe(State(1));m.Observe(State(1,true));
        Assert.That(m.Observe(State(2)),Is.EqualTo(VisitorLifecyclePhase.ReconciliationRequired));
    }
    [Test] public void MissedTransitionOrUnknownEvidenceStops(){
        var m=new VisitorLifecycleMonitor();m.Observe(State(0));
        Assert.That(m.Observe(State(1)),Is.EqualTo(VisitorLifecyclePhase.ReconciliationRequired));
        Assert.That(m.Observe(State(0)),Is.EqualTo(VisitorLifecyclePhase.ReconciliationRequired));
        var other=new VisitorLifecycleMonitor();other.Observe(State(0));
        Assert.That(other.Observe(new(VisitorRosterOutcome.Unknown,AcnhSceneState.Unknown,null)),Is.EqualTo(VisitorLifecyclePhase.ReconciliationRequired));
    }
}
