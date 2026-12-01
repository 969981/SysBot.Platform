using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;

static class DropSnapshotWireScenarios
{
    const ulong Title=0x01006F8002326000UL;
    const uint Online=0x949A748,Code=0xAC1B164;
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    public static async Task<List<object>> RunAsync(){
        var rows=new List<object>();for(uint mode=1;mode<=3;mode++)rows.Add(await Run(mode));return rows;
    }
    static async Task<object> Run(uint mode){
        Check(Native.Init()==1,"init");Native.Airport(1);Native.Dodo(1);Native.Visitor(1);Native.Snapshot(mode);
        string root=Path.Combine(Path.GetTempPath(),"drop-snapshot-"+Guid.NewGuid().ToString("N"));
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=budget.Token;
        var transport=new Sbp2SwitchTransport(new NativeUsb(),true,true);
        try{
            await transport.ConnectAsync(ct);var id=await transport.FreezeIdentityAsync(1,Title,true,ct);
            var key=Sbp2FreezeDeviceKey.FromIdentity(id);transport.Disconnect();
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
            bool blocked=false,restored=false;string evidence="Unknown",freezeAttribution="Unresolved";
            var plan=new DropBatchPlan(new string('A',64),1);
            var profile=new DropSnapshotProfile(expected.BuildId,0x100000,344064,0x200000);
            var slots=new[]{new FieldSlotExpectation(1,new byte[8],new byte[]{42,0,0,0,0,0,0,0}),
                new FieldSlotExpectation(2,new byte[8],new byte[]{3,0,0,0,0,0,0,0})};
            await using(var s=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct)){
                r=await s.BeginTrackedDropDeliveryAsync(recipient,plan,ct);
                for(uint phase=0;phase<3;phase++){
                    Native.VisitorPhase(phase);
                    await s.ObserveTrackedVisitorAsync(expected.BuildId,new long[]{256,0},new long[]{512,0},28,Online,Code,"A2345","Host",ct);
                }
                r=store.Load("order")!;
                Check(r.Visitor!.Phase==VisitorLifecyclePhase.GuestPresent,"guest present");
                try{
                    Native.SnapshotPhase(0);var baseline=await s.CaptureDropSnapshotAsync(profile,ct);
                    Check(mode==1,"unstable baseline accepted");
                    r=await s.ReserveDropBatchAsync(ct);
                    // Simulate a changed game-side field without performing any actual write.
                    Native.SnapshotPhase(1);var placed=await s.CaptureDropSnapshotAsync(profile,ct);
                    var placement=DropNativeSnapshot.AssessPlacement(baseline,placed,slots);
                    Check(placement.Field==FieldTransitionEvidence.ExactPlannedPlacement&&placement.InventoryRestored,"placement evidence");
                    var j=r.Visitor!;
                    r=await s.ConfirmDropBatchAsync(new(Guid.NewGuid(),j.DropBatch!.OperationId!.Value,j.TrackingId,recipient,
                        plan.ManifestHash,plan.Units,true,true),ct);
                    Native.SnapshotPhase(2);var current=await s.CaptureDropSnapshotAsync(profile,ct);
                    var attribution=DropNativeSnapshot.AssessAttribution(baseline,placed,current,slots);
                    var result=attribution.Bytes;freezeAttribution=attribution.Freeze.ToString();
                    Check(attribution.Freeze==DropFreezeAttribution.IdleAtSamples&&!attribution.CollectionProven,"sampled idle is not collection");
                    evidence=result.Field.ToString();restored=result.InventoryRestored;
                    Check(result.Field==FieldTransitionEvidence.ReturnedToBaseline&&restored,"returned bytes");
                    Check(r.Visitor!.DropBatch!.Phase==DropBatchPhase.Placed,"no automatic collection");
                }catch(InvalidDataException) when(mode!=1){}
                r=store.Load("order")!;
                try{store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryCommitted,"bypass");}
                catch(InvalidOperationException){blocked=true;}
                if(mode!=1)Check(r.Visitor!.DropBatch!.Phase==DropBatchPhase.AwaitDrop,"no drop intent after failed sample");
            }
            Check(blocked&&Native.Stat(0)==0&&Native.Stat(15)==0&&Native.Stat(16)==0,"no writes, guard");
            Check(Native.Stat(21)==(mode==1?6UL:2UL)&&Native.Stat(22)==(mode==1?6UL:2UL),"snapshot reads");
            return new{scenario=mode,field_evidence=evidence,inventory_restored=restored,field_bytes=profile.FieldBytes,
                field_reads=Native.Stat(21),inventory_reads=Native.Stat(22),completion_blocked=blocked,
                freeze_attribution=freezeAttribution,collection_proven=false,
                memory_writes=Native.Stat(0),hid_sequences=Native.Stat(15),verified=true};
        }finally{transport.Disconnect();Native.Finish();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
