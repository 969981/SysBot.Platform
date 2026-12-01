using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using SysBot.Base;
using SysBot.Base.Protocol;

if(args.Length!=1)throw new ArgumentException("report path");
var rows=new List<object>();
foreach(string channel in new[]{"tcp","usb","cross"}){
    Check(Native.Init()==1,"native initialization");
    using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(45));
    TcpListener? listener=null;
    Task? server=null;
    Sbp2SwitchTransport? transport=null;
    try{
        if(channel!="usb"){
            listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            server=Serve(listener,stop.Token);
            transport=new Sbp2SwitchTransport(new SwitchConnectionConfig{Protocol=SwitchProtocol.WiFi,IP="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port},BotbaseProfile.PlatformTcp2,true,true);
        }else transport=new Sbp2SwitchTransport(new NativeUsb(),true,true);
        var t=transport;
        var token=stop.Token;
        string currentChannel=channel=="usb"?"usb":"tcp";
        int channelSwitches=0;
        async Task Reconnect(){
            Check(!t.Connected,"explicit reconnect after failed session");
            if(channel=="cross"){
                t.Disconnect();
                currentChannel=currentChannel=="tcp"?"usb":"tcp";
                transport=currentChannel=="usb"?new Sbp2SwitchTransport(new NativeUsb(),true,true):
                    new Sbp2SwitchTransport(new SwitchConnectionConfig{Protocol=SwitchProtocol.WiFi,IP="127.0.0.1",Port=((IPEndPoint)listener!.LocalEndpoint).Port},BotbaseProfile.PlatformTcp2,true,true);
                t=transport;
                channelSwitches++;
            }
            await t.ConnectAsync(token);
        }
        await t.ConnectAsync(token);
        Check((t.Negotiated!.Value.Capabilities&(Sbp2Capability.FreezeOwnership|Sbp2Capability.FreezeMapV2))==(Sbp2Capability.FreezeOwnership|Sbp2Capability.FreezeMapV2),"negotiation");
        var identity=await t.FreezeIdentityAsync(1,7,true,token);
        var owner=new FreezeNonce(33,44);
        var foreign=new FreezeNonce(55,66);
        var observation=await t.FreezeOwnershipAsync(new(Sbp2FreezeOperation.Observe,identity.Boot,identity.Process,0,owner),token);
        Check(observation.Evidence==Sbp2FreezeEvidence.Idle,"initial idle");
        byte[] bytes=Enumerable.Range(0,344064).Select(i=>unchecked((byte)(i*13+7))).ToArray();
        var m=new Sbp2FreezeMapV2Manifest(identity.Boot,identity.Process,identity.Generation,new(77,88),16,(uint)bytes.Length,Sbp2FreezeMapV2Codec.ComputeCrc32(bytes));
        Task<Sbp2FreezeMapV2Ack> Map(Sbp2FreezeMapV2Operation op,uint index=0,ReadOnlyMemory<byte> data=default)
            =>t.FreezeMapV2Async(new(op,m,index,data),token);
        Task<Sbp2FreezeAck> Owner(Sbp2FreezeOperation op,ulong generation,FreezeNonce nonce)
            =>t.FreezeOwnershipAsync(new(op,identity.Boot,identity.Process,generation,nonce),token);
        Check((await Map(Sbp2FreezeMapV2Operation.Begin)).State==Sbp2FreezeMapV2State.Staging,"begin");
        var incomplete=await Map(Sbp2FreezeMapV2Operation.Commit);
        Check(incomplete.Result==Sbp2FreezeMapV2Result.Incomplete&&Native.Stat(4)==0,"incomplete commit rejected");
        for(uint i=0;i<84;i++){
            var ack=await Map(Sbp2FreezeMapV2Operation.Stage,i,bytes.AsMemory((int)i*4096,4096));
            Check(ack.Result==Sbp2FreezeMapV2Result.Ok&&ack.Count==i+1,"stage");
        }
        Check(Native.Stat(0)==0&&Native.Stat(10)==0,"staging no writes");
        Check((await Map(Sbp2FreezeMapV2Operation.Verify)).State==Sbp2FreezeMapV2State.Verified,"verify");
        Native.Drop((uint)Sbp2Command.FreezeMapV2,(uint)Sbp2FreezeMapV2Operation.Commit);
        await Unknown(()=>Map(Sbp2FreezeMapV2Operation.Commit));
        Check(!t.Connected&&Native.Stat(4)==1,"commit executed once");
        await Reconnect();
        var committed=await Map(Sbp2FreezeMapV2Operation.Status);
        Check(committed.State==Sbp2FreezeMapV2State.Committed&&committed.CurrentGeneration==m.Generation+1&&Native.Stat(4)==1,"commit receipt");
        var current=await t.FreezeIdentityAsync(1,7,false,token);
        Check(current.Generation==committed.CurrentGeneration&&current.Boot==identity.Boot&&current.Process==identity.Process,"same device");
        await Verified(t,identity,current.Generation,token);
        Check(Native.Stat(11)==1&&Native.Stat(10)==84,"exact map and unchanged margins");
        Native.Drop((uint)Sbp2Command.FreezeOwnership,(uint)Sbp2FreezeOperation.Acquire);
        await Unknown(()=>Owner(Sbp2FreezeOperation.Acquire,current.Generation,owner));
        Check(!t.Connected&&Native.Stat(5)==1,"acquire executed once");
        ulong pausedWrites=Native.Stat(0);
        await Reconnect();
        var held=await Owner(Sbp2FreezeOperation.Observe,0,owner);
        Check(held.Evidence==Sbp2FreezeEvidence.Owned&&held.Generation==current.Generation+1,"owner observed after lost ACK");
        Check((await Owner(Sbp2FreezeOperation.Release,held.Generation,foreign)).Result==Sbp2FreezeResult.Conflict,"foreign token denied");
        await Task.Delay(25,token);
        Check(Native.Stat(0)==pausedWrites,"no writes while paused");
        Native.Drop((uint)Sbp2Command.FreezeOwnership,(uint)Sbp2FreezeOperation.Release);
        await Unknown(()=>Owner(Sbp2FreezeOperation.Release,held.Generation,owner));
        Check(!t.Connected&&Native.Stat(6)==1,"release executed once");
        await Reconnect();
        var active=await Owner(Sbp2FreezeOperation.Observe,0,owner);
        Check(active.Evidence==Sbp2FreezeEvidence.Active&&active.Generation==held.Generation+1,"release observed");
        await Verified(t,identity,active.Generation,token);
        var hold2=await Owner(Sbp2FreezeOperation.Acquire,active.Generation,owner);
        Check(hold2.Result==Sbp2FreezeResult.Applied&&hold2.Evidence==Sbp2FreezeEvidence.Owned,"second acquire");
        ulong beforeWrites=Native.Stat(0),beforeReads=Native.Stat(1);
        Native.Corrupt();
        var rel=await Owner(Sbp2FreezeOperation.Release,hold2.Generation,owner);
        Check(rel.Result==Sbp2FreezeResult.Applied,"explicit release");
        while(true){
            var fault=await Owner(Sbp2FreezeOperation.Observe,0,owner);
            if(fault.Result==Sbp2FreezeResult.Fault){Check(fault.Evidence==Sbp2FreezeEvidence.Unknown,"fault receipt");break;}
            await Task.Delay(2,token);
        }
        Check(Native.Stat(0)==beforeWrites+1&&Native.Stat(1)==beforeReads+1,"first bad readback stopped cycle");
        try{
            await t.FreezeReadbackAsync(identity.Boot,identity.Process,rel.Generation,344064,token);
            throw new InvalidOperationException("quarantined readback accepted");
        }catch(Sbp2CommandException e) when(e.Status==Sbp2Status.ReadFailed){}
        await Task.Delay(25,token);
        Check(Native.Stat(0)==beforeWrites+1&&Native.Stat(4)==1&&Native.Stat(5)==2&&Native.Stat(6)==2&&Native.Stat(7)==3,"quarantine and no replay");
        Check(Native.Stat(2)==Native.Stat(3),"balanced handles");
        Check(channelSwitches==(channel=="cross"?3:0),"channel switch count");
        rows.Add(new{channel,channel_switches=channelSwitches,map_bytes=344064,chunks=84,commit_count=Native.Stat(4),acquire_count=Native.Stat(5),
            release_count=Native.Stat(6),lost_ack_count=Native.Stat(7),write_attempts=Native.Stat(0),readbacks=Native.Stat(1),
            attach_pairs=Native.Stat(2),backend_calls=Native.Stat(8),readback_failure_writes=1,verified=true});
    }finally{
        transport?.Disconnect();stop.Cancel();listener?.Stop();
        if(server is not null)try{await server;}catch(OperationCanceledException){}catch(SocketException) when(stop.IsCancellationRequested){}
        Native.Finish();
    }
}
var airportRows=await AirportWireScenarios.RunAsync();
var sessionRows=await NativeAirportSessionScenarios.RunAsync();
var dodoRows=await DodoWireScenarios.RunAsync();
var orvilleRows=await OrvilleWireScenarios.RunAsync();
var visitorRows=await VisitorWireScenarios.RunAsync();
var trackedRows=await TrackedVisitorWireScenarios.RunAsync();
var dropSnapshotRows=await DropSnapshotWireScenarios.RunAsync();
var arrivalRows=await VisitorArrivalWireScenarios.RunAsync();
var interferenceRows=await FreezeInterferenceWireScenarios.RunAsync();
var report=new{schema=11,freeze_interference_rows=interferenceRows,arrival_rows=arrivalRows,drop_snapshot_rows=dropSnapshotRows,tracked_visitor_rows=trackedRows,visitor_rows=visitorRows,orville_rows=orvilleRows,dodo_rows=dodoRows,airport_rows=airportRows,airport_session_rows=sessionRows,environment="real_modern_sdk_native_worker_host_tcp_proxy_usb_endpoint",hardware_verified=false,
    production_transport_loop_verified=false,assembly_sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(Sbp2SwitchTransport).Assembly.Location))),rows};
string json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);File.WriteAllText(args[0],json);Console.WriteLine(json);

static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
static async Task Unknown(Func<Task> action){
    try{await action();throw new InvalidOperationException("missing unknown outcome");}
    catch(Sbp2FreezeOutcomeUnknownException){}
}
static async Task Verified(Sbp2SwitchTransport t,Sbp2FreezeIdentity id,ulong gen,CancellationToken token){
    while(!(await t.FreezeReadbackAsync(id.Boot,id.Process,gen,344064,token)).Verified)
        await Task.Delay(2,token);
}
static async Task Serve(TcpListener listener,CancellationToken token){
    while(!token.IsCancellationRequested){
        using var peer=await listener.AcceptTcpClientAsync(token);peer.NoDelay=true;
        using var stream=peer.GetStream();
        if(Native.Open(1)!=1)throw new IOException("native TCP open");
        try{
            while(!token.IsCancellationRequested){
                byte[] header=new byte[32];
                try{await stream.ReadExactlyAsync(header,token);}catch(EndOfStreamException){break;}
                var h=Sbp2FrameCodec.Decode(header);
                if(h.PayloadLength>21128)throw new InvalidDataException("request cap");
                byte[] packet=new byte[32+(int)h.PayloadLength];header.CopyTo(packet,0);
                await stream.ReadExactlyAsync(packet.AsMemory(32),token);
                byte[] reply=new byte[128];int n=Native.Exchange(packet,(nuint)packet.Length,reply,(nuint)reply.Length);
                if(n<=0)break;
                // Exercise exact-frame receive with independently fragmented header/body.
                for(int i=0;i<n;i+=13)await stream.WriteAsync(reply.AsMemory(i,Math.Min(13,n-i)),token);
            }
        }finally{Native.Close();}
    }
}
sealed class NativeUsb:IUsbEndpointChannel{
    private byte[]? header;
    private byte[] reply=Array.Empty<byte>();
    private int pos;
    public bool IsOpen{get;private set;}
    public void Open(){if(Native.Open(2)!=1)throw new IOException("native USB open");IsOpen=true;header=null;reply=Array.Empty<byte>();pos=0;}
    public void Close(){Native.Close();IsOpen=false;header=null;reply=Array.Empty<byte>();pos=0;}
    public int Write(byte[] data,int timeoutMs){
        if(!IsOpen)throw new IOException("USB endpoint closed");
        if(header is null){if(pos!=reply.Length)throw new IOException("unread response");header=(byte[])data.Clone();if(Sbp2FrameCodec.Decode(header).PayloadLength==0)Complete(Array.Empty<byte>());}
        else Complete(data);
        return data.Length;
    }
    private void Complete(byte[] body){
        byte[] packet=new byte[32+body.Length];header!.CopyTo(packet,0);body.CopyTo(packet,32);header=null;
        byte[] output=new byte[32+Sbp2ScreenshotCodec.MaxPayload];int n=Native.Exchange(packet,(nuint)packet.Length,output,(nuint)output.Length);
        if(n<0)throw new IOException("native USB dispatch failed");
        reply=output[..n];pos=0;
    }
    public int Read(byte[] data,int offset,int count,int timeoutMs){
        int n=Math.Min(11,Math.Min(count,reply.Length-pos));Array.Copy(reply,pos,data,offset,n);pos+=n;return n;
    }
}
static class Native{
    const string Lib="freeze_wire_bridge";
    [DllImport(Lib,EntryPoint="bridge_arrival")] public static extern void Arrival(uint scenario);
    [DllImport(Lib,EntryPoint="bridge_fixture_drop")] public static extern void FixtureDrop();
    [DllImport(Lib,EntryPoint="bridge_snapshot")] public static extern void Snapshot(uint scenario);
    [DllImport(Lib,EntryPoint="bridge_snapshot_phase")] public static extern void SnapshotPhase(uint phase);
    [DllImport(Lib,EntryPoint="bridge_visitor")] public static extern void Visitor(uint scenario);
    [DllImport(Lib,EntryPoint="bridge_visitor_phase")] public static extern void VisitorPhase(uint phase);
    [DllImport(Lib,EntryPoint="bridge_orville")] public static extern void Orville(uint scenario);
    [DllImport(Lib,EntryPoint="bridge_dodo")] public static extern void Dodo(uint scenario);
    [DllImport(Lib,EntryPoint="bridge_jpegs")] public static extern void Jpegs(byte[] normal,nuint normalSize,byte[] loading,nuint loadingSize);
    [DllImport(Lib,EntryPoint="bridge_airport")] public static extern void Airport(uint scenario);
    [DllImport(Lib,EntryPoint="bridge_init")] public static extern int Init();
    [DllImport(Lib,EntryPoint="bridge_open")] public static extern int Open(int channel);
    [DllImport(Lib,EntryPoint="bridge_close")] public static extern void Close();
    [DllImport(Lib,EntryPoint="bridge_drop")] public static extern void Drop(uint cmd,uint op);
    [DllImport(Lib,EntryPoint="bridge_corrupt")] public static extern void Corrupt();
    [DllImport(Lib,EntryPoint="bridge_exchange")] public static extern int Exchange(byte[] packet,nuint n,[Out]byte[] reply,nuint capacity);
    [DllImport(Lib,EntryPoint="bridge_stat")] public static extern ulong Stat(int field);
    [DllImport(Lib,EntryPoint="bridge_finish")] public static extern void Finish();
}
