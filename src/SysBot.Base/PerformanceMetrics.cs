using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace SysBot.Base;

public sealed record SdkPerformanceSnapshot(long Operations, long Failures, long ResponseBytes, double TotalMilliseconds,
    int SampleCount, double P50Milliseconds, double P95Milliseconds, double P99Milliseconds);

/// <summary>Opt-in per-client facade metrics; includes transport queue and protocol time.
/// Send success means transmission only, not a device ACK. Last 1024 latencies, no payload retention.</summary>
public sealed class PerformanceMetrics
{
    private readonly object gate = new();
    private readonly double[] samples = new double[1024];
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
            samples[cursor] = ms;
            cursor = (cursor + 1) % samples.Length;
            count = Math.Min(count + 1, samples.Length);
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
            var copy = samples.AsSpan(0,count).ToArray();
            Array.Sort(copy);
            double P(double q) => count == 0 ? 0 : copy[(int)Math.Ceiling(count*q)-1];
            return new(operations,failures,bytes,total,count,P(.50),P(.95),P(.99));
        }
    }
}

public readonly record struct FirmwareStageMetrics(ulong Count, ulong Nanoseconds);
public sealed record FirmwarePerformanceSnapshot(FirmwareStageMetrics Dispatch, FirmwareStageMetrics Attach,
    FirmwareStageMetrics Detach, FirmwareStageMetrics Read, FirmwareStageMetrics Pointer,
    FirmwareStageMetrics Encode, FirmwareStageMetrics Sink, ulong FailureEvents)
{
    public static FirmwarePerformanceSnapshot Parse(string text)
    {
        if (text.Length != 242 || !text.StartsWith("M1", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid firmware metrics schema.");
        ulong Value(int index)
        {
            if (!ulong.TryParse(text.AsSpan(2+index*16,16),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var value))
                throw new InvalidDataException("Invalid firmware metric.");
            return value;
        }
        FirmwareStageMetrics Stage(int i) => new(Value(i*2),Value(i*2+1));
        return new(Stage(0),Stage(1),Stage(2),Stage(3),Stage(4),Stage(5),Stage(6),Value(14));
    }
}
