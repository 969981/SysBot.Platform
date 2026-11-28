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
            foreach (int size in new[] { 8, 16, 17, 32, 64, 344, 448, 1024, 4096, 65536 })
            {
                byte[] data = Pattern(size);
                byte[] hex = Encoding.ASCII.GetBytes(Convert.ToHexString(data) + "\n");
                byte[] usb = new byte[size + 4];
                BinaryPrimitives.WriteInt32LittleEndian(usb, size);
                data.CopyTo(usb, 4);
                rows.Add(Measure("tcp_hex_codec", data, iterations, () => TcpFrameCodec.DecodeHex(hex, size), stop.Token));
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
            }
            var offsets = new Dictionary<ulong, int> { [0x100] = 16, [0x200] = 16, [0x300] = 16, [0x400] = 16 };
            rows.Add(await Loopback("tcp_sdk_multi", Pattern(64), iterations,
                SwitchCommand.PeekMainMulti(offsets, true),
                (client, token) => client.Memory.ReadMultiAsync(SwitchOffsetType.Main, offsets, token), stop.Token));
            byte[] payload = Pattern(4096);
            byte[] expectedPoke = Encoding.ASCII.GetBytes("pokeMain 0x0000000000000100 0x" + Convert.ToHexString(payload) + "\r\n");
            rows.Add(Measure("command_encode_only", expectedPoke, iterations, () => SwitchCommand.PokeMain(0x100, payload), stop.Token));
#if !COMMON_LEGACY_BENCHMARK
            foreach (var tuning in new[] { ("tcp_nodelay", true, (int?)null), ("tcp_nodelay_256k", true, (int?)262144) })
                rows.Add(await Loopback(tuning.Item1, Pattern(4096), iterations,
                    SwitchCommand.PeekMain(0x100,4096,true),
                    (client, token)=>client.Memory.ReadMainAsync(0x100,4096,token),stop.Token,tuning.Item2,tuning.Item3));
#endif
            byte[] multiCommand = SwitchCommand.PeekMainMulti(offsets,true);
            rows.Add(Measure("multi_encode_only", multiCommand, iterations, () => SwitchCommand.PeekMainMulti(offsets,true), stop.Token));
            long[] jumps = [0x10, 0x20, 0x30];
            byte[] pointerCommand = SwitchCommand.PointerPeek(jumps,32,true);
            rows.Add(Measure("pointer_encode_only", pointerCommand, iterations, () => SwitchCommand.PointerPeek(jumps,32,true), stop.Token));
            rows.Add(await Loopback("tcp_sdk_pointer_read", Pattern(32), iterations,
                SwitchCommand.PointerPeek(jumps, 32, true),
                (client, token) => client.Pointer.ReadAsync(jumps, 32, token), stop.Token));
            foreach (int size in new[] { 5000, 8193 })
            {
                rows.Add(await LegacyChunkLoopback("tcp_legacy_chunk_default", size, 448, iterations, false, stop.Token));
#if !COMMON_LEGACY_BENCHMARK
                rows.Add(await LegacyChunkLoopback("tcp_legacy_chunk_optin", size, 4096, iterations, true, stop.Token));
#endif
            }
            foreach (int size in new[] { 344, 448, 65536 })
            {
                byte[] expected = Pattern(size);
                string command = FormattableString.Invariant($"peekMain 0x{0x100UL:X16} {size}");
                rows.Add(await UsbSdkLoopback("usb_sdk_read", expected, command, iterations,
                    (c,t) => c.Memory.ReadMainAsync(0x100,size,t), false, stop.Token));
#if !COMMON_LEGACY_BENCHMARK
                rows.Add(await UsbSdkLoopback("usb_sdk_read_optin", expected, command, iterations,
                    (c,t) => c.Memory.ReadMainAsync(0x100,size,t), true, stop.Token));
#endif
            }
            const string usbMulti = "peekMainMulti 0x0000000000000100 16 0x0000000000000200 16 0x0000000000000300 16 0x0000000000000400 16";
            const string usbPointer = "pointerPeek 32 16 32 48";
            rows.Add(await UsbSdkLoopback("usb_sdk_multi", Pattern(64), usbMulti, iterations,
                (c,t) => c.Memory.ReadMultiAsync(SwitchOffsetType.Main,offsets,t), false, stop.Token));
            rows.Add(await UsbSdkLoopback("usb_sdk_pointer", Pattern(32), usbPointer, iterations,
                (c,t) => c.Pointer.ReadAsync(jumps,32,t), false, stop.Token));
#if !COMMON_LEGACY_BENCHMARK
            rows.Add(await UsbSdkLoopback("usb_sdk_multi_optin", Pattern(64), usbMulti, iterations,
                (c,t) => c.Memory.ReadMultiAsync(SwitchOffsetType.Main,offsets,t), true, stop.Token));
            rows.Add(await UsbSdkLoopback("usb_sdk_pointer_optin", Pattern(32), usbPointer, iterations,
                (c,t) => c.Pointer.ReadAsync(jumps,32,t), true, stop.Token));
#endif
            string report = JsonSerializer.Serialize(new
            {
                schema = 1, utc = DateTimeOffset.UtcNow, environment = "offline_simulation",
                hardware_verified = false, read_only = true, warmup_iterations = 32,
                runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                sdk_build = typeof(SwitchClient).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion, results = rows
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
        for (int i = 0; i < 32; i++) Verify(read(), expected);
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
    // Exercise the public legacy chunk loop, not the typed one-request facade.
    // Zero configured pacing isolates transport/encoding cost; production defaults are untouched.
    private static async Task<Sample> LegacyChunkLoopback(string scenario, int size, int chunk, int iterations, bool optIn, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var bot = SwitchSocketAsync.CreateInstance(new SwitchConnectionConfig
        {
            IP = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, Protocol = SwitchProtocol.WiFi
        });
        bot.MaximumTransferSize = 448;
        bot.BaseDelay = 0;
        bot.DelayFactor = int.MaxValue;
        try
        {
#if !COMMON_LEGACY_BENCHMARK
            if (optIn) bot.ConfigureReadPerformance(BotbaseProfile.PlatformTcp1, chunk, true);
#endif
            bot.Connect();
            using var peer = await listener.AcceptTcpClientAsync(ct);
            peer.NoDelay = true;
            using var stream = peer.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
            byte[] expected = Pattern(size);
            var frames = new List<(string Command, byte[] Reply)>();
            for (int i = 0; i < size; i += chunk)
            {
                int length = Math.Min(chunk, size - i);
                frames.Add((FormattableString.Invariant($"peekMain 0x{0x100UL + (ulong)i:X16} {length}"),
                    Encoding.ASCII.GetBytes(Convert.ToHexString(expected.AsSpan(i, length)) + "\n")));
            }
            var server = Task.Run(async () =>
            {
                for (int i = 0; i < iterations + 32; i++)
                    foreach (var frame in frames)
                    {
                        if (await reader.ReadLineAsync(ct) != frame.Command)
                            throw new InvalidDataException("Unexpected legacy chunk address or size.");
                        await stream.WriteAsync(frame.Reply, ct);
                    }
            }, ct);
            try
            {
                for (int i = 0; i < 32; i++) Verify(await bot.ReadBytesMainAsync(0x100, size, ct), expected);
                var times = new double[iterations];
                for (int i = 0; i < iterations; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    byte[] data = await bot.ReadBytesMainAsync(0x100, size, ct);
                    times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                    Verify(data, expected);
                }
                await server;
                return Summarize(scenario, size, times, null);
            }
            finally
            {
                timeout.Cancel();
                try { await server; } catch when (ct.IsCancellationRequested) { }
            }
        }
        finally { bot.Disconnect(); listener.Stop(); }
    }

    // Complete SDK -> transport -> USB transaction -> fake endpoint -> response codec.
    // No real driver, device or writes. All commands and frame headers are independently checked.
    private sealed class BenchmarkUsbEndpoint(string expectedCommand, byte[] payload) : IUsbEndpointChannel
    {
        private readonly byte[] command = Encoding.ASCII.GetBytes(expectedCommand);
        private readonly byte[] frame = BuildFrame(payload);
        private int state, cursor;
        public bool IsOpen { get; private set; }
        public int Completed { get; private set; }
        private static byte[] BuildFrame(byte[] data)
        {
            byte[] result = new byte[data.Length+4];
            BinaryPrimitives.WriteInt32LittleEndian(result,data.Length);
            data.CopyTo(result,4);
            return result;
        }
        public void Open() { IsOpen=true; state=cursor=Completed=0; }
        public void Close() { IsOpen=false; state=cursor=0; }
        public int Write(byte[] buffer,int timeoutMs)
        {
            if(!IsOpen || timeoutMs<=0) throw new IOException("Mock USB closed or deadline exceeded.");
            if(state==0)
            {
                if(buffer.Length!=4 || BinaryPrimitives.ReadInt32LittleEndian(buffer)!=command.Length+2)
                    throw new InvalidDataException("Unexpected USB request header.");
                state=1;
            }
            else if(state==1)
            {
                if(!buffer.AsSpan().SequenceEqual(command)) throw new InvalidDataException("Unexpected USB command.");
                state=2; cursor=0;
            }
            else throw new InvalidDataException("Unconsumed USB response.");
            return buffer.Length;
        }
        public int Read(byte[] buffer,int offset,int count,int timeoutMs)
        {
            if(!IsOpen || state!=2 || timeoutMs<=0) throw new IOException("Unexpected USB read.");
            int n=Math.Min(Math.Min(count,512),frame.Length-cursor);
            if(n<=0) throw new IOException("Unexpected extra USB read.");
            frame.AsSpan(cursor,n).CopyTo(buffer.AsSpan(offset,n)); cursor+=n;
            if(cursor==frame.Length) { state=0; Completed++; }
            return n;
        }
    }
    private static async Task<Sample> UsbSdkLoopback(string scenario,byte[] expected,string command,int iterations,
        Func<SwitchClient,CancellationToken,Task<byte[]>> read,bool optIn,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var ct=deadline.Token;
        var endpoint=new BenchmarkUsbEndpoint(command,expected);
        var usb=new SwitchUSBAsync(1,endpoint);
#if !COMMON_LEGACY_BENCHMARK
        if(optIn) usb.ConfigureReadPerformance(BotbaseProfile.PlatformUsb1,skipReadDelay:true);
#endif
        using var client=new SwitchClient(new SwitchTransport(usb,BotbaseProfile.PlatformUsb1));
        client.Connect();
        for(int i=0;i<32;i++) Verify(await read(client,ct),expected);
        var times=new double[iterations];
        for(int i=0;i<iterations;i++)
        {
            ct.ThrowIfCancellationRequested();
            long start=Stopwatch.GetTimestamp();
            byte[] data=await read(client,ct);
            times[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            Verify(data,expected);
        }
        if(endpoint.Completed!=iterations+32) throw new InvalidDataException("USB transaction count mismatch.");
        return Summarize(scenario,expected.Length,times,null);
    }

    private static async Task<Sample> Loopback(string scenario, byte[] expected, int iterations, byte[] command,
        Func<SwitchClient, CancellationToken, Task<byte[]>> read, CancellationToken token, bool noDelay = false, int? socketBuffer = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var transport = new SwitchTransport(new SwitchConnectionConfig { Protocol = SwitchProtocol.WiFi, IP = "127.0.0.1", Port = port }, BotbaseProfile.PlatformTcp1);
#if !COMMON_LEGACY_BENCHMARK
            if(noDelay || socketBuffer.HasValue) transport.ConfigureTcpSocketPerformance(noDelay,socketBuffer,socketBuffer);
#endif
            using var client = new SwitchClient(transport);
            client.Connect();
            using var peer = await listener.AcceptTcpClientAsync(ct);
            peer.NoDelay = true;
            using var stream = peer.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
            string expectedCommand = Encoding.ASCII.GetString(command).TrimEnd('\r', '\n');
            byte[] frame = Encoding.ASCII.GetBytes(Convert.ToHexString(expected) + "\n");
            var server = Task.Run(async () =>
            {
                for (int i = 0; i < iterations + 32; i++)
                {
                    string? received = await reader.ReadLineAsync(ct);
                    if (received != expectedCommand) throw new InvalidDataException("Unexpected simulator command: " + received);
                    await stream.WriteAsync(frame.AsMemory(), ct);
                }
            }, ct);
            try
            {
                for (int i = 0; i < 32; i++) Verify(await read(client, ct), expected);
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
}
