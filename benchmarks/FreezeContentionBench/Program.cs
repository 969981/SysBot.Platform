using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using SysBot.Base;
if(args.Length!=3&&args.Length!=4)throw new ArgumentException("profile, native service executable, report, optional layout");
string profile=args[0],layout=args.Length==4?args[3]:"stress-contiguous";
if(layout is not ("stress-contiguous" or "acnh-layer1" or "acnh-gapped" or "acnh-reversed"))throw new ArgumentException("layout");
int blocks=layout=="stress-contiguous"?255:64,blockSize=layout=="stress-contiguous"?4096:5376;
int groups=layout=="stress-contiguous"?16:layout=="acnh-layer1"?6:64;
const int warmup=8,iterations=32;
var rows=new List<object>();
static void Check(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
static byte[] Pattern(ulong address,int n)=>Enumerable.Range(0,n).Select(i=>unchecked((byte)((address+(ulong)i)*31+7))).ToArray();
// Alternate unlock order across sizes/delays to reduce one systematic order effect.
foreach(int size in new[]{16384,65536,262144})
foreach(int delay in new[]{0,2000})
foreach(bool batch in new[]{false,true})
foreach(bool unlock in ((size==65536)^(delay!=0)^batch ? new[]{true,false}:new[]{false,true})){
    var psi=new ProcessStartInfo(args[1]){UseShellExecute=false,RedirectStandardOutput=true};
    foreach(int n in new[]{batch?1:0,unlock?1:0,delay,size,warmup+iterations})
        psi.ArgumentList.Add(n.ToString(CultureInfo.InvariantCulture));
    psi.ArgumentList.Add(layout);
    using var process=Process.Start(psi)??throw new IOException("native service missing");
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var token=deadline.Token;
    Socket? socket=null;
    try{
        string portLine=await process.StandardOutput.ReadLineAsync(token)??throw new EndOfStreamException("port");
        Check(portLine.StartsWith("PORT ",StringComparison.Ordinal),"native port");
        int port=int.Parse(portLine[5..],CultureInfo.InvariantCulture);
        var config=new SwitchConnectionConfig{IP="127.0.0.1",Port=port,Protocol=SwitchProtocol.WiFi};
        var usb=config.CreateAsynchronous();
        var type=usb.GetType();
        type.GetProperty("MaximumTransferSize")!.SetValue(usb,4096);
        type.GetProperty("BaseDelay")!.SetValue(usb,0);
        type.GetProperty("DelayFactor")!.SetValue(usb,int.MaxValue);
        var read=type.GetMethod("ReadBytesMainMultiAsync",new[]{typeof(IReadOnlyDictionary<ulong,int>),typeof(CancellationToken)})!
            .CreateDelegate<Func<IReadOnlyDictionary<ulong,int>,CancellationToken,Task<byte[]>>>(usb);
        type.GetMethod("Connect")!.Invoke(usb,null);
        socket=(Socket)type.GetProperty("Connection",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(usb)!;
        socket.NoDelay=true;socket.ReceiveTimeout=10000;socket.SendTimeout=10000;
        var ranges=new Dictionary<ulong,int>{{0x1000,size/2},{0x80000,size/2}};
        byte[] expected=ranges.SelectMany(x=>Pattern(x.Key,x.Value)).ToArray();
        var samples=new double[iterations];
        for(int i=0;i<warmup+iterations;i++){
            long start=Stopwatch.GetTimestamp();
            byte[] result=await read(ranges,token);
            double elapsed=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            Check(result.AsSpan().SequenceEqual(expected),"SDK read payload mismatch");
            if(i>=warmup)samples[i-warmup]=elapsed;
        }
        string report=await process.StandardOutput.ReadLineAsync(token)??throw new EndOfStreamException("native report");
        Check(report.StartsWith("REPORT ",StringComparison.Ordinal),"native report marker");
        using var parsed=JsonDocument.Parse(report[7..]);
        JsonElement server=parsed.RootElement.Clone();
        Check(server.GetProperty("verified").GetBoolean()&&server.GetProperty("commands").GetInt32()==warmup+iterations,"native verified count");
        await process.WaitForExitAsync(token);
        Check(process.ExitCode==0,"native exit");
        Array.Sort(samples);
        double P(double q)=>samples[(int)Math.Ceiling(q*iterations)-1];
        rows.Add(new{profile,batch,unlock,sink_delay_us=delay,payload_bytes=size,warmup,iterations,
            mean_us=samples.Average(),p50_us=P(.5),p95_us=P(.95),p99_us=P(.99),
            server,verified=true});
    }finally{
        socket?.Dispose();
        if(!process.HasExited){process.Kill(entireProcessTree:true);process.WaitForExit(5000);}
    }
}
var output=new{schema=1,environment="host_tcp_pthread_freeze_contention_synthetic_memory",hardware_verified=false,
    production_runtime_dispatch_verified=false,profile,assembly_sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(SwitchConnectionConfig).Assembly.Location))),
    layout,freeze_blocks=blocks,freeze_block_bytes=blockSize,planned_batch_groups=groups,worker_requested_sleep_us=1000,rows};
string json=JsonSerializer.Serialize(output,new JsonSerializerOptions{WriteIndented=true});
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
File.WriteAllText(args[2],json);Console.WriteLine(json);
