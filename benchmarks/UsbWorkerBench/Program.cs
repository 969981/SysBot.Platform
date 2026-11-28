using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SysBot.Base;

if(args.Length!=1)throw new ArgumentException("Expected output JSON path.");
const int Warmup=16,Iterations=128;
var rows=new List<object>();
foreach(int size in new[]{8,256,4096})
foreach(int concurrency in new[]{1,8})
foreach(int delay in new[]{0,1})
foreach(bool dedicated in new[]{false,true}){
    var endpoint=new SyntheticEndpoint(size);
    var usb=new SwitchUSBAsync(1,endpoint,dedicated);
    var setting=usb.GetType().GetProperty("InitialReadDelayMilliseconds");
    if(setting!=null)setting.SetValue(usb,delay);
    else{
        var method=usb.GetType().GetMethod("ConfigureReadPerformance")??throw new InvalidOperationException("SDK pacing option missing.");
        var platform=Enum.Parse(method.GetParameters()[0].ParameterType,"PlatformUsb1");
        method.Invoke(usb,new object[]{platform,delay==0,false});
    }
    if(usb.DedicatedIoEnabled!=dedicated)throw new InvalidDataException("Incorrect worker configuration.");
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60));
    usb.Connect();
    try{
        async Task<double> Read(int i)
        {
            ulong address=0x1000+(ulong)(i%16)*0x1000;
            long start=Stopwatch.GetTimestamp();
            byte[] result=await usb.ReadBytesMainAsync(address,size,deadline.Token);
            double us=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            if(result.Length!=size)throw new InvalidDataException("Length mismatch.");
            for(int k=0;k<size;k++)if(result[k]!=SyntheticEndpoint.Pattern(address,k))throw new InvalidDataException("Payload mismatch.");
            return us;
        }
        for(int i=0;i<Warmup;i+=concurrency)
            await Task.WhenAll(Enumerable.Range(i,concurrency).Select(Read));
        long wall=Stopwatch.GetTimestamp();var samples=new List<double>(Iterations);
        for(int i=0;i<Iterations;i+=concurrency)
            samples.AddRange(await Task.WhenAll(Enumerable.Range(i,concurrency).Select(Read)));
        double seconds=Stopwatch.GetElapsedTime(wall).TotalSeconds;
        if(endpoint.Commands!=Warmup+Iterations||endpoint.Pending!=0)throw new InvalidDataException("Request or frame count mismatch.");
        samples.Sort();double P(double q)=>samples[Math.Clamp((int)Math.Ceiling(q*Iterations)-1,0,Iterations-1)];
        rows.Add(new{mode=dedicated?"dedicated":"threadpool",delay_ms=delay,concurrency,payload_bytes=size,warmup=Warmup,iterations=Iterations,mean_us=samples.Average(),p50_us=P(.5),p95_us=P(.95),p99_us=P(.99),operations_per_second=Iterations/seconds,mib_per_second=Iterations*(double)size/1048576/seconds,endpoint_thread_count=endpoint.Threads.Count,verified=true});
    }finally{usb.Disconnect();}
}
var report=new{schema=1,environment="synthetic_usb_endpoint",hardware_verified=false,allocation_bytes_measured=false,endpoint_fragment_bytes=64,assembly_sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(SwitchUSBAsync).Assembly.Location))),runtime=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,os=System.Runtime.InteropServices.RuntimeInformation.OSDescription,rows};
string json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);File.WriteAllText(args[0],json);Console.WriteLine(json);

sealed class SyntheticEndpoint(int size):IUsbEndpointChannel
{
    private readonly byte[] frame=new byte[4+size];
    private int declared,position,remaining;
    public int Pending=>remaining;
    public int Commands{get;private set;}
    public HashSet<int> Threads{get;}=new();
    public bool IsOpen{get;private set;}
    public static byte Pattern(ulong address,int i)=>unchecked((byte)((address+(ulong)i)*31+7));
    public void Open(){IsOpen=true;declared=position=remaining=0;Commands=0;Threads.Clear();}
    public void Close(){IsOpen=false;declared=position=remaining=0;}
    public int Write(byte[] buffer,int timeoutMs)
    {
        if(!IsOpen||remaining!=0)throw new IOException("Interleaved or closed endpoint.");
        Threads.Add(Environment.CurrentManagedThreadId);
        if(declared==0){
            if(buffer.Length!=4)throw new IOException("Invalid header.");
            declared=BinaryPrimitives.ReadInt32LittleEndian(buffer);
            if(declared<3)throw new IOException("Invalid request length.");
        }else{
            if(buffer.Length!=declared-2)throw new IOException("Invalid command length.");
            declared=0;
            string[] fields=Encoding.ASCII.GetString(buffer).Split(' ');
            if(fields.Length!=3||fields[0]!="peekMain"||int.Parse(fields[2],CultureInfo.InvariantCulture)!=size)throw new IOException("Invalid command.");
            ulong address=ulong.Parse(fields[1][2..],NumberStyles.HexNumber,CultureInfo.InvariantCulture);
            BinaryPrimitives.WriteInt32LittleEndian(frame,size);
            for(int i=0;i<size;i++)frame[4+i]=Pattern(address,i);
            position=0;remaining=frame.Length;Commands++;
        }
        return buffer.Length;
    }
    public int Read(byte[] buffer,int offset,int count,int timeoutMs)
    {
        if(!IsOpen||remaining==0)throw new IOException("No pending frame.");
        Threads.Add(Environment.CurrentManagedThreadId);
        int n=Math.Min(64,Math.Min(count,remaining));
        Buffer.BlockCopy(frame,position,buffer,offset,n);position+=n;remaining-=n;return n;
    }
}
