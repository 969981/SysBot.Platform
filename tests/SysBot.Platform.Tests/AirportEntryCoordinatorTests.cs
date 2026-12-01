using NUnit.Framework;
using SysBot.ACNH.Adapter;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class AirportEntryCoordinatorTests
{
    private sealed class Backend:IVerifiedFreezeBackend
    {
        public ulong Generation=2;public int Acquire,Release,Motion,Readback;
        private string? owner;
        public Task<VerifiedFreezeState> AcquireAsync(string id,string token,CancellationToken ct){Acquire++;owner=token;Generation++;return Task.FromResult(VerifiedFreezeState.PausedByThisToken);}
        public Task<VerifiedFreezeState> ReleaseAsync(string id,string token,CancellationToken ct){Assert.That(token,Is.EqualTo(owner));Release++;owner=null;Generation++;return Task.FromResult(VerifiedFreezeState.Active);}
        public Task<VerifiedFreezeState> ObserveAsync(string id,string token,CancellationToken ct)=>Task.FromResult(owner==null?VerifiedFreezeState.Active:owner==token?VerifiedFreezeState.PausedByThisToken:VerifiedFreezeState.PausedByOther);
    }
    [TestCase("success")]
    [TestCase("timeout")]
    [TestCase("disconnect")]
    [TestCase("cancel")]
    [TestCase("identity")]
    [TestCase("readback")]
    public async Task OneAttemptPersistsIntentAndNeverReleasesOnUnverifiedScene(string scenario)
    {
        string root=Path.Combine(Path.GetTempPath(),"airport-entry-"+Guid.NewGuid().ToString("N"));
        try{
            var store=new OrderCheckpointStore(Path.Combine(root,"orders"));
            var record=store.Create("order","device");
            using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"device")).Open("physical-slot","order");
            var backend=new Backend();
            var coordinator=new AirportEntryCoordinator(store,new FreezePauseLease(store,backend));
            using var cts=new CancellationTokenSource();
            async Task<AirportMonitorResult> Motion(CancellationToken token){
                backend.Motion++;
                var saved=store.Load("order")!;
                Assert.That(saved.Checkpoint,Is.EqualTo(DeliveryCheckpoint.MutationInFlight));
                Assert.That(saved.Freeze.State,Is.EqualTo(FreezeLeaseState.OwnedPaused));
                if(scenario=="disconnect")throw new IOException("link fault");
                if(scenario=="cancel"){cts.Cancel();token.ThrowIfCancellationRequested();}
                int count=0;
                var monitor=new AirportTransitionMonitor(_=>{
                    count++;
                    return Task.FromResult(count==1?new SceneReadResult(AcnhSceneState.Loading,0xC906,1,SceneUnavailableReason.None):
                        new SceneReadResult(AcnhSceneState.Overworld,0xC0066666,1,SceneUnavailableReason.None));
                },_=>Task.FromResult<bool?>(false),(_,_)=>Task.FromResult(scenario=="timeout"?DestinationEvidence.Unknown:DestinationEvidence.Match),
                    maxObservations:4,interval:TimeSpan.Zero);
                var result=await monitor.ObserveAsync(AirportDirection.Enter,token);
                if(scenario=="identity")backend.Generation++;
                return result;
            }
            Task<AirportEntryExecution> Run()=>coordinator.EnterAsync(record,device,_=>Task.FromResult(backend.Generation),
                _=>Task.CompletedTask,Motion,(g,_)=>{
                    backend.Readback++;Assert.That(g,Is.EqualTo(backend.Generation));
                    if(scenario=="readback")throw new IOException("readback failed");
                    return Task.CompletedTask;
                },cts.Token);
            if(scenario=="cancel")Assert.CatchAsync<OperationCanceledException>(async()=>await Run());
            else if(scenario is "disconnect" or "identity" or "readback")Assert.ThrowsAsync<IOException>(async()=>await Run());
            else Assert.That((await Run()).ReadyForReconciliation,Is.EqualTo(scenario=="success"));
            var final=store.Load("order")!;
            bool released=scenario is "success" or "readback";
            Assert.That(final.Checkpoint,Is.EqualTo(DeliveryCheckpoint.MutationInFlight));
            Assert.That(final.Freeze.State,Is.EqualTo(released?FreezeLeaseState.Released:FreezeLeaseState.OwnedPaused));
            Assert.That(backend.Acquire,Is.EqualTo(1));Assert.That(backend.Motion,Is.EqualTo(1));
            Assert.That(backend.Release,Is.EqualTo(released?1:0));Assert.That(backend.Readback,Is.EqualTo(released?1:0));
            if(scenario!="cancel")Assert.ThrowsAsync<InvalidOperationException>(async()=>await Run());
            Assert.That(backend.Motion,Is.EqualTo(1));
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
