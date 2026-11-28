using SysBot.Base;
using SysBot.Base.Protocol;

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
    private static void Check(RgbFrame frame)
    {
        if(frame.Width<1||frame.Height<1||frame.Width>4096||frame.Height>4096||
            frame.Pixels.Length!=checked(frame.Width*frame.Height*3))
            throw new ArgumentException("Invalid RGB24 frame dimensions.");
    }
    public static RegionMatch Compare(RgbFrame actual,RgbFrame expected,PixelRegion region,int channelTolerance)
    {
        Check(actual);Check(expected);
        if(actual.Width!=expected.Width||actual.Height!=expected.Height||
            region.X<0||region.Y<0||region.Width<1||region.Height<1||
            region.Width>actual.Width-region.X||region.Height>actual.Height-region.Y||
            channelTolerance<0||channelTolerance>255)
            throw new ArgumentException("Invalid region, frame dimensions or tolerance.");
        int matched=0;var a=actual.Pixels.Span;var b=expected.Pixels.Span;
        for(int y=region.Y;y<region.Y+region.Height;y++)
            for(int x=region.X;x<region.X+region.Width;x++){
                int i=3*(y*actual.Width+x);
                if(Math.Abs(a[i]-b[i])<=channelTolerance&&Math.Abs(a[i+1]-b[i+1])<=channelTolerance&&Math.Abs(a[i+2]-b[i+2])<=channelTolerance)matched++;
            }
        return new(matched,checked(region.Width*region.Height));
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
    public Task<byte[]> ReadMainAsync(ulong offset,int size,CancellationToken token=default)=>client.Memory.ReadMainAsync(offset,size,token);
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
