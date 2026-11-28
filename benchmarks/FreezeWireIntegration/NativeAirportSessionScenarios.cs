using SysBot.Base.Protocol;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SysBot.ACNH.Adapter;

static class NativeAirportSessionScenarios
{
    const ulong Title=0x01006F8002326000UL;
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    public static async Task<List<object>> RunAsync(){
        var rows=new List<object>();
        foreach(uint mode in new uint[]{1,2,3})rows.Add(await Run(mode));
        return rows;
    }
    static async Task<object> Run(uint mode){
        Check(Native.Init()==1,"init");Native.Airport(mode);
        static byte[] Frame(byte value){
            using var img=new Image<Rgb24>(1280,720,new Rgb24(value,value,value));
            using var stream=new MemoryStream();img.Save(stream,new JpegEncoder{Quality=95});return stream.ToArray();
        }
        var classifier=new AcnhLoadingScreenClassifier(1280,720);
        byte[] normal=Frame(180),loading=Frame(2);
        Check(!classifier.IsLoading(normal)&&classifier.IsLoading(loading),"JPEG classifier fixture");
        Native.Jpegs(normal,(nuint)normal.Length,loading,(nuint)loading.Length);
        string root=Path.Combine(Path.GetTempPath(),"native-airport-"+Guid.NewGuid().ToString("N"));
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var ct=budget.Token;
        var t=new Sbp2SwitchTransport(new NativeUsb(),true,true);
        try{
            await t.ConnectAsync(ct);
            var id=await t.FreezeIdentityAsync(1,Title,true,ct);
            var key=Sbp2FreezeDeviceKey.FromIdentity(id);
            byte[] bytes=Enumerable.Range(0,344064).Select(i=>unchecked((byte)(i*13+7))).ToArray();
            var m=new Sbp2FreezeMapV2Manifest(id.Boot,id.Process,id.Generation,new(77,88),16,(uint)bytes.Length,Sbp2FreezeMapV2Codec.ComputeCrc32(bytes));
            Task<Sbp2FreezeMapV2Ack> Map(Sbp2FreezeMapV2Operation op,uint index=0,ReadOnlyMemory<byte> data=default)=>t.FreezeMapV2Async(new(op,m,index,data),ct);
            Check((await Map(Sbp2FreezeMapV2Operation.Begin)).State==Sbp2FreezeMapV2State.Staging,"begin");
            for(uint i=0;i<84;i++)Check((await Map(Sbp2FreezeMapV2Operation.Stage,i,bytes.AsMemory((int)i*4096,4096))).Result==Sbp2FreezeMapV2Result.Ok,"stage");
            Check((await Map(Sbp2FreezeMapV2Operation.Verify)).State==Sbp2FreezeMapV2State.Verified,"verify");
            var ack=await Map(Sbp2FreezeMapV2Operation.Commit);
            Check(ack.State==Sbp2FreezeMapV2State.Committed,"commit");
            while(!(await t.FreezeReadbackAsync(id.Boot,id.Process,ack.CurrentGeneration,344064,ct)).Verified)await Task.Delay(2,ct);
            Check(Native.Stat(11)==1,"map");
            t.Disconnect();
            var store=new OrderCheckpointStore(Path.Combine(root,"orders"));
            var record=store.Create("order",key.ToString());
            using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"device")).Open("fixture-slot","order");
            var expected=new Sbp2DeviceIdentity(1,Title,1,0x2000,0x1000,string.Concat(Enumerable.Repeat("AB",32)));
            bool ready=false,unknown=false;
            await using(var session=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct)){
                if(mode==3)Native.Drop((uint)Sbp2Command.HidSequence,1);
                byte[] outside=new byte[16],inside=new byte[16];outside[0]=1;inside[0]=2;outside[12]=inside[12]=3;
                try{
                    var result=await session.EnterAirportAsync(record,new long[]{256,0},new[]{inside},new[]{outside},
                        new Sbp2ControllerStep[]{new(10,new(Sbp2Buttons.None,LeftY:1000))},
                        classifier.IsLoading,344064,ct);
                    ready=result.ReadyForReconciliation;
                    if(mode==2)Check(result.Transition?.Outcome==AirportMonitorOutcome.ObservationLimit,"mismatch limit");
                }catch(Sbp2HidOutcomeUnknownException) when(mode==3){unknown=true;}
            }
            Check(ready==(mode==1)&&unknown==(mode==3),"result");
            var saved=store.Load("order")!;
            Check(saved.Checkpoint==DeliveryCheckpoint.MutationInFlight&&saved.Freeze.State==(ready?FreezeLeaseState.Released:FreezeLeaseState.OwnedPaused),"checkpoint");
            Check(Native.Stat(4)==1&&Native.Stat(5)==1&&Native.Stat(6)==(ready?1UL:0UL)&&Native.Stat(15)==1,"exact mutations");
            Check(Native.Stat(12)>=2&&Native.Stat(13)>=2&&Native.Stat(14)>=4&&Native.Stat(17)==1,"scene wire and neutral controller");
            if(!ready){ulong writes=Native.Stat(0);await Task.Delay(25,ct);Check(Native.Stat(0)==writes,"pause survived session disposal");}
            Check(Native.Stat(2)==Native.Stat(3),"handles");
            return new{scenario=mode==1?"success":mode==2?"wrong-anchor":"hid-ack-loss",ready,unknown,
                scene_reads=Native.Stat(12),screenshots=Native.Stat(13),anchor_reads=Native.Stat(14),motion_count=Native.Stat(15),
                hid_applies=Native.Stat(16),jpeg_decoded=true,neutral=true,commit_count=Native.Stat(4),acquire_count=Native.Stat(5),release_count=Native.Stat(6),
                checkpoint=saved.Checkpoint.ToString(),freeze_state=saved.Freeze.State.ToString(),verified=true};
        }finally{t.Disconnect();Native.Finish();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
