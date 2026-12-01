using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;

static class FreezeInterferenceWireScenarios
{
    const ulong Title=0x01006F8002326000UL;
    const uint Online=0x949A748,Code=0xAC1B164;
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    public static async Task<List<object>> RunAsync(){
        var rows=new List<object>();for(uint mode=4;mode<=5;mode++)rows.Add(await Run(mode));return rows;
    }
    static async Task<object> Run(uint mode){
        Check(Native.Init()==1,"init");Native.Airport(1);Native.Dodo(1);Native.Visitor(1);Native.Snapshot(mode);
        string root=Path.Combine(Path.GetTempPath(),"freeze-interference-"+Guid.NewGuid().ToString("N"));
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=budget.Token;
        var transport=new Sbp2SwitchTransport(new NativeUsb(),true,true);
        try{
            await transport.ConnectAsync(ct);var id=await transport.FreezeIdentityAsync(1,Title,true,ct);
            var key=Sbp2FreezeDeviceKey.FromIdentity(id);
            byte[] frozen=new byte[344064];
            var manifest=new Sbp2FreezeMapV2Manifest(id.Boot,id.Process,id.Generation,new(77,88),16,(uint)frozen.Length,Sbp2FreezeMapV2Codec.ComputeCrc32(frozen));
            Task<Sbp2FreezeMapV2Ack> Map(Sbp2FreezeMapV2Operation op,uint index=0,ReadOnlyMemory<byte> data=default)
                =>transport.FreezeMapV2Async(new(op,manifest,index,data),ct);
            Check((await Map(Sbp2FreezeMapV2Operation.Begin)).State==Sbp2FreezeMapV2State.Staging,"begin");
            for(uint i=0;i<84;i++)Check((await Map(Sbp2FreezeMapV2Operation.Stage,i,frozen.AsMemory((int)i*4096,4096))).Result==Sbp2FreezeMapV2Result.Ok,"stage");
            Check((await Map(Sbp2FreezeMapV2Operation.Verify)).State==Sbp2FreezeMapV2State.Verified,"verify");
            var commit=await Map(Sbp2FreezeMapV2Operation.Commit);Check(commit.State==Sbp2FreezeMapV2State.Committed,"commit");
            async Task WaitVerified(ulong generation){
                while(!(await transport.FreezeReadbackAsync(id.Boot,id.Process,generation,344064,ct)).Verified)await Task.Delay(2,ct);
            }
            await WaitVerified(commit.CurrentGeneration);
            var owner=new FreezeNonce(33,44);
            ulong generation=commit.CurrentGeneration;
            if(mode==5){
                var hold=await transport.FreezeOwnershipAsync(new(Sbp2FreezeOperation.Acquire,id.Boot,id.Process,generation,owner),ct);
                Check(hold.Result==Sbp2FreezeResult.Applied&&hold.Evidence==Sbp2FreezeEvidence.Owned,"hold");generation=hold.Generation;
            }
            transport.Disconnect();
            var store=new OrderCheckpointStore(Path.Combine(root,"orders"));var r=store.Create("order",key.ToString());
            foreach(var next in new[]{DeliveryCheckpoint.MutationInFlight,DeliveryCheckpoint.MutationConfirmed})
                r=store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,next,"synthetic airport stage");
            using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"device")).Open("fixture","order");
            var expected=new Sbp2DeviceIdentity(1,Title,1,0x2000,0x1000,string.Concat(Enumerable.Repeat("AB",32)));
            var recipient=Guid.NewGuid();
            // Prior publication is a synthetic local assertion, not real notification evidence.
            var d=new OrvilleNormalDialogue(Path.Combine(root,"dialogue"),store,device,
                new[]{new OrvilleNormalStep("ui.orville",OrvilleNormalInput.A,"ui.gate-active")});
            int seen=0;
            await d.ExecuteNextAsync(_=>Task.FromResult(new OrvilleObservation(key.ToString(),++seen==1?"ui.orville":"ui.gate-active",Guid.NewGuid(),true)),
                (b,o,t)=>Task.CompletedTask,ct);
            var v=new DodoSessionVerifier(_=>Task.FromResult<string?>(key.ToString()),_=>Task.FromResult(new byte[]{1}),_=>Task.FromResult("A2345"u8.ToArray()));
            Check((await d.PublishDiscoveredCodeAsync(_=>Task.FromResult(new OrvilleObservation(key.ToString(),"ui.gate-active",Guid.NewGuid(),true)),
                v,recipient,(i,c,t)=>Task.FromResult<DodoPublicationReceipt?>(new(i,true)),ct)).Confirmed,"fixture publication");
            bool blocked=false,reopenBlocked=false;
            string freezeBefore="",placementEvidence="",attribution="";
            ulong beforeWrites=0;
            var plan=new DropBatchPlan(new string('A',64),1);
            var profile=new DropSnapshotProfile(expected.BuildId,16,344064,0x200000);
            var slots=new[]{new FieldSlotExpectation(1,new byte[8],new byte[]{42,0,0,0,0,0,0,0}),
                new FieldSlotExpectation(2,new byte[8],new byte[]{3,0,0,0,0,0,0,0})};
            await using(var s=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct)){
                r=await s.BeginTrackedDropDeliveryAsync(recipient,plan,ct);
                for(uint phase=0;phase<3;phase++){
                    Native.VisitorPhase(phase);
                    await s.ObserveTrackedVisitorAsync(expected.BuildId,new long[]{256,0},new long[]{512,0},28,Online,Code,"A2345","Host",ct);
                }
                var baseline=await s.CaptureDropSnapshotAsync(profile,ct);
                freezeBefore=baseline.FreezeBefore.ToString();
                Check(baseline.FreezeBefore==(mode==4?Sbp2FreezeEvidence.Active:Sbp2FreezeEvidence.Other),"actual freeze observation");
                r=await s.ReserveDropBatchAsync(ct);
                beforeWrites=Native.Stat(0);
                Native.FixtureDrop();
                if(mode==4){
                    while(Native.Stat(25)!=1||Native.Stat(0)<=beforeWrites)await Task.Delay(2,ct);
                }else{
                    await Task.Delay(20,ct);
                    Check(Native.Stat(25)==0&&Native.Stat(0)==beforeWrites,"paused map unchanged");
                }
                var placed=await s.CaptureDropSnapshotAsync(profile,ct);
                var e=DropNativeSnapshot.AssessPlacementAttribution(baseline,placed,slots);
                placementEvidence=e.Bytes.Field.ToString();attribution=e.Freeze.ToString();
                Check(e.Bytes.Field==(mode==4?FieldTransitionEvidence.Unknown:FieldTransitionEvidence.ExactPlannedPlacement),"placement distinction");
                Check(e.Freeze==DropFreezeAttribution.FreezeMayAffectField&&!e.CollectionProven,"freeze not collection");
                r=store.Load("order")!;
                try{store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryCommitted,"bypass");}
                catch(InvalidOperationException){blocked=true;}
            }
            if(mode==5){
                await transport.ConnectAsync(ct);
                var release=await transport.FreezeOwnershipAsync(new(Sbp2FreezeOperation.Release,id.Boot,id.Process,generation,owner),ct);
                Check(release.Result==Sbp2FreezeResult.Applied,"release");
                await WaitVerified(release.Generation);
                transport.Disconnect();
            }
            Check(Native.Stat(25)==1&&Native.Stat(0)>beforeWrites&&Native.Stat(26)==1,"worker restored changed fixture");
            await using(var reopened=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct)){
                try{await reopened.CaptureDropSnapshotAsync(profile,ct);}
                catch(InvalidOperationException){reopenBlocked=true;}
            }
            r=store.QuarantineTrackedDelivery(store.Load("order")!);
            Check(blocked&&reopenBlocked&&Native.Stat(15)==0&&Native.Stat(16)==0,"no delivery replay");
            Check(Native.Stat(21)==4&&Native.Stat(22)==4,"snapshot reads");
            return new{scenario=mode,freeze_before=freezeBefore,placement_evidence=placementEvidence,freeze_attribution=attribution,
                fixture_changes=Native.Stat(26),worker_writes_after_change=Native.Stat(0)-beforeWrites,worker_restored=true,
                acquires=Native.Stat(5),releases=Native.Stat(6),field_reads=Native.Stat(21),inventory_reads=Native.Stat(22),
                drop_phase=r.Visitor!.DropBatch!.Phase.ToString(),visitor_phase=r.Visitor.Phase.ToString(),
                completion_blocked=blocked,reopen_blocked=reopenBlocked,collection_proven=false,hid_sequences=Native.Stat(15),verified=true};
        }finally{transport.Disconnect();Native.Finish();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
