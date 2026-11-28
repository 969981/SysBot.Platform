using SysBot.Base;
using SysBot.Base.Protocol;
using SysBot.Platform.Imaging;

namespace SysBot.ACNH.Adapter;

public readonly record struct PixelRegion(int X,int Y,int Width,int Height);
public readonly record struct RgbFrame(int Width,int Height,ReadOnlyMemory<byte> Pixels);
public readonly record struct RegionMatch(int MatchingPixels,int TotalPixels)
{
    public double Fraction => (double)MatchingPixels/TotalPixels;
}
/// <summary>Application-supplied decoder; must decode the actual JPEG to tightly packed RGB24.
/// No synthetic fallback or assumed image dimensions.</summary>
public interface IJpegDecoder
{
    RgbFrame Decode(ReadOnlyMemory<byte> jpeg);
}
public static class RegionMatcher
{
    public static RegionMatch Compare(RgbFrame actual,RgbFrame expected,PixelRegion region,int channelTolerance)
    {
        var result=RegionAnalysis.ComparePixels(new(actual.Width,actual.Height,actual.Pixels),
            new(expected.Width,expected.Height,expected.Pixels),new(region.X,region.Y,region.Width,region.Height),channelTolerance);
        return new(result.MatchingPixels,result.TotalPixels);
    }
}
/// <summary>Composition adapter for new ACNH applications, not an ABI shim for the historical fork.
/// Caller owns SwitchClient and explicit profile/mutation settings.</summary>
public sealed class AcnhDeviceAdapter(SwitchClient client,IJpegDecoder decoder)
{
    private readonly SwitchClient client=client??throw new ArgumentNullException(nameof(client));
    private readonly IJpegDecoder decoder=decoder??throw new ArgumentNullException(nameof(decoder));
    private readonly SemaphoreSlim controllerGate=new(1,1);
    public async Task<RegionMatch> CompareScreenJpegAsync(ReadOnlyMemory<byte> referenceJpeg,PixelRegion region,int tolerance,CancellationToken token=default)
    {
        // Decode the caller's actual reference before capturing a device frame.
        ValidateJpeg(referenceJpeg.Span);
        token.ThrowIfCancellationRequested();
        var reference=decoder.Decode(referenceJpeg);
        return await CompareScreenAsync(reference,region,tolerance,token).ConfigureAwait(false);
    }
    private static void ValidateJpeg(ReadOnlySpan<byte> data)
    {
        if(data.Length<4||data.Length>Sbp2ScreenshotCodec.MaxJpegBytes||data[0]!=255||data[1]!=216||data[^2]!=255||data[^1]!=217)
            throw new InvalidDataException("Invalid or oversized reference JPEG envelope.");
    }
    public SceneStateReader CreateSceneStateReader(IEnumerable<long> coordinateJumps,long fieldOffset=0x20,
        int maxAttempts=3,TimeSpan? pollDelay=null,TimeSpan? deadline=null)
        =>new(client,coordinateJumps,fieldOffset,maxAttempts,pollDelay,deadline);
    public AirportTransitionMonitor CreateAirportTransitionMonitor(SceneStateReader reader,
        Func<CancellationToken,Task<bool?>> readLoadingScreen,
        Func<AirportDirection,CancellationToken,Task<DestinationEvidence>> verifyDestination,
        int stableRequired=2,int maxObservations=30,TimeSpan? interval=null,TimeSpan? timeout=null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new(reader.ReadAsync,readLoadingScreen,verifyDestination,stableRequired,maxObservations,interval,timeout);
    }
    public Task<byte[]> ReadMainAsync(ulong offset,int size,CancellationToken token=default)=>client.Memory.ReadMainAsync(offset,size,token);
    public async Task<bool> MatchScreenColorsAsync(IReadOnlyList<ColorRegionRule> rules,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if(rules.Count is <1 or >64)throw new ArgumentException("Expected 1..64 regions.");
        var snapshot=rules.ToArray();
        if(snapshot.Any(r=>r.Tolerance is <0 or >255))throw new ArgumentException("Invalid tolerance.");
        var jpeg=await client.Screen.CaptureAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var frame=decoder.Decode(jpeg);
        return RegionAnalysis.AllRegionsMatch(new(frame.Width,frame.Height,frame.Pixels),snapshot);
    }
    public async Task<bool> MatchScreenColorsLegacy2026Async(IReadOnlyList<ColorRegionRule> rules,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if(rules.Count is <1 or >64)throw new ArgumentException("Expected 1..64 regions.");
        var snapshot=rules.ToArray();
        if(snapshot.Any(r=>r.Tolerance is <0 or >255))throw new ArgumentException("Invalid tolerance.");
        var jpeg=await client.Screen.CaptureAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var frame=decoder.Decode(jpeg);
        return RegionAnalysis.AllRegionsMatchLegacy2026(new(frame.Width,frame.Height,frame.Pixels),snapshot);
    }
    public async Task<RegionMatch> CompareScreenAsync(RgbFrame reference,PixelRegion region,int tolerance,CancellationToken token=default)
    {
        var jpeg=await client.Screen.CaptureAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return RegionMatcher.Compare(decoder.Decode(jpeg),reference,region,tolerance);
    }
    public async Task<Sbp2ControllerResult> ExecuteBinarySequenceAsync(IReadOnlyList<Sbp2ControllerStep> steps,CancellationToken token=default)
    {
        // Validate before acquisition. No fallback, implicit retries or automatic replay.
        ArgumentNullException.ThrowIfNull(steps);
        if(steps.Count is <1 or >16)throw new ArgumentException("Invalid step count.");
        var snapshot=steps.ToArray();Sbp2HidCodec.EncodeSequence(snapshot);
        await controllerGate.WaitAsync(token).ConfigureAwait(false);
        try {
            var owner=await client.Controller.AcquireBinaryAsync(token).ConfigureAwait(false);
            if(owner!=Sbp2ControllerResult.Applied)return owner;
            // On cancellation or lost ACK, caller reconciles; expiry is best-effort cleanup.
            return await client.Controller.SequenceBinaryAsync(snapshot,token).ConfigureAwait(false);
        }
        finally {controllerGate.Release();}
    }
}
