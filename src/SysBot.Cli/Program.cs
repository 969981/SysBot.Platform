using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using SysBot.Base;

if (args.Length > 0 && args[0] == "benchmark") return await BenchmarkCli.RunAsync(args[1..]);
if (args.Length > 0 && args[0] == "soak-device") return await DeviceSoakCli.RunAsync(args[1..]);
if (args.Length > 0 && args[0] == "benchmark-device") return await DeviceBenchmarkCli.RunAsync(args[1..]);
return await DiagnosticCli.RunAsync(args);

internal static class DiagnosticCli
{
    private const string Help = """
        sysbot profiles
        sysbot benchmark [--iterations N] [--output DIR]
        sysbot benchmark-device --help
        sysbot soak-device --help
        sysbot diagnose --profile OriginalTcp25|KoiTcp25|KoiUsb25|PlatformTcp1|PlatformUsb1|PlatformTcp2|PlatformUsb2
                        --ip IPv4 [--port 6000] | --usb-address N
                        [--timeout 5] [--expected-title HEX16] [--game-info] [--json] [--screenshot]
        Explicit firmware profile required. Read-only; no scanning, clock queries, writes or retries.
        --timeout bounds each query; connection/driver cleanup have separate SDK deadlines.
        Exit codes: 0 success, 2 arguments, 3 connection, 4 diagnostic/identity mismatch, 130 cancelled.
        """;
    internal sealed record Options(BotbaseProfile Profile, SwitchConnectionConfig Config, int Timeout,
        ulong? ExpectedTitle, bool GameInfo, bool Json, bool Screenshot=false);
    internal static Options Parse(string[] args)
    {
        var values = new Dictionary<string,string>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);
        for (int i=0;i<args.Length;i++)
        {
            var k=args[i];
            if (k is "--game-info" or "--json" or "--screenshot")
            {
                if (!flags.Add(k)) throw new ArgumentException("Duplicate option: "+k);
            }
            else if (k is "--profile" or "--ip" or "--port" or "--usb-address" or "--timeout" or "--expected-title")
            {
                if (i+1>=args.Length || args[i+1].StartsWith("--") || !values.TryAdd(k,args[++i]))
                    throw new ArgumentException("Missing or duplicate value: "+k);
            }
            else throw new ArgumentException("Unknown option: "+k);
        }
        if (!values.TryGetValue("--profile",out var p) ||
            !Enum.GetNames<BotbaseProfile>().Contains(p,StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse<BotbaseProfile>(p,true,out var profile))
            throw new ArgumentException("Explicit named profile required.");
        var profileCaps=new BotbaseCapabilities(profile);
        bool tcp = profileCaps.IsTcp;
        int IntOption(string name,int fallback,int min,int max)
        {
            if (!values.TryGetValue(name,out var s)) return fallback;
            if (!int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out int n)||n<min||n>max)
                throw new ArgumentException("Invalid "+name);
            return n;
        }
        SwitchConnectionConfig config;
        if (tcp)
        {
            if (values.ContainsKey("--usb-address") || !values.TryGetValue("--ip",out var ip) ||
                !IPAddress.TryParse(ip,out var addr) || addr.AddressFamily!=AddressFamily.InterNetwork ||
                addr.Equals(IPAddress.Any) || addr.Equals(IPAddress.Broadcast))
                throw new ArgumentException("TCP requires an explicit IPv4 device address.");
            config=new(){Protocol=SwitchProtocol.WiFi,IP=addr.ToString(),Port=IntOption("--port",6000,1,65535)};
        }
        else
        {
            if (values.ContainsKey("--ip") || values.ContainsKey("--port") || !values.ContainsKey("--usb-address"))
                throw new ArgumentException("USB requires --usb-address (not TCP port).");
            config=new(){Protocol=SwitchProtocol.USB,Port=IntOption("--usb-address",0,1,65534)};
        }
        ulong? title=null;
        if (values.TryGetValue("--expected-title",out var ts))
        {
            if(ts.Length!=16 || !ulong.TryParse(ts,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var v))
                throw new ArgumentException("Expected title must be 16 HEX digits.");
            title=v;
        }
        return new(profile,config,IntOption("--timeout",5,1,30),title,flags.Contains("--game-info"),flags.Contains("--json"),flags.Contains("--screenshot"));
    }

    internal static async Task<int> RunAsync(string[] args)
    {
        if(args.Length==0 || args.SequenceEqual(new[]{"--help"}) || args.SequenceEqual(new[]{"help"}))
        { Console.WriteLine(Help); return 0; }
        if(args.SequenceEqual(new[]{"profiles"}))
        {
            foreach(var p in Enum.GetValues<BotbaseProfile>())
            {
                var caps=new BotbaseCapabilities(p);
                Console.WriteLine($"{p}: {(caps.IsTcp?"TCP":"USB")}, {(caps.IsBinary?"SBP/2 read-only SDK":caps.IsPlatform?"platform extensions":"legacy; no extension probing")}");
            }
            return 0;
        }
        Options o;
        try
        {
            if(args[0]!="diagnose") throw new ArgumentException("Unknown command.");
            o=Parse(args[1..]);
        }
        catch(ArgumentException ex) { Console.Error.WriteLine(ex.Message); return 2; }
        using var stop=new CancellationTokenSource();
        ConsoleCancelEventHandler cancel=(_,e)=>{e.Cancel=true;stop.Cancel();};
        Console.CancelKeyPress+=cancel;
        var report=new Dictionary<string,object?> {
            ["schema"]=1,["utc"]=DateTimeOffset.UtcNow,["profile"]=o.Profile.ToString(),
            ["transport"]=o.Config.Protocol.ToString(),["read_only"]=true,["hardware_certified"]=false
        };
        var checks=new List<object>();
        report["checks"]=checks;
        SwitchClient? client=null;
        int result=0;
        string stage="connect";
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            LogConfig.LoggingEnabled=false;
            LogConfig.EnableMasterLog=false;
            LogConfig.EnablePerBotLogging=false;
            client=new SwitchClient(o.Config,o.Profile);
            client.Connect();
            if(!client.Connected) throw new IOException("Transport did not connect.");
            checks.Add(new {name="connect",status="pass"});
            async Task<T> Check<T>(string name,Func<CancellationToken,Task<T>> query)
            {
                stage=name;
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(o.Timeout));
                var timer=Stopwatch.StartNew();
                try
                {
                    var value=await query(deadline.Token);
                    checks.Add(new {name,status="pass",milliseconds=timer.ElapsedMilliseconds,value});
                    return value;
                }
                catch(OperationCanceledException) when(!stop.IsCancellationRequested)
                { throw new TimeoutException("Diagnostic query deadline exceeded."); }
            }
            var c=client;
            if(c.Capabilities.IsBinary)
            {
                if(o.GameInfo)throw new NotSupportedException("Binary game-info metadata not implemented.");
                var identity=await Check("binary_identity",c.Device.GetBinaryIdentityAsync);
                if(o.ExpectedTitle.HasValue && identity.TitleId!=o.ExpectedTitle.Value)
                    throw new InvalidDataException("Title identity mismatch.");
                report["protocol_version"]=2;
                report["negotiated"]=c.BinaryNegotiation;
                if((c.BinaryNegotiation!.Value.Capabilities&SysBot.Base.Protocol.Sbp2Capability.Metrics)!=0)
                    await Check("firmware_metrics",c.Device.GetPerformanceMetricsAsync);
                if((c.BinaryNegotiation!.Value.Capabilities&SysBot.Base.Protocol.Sbp2Capability.RuntimeMetrics)!=0)
                    await Check("runtime_metrics",c.Device.GetRuntimeMetricsAsync);
                else checks.Add(new {name="runtime_metrics",status="skipped",reason="Not negotiated"});
                if(o.Screenshot)await Check("screenshot_envelope",async t=>{
                    byte[] jpeg=await c.Screen.CaptureAsync(t);
                    return new {bytes=jpeg.Length,sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(jpeg))};
                });
                if(await Check("binary_identity_recheck",c.Device.GetBinaryIdentityAsync)!=identity)
                    throw new InvalidDataException("Identity changed during diagnosis.");
            }
            else
            {
            await Check("botbase_version",c.Device.GetVersionAsync);
            if(c.Capabilities.IsPlatform)
            {
                var protocol=await Check("protocol_version",c.Device.GetProtocolVersionAsync);
                if(protocol!="1") throw new InvalidDataException("Unexpected platform protocol.");
                var caps=await Check("capabilities",c.Device.GetCapabilitiesAsync);
                string mode=c.Capabilities.UseCRLF?"mode=tcp":"mode=usb";
                var fields=caps.Split(';');
                if(!fields.Contains("platform=1")||!fields.Contains("protocol=1")||!fields.Contains(mode))
                    throw new InvalidDataException("Selected profile does not match capabilities.");
            }
            ulong title=await Check("title_id",c.Device.GetTitleIdAsync);
            if(o.ExpectedTitle.HasValue && title!=o.ExpectedTitle.Value)
                throw new InvalidDataException("Title identity mismatch; stopped before further queries.");
            if(title==0) checks.Add(new {name="game_identity",status="skipped",reason="No active title"});
            else
            {
                await Check("title_version",c.Device.GetTitleVersionAsync);
                if(c.Capabilities.GetAvailability("getBuildID")==CommandAvailability.StaticCandidate)
                    await Check("build_id",async t=>Convert.ToHexString(await c.Device.GetBuildIdAsync(t)));
                else checks.Add(new {name="build_id",status="skipped",reason="Known legacy USB defect"});
                if(o.GameInfo) await Check("game_name",c.Device.GetGameNameAsync);
                // A second title query detects changes, not every possible session race.
                if(await Check("title_id_recheck",c.Device.GetTitleIdAsync)!=title)
                    throw new InvalidDataException("Active title changed during diagnosis.");
            }
            await Check("battery",c.Device.GetBatteryPercentAsync);
            await Check("system_language",c.Device.GetLanguageAsync);
            if(o.Screenshot)await Check("screenshot_envelope",async t=>{byte[] jpeg=await c.Screen.CaptureAsync(t);return new {bytes=jpeg.Length,sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(jpeg))};});
            }
        }
        catch(Exception ex)
        {
            result=stop.IsCancellationRequested?130:stage=="connect"?3:4;
            checks.Add(new {name=stage,status="fail",error=ex.GetType().Name,message=ex.Message});
        }
        finally
        {
            try {client?.Dispose();}
            catch(Exception ex)
            {
                checks.Add(new {name="disconnect",status="fail",error=ex.GetType().Name});
                if(result==0) result=4;
            }
            Console.CancelKeyPress-=cancel;
        }
        report["exit_code"]=result;
        if(o.Json) Console.WriteLine(JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        else
        {
            Console.WriteLine($"Profile: {o.Profile} / read-only / exit {result}");
            foreach(var check in checks) Console.WriteLine(JsonSerializer.Serialize(check));
        }
        return result;
    }
}
