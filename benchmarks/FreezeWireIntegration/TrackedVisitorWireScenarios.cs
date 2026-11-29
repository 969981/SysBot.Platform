using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;

static class TrackedVisitorWireScenarios
{
    const ulong Title=0x01006F8002326000UL;
    const uint Online=0x949A748,Code=0xAC1B164;
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    public static async Task<List<object>> RunAsync(){
        var rows=new List<object>();for(uint mode=1;mode<=3;mode++)rows.Add(await Run(mode));return rows;
    }
    static async Task<object> Run(uint mode){
        Check(Native.Init()==1,"init");Native.Airport(1);Native.Dodo(1);Native.Visitor(1);
        string root=Path.Combine(Path.GetTempPath(),"tracked-visitor-"+Guid.NewGuid().ToString("N"));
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
            bool blocked=false;
            async Task Observe(AcnhNativeAirportSession s,string host="Host"){
                await s.ObserveTrackedVisitorAsync(expected.BuildId,new long[]{256,0},new long[]{512,0},28,Online,Code,"A2345",host,ct);
            }
            await using(var s=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct)){
                r=await s.BeginTrackedDeliveryAsync(recipient,ct);
                for(uint phase=0;phase<(mode==1?5u:1u);phase++){Native.VisitorPhase(phase);await Observe(s);}
                r=store.Load("order")!;
                try{store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryCommitted,"bypass");}
                catch(InvalidOperationException){blocked=true;}
                if(mode==1){
                    var j=r.Visitor!;
                    Check(j.Phase==VisitorLifecyclePhase.DepartureObserved&&r.Checkpoint==DeliveryCheckpoint.DeliveryInProgress,"departure not commit");
                    // Fixture receipt, not physical identity/collection/notification proof.
                    r=await s.CommitTrackedDeliveryAsync(new(Guid.NewGuid(),j.TrackingId,j.PublicationId,j.RecipientId,true,true,true),ct);
                }else if(mode==3){
                    try{await Observe(s,"OtherHost");throw new Exception("profile change accepted");}
                    catch(InvalidOperationException){}
                }
            }
            if(mode==2){
                await using var s=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct);
                try{await Observe(s);throw new Exception("new session resumed journal");}
                catch(IOException){}
                catch(InvalidOperationException){}
            }
            if(mode!=1)r=store.QuarantineTrackedDelivery(store.Load("order")!);
            Check(blocked&&Native.Stat(0)==0&&Native.Stat(15)==0&&Native.Stat(16)==0,"no writes, guard");
            Check(r.Visitor!.Observations==(mode==1?5:1)&&Native.Stat(20)==(mode==1?10UL:2UL),"no repeated samples");
            return new{scenario=mode,phase=r.Visitor.Phase.ToString(),checkpoint=r.Checkpoint.ToString(),observations=r.Visitor.Observations,
                roster_reads=Native.Stat(20),ordinary_advance_blocked=blocked,memory_writes=Native.Stat(0),hid_sequences=Native.Stat(15),verified=true};
        }finally{transport.Disconnect();Native.Finish();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
