using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SysBot.Base;

// The same source is compiled separately against the exact old and candidate DLLs.
// Only a private loopback simulator is used, never an external console.
if (args.Length != 2 && args.Length != 3) return 2;
bool profilesOnly = args.Length == 3 && args[2] == "profiles";
if (args.Length == 3 && !profilesOnly) return 2;
var output = args[0];
var expectedHash = args[1];
var sdkPath = typeof(SwitchSocketAsync).Assembly.Location;
var sdkHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sdkPath)));
Console.WriteLine($"SDK path={sdkPath}; actual SHA256={sdkHash}; expected SHA256={JsonSerializer.Serialize(expectedHash)}");
if (expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit) ||
    !sdkHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Incorrect SDK binary or malformed expected SHA256; refusing to measure.");
const int islandBytes = 7 * 6 * 32 * 32 * 8; // original item layer, NOT terrain or acre parameters
const uint start = 0x1000; // synthetic address, not an ACNH game address
const int mapChunk = 4096;
var results = new List<object>();
var data = new byte[islandBytes];
new Random(421337).NextBytes(data); // deterministic non-repeating fixture

async Task Measure(string name, int bytes, int iterations, Func<SwitchSocketAsync, CancellationToken, Task> action, int expectedReads, int expectedWrites, int expectedFreezes,
    Action<SwitchSocketAsync>? configure = null, int expectedReadChunk = mapChunk)
{
    var times = new List<double>();
    var observed = new List<object>();
    string? error = null;
    for (int run = -1; run < iterations; run++)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = deadline.Token;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var memory = expectedWrites > 0 ? data.Select(b => (byte)~b).ToArray() : (byte[])data.Clone();
        var reads = 0;
        int readBytes = 0;
        var writes = 0;
        var writtenBytes = 0;
        var freezes = 0;
        var frozenBytes = 0;
        var server = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(token);
            peer.NoDelay = true;
            using var stream = peer.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen:true);
            while (true)
            {
                var line = await reader.ReadLineAsync(token);
                if (line is null) break;
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 3) throw new InvalidDataException("Unexpected command shape: " + parts[0]);
                uint address = uint.Parse(parts[1].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (address < start || address >= start + islandBytes) throw new InvalidDataException("Invalid simulator address");
                int offset = checked((int)(address - start));
                switch (parts[0])
                {
                    case "peek":
                        int count = parts[2].StartsWith("0x") ? int.Parse(parts[2].AsSpan(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture) : int.Parse(parts[2],CultureInfo.InvariantCulture);
                        if (count <= 0 || count > memory.Length - offset) throw new InvalidDataException("Invalid peek length");
                        if (offset != readBytes || count != Math.Min(expectedReadChunk, bytes - readBytes))
                        {
                            // The Freeze barrier always reads exactly eight bytes.
                            if (!(expectedFreezes > 0 && reads == 0 && offset == 0 && count == 8))
                                throw new InvalidDataException("Read coverage/order/chunk mismatch");
                        }
                        reads++;
                        readBytes += count;
                        var response = Encoding.ASCII.GetBytes(Convert.ToHexString(memory.AsSpan(offset,count)) + "\n");
                        await stream.WriteAsync(response,token);
                        break;
                    case "poke":
                    case "freeze":
                        var payload = Convert.FromHexString(parts[2].AsSpan(2));
                        if (payload.Length == 0 || payload.Length > memory.Length - offset) throw new InvalidDataException("Invalid payload");
                        if (!payload.AsSpan().SequenceEqual(data.AsSpan(offset,payload.Length))) throw new InvalidDataException("Incorrect write or freeze payload");
                        if (parts[0] == "poke")
                        {
                            if (offset != writtenBytes || payload.Length != mapChunk)
                                throw new InvalidDataException("Write coverage/order mismatch");
                            payload.CopyTo(memory,offset);
                            writtenBytes += payload.Length;
                            writes++;
                        }
                        else
                        {
                            if (offset != frozenBytes || payload.Length != islandBytes / 64)
                                throw new InvalidDataException("Freeze coverage or chunk size mismatch");
                            frozenBytes += payload.Length;
                            freezes++;
                        }
                        break;
                    default: throw new InvalidDataException("Unexpected simulator command: " + parts[0]);
                }
            }
        }, token);
        var sdk = new SwitchSocketAsync(new SwitchConnectionConfig { IP = "127.0.0.1", Port = port, Protocol = SwitchProtocol.WiFi });
        sdk.MaximumTransferSize = mapChunk;
        try
        {
            configure?.Invoke(sdk);
            sdk.Connect();
            var before = Stopwatch.GetTimestamp();
            await action(sdk, token);
            double us = Stopwatch.GetElapsedTime(before).TotalMicroseconds;
            sdk.Disconnect();
            await server.WaitAsync(token);
            if (reads != expectedReads || writes != expectedWrites || freezes != expectedFreezes ||
                (expectedFreezes > 0 && frozenBytes != islandBytes) ||
                (expectedWrites > 0 && (writtenBytes != islandBytes || !memory.AsSpan().SequenceEqual(data))))
                throw new InvalidDataException($"Unexpected command counts: {reads}/{writes}/{freezes}, frozen bytes={frozenBytes}");
            if (run >= 0)
            {
                times.Add(us);
                observed.Add(new { reads, readBytes, writes, writtenBytes, freezes, frozenBytes });
            }
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
            Console.WriteLine($"{name}: {error}");
            break;
        }
        finally
        {
            deadline.Cancel();
            listener.Stop();
            try { sdk.Disconnect(); } catch { }
            try { await server; } catch { }
        }
    }
    var sorted = times.Order().ToArray();
    double? P(double q) => sorted.Length == 0 ? null : sorted[Math.Clamp((int)Math.Ceiling(sorted.Length*q)-1,0,sorted.Length-1)];
    results.Add(new { scenario=name, bytes, requested_samples=iterations, completed_samples=times.Count, status=error is null ? "pass" : "failed", error, p50_us=P(.5), p95_us=P(.95), p99_us=P(.99), samples_us=times, observed });
    Console.WriteLine($"{name}: {times.Count}/{iterations}, p95={P(.95)} us");
}
async Task VerifyRead(SwitchSocketAsync sdk, int length, CancellationToken token)
{
    var actual = await sdk.ReadBytesAsync(start,length,token);
    if (!actual.AsSpan().SequenceEqual(data.AsSpan(0,length))) throw new InvalidDataException("Readback mismatch");
}
if (profilesOnly)
{
#if BENCHMARK_CANDIDATE_PROFILES
    // Explicitly opt in ONLY on the loopback simulator. Default SDK config is untouched.
    // Repeat baseline at end to reveal run-order drift; compare actual coverage and counts.
    await Measure("default_4k_first",islandBytes,5,(s,t)=>VerifyRead(s,islandBytes,t),84,0,0);
    foreach (int kib in new[] {4,16,32,64})
    foreach (bool skip in new[] {false,true})
    {
        int chunk = kib * 1024;
        await Measure($"read_{kib}k_{(skip ? "skip_delay" : "paced")}",islandBytes,5,
            (s,t)=>VerifyRead(s,islandBytes,t),(islandBytes+chunk-1)/chunk,0,0,
            s=>s.ConfigureReadPerformance(BotbaseProfile.PlatformTcp1,chunk,skip),chunk);
    }
    await Measure("default_4k_last",islandBytes,5,(s,t)=>VerifyRead(s,islandBytes,t),84,0,0);

    byte[] EncodeLegacy(int i)
    {
        int chunk = islandBytes / 64;
        return Encoding.ASCII.GetBytes($"freeze 0x{start+(uint)(i*chunk):X8} 0x{string.Concat(data.AsSpan(i*chunk,chunk).ToArray().Select(z=>$"{z:X2}"))}\r\n");
    }
    byte[] EncodeFast(int i)
    {
        int chunk = islandBytes / 64;
        return Encoding.ASCII.GetBytes($"freeze 0x{start+(uint)(i*chunk):X8} 0x{Convert.ToHexString(data.AsSpan(i*chunk,chunk))}\r\n");
    }
    for (int i=0;i<64;i++)
        if (!EncodeLegacy(i).AsSpan().SequenceEqual(EncodeFast(i)))
            throw new InvalidDataException("Freeze encoders differ on wire bytes");
    int expectedEncodedBytes = Enumerable.Range(0,64).Sum(i=>EncodeFast(i).Length);
    // CPU-only encoding benchmarks on the same thread: ABBA, warm-up and allocation counts.
    var encoding = new List<object>();
    foreach (var name in new[]{"legacy","fast","fast","legacy"})
    {
        Func<int,byte[]> encoder = name == "legacy" ? EncodeLegacy : EncodeFast;
        for (int i=0;i<64;i++) _ = encoder(i);
        var times = new List<double>(50);
        var allocations = new List<long>(50);
        for (int j=0;j<50;j++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long begin = Stopwatch.GetTimestamp();
            int total = 0;
            for(int i=0;i<64;i++) total += encoder(i).Length;
            times.Add(Stopwatch.GetElapsedTime(begin).TotalMicroseconds);
            allocations.Add(GC.GetAllocatedBytesForCurrentThread()-allocated);
            if (total != expectedEncodedBytes) throw new InvalidDataException("Encoder length mismatch");
        }
        encoding.Add(new { name, samples_us=times, allocated_bytes=allocations, p95_us=times.Order().ElementAt(47) });
    }
    foreach(var name in new[]{"legacy","fast","fast","legacy"})
    {
        Func<int,byte[]> encoder = name == "legacy" ? EncodeLegacy : EncodeFast;
        await Measure($"freeze_inline_{name}_{results.Count}",islandBytes,20,async(s,t)=>
        {
            for(int i=0;i<64;i++) await s.SendRaw(encoder(i),t);
            await VerifyRead(s,8,t);
        },1,0,64);
    }
    File.WriteAllText(output,JsonSerializer.Serialize(new { schema=1, environment="offline_loopback", hardware_verified=false,
        sdk_sha256=sdkHash, sdk_path=sdkPath, island_bytes=islandBytes, map_chunk=mapChunk, results, encoding },
        new JsonSerializerOptions{WriteIndented=true}));
    return 0;
#else
    throw new InvalidOperationException("Profile mode requires the candidate SDK build");
#endif
}
await Measure("tcp_read_8",8,20,(s,t)=>VerifyRead(s,8,t),1,0,0);
await Measure("tcp_read_4096",4096,20,(s,t)=>VerifyRead(s,4096,t),1,0,0);
await Measure("island_item_layer_read",islandBytes,5,(s,t)=>VerifyRead(s,islandBytes,t),islandBytes/mapChunk,0,0);
await Measure("island_item_layer_write_and_barrier",islandBytes,5,async (s,t)=>
{
    // No ACK on poke. Readback of the entire layer confirms simulator order and payload.
    for (int i=0;i<islandBytes;i+=mapChunk)
        await s.WriteBytesAsync(data.AsSpan(i,mapChunk).ToArray(),start+(uint)i,t);
    await VerifyRead(s,islandBytes,t);
},islandBytes/mapChunk,islandBytes/mapChunk,0);
await Measure("freeze_64_and_barrier",islandBytes,20,async (s,t)=>
{
    int chunk = islandBytes/64;
    for (int i=0;i<64;i++)
    {
        // Identical original ACNHOrders construction and SendRaw path in both SDKs.
        var piece = data.AsSpan(i*chunk,chunk).ToArray();
        var command = Encoding.ASCII.GetBytes($"freeze 0x{start+(uint)(i*chunk):X8} 0x{string.Concat(piece.Select(z=>$"{z:X2}"))}\r\n");
        await s.SendRaw(command,t);
    }
    await VerifyRead(s,8,t);
},1,0,64);
// Same exact commands, pre-encoded outside the measured interval, to isolate send/barrier cost.
var preEncoded = Enumerable.Range(0,64).Select(i =>
{
    int chunk = islandBytes / 64;
    return Encoding.ASCII.GetBytes($"freeze 0x{start+(uint)(i*chunk):X8} 0x{Convert.ToHexString(data.AsSpan(i*chunk,chunk))}\r\n");
}).ToArray();
await Measure("freeze_64_preencoded_and_barrier",islandBytes,20,async (s,t)=>
{
    foreach (var command in preEncoded)
        await s.SendRaw(command,t);
    await VerifyRead(s,8,t);
},1,0,64);
File.WriteAllText(output,JsonSerializer.Serialize(new { schema=2, environment="offline_loopback", hardware_verified=false, sdk_sha256=sdkHash, sdk_path=sdkPath, island_bytes=islandBytes, map_chunk=mapChunk, results },new JsonSerializerOptions{WriteIndented=true}));
return results.Count == 6 ? 0 : 1;
