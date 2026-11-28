using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SysBot.Base;

// Exact binary consumer probe. Only loopback reads, no writes or hardware.
if (args.Length != 2) throw new ArgumentException("mode scenario required");
string mode=args[0], scenario=args[1];
byte[] reply=scenario switch {
    "valid"=>"666606C0\n"u8.ToArray(),
    "empty"=>"\n"u8.ToArray(),
    "partial"=>"AABB\n"u8.ToArray(),
    "invalid"=>"GGGGGGGG\n"u8.ToArray(),
    _=>throw new ArgumentException("unknown scenario")
};
using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(6));
var token=stop.Token;
var listener=new TcpListener(IPAddress.Loopback,0); listener.Start();
var bot=SwitchSocketAsync.CreateInstance(new SwitchConnectionConfig{IP="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port,Protocol=SwitchProtocol.WiFi});
var assembly=typeof(SwitchSocketAsync).Assembly;
string loadedHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location)));
string command="", outcome="", errorType="", errorMessage="", stack="";
Task server=Task.CompletedTask;
try {
    bot.Connect();
    using var peer=await listener.AcceptTcpClientAsync(token);
    using var stream=peer.GetStream();
    server=Task.Run(async()=>{
        var data=new List<byte>(); var one=new byte[1];
        while(data.Count<512){
            if(await stream.ReadAsync(one.AsMemory(),token)==0)throw new EndOfStreamException();
            if(one[0]==10)break;
            data.Add(one[0]);
        }
        command=Encoding.ASCII.GetString(data.ToArray()).TrimEnd('\r');
        if(!command.StartsWith("peekAbsolute ",StringComparison.Ordinal))throw new InvalidDataException("wrong command");
        await stream.WriteAsync(reply,token);
        // EOF is deliberately withheld until the read finishes or watchdog expires.
        await Task.Delay(Timeout.Infinite,token);
    },token);
    try{
        var result=await bot.ReadBytesAbsoluteAsync(0x1020,4,token).WaitAsync(token);
        outcome="returned:"+Convert.ToHexString(result);
    }catch(Exception e){outcome="exception";errorType=e.GetType().FullName??"";errorMessage=e.Message;stack=e.StackTrace??"";}
    if(scenario=="valid" && outcome!="returned:666606C0")throw new InvalidDataException("valid control failed: "+outcome+" "+errorMessage);
    if(mode=="candidate" && scenario!="valid" && (outcome!="exception"||errorType!="System.IO.InvalidDataException"))throw new InvalidDataException("candidate must reject malformed data: "+outcome+" "+errorMessage);
    if(mode=="candidate" && scenario is "empty" or "partial" && !errorMessage.Contains("complete but short"))throw new InvalidDataException("candidate short reply classification mismatch");
    Console.WriteLine(JsonSerializer.Serialize(new{mode,scenario,loadedHash,assembly=assembly.FullName,command,reply=Convert.ToHexString(reply),outcome,errorType,errorMessage,stack,hardware_verified=false}));
}finally{
    stop.Cancel(); bot.Disconnect(); listener.Stop();
    try{await server.WaitAsync(TimeSpan.FromSeconds(2));}catch(OperationCanceledException){}
}
