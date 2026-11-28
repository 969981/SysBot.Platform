using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class TcpLoopbackBench
{
    private const int Warmup=20,Iterations=50,Chunk=4096;
    private static byte[] Pattern(ulong offset,int count)
    {
        var result=new byte[count];
        for(int i=0;i<count;i++)result[i]=unchecked((byte)((offset+(ulong)i)*31+7));
        return result;
    }
    private static byte[] Screenshot()
    {
        var b=Pattern(0x9000,16384);b[0]=255;b[1]=216;b[^2]=255;b[^1]=217;return b;
    }
    private static byte[] Hex(byte[] data)
    {
        string? encoder=Environment.GetEnvironmentVariable("BOTBASE_NATIVE_RESPONSE_FIXTURE");
        if(string.IsNullOrEmpty(encoder))return Encoding.ASCII.GetBytes(Convert.ToHexString(data)+"\n");
        string input=Path.GetTempFileName(),output=Path.GetTempFileName();
        try{
            File.WriteAllBytes(input,data);
            var info=new ProcessStartInfo(encoder){UseShellExecute=false};
            info.ArgumentList.Add(input);info.ArgumentList.Add(output);
            using var process=Process.Start(info)??throw new IOException("Could not start native response fixture.");
            if(!process.WaitForExit(10000)){process.Kill();throw new TimeoutException("Native response fixture timeout.");}
            if(process.ExitCode!=0)throw new InvalidDataException("Native response fixture failed.");
            var bytes=File.ReadAllBytes(output);
            if(!bytes.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(Convert.ToHexString(data)+"\n")))
                throw new InvalidDataException("Native response differs from expected legacy wire.");
            return bytes;
        }finally{File.Delete(input);File.Delete(output);}
    }
    private const int MutationCommands=20;
    private static async Task VerifyMutationsAsync(object client,Type type,Socket socket,Func<ulong,int,CancellationToken,Task<byte[]>> read,CancellationToken token)
    {
        var write=type.GetMethod("WriteBytesMainAsync",new[]{typeof(byte[]),typeof(ulong),typeof(CancellationToken)})??throw new MissingMethodException(type.FullName,"WriteBytesMainAsync");
        var send=type.GetMethod("SendAsync",new[]{typeof(byte[]),typeof(CancellationToken)})??throw new MissingMethodException(type.FullName,"SendAsync");
        async Task AwaitSend(object? operation)
        {
            switch(operation){
                case Task task: await task;break;
                case ValueTask<int> value: await value;break;
                case ValueTask value: await value;break;
                default:throw new InvalidOperationException("Unsupported legacy async return type.");
            }
        }
        async Task Raw(string line)
            =>await AwaitSend(send.Invoke(client,new object[]{Encoding.ASCII.GetBytes(line+"\r\n"),token}));
        async Task Count(string expected)
        {
            await Raw("freezeCount");
            var buffer=new byte[3];int pos=0;
            while(pos<buffer.Length){
                int got=await socket.ReceiveAsync(buffer.AsMemory(pos),SocketFlags.None,token);
                if(got<=0)throw new EndOfStreamException("freezeCount reply incomplete");
                pos+=got;
            }
            if(Encoding.ASCII.GetString(buffer)!=expected+"\n")throw new InvalidDataException("freezeCount or preceding no-ACK mismatch");
        }
        byte[] value=Pattern(0x1234,4096);
        await AwaitSend(write.Invoke(client,new object[]{value,0x1234UL,token}));
        if(!(await read(0x1234,value.Length,token)).AsSpan().SequenceEqual(value))
            throw new InvalidDataException("PokeMain readback or no-ACK mismatch");
        await Raw("freeze 0x0000000000000020 0xA1B2");await Count("01");
        await Raw("freezePause");await Raw("freezeUnpause");
        await Raw("unFreeze 0x0000000000000020");await Count("00");
        await Raw("freeze 0x0000000000000024 0xC3D4");await Raw("freezeClear");await Count("00");
        await Raw("press A");await Raw("release A");
        await Raw("setStick LEFT 123 -456");await Raw("setStick LEFT 0 0");
        await Raw("click B");await Raw("clickSeq +A,W10,-A");
        await Raw("clickCancel");await Raw("detachController");
        if(!(await read(0x1000,8,token)).AsSpan().SequenceEqual(Pattern(0x1000,8)))
            throw new InvalidDataException("Final HID no-ACK read barrier mismatch");
        if(socket.Available!=0)throw new InvalidDataException("Unexpected trailing response bytes");
    }
    private static ulong Address(string s)
        =>ulong.Parse(s[2..],NumberStyles.HexNumber,CultureInfo.InvariantCulture);
    public static async Task RunAsync(string[] paths,string output,string? nativeMode=null,string[]? variantLabels=null)
    {
        string[] labels=variantLabels??new[]{"acnh2026","platform-v25","platform-rc2"};
        if(labels.Length!=paths.Length || labels.Distinct().Count()!=labels.Length)throw new ArgumentException("Invalid assembly labels.");
        var rows=new List<object>();var mutations=new List<object>();
        for(int index=0;index<paths.Length;index++){
            string path=Path.GetFullPath(paths[index]),label=labels[index],dir=Path.GetDirectoryName(path)!;
            var alc=new AssemblyLoadContext("tcp-"+label,false);
            alc.Resolving+=(ctx,identity)=>{
                string dep=Path.Combine(dir,identity.Name+".dll");return File.Exists(dep)?ctx.LoadFromAssemblyPath(dep):null;
            };
            var asm=alc.LoadFromAssemblyPath(path);
            Console.WriteLine($"Loopback assembly {label}: {asm.FullName}");
            // Fail before opening sockets if direct runtime references cannot resolve.
            foreach(var reference in asm.GetReferencedAssemblies()){
                var resolved=alc.LoadFromAssemblyName(reference);
                Console.WriteLine($"Dependency {label}: {reference.FullName} -> {resolved.FullName}");
                if(reference.Name=="NLog"&&resolved.GetName().Version?.Major!=reference.Version?.Major)
                    throw new FileLoadException("Incorrect NLog major version in isolated context.");
            }
            var configType=asm.GetType("SysBot.Base.SwitchConnectionConfig",true)!;
            var config=Activator.CreateInstance(configType)!;
            using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            using var native=nativeMode==null?null:new NativeLegacyPeer(nativeMode,Warmup+Iterations);
            configType.GetProperty("IP")!.SetValue(config,"127.0.0.1");
            configType.GetProperty("Port")!.SetValue(config,native?.Port??((IPEndPoint)listener.LocalEndpoint).Port);
            var protocol=configType.GetProperty("Protocol")!;
            protocol.SetValue(config,Enum.Parse(protocol.PropertyType,"WiFi"));
            object client=configType.GetMethod("CreateAsynchronous")!.Invoke(config,null)!;
            var type=client.GetType();
            type.GetProperty("MaximumTransferSize")!.SetValue(client,Chunk);
            type.GetProperty("BaseDelay")!.SetValue(client,0);
            type.GetProperty("DelayFactor")!.SetValue(client,int.MaxValue);
            var sockProperty=type.GetProperty("Connection",BindingFlags.NonPublic|BindingFlags.Instance)!;
            var read=type.GetMethod("ReadBytesMainAsync",new[]{typeof(ulong),typeof(int),typeof(CancellationToken)})!.CreateDelegate<Func<ulong,int,CancellationToken,Task<byte[]>>>(client);
            var multi=type.GetMethod("ReadBytesMainMultiAsync",new[]{typeof(IReadOnlyDictionary<ulong,int>),typeof(CancellationToken)})!.CreateDelegate<Func<IReadOnlyDictionary<ulong,int>,CancellationToken,Task<byte[]>>>(client);
            var pointer=type.GetMethod("PointerPeek",new[]{typeof(int),typeof(IEnumerable<long>),typeof(CancellationToken)})!.CreateDelegate<Func<int,IEnumerable<long>,CancellationToken,Task<byte[]>>>(client);
            var pixel=type.GetMethod("PixelPeek",new[]{typeof(CancellationToken)})!.CreateDelegate<Func<CancellationToken,Task<byte[]>>>(client);
            var ranges=new Dictionary<ulong,int>{{0x4000,128},{0x3000,128},{0x7000,128},{0x5000,128}};
            long[] jumps={256,8};var image=Screenshot();
            var specs=new List<(string Name,int Size,Func<Task<byte[]>> Run,byte[] Expected,int Commands)>();
            foreach(int n in new[]{8,256,4096,16384}){
                int size=n;
                specs.Add(("main_read",size,()=>read(0x1000,size,deadline.Token),Pattern(0x1000,size),(size+Chunk-1)/Chunk));
            }
            specs.Add(("multi_read",512,()=>multi(ranges,deadline.Token),ranges.SelectMany(r=>Pattern(r.Key,r.Value)).ToArray(),1));
            specs.Add(("pointer_read",256,()=>pointer(256,jumps,deadline.Token),Pattern(0x8000,256),1));
            specs.Add(("pixel_peek_synthetic",image.Length,()=>pixel(deadline.Token),image,1));
            var replies=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            foreach(int size in new[]{8,256,4096,16384})
                for(int i=0;i<size;i+=Chunk){
                    int n=Math.Min(Chunk,size-i);ulong addr=0x1000+(ulong)i;
                    replies[$"peekMain 0x{addr:X16} {n}"]=Hex(Pattern(addr,n));
                }
            replies["peekMainMulti"+string.Concat(ranges.Select(r=>$" 0x{r.Key:X16} {r.Value}"))]=Hex(specs[^3].Expected);
            replies["pointerPeek 256 256 8"]=Hex(specs[^2].Expected);
            replies["pixelPeek"]=Hex(image);
            int commands=0;
            int expectedCommands=specs.Sum(s=>s.Commands)*(Warmup+Iterations);
            var server=native!=null?native.VerifyAsync(expectedCommands+MutationCommands,deadline.Token):Task.Run(async()=>{
                using var peer=await listener.AcceptTcpClientAsync(deadline.Token);peer.NoDelay=true;
                using var stream=peer.GetStream();
                using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
                for(int i=0;i<expectedCommands;i++){
                    string line=await reader.ReadLineAsync(deadline.Token)??throw new EndOfStreamException("Client closed before all commands.");
                    if(!replies.TryGetValue(line,out var reply))throw new InvalidDataException("Unexpected loopback command: "+line);
                    Interlocked.Increment(ref commands);
                    await stream.WriteAsync(reply,deadline.Token);
                }
                // Keep the peer alive until client cleanup, but the server task is complete.
                await Task.Delay(Timeout.InfiniteTimeSpan,deadline.Token).ContinueWith(_=>{},TaskScheduler.Default);
            });
            bool connected=false;Exception? primary=null;Socket? socket=null;
            string stage="connect";
            try{
                Console.WriteLine($"Loopback {label}: connect");
                type.GetMethod("Connect")!.Invoke(client,null);connected=true;
                socket=(Socket)sockProperty.GetValue(client)!;socket.NoDelay=true;socket.ReceiveTimeout=10000;socket.SendTimeout=10000;
                foreach(var spec in specs){
                    stage=$"{spec.Name}/{spec.Size}";Console.WriteLine($"Loopback {label}: {stage}");
                    int before=Volatile.Read(ref commands);
                    for(int i=0;i<Warmup;i++){
                        if(!(await spec.Run()).AsSpan().SequenceEqual(spec.Expected))throw new InvalidDataException(label+" warmup payload mismatch");
                    }
                    var samples=new double[Iterations];
                    for(int i=0;i<Iterations;i++){
                        long start=Stopwatch.GetTimestamp();
                        byte[] result=await spec.Run();
                        samples[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                        if(!result.AsSpan().SequenceEqual(spec.Expected))throw new InvalidDataException(label+" payload mismatch");
                    }
                    if(native==null && Volatile.Read(ref commands)-before!=(Warmup+Iterations)*spec.Commands)throw new InvalidDataException("Wire request count mismatch.");
                    Array.Sort(samples);double P(double q)=>samples[Math.Clamp((int)Math.Ceiling(q*Iterations)-1,0,Iterations-1)];
                    rows.Add(new{version=label,scenario=spec.Name,payload_bytes=spec.Size,commands_per_operation=spec.Commands,warmup=Warmup,iterations=Iterations,mean_us=samples.Average(),p50_us=P(.5),p95_us=P(.95),p99_us=P(.99),payload_sha256=Convert.ToHexString(SHA256.HashData(spec.Expected)),dll_sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),verified=true});
                }
                if(native==null && Volatile.Read(ref commands)!=expectedCommands)throw new InvalidDataException("Total wire command count mismatch.");
                if(native!=null){
                    stage="mutation-wire";
                    await VerifyMutationsAsync(client,type,socket!,read,deadline.Token);
                    await server.WaitAsync(TimeSpan.FromSeconds(10));
                    mutations.Add(new{version=label,commands=MutationCommands,write_readback=true,freeze_counts=true,hid_wire=true,no_ack_barrier=true,dll_sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))});
                }
                // Stop only after all response bytes have been consumed and validated.
            }catch(Exception ex){
                primary=ex;Console.Error.WriteLine($"Loopback {label} {stage} failed: {ex}");throw;
            }finally{
                // Dispose the exact socket captured after Connect. The historical
                // Disconnect starts an APM callback and replaces the socket; that is
                // not part of measured read latency and may outlive the benchmark.
                try {
                    if(connected)socket?.Dispose();
                    else ((Socket?)sockProperty.GetValue(client))?.Dispose();
                }catch(Exception ex){Console.Error.WriteLine($"Socket teardown {label}: {ex}");}
                deadline.Cancel();listener.Stop();
                try{await server.WaitAsync(TimeSpan.FromSeconds(10));}
                catch(Exception ex) when(primary!=null){Console.Error.WriteLine($"Secondary server error {label}: {ex}");}
            }
            // Preserve completed versions even if a later assembly cannot be loaded.
            // The full-report filename is created only after every version passes.
            var checkpoint=new{schema=1,environment=native==null?"localhost_tcp_synthetic":"host_production_legacy_tcp_loop_synthetic_memory",native_mode=nativeMode,hardware_verified=false,complete=false,completed_versions=labels.Take(index+1).ToArray(),rows,mutations};
            File.WriteAllText(Path.ChangeExtension(output,"partial.json"),JsonSerializer.Serialize(checkpoint,new JsonSerializerOptions{WriteIndented=true}));
        }
        var report=new{schema=1,environment=nativeMode==null?"localhost_tcp_synthetic":"host_production_legacy_tcp_loop_synthetic_memory",native_mode=nativeMode,native_response_encoder=nativeMode!=null||!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BOTBASE_NATIVE_RESPONSE_FIXTURE")),hardware_verified=false,client_chunk_bytes=Chunk,base_delay=0,delay_factor=int.MaxValue,client_tcp_no_delay=true,server_tcp_no_delay=nativeMode==null||nativeMode=="wifi-event-nodelay"||nativeMode=="wifi-event-fast",server_response_coalesce=nativeMode=="wifi-event-coalesce"||nativeMode=="wifi-event-fast",allocation_bytes_measured=false,notes="Synthetic memory and screenshot envelope, not physical device or real JPEG decode. Native modes compile the production TCP loop and validate the exact request sequence. Mutation tests are untimed; game memory and HID are synthetic.",rows,mutations};
        string json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});File.WriteAllText(output,json);Console.WriteLine(json);
        File.Delete(Path.ChangeExtension(output,"partial.json"));
    }
}

internal sealed class NativeLegacyPeer:IDisposable
{
    private readonly Process process;
    public int Port {get;}
    public NativeLegacyPeer(string mode,int repetitions)
    {
        var executable=Environment.GetEnvironmentVariable("BOTBASE_NATIVE_TCP_SERVICE")??throw new InvalidOperationException("Native TCP service missing.");
        var info=new ProcessStartInfo(executable){UseShellExecute=false,RedirectStandardOutput=true};
        info.ArgumentList.Add(mode);
        info.ArgumentList.Add(repetitions.ToString(CultureInfo.InvariantCulture));
        process=Process.Start(info)??throw new IOException("Native TCP service start failed.");
        try{
            string? line=process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            if(line==null||!line.StartsWith("PORT ",StringComparison.Ordinal)||!int.TryParse(line[5..],out int port)||port<1||port>65535)
                throw new InvalidDataException("Invalid native service port: "+line);
            Port=port;
        }catch{Dispose();throw;}
    }
    public async Task VerifyAsync(int expected,CancellationToken token)
    {
        string? line=await process.StandardOutput.ReadLineAsync(token);
        if(line!="DONE "+expected.ToString(CultureInfo.InvariantCulture))
            throw new InvalidDataException("Native service sequence incomplete: "+line);
    }
    public void Dispose()
    {
        try{if(!process.HasExited){process.Kill(entireProcessTree:true);process.WaitForExit(5000);}}
        finally{process.Dispose();}
    }
}
