using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using SysBot.Base;
using SysBot.Base.Protocol;

internal static class DeviceSoakCli
{
    private const string Help="sysbot soak-device --profile PlatformTcp2|PlatformUsb2 --ip IPv4 [--port 6000] | --usb-address N --expected-title HEX16 --duration-seconds 60 --interval-ms 1000 [--timeout 5] [--screenshot] [--json]\nRead-only; explicit device and title, no writes, HID, reconnect or retry. Reports are not hardware certification.";
    public static async Task<int> RunAsync(string[] args)
    {
        if(args.Length==0||args.SequenceEqual(new[]{"--help"})){Console.WriteLine(Help);return 0;}
        DiagnosticCli.Options o;int seconds=60,interval=1000;
        try {
            var remaining=new List<string>();var seen=new HashSet<string>();
            for(int i=0;i<args.Length;i++){
                var key=args[i];
                if(key is "--duration-seconds" or "--interval-ms"){
                    if(!seen.Add(key)||++i>=args.Length||!int.TryParse(args[i],NumberStyles.None,CultureInfo.InvariantCulture,out int n))throw new ArgumentException("Invalid "+key);
                    if(key=="--duration-seconds")seconds=n;else interval=n;
                }else remaining.Add(key);
            }
            if(seconds<1||seconds>86400||interval<100||interval>60000)throw new ArgumentException("Duration 1..86400 s; interval 100..60000 ms.");
            o=DiagnosticCli.Parse(remaining.ToArray());
            if(!new BotbaseCapabilities(o.Profile).IsBinary||!o.ExpectedTitle.HasValue||o.GameInfo)
                throw new ArgumentException("Binary profile and expected title required; no game-info.");
        }catch(ArgumentException ex){Console.Error.WriteLine(ex.Message);return 2;}
        using var stop=new CancellationTokenSource();
        ConsoleCancelEventHandler cancel=(_,e)=>{e.Cancel=true;stop.Cancel();};
        Console.CancelKeyPress+=cancel;
        var report=new Dictionary<string,object?>{["schema"]=1,["environment"]="device_endpoint_unverified",["hardware_verified"]=false,["read_only"]=true,["profile"]=o.Profile.ToString(),["requested_seconds"]=seconds,["interval_ms"]=interval};
        var times=new List<double>();int exit=0;SwitchClient? client=null;var wall=Stopwatch.StartNew();
        Sbp2RuntimeMetrics? first=null,last=null;
        try {
            LogConfig.LoggingEnabled=false;LogConfig.EnableMasterLog=false;LogConfig.EnablePerBotLogging=false;
            client=new SwitchClient(o.Config,o.Profile);client.Connect();
            if(!client.Connected)throw new IOException("Connection did not open.");
            var c=client;
            async Task<T> Query<T>(Func<CancellationToken,Task<T>> f){
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);deadline.CancelAfter(TimeSpan.FromSeconds(o.Timeout));
                return await f(deadline.Token).ConfigureAwait(false);
            }
            var identity=await Query(c.Device.GetBinaryIdentityAsync);
            if(identity.TitleId!=o.ExpectedTitle.Value)throw new InvalidDataException("Title mismatch.");
            report["identity"]=identity;report["negotiation"]=c.BinaryNegotiation;
            var clock=Stopwatch.StartNew();
            do {
                stop.Token.ThrowIfCancellationRequested();
                long start=Stopwatch.GetTimestamp();
                if(await Query(c.Device.GetBinaryIdentityAsync)!=identity)throw new InvalidDataException("Identity changed.");
                var m=await Query(c.Device.GetRuntimeMetricsAsync);first??=m;last=m;
                if(o.Screenshot){
                    byte[] jpeg=await Query(c.Screen.CaptureAsync);
                    report["last_screenshot_bytes"]=jpeg.Length;
                    report["last_screenshot_sha256"]=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(jpeg));
                }
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                double left=seconds-clock.Elapsed.TotalSeconds;
                if(left<=0)break;
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(interval,left*1000)),stop.Token);
            }while(clock.Elapsed.TotalSeconds<seconds);
            if(await Query(c.Device.GetBinaryIdentityAsync)!=identity)throw new InvalidDataException("Final identity changed.");
            report["observed_seconds"]=clock.Elapsed.TotalSeconds;
        }catch(Exception ex){exit=stop.IsCancellationRequested?130:4;report["error"]=ex.GetType().Name+": "+ex.Message;}
        finally{
            try{client?.Dispose();}catch(Exception ex){if(exit==0)exit=4;report["disconnect_error"]=ex.GetType().Name;}
            Console.CancelKeyPress-=cancel;
        }
        times.Sort();
        double? P(double q)=>times.Count==0?null:times[Math.Clamp((int)Math.Ceiling(q*times.Count)-1,0,times.Count-1)];
        report["samples"]=times.Count;report["p50_ms"]=P(.5);report["p95_ms"]=P(.95);report["p99_ms"]=P(.99);
        report["first_runtime"]=first;report["last_runtime"]=last;report["wall_seconds"]=wall.Elapsed.TotalSeconds;report["exit_code"]=exit;
        Console.WriteLine(JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));return exit;
    }
}
