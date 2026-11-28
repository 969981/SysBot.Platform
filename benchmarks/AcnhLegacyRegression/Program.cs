using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if(args.Length!=4)throw new ArgumentException("Expected 2021 DLL, 2026 DLL, RC2 packaged DLL, report path.");
string[] labels={"acnh2021","acnh2026","platform-rc2"};
const string rc2Hash="25B47AE357C85A907475AC636CFE3AEFFB4C1D4A27533400E884A1F53A497A00";
var rows=new List<CaseResult>();var assemblies=new List<object>();var errors=new List<string>();
var options=new JsonSerializerOptions{WriteIndented=true};
string output=Path.GetFullPath(args[3]);Directory.CreateDirectory(Path.GetDirectoryName(output)!);
string Hash(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));
void Save(bool complete)=>File.WriteAllText(output,JsonSerializer.Serialize(new{schema=1,environment="localhost_tcp_fault_injection",hardware_verified=false,complete,firmware_executed=false,assemblies,rows,errors},options));
for(int i=0;i<3;i++){
    string label=labels[i],path=Path.GetFullPath(args[i]),hash=Hash(path);
    if(i==2&&hash!=rc2Hash)throw new InvalidDataException("Not the frozen RC2 packaged binary.");
    var alc=new AssemblyLoadContext(label,false);
    alc.Resolving+=(ctx,id)=>{
        string dep=Path.Combine(Path.GetDirectoryName(path)!,id.Name+".dll");
        return File.Exists(dep)?ctx.LoadFromAssemblyPath(dep):null;
    };
    var asm=alc.LoadFromAssemblyPath(path);
    assemblies.Add(new{label,hash,identity=asm.FullName,bytes=new FileInfo(path).Length});
    foreach(var reference in asm.GetReferencedAssemblies()){
        var resolved=alc.LoadFromAssemblyName(reference);
        if(reference.Name=="NLog"&&resolved.GetName().Version?.Major!=reference.Version?.Major)
            throw new FileLoadException("NLog major version mismatch.");
    }
    foreach(var scenario in new[]{"valid","empty_lf","short_lf","invalid_hex","zero_pointer_unguarded","zero_pointer_guarded","nonzero_pointer_unreadable","partial_eof","eof_without_payload"}){
        try{
            var row=await Run(asm,label,scenario);
            rows.Add(row);Console.WriteLine(JsonSerializer.Serialize(row));
            if(row.Supported){
                if(scenario=="valid"&&(!row.First.Ok||row.First.Hex!="666606C0"||!row.Recovery.Ok))
                    errors.Add(label+"/"+scenario+": healthy control failed");
                if(scenario=="zero_pointer_guarded"&&(!row.First.Ok||row.First.Hex!="666606C0"||row.Commands.Any(c=>c.StartsWith("peekAbsolute 0x0000000000000020 ",StringComparison.OrdinalIgnoreCase))))
                    errors.Add(label+"/"+scenario+": guard or recovery failed");
                if(i==2&&scenario is not ("valid" or "zero_pointer_guarded" or "partial_eof" or "eof_without_payload")&&(row.First.Ok||!row.Recovery.Ok||row.Recovery.Hex!="666606C0"))
                    errors.Add(label+"/"+scenario+": RC2 must reject bad frame and accept subsequent healthy frame");
                if(i==2&&scenario is ("partial_eof" or "eof_without_payload")&&(row.First.Ok||row.Recovery.Ok||row.Commands.Length!=1||!(row.Recovery.Message?.Contains("out of sync",StringComparison.OrdinalIgnoreCase)??false)))
                    errors.Add(label+"/"+scenario+": RC2 must reject further I/O on an incomplete frame");
            }else if(i!=0)errors.Add(label+"/"+scenario+": required API absent");
        }catch(Exception ex){errors.Add(label+"/"+scenario+": "+ex);Console.Error.WriteLine(ex);}
        Save(false);
    }
}
Save(errors.Count==0&&rows.Count==27);
if(errors.Count!=0||rows.Count!=27)throw new InvalidDataException(string.Join("\n",errors));
Console.WriteLine(File.ReadAllText(output));

static async Task<CaseResult> Run(Assembly asm,string label,string scenario)
{
    var cfgType=asm.GetType("SysBot.Base.SwitchConnectionConfig",true)!;
    var cfg=Activator.CreateInstance(cfgType)!;
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
    using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
    cfgType.GetProperty("IP")!.SetValue(cfg,"127.0.0.1");
    cfgType.GetProperty("Port")!.SetValue(cfg,((IPEndPoint)listener.LocalEndpoint).Port);
    var protocol=cfgType.GetProperty("Protocol")!;
    protocol.SetValue(cfg,Enum.Parse(protocol.PropertyType,"WiFi"));
    object client=cfgType.GetMethod("CreateAsynchronous")!.Invoke(cfg,null)!;
    var type=client.GetType();
    // 2021 stores its socket as a field rather than exposing the later property.
    // Walk declared instance members including private base members; never bind a non-Socket value.
    Socket? GetSocket()
    {
        for(Type? t=type;t!=null;t=t.BaseType){
            const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly;
            var property=t.GetProperty("Connection",flags);
            if(property!=null&&typeof(Socket).IsAssignableFrom(property.PropertyType))
                return (Socket?)property.GetValue(client);
            var field=t.GetField("Connection",flags);
            if(field!=null&&typeof(Socket).IsAssignableFrom(field.FieldType))
                return (Socket?)field.GetValue(client);
        }
        var matches=new List<FieldInfo>();
        for(Type? t=type;t!=null;t=t.BaseType)
            matches.AddRange(t.GetFields(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly).Where(x=>typeof(Socket).IsAssignableFrom(x.FieldType)));
        if(matches.Count!=1)throw new MissingMemberException(type.FullName,"unique Socket field or Connection property");
        return (Socket?)matches[0].GetValue(client);
    }
    var read=type.GetMethod("ReadBytesAbsoluteAsync",new[]{typeof(ulong),typeof(int),typeof(CancellationToken)})!.CreateDelegate<Func<ulong,int,CancellationToken,Task<byte[]>>>(client);
    var pointerMethod=type.GetMethod("PointerAll",new[]{typeof(IEnumerable<long>),typeof(CancellationToken)});
    bool needsPointer=scenario.Contains("pointer");
    if(needsPointer&&pointerMethod==null){
        GetSocket()?.Dispose();
        return new(label,scenario,false,null,new(false,null,"UnsupportedApi","PointerAll unavailable",null),new(false,null,"NotRun",null,null),[],[]);
    }
    var pointer=pointerMethod?.CreateDelegate<Func<IEnumerable<long>,CancellationToken,Task<ulong>>>(client);
    const ulong address=0x1020;
    string[] reply=scenario switch{
        "valid"=>["666606C0\n","666606C0\n"],
        "empty_lf"=>["\n","666606C0\n"],
        "short_lf"=>["6666\n","666606C0\n"],
        "invalid_hex"=>["GG6606C0\n","666606C0\n"],
        "zero_pointer_unguarded"=>["0000000000000000\n","\n","666606C0\n"],
        "zero_pointer_guarded"=>["0000000000000000\n","0000000000001000\n","666606C0\n","666606C0\n"],
        "nonzero_pointer_unreadable"=>["0000000000001000\n","\n","666606C0\n"],
        "partial_eof"=>["6666"],
        "eof_without_payload"=>[""],
        _=>throw new ArgumentException(scenario)
    };
    var commands=new List<string>();var frames=new List<string>();var expected=new List<string>();
    string Peek(ulong addr)=>$"peekAbsolute 0x{addr:X16} 4";
    if(needsPointer){
        expected.Add("pointerAll 256 8");
        if(scenario=="zero_pointer_guarded")expected.Add("pointerAll 256 8");
        expected.Add(Peek(scenario=="zero_pointer_unguarded"?0x20:address));
    }else expected.Add(Peek(address));
    expected.Add(Peek(address));
    var server=Task.Run(async()=>{
        try{
            using var peer=await listener.AcceptTcpClientAsync(deadline.Token);peer.NoDelay=true;
            using var stream=peer.GetStream();using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
            for(int n=0;n<reply.Length;n++){
                var command=await reader.ReadLineAsync(deadline.Token);
                if(command==null)break;
                commands.Add(command);
                if(!string.Equals(command,expected[n],StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unexpected command "+command+" expected "+expected[n]);
                byte[] data=Encoding.ASCII.GetBytes(reply[n]);frames.Add(Convert.ToHexString(data));
                await stream.WriteAsync(data,deadline.Token);
            }
            if(scenario is "partial_eof" or "eof_without_payload"){peer.Client.Shutdown(SocketShutdown.Send);return;}
            await Task.Delay(Timeout.InfiniteTimeSpan,deadline.Token);
        }catch(OperationCanceledException) when(deadline.IsCancellationRequested){}
    });
    Socket? socket=null;ulong? observedPointer=null;
    Outcome first=new(false,null,"NotRun",null,null),recovery=first;
    async Task<Outcome> Capture(Func<Task<byte[]>> action){
        try{
            byte[] b=await Task.Run(action).WaitAsync(TimeSpan.FromSeconds(4),deadline.Token);
            if(b.Length!=4)throw new InvalidDataException("Unexpected result length "+b.Length);
            _=BitConverter.ToUInt32(b,0);
            return new(true,Convert.ToHexString(b),null,null,null);
        }catch(Exception ex){return new(false,null,ex.GetType().FullName,ex.Message,ex.StackTrace);}
    }
    try{
        type.GetMethod("Connect")!.Invoke(client,null);
        socket=GetSocket()??throw new InvalidOperationException("Connected client has no Socket.");socket.NoDelay=true;socket.ReceiveTimeout=3000;socket.SendTimeout=3000;
        first=await Capture(async()=>{
            ulong target=address;
            if(needsPointer){
                observedPointer=await pointer!(new long[]{256,8},deadline.Token);
                ulong solved=observedPointer.Value;
                if(scenario=="zero_pointer_guarded"&&solved==0)
                    solved=await pointer(new long[]{256,8},deadline.Token);
                if(scenario=="zero_pointer_guarded"&&solved==0)throw new InvalidDataException("Guarded pointer remains invalid.");
                target=checked(solved+0x20);
            }
            return await read(target,4,deadline.Token);
        });
        if(first.ExceptionType!=typeof(TimeoutException).FullName)
            recovery=await Capture(()=>read(address,4,deadline.Token));
    }finally{
        try{(socket??GetSocket())?.Dispose();}finally{deadline.Cancel();listener.Stop();}
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }
    return new(label,scenario,true,observedPointer,first,recovery,commands.ToArray(),frames.ToArray());
}
record Outcome(bool Ok,string? Hex,string? ExceptionType,string? Message,string? Stack);
record CaseResult(string Version,string Scenario,bool Supported,ulong? FirstPointer,Outcome First,Outcome Recovery,string[] Commands,string[] FramesHex);
