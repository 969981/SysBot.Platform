using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;

static class VisitorWireScenarios
{
    const ulong Title=0x01006F8002326000UL;
    const uint Online=0x949A748,Code=0xAC1B164;
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    public static async Task<List<object>> RunAsync(){
        var rows=new List<object>();for(uint mode=1;mode<=3;mode++)rows.Add(await Run(mode));return rows;
    }
    static async Task<object> Run(uint mode){
        Check(Native.Init()==1,"init");Native.Airport(1);Native.Dodo(1);Native.Visitor(mode);
        string root=Path.Combine(Path.GetTempPath(),"visitor-wire-"+Guid.NewGuid().ToString("N"));
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=budget.Token;
        var transport=new Sbp2SwitchTransport(new NativeUsb(),true,true);
        try{
            await transport.ConnectAsync(ct);var id=await transport.FreezeIdentityAsync(1,Title,true,ct);
            var key=Sbp2FreezeDeviceKey.FromIdentity(id);transport.Disconnect();
            var store=new OrderCheckpointStore(Path.Combine(root,"orders"));var r=store.Create("order",key.ToString());
            foreach(var next in new[]{DeliveryCheckpoint.MutationInFlight,DeliveryCheckpoint.MutationConfirmed,DeliveryCheckpoint.DeliveryInProgress})
                r=store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,next,"synthetic downstream stage");
            using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"device")).Open("fixture","order");
            var expected=new Sbp2DeviceIdentity(1,Title,1,0x2000,0x1000,string.Concat(Enumerable.Repeat("AB",32)));
            var monitor=new VisitorLifecycleMonitor();
            await using var session=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct);
            var phases=new List<string>();
            for(uint phase=0;phase<(mode==3?1u:5u);phase++){
                Native.VisitorPhase(phase);
                var e=await session.ObserveVisitorRosterAsync(expected.BuildId,new long[]{256,0},new long[]{512,0},28,Online,Code,"A2345","Host",ct);
                var current=monitor.Observe(e);phases.Add(current.ToString());
                Check(e.Stable==(mode!=3),"stable roster");
            }
            Check(monitor.Phase==(mode==1?VisitorLifecyclePhase.DepartureObserved:VisitorLifecyclePhase.ReconciliationRequired),"advisory lifecycle");
            Check(Native.Stat(20)==(mode==3?2UL:10UL)&&Native.Stat(12)==(mode==3?3UL:15UL),"native pointer samples");
            Check(Native.Stat(18)==(mode==3?3UL:30UL)&&Native.Stat(19)==(mode==3?2UL:20UL),"native online samples");
            Check(store.Load("order")==r&&Native.Stat(0)==0&&Native.Stat(15)==0&&Native.Stat(16)==0,"read-only");
            return new{scenario=mode,phase=monitor.Phase.ToString(),phases,roster_reads=Native.Stat(20),scene_reads=Native.Stat(12),
                online_reads=Native.Stat(18),code_reads=Native.Stat(19),memory_writes=Native.Stat(0),hid_sequences=Native.Stat(15),order_unchanged=true,verified=true};
        }finally{transport.Disconnect();Native.Finish();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
