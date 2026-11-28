using System.Text;
using SysBot.Base.Protocol;
using SysBot.ACNH.Adapter;

// Actual SDK, native C freeze backend and persistent order state. Scene/anchor
// observations and movement boundary are synthetic, not the native HID driver.
static class AirportWireScenarios
{
    public static async Task<List<object>> RunAsync()
    {
        var rows=new List<object>();
        foreach(string scenario in new[]{"success","observation-limit","scene-disconnect","acquire-ack-loss","release-ack-loss","readback-fault","cancel"})
            rows.Add(await RunOne(scenario));
        return rows;
    }
    private static void Check(bool ok,string detail){if(!ok)throw new InvalidDataException(detail);}
    private static async Task<object> RunOne(string scenario)
    {
        Check(Native.Init()==1,"init");
        string root=Path.Combine(Path.GetTempPath(),"acnh-wire-"+Guid.NewGuid().ToString("N"));
        var t=new Sbp2SwitchTransport(new NativeUsb(),true,true);
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var operation=CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        var ct=budget.Token;
        try{
            await t.ConnectAsync(ct);
            var id=await t.FreezeIdentityAsync(1,7,true,ct);
            var key=Sbp2FreezeDeviceKey.FromIdentity(id);
            byte[] bytes=Enumerable.Range(0,344064).Select(i=>unchecked((byte)(i*13+7))).ToArray();
            var m=new Sbp2FreezeMapV2Manifest(id.Boot,id.Process,id.Generation,new(77,88),16,(uint)bytes.Length,Sbp2FreezeMapV2Codec.ComputeCrc32(bytes));
            Task<Sbp2FreezeMapV2Ack> Map(Sbp2FreezeMapV2Operation op,uint index=0,ReadOnlyMemory<byte> data=default)
                =>t.FreezeMapV2Async(new(op,m,index,data),ct);
            Check((await Map(Sbp2FreezeMapV2Operation.Begin)).State==Sbp2FreezeMapV2State.Staging,"begin");
            for(uint i=0;i<84;i++)Check((await Map(Sbp2FreezeMapV2Operation.Stage,i,bytes.AsMemory((int)i*4096,4096))).Result==Sbp2FreezeMapV2Result.Ok,"stage");
            Check((await Map(Sbp2FreezeMapV2Operation.Verify)).State==Sbp2FreezeMapV2State.Verified,"verify");
            var commit=await Map(Sbp2FreezeMapV2Operation.Commit);
            Check(commit.State==Sbp2FreezeMapV2State.Committed&&Native.Stat(4)==1,"commit");
            async Task<ulong> Generation(CancellationToken token){
                var now=await t.FreezeIdentityAsync(id.Pid,id.Title,false,token);
                Check(Sbp2FreezeDeviceKey.FromIdentity(now)==key,"identity");return now.Generation;
            }
            async Task Verify(ulong g,CancellationToken token){
                while(!(await t.FreezeReadbackAsync(id.Boot,id.Process,g,344064,token)).Verified)
                    await Task.Delay(2,token);
                Check(await Generation(token)==g,"generation");
            }
            await Verify(commit.CurrentGeneration,ct);
            Check(Native.Stat(11)==1,"initial map readback");
            var store=new OrderCheckpointStore(Path.Combine(root,"orders"));
            var initial=store.Create("order",key.ToString());
            using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"device")).Open("fixture-slot","order");
            var lease=new FreezePauseLease(store,new Sbp2VerifiedFreezeBackend(t));
            var coordinator=new AirportEntryCoordinator(store,lease);
            int motion=0,observations=0,resumedProofs=0;
            ulong pausedWrites=0;
            if(scenario=="acquire-ack-loss")Native.Drop((uint)Sbp2Command.FreezeOwnership,(uint)Sbp2FreezeOperation.Acquire);
            if(scenario=="release-ack-loss")Native.Drop((uint)Sbp2Command.FreezeOwnership,(uint)Sbp2FreezeOperation.Release);
            async Task<AirportMonitorResult> Enter(CancellationToken token)
            {
                motion++;
                var saved=store.Load("order")!;
                Check(saved.Checkpoint==DeliveryCheckpoint.MutationInFlight&&saved.Freeze.State==FreezeLeaseState.OwnedPaused,"durable motion intent");
                pausedWrites=Native.Stat(0);
                var monitor=new AirportTransitionMonitor(async c=>{
                    observations++;
                    Check(Native.Stat(0)==pausedWrites,"worker wrote during airport pause");
                    if(scenario=="scene-disconnect"){t.Disconnect();throw new IOException("injected scene transport loss");}
                    if(scenario=="cancel"){operation.Cancel();c.ThrowIfCancellationRequested();}
                    await Task.Delay(5,c);
                    return observations==1?new SceneReadResult(AcnhSceneState.Loading,0xC906,1,SceneUnavailableReason.None):
                        new SceneReadResult(AcnhSceneState.Overworld,0xC0066666,1,SceneUnavailableReason.None);
                },_=>Task.FromResult<bool?>(false),(_,_)=>Task.FromResult(scenario=="observation-limit"?DestinationEvidence.Unknown:DestinationEvidence.Match),
                    maxObservations:4,interval:TimeSpan.Zero);
                var result=await monitor.ObserveAsync(AirportDirection.Enter,token);
                Check(Native.Stat(0)==pausedWrites,"pause survived observation");
                if(scenario=="readback-fault")Native.Corrupt();
                return result;
            }
            Task<AirportEntryExecution> Run()=>coordinator.EnterAsync(initial,device,Generation,_=>Task.CompletedTask,Enter,
                async(g,token)=>{await Verify(g,token);resumedProofs++;},operation.Token);
            bool ready=false,failed=false;
            try{ready=(await Run()).ReadyForReconciliation;}
            catch(Sbp2FreezeOutcomeUnknownException) when(scenario is "acquire-ack-loss" or "release-ack-loss"){failed=true;}
            catch(IOException) when(scenario=="scene-disconnect"){failed=true;}
            catch(OperationCanceledException) when(scenario=="cancel"&&operation.IsCancellationRequested&&!budget.IsCancellationRequested){failed=true;}
            catch(Sbp2CommandException e) when(scenario=="readback-fault"&&e.Status==Sbp2Status.ReadFailed){failed=true;}
            Check(ready==(scenario=="success"),"unexpected ready");
            Check(failed==(scenario is not ("success" or "observation-limit")),"unexpected fault result");
            var saved=store.Load("order")!;
            var checkpoint=scenario=="acquire-ack-loss"?DeliveryCheckpoint.BeforeMutation:DeliveryCheckpoint.MutationInFlight;
            var state=scenario switch{
                "success" or "readback-fault"=>FreezeLeaseState.Released,
                "acquire-ack-loss" or "release-ack-loss"=>FreezeLeaseState.Uncertain,
                _=>FreezeLeaseState.OwnedPaused};
            Check(saved.Checkpoint==checkpoint&&saved.Freeze.State==state,"persisted final state");
            bool release=scenario is "success" or "release-ack-loss" or "readback-fault";
            Check(Native.Stat(5)==1&&Native.Stat(6)==(release?1UL:0UL)&&motion==(scenario=="acquire-ack-loss"?0:1),"exact mutation counts");
            Check(resumedProofs==(scenario=="success"?1:0),"readback proof");
            if(!release&&scenario!="acquire-ack-loss"){
                await Task.Delay(20,ct);Check(Native.Stat(0)==pausedWrites,"retained pause");
            }
            if(scenario=="readback-fault"){
                Check(Native.Stat(0)==pausedWrites+1,"first mismatch stopped worker");
                await Task.Delay(20,ct);Check(Native.Stat(0)==pausedWrites+1,"quarantine stable");
            }
            // Fresh order entry is forbidden even if a prior release succeeded.
            try{
                await coordinator.EnterAsync(initial,device,Generation,_=>Task.CompletedTask,Enter,Verify,ct);
                throw new Exception("stale order accepted");
            }catch(InvalidOperationException){}
            string reconciliation="not-required";
            if(scenario is "acquire-ack-loss" or "release-ack-loss" or "scene-disconnect"){
                Check(!t.Connected,"explicit reconnect required");
                await t.ConnectAsync(ct);
                var reopened=new OrderCheckpointStore(Path.Combine(root,"orders"));
                var reconciler=new FreezeLeaseReconciler(reopened,new FreezePauseLease(reopened,new Sbp2VerifiedFreezeBackend(t)));
                var r=await reconciler.ReconcileAsync("order",key.ToString(),ct);
                var expected=scenario=="release-ack-loss"?FreezeReconciliationResult.ActiveVerified:FreezeReconciliationResult.OwnedPauseVerified;
                Check(r.Result==expected,"read-only reconciliation");
                reconciliation=r.Result.ToString();
                Check(r.Record.Freeze.Token==saved.Freeze.Token&&r.Record.Checkpoint==checkpoint,"original token and checkpoint");
            }
            // Recovery policy cannot progress or re-probe an unresolved movement.
            var recovery=new OrderRecoveryCoordinator(store,new DodoSessionVerifier(
                _=>throw new Exception("unexpected Dodo probe"),_=>throw new Exception("unexpected online read"),_=>throw new Exception("unexpected code read")));
            var assessment=await recovery.AssessAsync("order",key.ToString(),null,null,ct);
            Check(assessment.Decision.Action==(scenario=="acquire-ack-loss"?DodoRecoveryAction.RequireOperator:DodoRecoveryAction.RequireReconciliation),"recovery blocks replay");
            Check(Native.Stat(4)==1&&Native.Stat(5)==1&&Native.Stat(6)==(release?1UL:0UL),"no replay");
            Check(Native.Stat(2)==Native.Stat(3),"balanced handles");
            return new{scenario,ready,failed,motion,observations,resumed_proofs=resumedProofs,checkpoint=checkpoint.ToString(),
                persisted_state=state.ToString(),reconciliation,commit_count=Native.Stat(4),acquire_count=Native.Stat(5),release_count=Native.Stat(6),
                lost_ack_count=Native.Stat(7),readbacks=Native.Stat(1),verified=true};
        }finally{t.Disconnect();Native.Finish();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
