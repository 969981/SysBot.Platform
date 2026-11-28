using SkiaSharp;
using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;

static class OrvilleWireScenarios
{
    const ulong Title=0x01006F8002326000UL;
    const uint Online=0x949A748,Code=0xAC1B164;
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    public static async Task<List<object>> RunAsync(){
        var rows=new List<object>();for(uint mode=1;mode<=4;mode++)rows.Add(await Run(mode));return rows;
    }
    static byte[] Frame(byte color){
        using var image=new SKBitmap(1280,720);image.Erase(new SKColor(color,color,color));
        using var encoded=image.Encode(SKEncodedImageFormat.Jpeg,95)??throw new InvalidDataException("Fixture JPEG.");
        return encoded.ToArray();
    }
    static async Task<object> Run(uint mode){
        Check(Native.Init()==1,"init");Native.Airport(1);Native.Orville(mode);Native.Dodo(1);
        // Synthetic flat screenshots. Not recovered game UI. Both are non-loading.
        var first=Frame(80);var second=Frame(180);Native.Jpegs(first,(nuint)first.Length,second,(nuint)second.Length);
        string root=Path.Combine(Path.GetTempPath(),"orville-wire-"+Guid.NewGuid().ToString("N"));
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=budget.Token;
        var transport=new Sbp2SwitchTransport(new NativeUsb(),true,true);
        try{
            await transport.ConnectAsync(ct);var id=await transport.FreezeIdentityAsync(1,Title,true,ct);
            var key=Sbp2FreezeDeviceKey.FromIdentity(id);transport.Disconnect();
            var store=new OrderCheckpointStore(Path.Combine(root,"orders"));var r=store.Create("order",key.ToString());
            r=store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.MutationInFlight,"synthetic airport intent");
            r=store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.MutationConfirmed,"synthetic airport reconciled");
            using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"device")).Open("fixture","order");
            var expected=new Sbp2DeviceIdentity(1,Title,1,0x2000,0x1000,string.Concat(Enumerable.Repeat("AB",32)));
            byte[] other=new byte[16],orville=new byte[16];other[0]=1;orville[0]=2;other[12]=orville[12]=3;
            var profile=new OrvilleNativeProfile(expected.BuildId,"host-flat-jpeg-v1",1280,720,new long[]{256,0},new[]{orville},new[]{other},
                new[]{new OrvilleNormalStep("ui.orville",OrvilleNormalInput.A,"ui.gate-active")},jpeg=>{
                    // Verify exact synthetic fixture bytes, not the physical game.
                    if(jpeg.AsSpan().SequenceEqual(first))return new("ui.orville",true);
                    if(jpeg.AsSpan().SequenceEqual(second))return new("ui.gate-active",true);
                    return null;
                },Online,Code);
            string journal=Path.Combine(root,"journal");bool ackLost=false,verified=false,blocked=false;
            await using(var s=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct)){
                if(mode==3)Native.Drop((uint)Sbp2Command.HidSequence,1);
                try{
                    var j=await s.ExecuteOrvilleStepAsync(journal,profile,ct);
                    Check(mode is 1 or 4&&j.Steps.Single().Outcome==OrvilleStepOutcome.Observed,"dialogue result");
                }catch(Sbp2HidOutcomeUnknownException) when(mode==3){ackLost=true;}
                catch(IOException) when(mode==2){Check(Native.Stat(15)==0,"wrong anchor no action");}
            }
            if(mode==2){
                // No guard created; verify failed precondition and untouched order.
                Check(!Directory.GetFiles(Path.Combine(root,"orders"),"*.dialogue").Any(),"wrong anchor no guard");
                blocked=store.Load("order")==r;
            }else{
                try{store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass");}
                catch(InvalidOperationException){blocked=true;}
                await using var s=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct);
                if(mode==3){
                    var j=await s.ReconcileOrvilleStepAsync(journal,profile,ct);
                    Check(j.Steps.Single().Outcome==OrvilleStepOutcome.Reconciled,"read-only reconciliation");
                }
                var evidence=await s.VerifyOrvilleCompletionAsync(journal,profile,mode==4?"Z2345":"A2345",ct);
                verified=evidence.Verified;
                Check(verified==(mode!=4),"Dodo completion");
                if(!verified){
                    try{store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"bypass");throw new Exception("guard bypass");}
                    catch(InvalidOperationException){}
                }else{
                    var next=store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryInProgress,"explicit synthetic continuation");
                    Check(next.Checkpoint==DeliveryCheckpoint.DeliveryInProgress,"verified guard released");
                }
            }
            Check(blocked&&ackLost==(mode==3)&&Native.Stat(15)==(mode==2?0UL:1UL),"one input, guard");
            Check(Native.Stat(17)==1&&Native.Stat(0)==0&&Native.Stat(4)==0&&Native.Stat(5)==0&&Native.Stat(6)==0,"neutral, no writes");
            Check(Native.Stat(18)==(mode==2?0UL:3UL)&&Native.Stat(19)==(mode==2?0UL:2UL),"Dodo samples");
            return new{scenario=mode,motion_count=Native.Stat(15),screenshots=Native.Stat(13),anchor_reads=Native.Stat(14),
                session_verified=verified,ack_lost=ackLost,online_reads=Native.Stat(18),code_reads=Native.Stat(19),neutral=true,guard_blocked=blocked,memory_writes=Native.Stat(0),verified=true};
        }finally{transport.Disconnect();Native.Finish();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
