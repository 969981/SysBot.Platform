using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SysBot.Base;

internal static class DeviceBenchmarkCli
{
    private const string Help = """
        sysbot benchmark-device --fixture FILE --firmware-id LABEL --output DIR [--iterations 100]
          --profile OriginalTcp25|KoiTcp25|KoiUsb25|PlatformTcp1|PlatformUsb1|PlatformTcp2|PlatformUsb2
          --ip IPv4 [--port 6000] | --usb-address N [--timeout 5]
        Explicit authorized read-only stable fixture, expected title/version, expected SHA256 per case.
        No discovery, writes or retries. One firmware/profile per run.
        """;
    private static readonly JsonSerializerOptions Json = new()
    { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
    private sealed record Range(string Offset, int Length);
    private sealed record Scenario(string Name, string Kind, int Length, string Sha256, string? Offset, Range[]? Ranges, long[]? Jumps);
    private sealed record Fixture(string TitleId, ulong TitleVersion, string? BuildId, Scenario[] Cases);
    private sealed record Plan(string Name, int Bytes, string Hash, Func<SwitchClient,CancellationToken,Task<byte[]>> Read);
    private sealed record Result(string Name, int Bytes, int Iterations, double P50Us, double P95Us, double P99Us,
        double MeanUs, [property: System.Text.Json.Serialization.JsonPropertyName("mib_per_second")] double MiBPerSecond);
    private static ulong Hex(string? value)
    {
        if (value is null || value.Length is < 1 or > 16 ||
            !ulong.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong result))
            throw new ArgumentException("Expected hexadecimal address without 0x prefix.");
        return result;
    }
    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    private static bool ValidHex(string? s,int size) => s is not null && s.Length==size && s.All(Uri.IsHexDigit);
    private static void CheckRange(ulong offset,int count)
    {
        if (count is < 1 or > 2*1024*1024 || offset > ulong.MaxValue-(ulong)(count-1))
            throw new ArgumentException("Invalid bounded fixture range.");
    }
    private static Plan[] BuildPlans(Fixture f)
    {
        if (!ValidHex(f.TitleId,16) || Hex(f.TitleId)==0 || (f.BuildId is not null && !ValidHex(f.BuildId,16)) ||
            f.Cases is null || f.Cases.Length is < 1 or > 32)
            throw new ArgumentException("Invalid fixture identity or case count.");
        var names=new HashSet<string>(StringComparer.Ordinal);
        var plans=new List<Plan>();
        foreach(var s in f.Cases)
        {
            if (s is null || string.IsNullOrWhiteSpace(s.Name) || s.Name.Length>64 || !s.Name.All(ch=>char.IsAsciiLetterOrDigit(ch)||ch=='_'||ch=='-') ||
                !names.Add(s.Name) || !ValidHex(s.Sha256,64) || s.Length is < 1 or > 2*1024*1024)
                throw new ArgumentException("Invalid case name, length or SHA256.");
            switch(s.Kind)
            {
                case "main":
                    if(s.Ranges is not null || s.Jumps is not null) throw new ArgumentException("Unexpected main case fields.");
                    ulong offset=Hex(s.Offset); CheckRange(offset,s.Length);
                    plans.Add(new(s.Name,s.Length,s.Sha256,(c,t)=>c.Memory.ReadMainAsync(offset,s.Length,t)));
                    break;
                case "multi_main":
                    if(s.Offset is not null || s.Jumps is not null || s.Ranges is null || s.Ranges.Length is < 1 or > 40)
                        throw new ArgumentException("Invalid multi_main fixture.");
                    var ranges=new Dictionary<ulong,int>();
                    foreach(var range in s.Ranges)
                    {
                        ulong address=Hex(range.Offset); CheckRange(address,range.Length);
                        if(!ranges.TryAdd(address,range.Length)) throw new ArgumentException("Duplicate range.");
                    }
                    if(ranges.Values.Sum(x=>(long)x)!=s.Length) throw new ArgumentException("Multi length mismatch.");
                    plans.Add(new(s.Name,s.Length,s.Sha256,(c,t)=>c.Memory.ReadMultiAsync(SwitchOffsetType.Main,ranges,t)));
                    break;
                case "pointer":
                    if(s.Offset is not null || s.Ranges is not null || s.Jumps is null || s.Jumps.Length is < 2 or > 64)
                        throw new ArgumentException("Invalid pointer fixture.");
                    plans.Add(new(s.Name,s.Length,s.Sha256,(c,t)=>c.Pointer.ReadAsync(s.Jumps,s.Length,t)));
                    break;
                default: throw new ArgumentException("Unknown read-only case kind.");
            }
        }
        return plans.ToArray();
    }

    internal static async Task<int> RunAsync(string[] args)
    {
        if(args.Length==1 && args[0]=="--help") { Console.WriteLine(Help); return 0; }
        string? fixturePath=null,output=null,firmwareId=null;
        int iterations=100;
        Fixture fixture;
        Plan[] plans;
        DiagnosticCli.Options options;
        byte[] fixtureBytes;
        try
        {
            var rest=new List<string>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            for(int i=0;i<args.Length;i++)
            {
                string key=args[i];
                if(!seen.Add(key) || i+1>=args.Length || args[i+1].StartsWith("--",StringComparison.Ordinal))
                    throw new ArgumentException("Each option requires one value.");
                string value=args[++i];
                switch(key)
                {
                    case "--fixture": fixturePath=value; break;
                    case "--firmware-id": firmwareId=value; break;
                    case "--output": output=value; break;
                    case "--iterations":
                        if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out iterations)||iterations is < 1 or > 1000)
                            throw new ArgumentException("Iterations must be 1..1000.");
                        break;
                    case "--profile": case "--ip": case "--port": case "--usb-address": case "--timeout":
                        rest.Add(key); rest.Add(value); break;
                    default: throw new ArgumentException("Unknown option: "+key);
                }
            }
            if(string.IsNullOrWhiteSpace(fixturePath)||string.IsNullOrWhiteSpace(output)||string.IsNullOrWhiteSpace(firmwareId)||firmwareId.Length>128)
                throw new ArgumentException("Fixture, firmware-id and output are required.");
            using(var fs=File.OpenRead(fixturePath))
            {
                if(fs.Length is < 2 or > 65536) throw new ArgumentException("Fixture file size outside bounds.");
                fixtureBytes=new byte[(int)fs.Length]; fs.ReadExactly(fixtureBytes);
            }
            fixture=JsonSerializer.Deserialize<Fixture>(fixtureBytes,Json)??throw new ArgumentException("Missing fixture.");
            plans=BuildPlans(fixture);
            options=DiagnosticCli.Parse(rest.ToArray());
            if(options.Profile!=BotbaseProfile.KoiUsb25 && fixture.BuildId is null)
                throw new ArgumentException("Expected build_id required for profiles supporting BuildID.");
            if((long)plans.Length*iterations>10000) throw new ArgumentException("Total iterations exceed 10000.");
        }
        catch(Exception ex) when(ex is ArgumentException or IOException or JsonException or UnauthorizedAccessException or NullReferenceException)
        { Console.Error.WriteLine(ex.Message); return 2; }

        var results=new List<Result>();
        var report=new Dictionary<string,object?>
        {
            ["schema"]=1, ["environment"]="device_endpoint_unverified", ["hardware_verified"]=false,
            ["read_only"]=true, ["utc"]=DateTimeOffset.UtcNow, ["profile"]=options.Profile.ToString(),
            ["transport"]=options.Config.Protocol.ToString(), ["firmware_id_user_supplied"]=firmwareId,
            ["fixture_sha256"]=Hash(fixtureBytes), ["title_id"]=fixture.TitleId,
            ["title_version"]=fixture.TitleVersion, ["expected_build_id"]=fixture.BuildId,
            ["runtime"]=RuntimeInformation.FrameworkDescription, ["os"]=RuntimeInformation.OSDescription,
            ["sdk_build"]=typeof(SwitchClient).Assembly.GetName().Version?.ToString(),
            ["warmup_iterations"]=3, ["results"]=results
        };
        using var stop=new CancellationTokenSource(TimeSpan.FromMinutes(30));
        ConsoleCancelEventHandler cancel=(_,e)=>{e.Cancel=true;stop.Cancel();};
        Console.CancelKeyPress+=cancel;
        int exit=0;
        SwitchClient? client=null;
        try
        {
            LogConfig.LoggingEnabled=false; LogConfig.EnableMasterLog=false; LogConfig.EnablePerBotLogging=false;
            client=new SwitchClient(options.Config,options.Profile);
            client.Connect();
            var c=client;
            async Task<T> Query<T>(Func<CancellationToken,Task<T>> action)
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(options.Timeout));
                return await action(deadline.Token);
            }
            SysBot.Base.Protocol.Sbp2DeviceIdentity? binaryBaseline=null;
            async Task Identity()
            {
                if(c.Capabilities.IsBinary)
                {
                    var id=await Query(c.Device.GetBinaryIdentityAsync);
                    if(id.TitleId!=Hex(fixture.TitleId) || id.TitleVersion!=fixture.TitleVersion ||
                        !id.BuildId[..16].Equals(fixture.BuildId,StringComparison.OrdinalIgnoreCase) ||
                        (binaryBaseline is not null && binaryBaseline!=id))
                        throw new InvalidDataException("Binary process identity changed or mismatch.");
                    binaryBaseline=id;
                    report["binary_identity"]=id;
                    report["observed_build_id"]=id.BuildId[..16];
                    return;
                }
                if(await Query(c.Device.GetTitleIdAsync)!=Hex(fixture.TitleId) ||
                   await Query(c.Device.GetTitleVersionAsync)!=fixture.TitleVersion)
                    throw new InvalidDataException("Title/version changed or mismatch.");
                if(options.Profile!=BotbaseProfile.KoiUsb25)
                {
                    string build=Convert.ToHexString(await Query(c.Device.GetBuildIdAsync));
                    if(!build.Equals(fixture.BuildId,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Build ID mismatch.");
                    report["observed_build_id"]=build;
                }
                else report["build_id_status"]="known_legacy_usb_defect_not_queried";
            }
            bool metrics=false;
            if(c.Capabilities.IsBinary)
            {
                var negotiated=c.BinaryNegotiation??throw new InvalidDataException("Missing binary negotiation.");
                report["protocol_version"]=2;
                report["capabilities"]=negotiated;
                metrics=(negotiated.Capabilities&SysBot.Base.Protocol.Sbp2Capability.Metrics)!=0;
            }
            else report["botbase_version"]=await Query(c.Device.GetVersionAsync);
            if(c.Capabilities.IsPlatform && !c.Capabilities.IsBinary)
            {
                string protocol=await Query(c.Device.GetProtocolVersionAsync);
                string caps=await Query(c.Device.GetCapabilitiesAsync);
                string[] fields=caps.Split(';');
                if(protocol!="1"||!fields.Contains("platform=1")||!fields.Contains("protocol=1")||
                    !fields.Contains(c.Capabilities.UseCRLF?"mode=tcp":"mode=usb"))
                    throw new InvalidDataException("Platform profile mismatch.");
                report["capabilities"]=caps;
                metrics=fields.Contains("metrics=1");
            }
            await Identity();
            if(metrics) report["firmware_metrics_before"]=await Query(c.Device.GetPerformanceMetricsAsync);
            c.Performance.Enabled=true;
            foreach(var plan in plans)
            {
                await Identity();
                async Task<double> Read()
                {
                    long start=Stopwatch.GetTimestamp();
                    byte[] data=await Query(t=>plan.Read(c,t));
                    double elapsed=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                    if(data.Length!=plan.Bytes || !Hash(data).Equals(plan.Hash,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Fixture hash mismatch in "+plan.Name);
                    return elapsed;
                }
                for(int i=0;i<3;i++) await Read();
                var times=new double[iterations];
                for(int i=0;i<iterations;i++) times[i]=await Read();
                await Identity();
                Array.Sort(times);
                double P(double q)=>times[(int)Math.Ceiling(times.Length*q)-1];
                double mean=times.Average();
                results.Add(new(plan.Name,plan.Bytes,iterations,P(.5),P(.95),P(.99),mean,
                    plan.Bytes/1048576d/Math.Max(mean/1e6,1e-9)));
            }
            c.Performance.Enabled=false;
            report["sdk_metrics"]=c.Performance.Snapshot();
            if(metrics) report["firmware_metrics_after"]=await Query(c.Device.GetPerformanceMetricsAsync);
            await Identity();
        }
        catch(Exception ex)
        {
            report["error"]=ex.GetType().Name+": "+ex.Message;
            exit=stop.IsCancellationRequested?130:4;
        }
        finally
        {
            try { client?.Dispose(); }
            catch(Exception ex) { report["disconnect_error"]=ex.GetType().Name; if(exit==0)exit=4; }
            Console.CancelKeyPress-=cancel;
        }
        report["exit_code"]=exit;
        report["all_cases_passed"]=exit==0 && results.Count==plans.Length;
        try
        {
            Directory.CreateDirectory(output!);
            string json=JsonSerializer.Serialize(report,Json);
            File.WriteAllText(Path.Combine(output!,"device-benchmark.json"),json);
            var csv=new StringBuilder("name,bytes,iterations,p50_us,p95_us,p99_us,mean_us,mib_per_second\n");
            foreach(var r in results) csv.AppendLine(FormattableString.Invariant($"{r.Name},{r.Bytes},{r.Iterations},{r.P50Us:F3},{r.P95Us:F3},{r.P99Us:F3},{r.MeanUs:F3},{r.MiBPerSecond:F3}"));
            File.WriteAllText(Path.Combine(output!,"device-benchmark.csv"),csv.ToString());
            Console.WriteLine(json);
            return exit;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex.Message); return 4; }
    }
}
