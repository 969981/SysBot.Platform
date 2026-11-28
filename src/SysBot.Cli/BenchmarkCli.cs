using SysBot.Base.Protocol;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SysBot.Base;

internal static class BenchmarkCli
{
    private const int Warmup=20;
    private sealed record Sample(string Scenario, int Bytes, int Iterations, double P50Us,
        double P95Us, double P99Us, double MeanUs, [property: System.Text.Json.Serialization.JsonPropertyName("mib_per_second")] double MiBPerSecond, long? AllocatedBytes);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    internal static async Task<int> RunAsync(string[] args)
    {
        int iterations = 30;
        string? output = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (args.Length == 1 && args[0] == "--help")
        {
            Console.WriteLine("sysbot benchmark [--iterations 1..1000] [--output DIR]\nOffline codec and loopback SDK benchmark; no device connection or writes.");
            return 0;
        }
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (!seen.Add(key) || i + 1 >= args.Length) return 2;
            string value = args[++i];
            if (key == "--iterations" && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 1000)
                iterations = n;
            else if (key == "--output" && !string.IsNullOrWhiteSpace(value) && !value.StartsWith("--", StringComparison.Ordinal))
                output = value;
            else return 2;
        }
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            var rows = new List<Sample>();
            foreach (int size in new[] { 8, 32, 1024, 4096, 65536, 1048576, 2097152 })
            {
                byte[] data = Pattern(size);
                byte[] hex = Encoding.ASCII.GetBytes(Convert.ToHexString(data) + "\n");
                byte[] usb = new byte[size + 4];
                BinaryPrimitives.WriteInt32LittleEndian(usb, size);
                data.CopyTo(usb, 4);
                rows.Add(Measure("tcp_hex_scalar_reference", data, iterations, () => ScalarHex(hex,size), stop.Token));
                rows.Add(Measure("tcp_hex_codec", data, iterations, () => TcpFrameCodec.DecodeHex(hex, size), stop.Token));
                byte[] destination=new byte[size];
                rows.Add(Measure("tcp_hex_into",data,iterations,()=>{TcpFrameCodec.DecodeHexInto(hex,destination);return destination;},stop.Token));
                rows.Add(Measure("usb_frame_codec", data, iterations, () =>
                {
                    int cursor = 0;
                    return UsbFrameCodec.ReadFrame((buffer, offset, count, _) =>
                    {
                        int length = Math.Min(Math.Min(count, 512), usb.Length - cursor);
                        usb.AsSpan(cursor, length).CopyTo(buffer.AsSpan(offset, length));
                        cursor += length;
                        return length;
                    }, maxBytes: size, token: stop.Token);
                }, stop.Token));
                rows.Add(await Loopback("tcp_sdk_read", data, iterations,
                    SwitchCommand.PeekMain(0x100, size, true),
                    (client, token) => client.Memory.ReadMainAsync(0x100, size, token), stop.Token));
                rows.Add(await BinaryLoopback(data,iterations,stop.Token));
                rows.Add(await BinaryUsb(data,iterations,stop.Token));
            }
            var offsets = new Dictionary<ulong, int> { [0x100] = 16, [0x200] = 16, [0x300] = 16, [0x400] = 16 };
            rows.Add(await Loopback("tcp_sdk_multi", Pattern(64), iterations,
                SwitchCommand.PeekMainMulti(offsets, true),
                (client, token) => client.Memory.ReadMultiAsync(SwitchOffsetType.Main, offsets, token), stop.Token));
            long[] jumps = [0x10, 0x20, 0x30];
            rows.Add(await Loopback("tcp_sdk_pointer_read", Pattern(32), iterations,
                SwitchCommand.PointerPeek(jumps, 32, true),
                (client, token) => client.Pointer.ReadAsync(jumps, 32, token), stop.Token));
            var comparisons=rows.Where(r=>r.Scenario=="tcp_hex_codec").Select(r=>new { bytes=r.Bytes, scalar_mean_us=rows.Single(x=>x.Scenario=="tcp_hex_scalar_reference"&&x.Bytes==r.Bytes).MeanUs, optimized_mean_us=r.MeanUs, speedup=rows.Single(x=>x.Scenario=="tcp_hex_scalar_reference"&&x.Bytes==r.Bytes).MeanUs/Math.Max(r.MeanUs,0.001) }).ToArray();
            string report = JsonSerializer.Serialize(new
            {
                schema = 1, utc = DateTimeOffset.UtcNow, environment = "offline_simulation",
                hardware_verified = false, read_only = true, warmup_iterations = Warmup,
                runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                processor_count = Environment.ProcessorCount,
                vector128 = System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated,
                vector256 = System.Runtime.Intrinsics.Vector256.IsHardwareAccelerated,
                sdk_build = typeof(SwitchClient).Assembly.GetName().Version?.ToString(), results = rows, hex_ab = comparisons
            }, Json);
            if (output is not null)
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "benchmark.json"), report);
                var csv = new StringBuilder("scenario,bytes,iterations,p50_us,p95_us,p99_us,mean_us,mib_per_second,allocated_bytes\n");
                var md = new StringBuilder("# Offline benchmark\n\nNot hardware verified. No device connection or writes.\n\n| Scenario | Bytes | Iterations | P50 us | P95 us | P99 us | MiB/s |\n|---|---:|---:|---:|---:|---:|---:|\n");
                foreach (var r in rows)
                {
                    csv.AppendLine(FormattableString.Invariant($"{r.Scenario},{r.Bytes},{r.Iterations},{r.P50Us:F3},{r.P95Us:F3},{r.P99Us:F3},{r.MeanUs:F3},{r.MiBPerSecond:F3},{r.AllocatedBytes}"));
                    md.AppendLine(FormattableString.Invariant($"| {r.Scenario} | {r.Bytes} | {r.Iterations} | {r.P50Us:F3} | {r.P95Us:F3} | {r.P99Us:F3} | {r.MiBPerSecond:F3} |"));
                }
                File.WriteAllText(Path.Combine(output, "benchmark.csv"), csv.ToString());
                File.WriteAllText(Path.Combine(output, "benchmark.md"), md.ToString());
            }
            Console.WriteLine(report);
            return 0;
        }
        catch (OperationCanceledException) { return 130; }
        catch (Exception ex) { Console.Error.WriteLine(ex.ToString()); return 4; }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static byte[] Pattern(int size) => Enumerable.Range(0, size).Select(i => (byte)(i * 31 + 7)).ToArray();
    private static void Verify(byte[] actual, byte[] expected)
    {
        if (!actual.AsSpan().SequenceEqual(expected)) throw new InvalidDataException("Benchmark data mismatch.");
    }
    private static Sample Summarize(string scenario, int bytes, double[] times, long? allocated)
    {
        Array.Sort(times);
        double Percentile(double p) => times[Math.Max(0, (int)Math.Ceiling(times.Length * p) - 1)];
        double mean = times.Average();
        return new(scenario, bytes, times.Length, Percentile(.50), Percentile(.95), Percentile(.99),
            mean, bytes / 1048576d / Math.Max(mean / 1e6, 1e-9), allocated);
    }
    private static Sample Measure(string scenario, byte[] expected, int iterations, Func<byte[]> read, CancellationToken token)
    {
        for (int i = 0; i < Warmup; i++) Verify(read(), expected);
        var times = new double[iterations];
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            token.ThrowIfCancellationRequested();
            long start = Stopwatch.GetTimestamp();
            byte[] actual = read();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            Verify(actual, expected);
        }
        return Summarize(scenario, expected.Length, times, GC.GetAllocatedBytesForCurrentThread() - before);
    }
    private static async Task<Sample> Loopback(string scenario, byte[] expected, int iterations, byte[] command,
        Func<SwitchClient, CancellationToken, Task<byte[]>> read, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = new SwitchClient(new SwitchConnectionConfig { Protocol = SwitchProtocol.WiFi, IP = "127.0.0.1", Port = port }, BotbaseProfile.PlatformTcp1);
            client.Connect();
            using var peer = await listener.AcceptTcpClientAsync(ct);
            peer.NoDelay = true;
            using var stream = peer.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
            string expectedCommand = Encoding.ASCII.GetString(command).TrimEnd('\r', '\n');
            byte[] frame = Encoding.ASCII.GetBytes(Convert.ToHexString(expected) + "\n");
            var server = Task.Run(async () =>
            {
                for (int i = 0; i < iterations + Warmup; i++)
                {
                    string? received = await reader.ReadLineAsync(ct);
                    if (received != expectedCommand) throw new InvalidDataException("Unexpected simulator command: " + received);
                    await stream.WriteAsync(frame.AsMemory(), ct);
                }
            }, ct);
            try
            {
                for (int i = 0; i < Warmup; i++) Verify(await read(client, ct), expected);
                var times = new double[iterations];
                for (int i = 0; i < iterations; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    byte[] data = await read(client, ct);
                    times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                    Verify(data, expected);
                }
                await server;
                return Summarize(scenario, expected.Length, times, null);
            }
            finally
            {
                timeout.Cancel();
                try { await server; } catch when (ct.IsCancellationRequested) { }
            }
        }
        finally { listener.Stop(); }
    }

    // Exact previous scalar algorithm for same-run A/B measurement.
    private static byte[] ScalarHex(ReadOnlySpan<byte> frame,int size)
    {
        if(frame.Length!=checked(size*2+1)||frame[^1]!=(byte)'\n')throw new InvalidDataException();
        var data=new byte[size];
        static int Nibble(byte ch)
        {
            if(ch>='0'&&ch<='9')return ch-'0';
            if(ch>='a'&&ch<='f')return ch-'a'+10;
            if(ch>='A'&&ch<='F')return ch-'A'+10;
            throw new InvalidDataException();
        }
        for(int i=0;i<size;i++)data[i]=(byte)((Nibble(frame[2*i])<<4)|Nibble(frame[2*i+1]));
        return data;
    }
    private static (Sbp2Header,byte[]) BinaryReply(Sbp2Header req,byte[] body,byte[] data)
    {
        if(req.Command==(ushort)Sbp2Command.Hello)
        {
            if(req.RequestId!=1||req.SessionEpoch!=0||body.Length!=8)throw new InvalidDataException("Unexpected Hello.");
            byte[] selected=new byte[16];
            BinaryPrimitives.WriteUInt32LittleEndian(selected,(uint)Sbp2Capability.ReadMemory);
            BinaryPrimitives.WriteUInt32LittleEndian(selected.AsSpan(4),Sbp2FrameCodec.MaxPayload);
            return (req with {Flags=1,SessionEpoch=42,PayloadLength=16},selected);
        }
        if(req.SessionEpoch!=42||req.Command!=(ushort)Sbp2Command.ReadMain||
           !Sbp2PayloadCodec.TryReadSize(Sbp2Command.ReadMain,body,Sbp2FrameCodec.MaxPayload,out uint size,out _)||
           size!=data.Length||BinaryPrimitives.ReadUInt64LittleEndian(body)!=0x100)
            throw new InvalidDataException("Unexpected binary benchmark request.");
        return (req with{Flags=1,PayloadLength=(uint)data.Length},data);
    }
    private static async Task<Sample> BinaryLoopback(byte[] data,int iterations,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));var ct=timeout.Token;
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var server=Task.Run(async()=>
        {
            using var peer=await listener.AcceptTcpClientAsync(ct);peer.NoDelay=true;
            using var stream=peer.GetStream();
            byte[] header=new byte[32];
            for(int i=0;i<iterations+Warmup+1;i++){
                await stream.ReadExactlyAsync(header,ct);
                var req=Sbp2FrameCodec.Decode(header);
                if(req.RequestId!=i+1||req.PayloadLength>12)throw new InvalidDataException("Unexpected binary benchmark frame.");
                byte[] body=new byte[(int)req.PayloadLength];await stream.ReadExactlyAsync(body,ct);
                var (reply,result)=BinaryReply(req,body,data);
                if(!Sbp2FrameCodec.TryEncode(reply,header))throw new InvalidDataException();
                await stream.WriteAsync(header,ct);await stream.WriteAsync(result,ct);
            }
        },ct);
        try{
            using var client=new SwitchClient(new SwitchConnectionConfig{Protocol=SwitchProtocol.WiFi,IP="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port},BotbaseProfile.PlatformTcp2);
            client.Connect();
            var sample=await MeasureBinary("sbp2_tcp_sdk_read",client,data,iterations,ct);
            await server;return sample;
        }
        finally{timeout.Cancel();try{await server;}catch when(ct.IsCancellationRequested){}}
    }
    private static async Task<Sample> BinaryUsb(byte[] data,int iterations,CancellationToken token)
    {
        using var client=new SwitchClient(new Sbp2SwitchTransport(new SyntheticUsb(data)));
        client.Connect();
        return await MeasureBinary("sbp2_usb_sdk_read",client,data,iterations,token);
    }
    private static async Task<Sample> MeasureBinary(string scenario,SwitchClient client,byte[] data,int iterations,CancellationToken token)
    {
        for(int i=0;i<Warmup;i++)Verify(await client.Memory.ReadMainAsync(0x100,data.Length,token),data);
        var times=new double[iterations];
        for(int i=0;i<iterations;i++){
            long start=Stopwatch.GetTimestamp();
            var actual=await client.Memory.ReadMainAsync(0x100,data.Length,token);
            times[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;Verify(actual,data);
        }
        return Summarize(scenario,data.Length,times,null);
    }
    private sealed class SyntheticUsb(byte[] data):IUsbEndpointChannel
    {
        private Sbp2Header? pending;
        private readonly byte[] reply=new byte[32];
        private byte[] result=Array.Empty<byte>();
        private int position;
        public bool IsOpen{get;private set;}
        public void Open(){IsOpen=true;pending=null;position=32;result=Array.Empty<byte>();}
        public void Close(){IsOpen=false;pending=null;result=Array.Empty<byte>();}
        public int Write(byte[] buffer,int timeoutMs)
        {
            if(!IsOpen)throw new IOException();
            if(pending is null){
                if(position!=32+result.Length)throw new InvalidDataException();
                pending=Sbp2FrameCodec.Decode(buffer);
                if(pending.Value.PayloadLength==0)throw new InvalidDataException();
            }else{
                if(pending.Value.PayloadLength!=buffer.Length)throw new InvalidDataException();
                var (h,b)=BinaryReply(pending.Value,buffer,data);
                if(!Sbp2FrameCodec.TryEncode(h,reply))throw new InvalidDataException();
                result=b;position=0;pending=null;
            }
            return buffer.Length;
        }
        public int Read(byte[] buffer,int offset,int count,int timeoutMs)
        {
            if(!IsOpen||pending.HasValue)throw new IOException();
            byte[] source=position<32?reply:result;int at=position<32?position:position-32;
            int n=Math.Min(Math.Min(count,16*1024),source.Length-at);
            source.AsSpan(at,n).CopyTo(buffer.AsSpan(offset,n));position+=n;return n;
        }
    }
}
