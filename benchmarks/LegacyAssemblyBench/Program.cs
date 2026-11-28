using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if(args.Length==6 && args[0]=="--variant-wire"){
    if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BOTBASE_NATIVE_TCP_SERVICE")))
        throw new InvalidOperationException("Variant wire requires the production C TCP loop fixture.");
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    await TcpLoopbackBench.RunAsync(args.Skip(2).ToArray(),args[1],"wifi-event-fast",
        new[]{"modern-v26","legacy-v252","acnh-legacy-rc4","rc4-modern-diagnostic"});
    return;
}
if(args.Length!=4)throw new ArgumentException("Expected original, v25, rc2 DLL and output JSON.");
var versions=new[]{"acnh2026","platform-v25","platform-rc2"};
var encoders=args.Take(3).Select((p,i)=>new EncoderAssembly(versions[i],p)).ToArray();
var rows=new List<object>();
const int warmup=50,iterations=200;
foreach(int size in new[]{8,32,256,1024,4096})
foreach(bool crlf in new[]{true,false}){
    byte[] data=Enumerable.Range(0,size).Select(i=>(byte)(i*31+7)).ToArray();
    byte[] expected=Encoding.ASCII.GetBytes("pokeMain 0x0000000000001234 0x"+Convert.ToHexString(data)+(crlf?"\r\n":""));
    foreach(var e in encoders)
        for(int i=0;i<warmup;i++)if(!e.Encode(data,crlf).AsSpan().SequenceEqual(expected))throw new InvalidDataException(e.Name+" wire mismatch");
    var elapsed=encoders.Select(_=>new double[iterations]).ToArray();
    var allocations=encoders.Select(_=>new long[iterations]).ToArray();
    // Rotate ordering to reduce systematic first/last measurement effects.
    for(int i=0;i<iterations;i++)
        for(int n=0;n<encoders.Length;n++){
            int k=(i+n)%encoders.Length;
            long a=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();
            byte[] actual=encoders[k].Encode(data,crlf);
            elapsed[k][i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            allocations[k][i]=GC.GetAllocatedBytesForCurrentThread()-a;
            if(!actual.AsSpan().SequenceEqual(expected))throw new InvalidDataException(encoders[k].Name+" wire mismatch");
        }
    for(int k=0;k<encoders.Length;k++){
        Array.Sort(elapsed[k]);double P(double q)=>elapsed[k][Math.Clamp((int)Math.Ceiling(q*iterations)-1,0,iterations-1)];
        rows.Add(new{version=encoders[k].Name,payload_bytes=size,crlf,warmup,iterations,mean_us=elapsed[k].Average(),p50_us=P(.5),p95_us=P(.95),p99_us=P(.99),allocated_bytes=allocations[k].Average(),wire_sha256=Convert.ToHexString(SHA256.HashData(expected)),verified=true});
    }
}
var report=new{schema=1,environment="host_offline_command_encoder",hardware_verified=false,runtime=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,os=System.Runtime.InteropServices.RuntimeInformation.OSDescription,architecture=System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),assemblies=encoders.Select(e=>new{e.Name,e.Sha256,e.Signature}),rows};
var json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[3]))!);
File.WriteAllText(args[3],json);Console.WriteLine(json);
var tcpOutput=Path.GetDirectoryName(Path.GetFullPath(args[3]))!;
await TcpLoopbackBench.RunAsync(args.Take(3).ToArray(),Path.Combine(tcpOutput,"tcp-loopback-comparison.json"));
if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BOTBASE_NATIVE_TCP_SERVICE")))
{
    await TcpLoopbackBench.RunAsync(args.Take(3).ToArray(),Path.Combine(tcpOutput,"tcp-native-wifi.json"),"wifi");
    foreach(string mode in new[]{"wifi-event","wifi-event-nodelay","wifi-event-coalesce","wifi-event-fast"})
        await TcpLoopbackBench.RunAsync(args.Take(3).ToArray(),Path.Combine(tcpOutput,"tcp-native-"+mode+".json"),mode);
}

delegate byte[] ArrayEncoder(ulong address,byte[] data,bool crlf);
delegate byte[] SpanEncoder(ulong address,ReadOnlySpan<byte> data,bool crlf);
sealed class EncoderAssembly
{
    private readonly AssemblyLoadContext context;
    private readonly ArrayEncoder? array;
    private readonly SpanEncoder? span;
    public string Name {get;}
    public string Sha256 {get;}
    public string Signature {get;}
    public EncoderAssembly(string name,string path){
        Name=name;path=Path.GetFullPath(path);Sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        context=new AssemblyLoadContext(name,isCollectible:false);
        string dir=Path.GetDirectoryName(path)!;
        context.Resolving+=(ctx,identity)=>{
            string dep=Path.Combine(dir,identity.Name+".dll");return File.Exists(dep)?ctx.LoadFromAssemblyPath(dep):null;
        };
        var type=context.LoadFromAssemblyPath(path).GetType("SysBot.Base.SwitchCommand",throwOnError:true)!;
        var m=type.GetMethod("PokeMain",BindingFlags.Public|BindingFlags.Static,null,new[]{typeof(ulong),typeof(byte[]),typeof(bool)},null);
        if(m!=null){array=m.CreateDelegate<ArrayEncoder>();Signature="byte[]";}
        else{
            m=type.GetMethod("PokeMain",BindingFlags.Public|BindingFlags.Static,null,new[]{typeof(ulong),typeof(ReadOnlySpan<byte>),typeof(bool)},null)??throw new MissingMethodException(name,"PokeMain");
            span=m.CreateDelegate<SpanEncoder>();Signature="ReadOnlySpan<byte>";
        }
    }
    public byte[] Encode(byte[] data,bool crlf)=>array!=null?array(0x1234,data,crlf):span!(0x1234,data,crlf);
}
