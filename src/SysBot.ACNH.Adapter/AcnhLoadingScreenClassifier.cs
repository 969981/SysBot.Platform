using SkiaSharp;
using SysBot.Base.Protocol;
using SysBot.Platform.Imaging;

namespace SysBot.ACNH.Adapter;

/// <summary>Source-derived ACNH 2026 loading pixel rule. Caller supplies
/// verified capture dimensions; never scales, crops or accepts a malformed JPEG
/// as a non-loading screen. Single-pixel evidence is not proof of location.</summary>
public sealed class AcnhLoadingScreenClassifier
{
    private readonly int width,height;
    public AcnhLoadingScreenClassifier(int captureWidth,int captureHeight)
    {
        if(captureWidth<275||captureWidth>1920||captureHeight<25||captureHeight>1080)
            throw new ArgumentOutOfRangeException(nameof(captureWidth),"Invalid capture geometry.");
        width=captureWidth;height=captureHeight;
    }
    public bool IsLoading(byte[] jpeg)
    {
        ArgumentNullException.ThrowIfNull(jpeg);
        if(jpeg.Length<4||jpeg.Length>Sbp2ScreenshotCodec.MaxJpegBytes||jpeg[0]!=255||jpeg[1]!=216||jpeg[^2]!=255||jpeg[^1]!=217)
            throw new InvalidDataException("Invalid loading-screen JPEG envelope.");
        // Check geometry and encoded format before allocating pixel memory.
        using var data=SKData.CreateCopy(jpeg);
        using var codec=SKCodec.Create(data)??throw new InvalidDataException("Malformed screenshot.");
        // SKCodec.FrameCount documents 0 for still images; native versions may
        // report one. Neither value is a substitute for a successful pixel decode.
        // https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skcodec.framecount
        var format=codec.EncodedFormat;
        var geometry=codec.Info;
        if(format!=SKEncodedImageFormat.Jpeg||geometry.Width!=width||geometry.Height!=height)
            throw new InvalidDataException($"Unexpected screenshot format or geometry: {format}, {geometry.Width}x{geometry.Height}; expected JPEG {width}x{height}.");
        int frameCount=codec.FrameCount;
        if(frameCount is <0 or >1)
            throw new InvalidDataException($"Unexpected screenshot frame count: {frameCount}.");
        var info=new SKImageInfo(width,height,SKColorType.Rgba8888,SKAlphaType.Opaque);
        using var bitmap=new SKBitmap(info);
        if(bitmap.GetPixels()==IntPtr.Zero||codec.GetPixels(info,bitmap.GetPixels())!=SKCodecResult.Success)
            throw new InvalidDataException("Screenshot decode incomplete or failed.");
        var p=bitmap.GetPixel(274,24);
        return RegionAnalysis.CompareColorLegacy2026(new Rgb24Frame(1,1,new byte[]{p.Red,p.Green,p.Blue}),
            new(new(0,0,1,1),new(2,2,2),2)).Matches;
    }
}
