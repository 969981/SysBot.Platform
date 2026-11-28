using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace SysBot.Base;

public sealed record SdkPerformanceSnapshot(long Operations, long Failures, long ResponseBytes, double TotalMilliseconds,
    int SampleCount, double P50Milliseconds, double P95Milliseconds, double P99Milliseconds);

/// <summary>Opt-in per-client facade metrics; includes transport queue and protocol time.
/// Send success means transmission only, not a device ACK. Last 1024 latencies, no payload retention.</summary>
public sealed class PerformanceMetrics
{
    private readonly object gate = new();
    private double[]? samples;
    private const int SampleCapacity = 1024;
    private volatile bool enabled;
    private long operations, failures, bytes;
    private int cursor, count;
    private double total;
    public bool Enabled { get => enabled; set => enabled = value; }
    private void Record(long start, int size, bool failure)
    {
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        lock (gate)
        {
            operations++;
            if (failure) failures++;
            bytes += size;
            total += ms;
            var ring = samples ??= new double[SampleCapacity];
            ring[cursor] = ms;
            cursor = (cursor + 1) % ring.Length;
            count = Math.Min(count + 1, ring.Length);
        }
    }
    internal Task<byte[]> ObserveAsync(Func<Task<byte[]>> action) => enabled ? ObserveCoreAsync(action) : action();
    private async Task<byte[]> ObserveCoreAsync(Func<Task<byte[]>> action)
    {
        long start = Stopwatch.GetTimestamp();
        try { var result = await action().ConfigureAwait(false); Record(start,result.Length,false); return result; }
        catch { Record(start,0,true); throw; }
    }
    internal Task ObserveSendAsync(Func<Task> action) => enabled ? ObserveSendCoreAsync(action) : action();
    private async Task ObserveSendCoreAsync(Func<Task> action)
    {
        long start = Stopwatch.GetTimestamp();
        try { await action().ConfigureAwait(false); Record(start,0,false); }
        catch { Record(start,0,true); throw; }
    }
    public SdkPerformanceSnapshot Snapshot()
    {
        lock (gate)
        {
            var copy = samples is null ? Array.Empty<double>() : samples.AsSpan(0,count).ToArray();
            Array.Sort(copy);
            double P(double q) => count == 0 ? 0 : copy[(int)Math.Ceiling(count*q)-1];
            return new(operations,failures,bytes,total,count,P(.50),P(.95),P(.99));
        }
    }
}

