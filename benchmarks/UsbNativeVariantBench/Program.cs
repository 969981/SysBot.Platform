using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SysBot.Base;

if(args.Length!=2 && args.Length!=3)throw new ArgumentException("profile, output path, optional copy/direct required");
string profile=args[0];
string copyMode=args.Length==3?args[2]:"copy";
if(copyMode!="copy" && copyMode!="direct")throw new ArgumentException("Invalid endpoint copy mode.");
var rows=new List<object>();
const int warmup=8,iters=32;
static void Require(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
static byte[] Pattern(ulong address,int size)=>Enumerable.Range(0,size).Select(i=>unchecked((byte)((address+(ulong)i)*31+7))).ToArray();
foreach(bool fast in new[]{false,true})
foreach(bool skip in new[]{false,true})
foreach(int fragment in new[]{64,4096}){
    var ep=new NativeEndpoint(fast,fragment,copyMode=="direct");
    var usb=new SwitchUSBAsync(1,ep){MaximumTransferSize=4096,BaseDelay=0,DelayFactor=int.MaxValue};
    if(profile=="modern-v26")usb.GetType().GetProperty("InitialReadDelayMilliseconds")!.SetValue(usb,skip?0:1);
    else{
        var method=usb.GetType().GetMethod("ConfigureReadPerformance")!;
        var p=Enum.Parse(method.GetParameters()[0].ParameterType,"PlatformUsb1");
        method.Invoke(usb,new object[]{p,skip,false});
    }
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var token=deadline.Token;
    usb.Connect();
    try{
        var ranges=new Dictionary<ulong,int>{{0x4000,128},{0x3000,128}};
        var jpeg=Pattern(0x9000,16384);jpeg[0]=255;jpeg[1]=216;jpeg[^2]=255;jpeg[^1]=217;
        var scenarios=new List<(string Name,int Size,Func<Task<byte[]>> Call,byte[] Expected)>();
        foreach(int n in new[]{8,256,4096,16384,65536}){
            int size=n;
            scenarios.Add(("main_read",size,()=>usb.ReadBytesMainAsync(0x1000,size,token),Pattern(0x1000,size)));
        }
        scenarios.Add(("multi_read",256,()=>usb.ReadBytesMainMultiAsync(ranges,token),ranges.SelectMany(x=>Pattern(x.Key,x.Value)).ToArray()));
        scenarios.Add(("pointer_read",256,()=>usb.PointerPeek(256,new long[]{256,8},token),Pattern(0x8000,256)));
        scenarios.Add(("pixel_peek_synthetic",16384,()=>usb.PixelPeek(token),jpeg));
        foreach(var scenario in scenarios){
            ulong before=Native.Stat(0),scheduled=Native.Stat(1),reads=Native.Stat(4),writes=Native.Stat(5);
            var samples=new double[iters];
            long allocatedStart=0;
            for(int i=0;i<warmup+iters;i++){
                if(i==warmup)allocatedStart=GC.GetTotalAllocatedBytes(precise:true);
                long start=Stopwatch.GetTimestamp();
                byte[] result=await scenario.Call();
                double elapsed=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                Require(result.AsSpan().SequenceEqual(scenario.Expected),"payload mismatch: "+scenario.Name);
                if(i>=warmup)samples[i-warmup]=elapsed;
            }
            long allocated=GC.GetTotalAllocatedBytes(precise:true)-allocatedStart;
            Require(allocated>=0,"process allocation counter");
            Require(Native.Stat(0)-before==warmup+iters && Native.Stat(6)==0 && Native.Stat(7)==0,"wire count or pending bytes");
            ulong planned=Native.Stat(1)-scheduled;
            Require(planned==(fast?0UL:50000000UL*(warmup+iters)),"firmware pacing policy");
            Array.Sort(samples);
            rows.Add(new{profile,mode=fast?"usb-fast":"usb",sdk_skip_read_delay=skip,fragment_bytes=fragment,scenario=scenario.Name,payload_bytes=scenario.Size,warmup,iterations=iters,mean_us=samples.Average(),p50_us=samples[(int)Math.Ceiling(iters*.5)-1],p95_us=samples[(int)Math.Ceiling(iters*.95)-1],host_read_calls=Native.Stat(4)-reads,host_write_calls=Native.Stat(5)-writes,planned_firmware_sleep_ns=planned,process_allocated_bytes_per_measured_operation=allocated/(double)iters,verified=true});
        }
        var value=Pattern(0x7777,4096);
        await usb.WriteBytesMainAsync(value,0x1234,token);
        Require(Native.Stat(6)==0,"write returned unexpected ACK");
        Require((await usb.ReadBytesMainAsync(0x1234,value.Length,token)).AsSpan().SequenceEqual(value),"mutation readback");
        foreach(string cmd in new[]{"freezePause","freezeClear","click A"}){
            await usb.SendAsync(Encoding.ASCII.GetBytes(cmd),token);
            Require(Native.Stat(6)==0,"unexpected mutation ACK");
        }
        Require(await usb.GetBotbaseVersion(token)=="2.5","read barrier");
        Require(Native.Stat(0)==(ulong)(scenarios.Count*(warmup+iters)+6),"total commands");
        Require(Native.Stat(2)==Native.Stat(0)*2 && Native.Stat(5)==Native.Stat(0)*2,"request transfer boundaries");
        Require(Native.Stat(3)==(ulong)(scenarios.Count*(warmup+iters)+2)*2 && Native.Stat(8)==0,"response transfer boundaries");
    }finally{usb.Disconnect();}
}
var report=new{schema=1,environment="host_native_legacy_usb_frame_synthetic_endpoint",hardware_verified=false,firmware_sleep_executed=false,endpoint_copy_mode=copyMode,allocation_scope="process-wide managed allocation delta, includes SDK, tasks and fixture",profile,assembly_sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(SwitchUSBAsync).Assembly.Location))),mutation_profiles=8,rows};
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
string json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});
File.WriteAllText(args[1],json);Console.WriteLine(json);
static class Native{
    [DllImport("legacy_usb_bridge",EntryPoint="bridge_open")]public static extern void Open(int mode);
    [DllImport("legacy_usb_bridge",EntryPoint="bridge_write")]public static extern int Write(byte[] buffer,int length);
    [DllImport("legacy_usb_bridge",EntryPoint="bridge_read")]public static extern int Read([Out] byte[] buffer,int count,int fragment);
    [DllImport("legacy_usb_bridge",EntryPoint="bridge_read")]public static extern unsafe int ReadDirect(byte* buffer,int count,int fragment);
    [DllImport("legacy_usb_bridge",EntryPoint="bridge_stat")]public static extern ulong Stat(int key);
}
sealed class NativeEndpoint(bool fast,int fragment,bool direct):IUsbEndpointChannel{
    public bool IsOpen{get;private set;}
    public void Open(){Native.Open(fast?1:0);IsOpen=true;}
    public void Close(){IsOpen=false;}
    public int Write(byte[] buffer,int timeoutMs){
        if(!IsOpen)throw new IOException("closed");
        int n=Native.Write(buffer,buffer.Length);
        if(n<0)throw new IOException("native write rejected");
        return n;
    }
    public unsafe int Read(byte[] buffer,int offset,int count,int timeoutMs){
        if(!IsOpen)throw new IOException("closed");
        if(offset<0 || count<=0 || offset>buffer.Length || count>buffer.Length-offset)
            throw new ArgumentOutOfRangeException(nameof(count));
        if(direct){
            int directBytes;
            // Synchronous C call; never retains pointer after return.
            fixed(byte* p=&buffer[offset]) directBytes=Native.ReadDirect(p,count,fragment);
            if(directBytes<=0 || directBytes>Math.Min(count,fragment))throw new IOException("native read rejected");
            return directBytes;
        }
        var tmp=new byte[Math.Min(count,fragment)];
        int copiedBytes=Native.Read(tmp,tmp.Length,fragment);
        if(copiedBytes<=0 || copiedBytes>tmp.Length)throw new IOException("native read rejected");
        Buffer.BlockCopy(tmp,0,buffer,offset,copiedBytes);return copiedBytes;
    }
}
