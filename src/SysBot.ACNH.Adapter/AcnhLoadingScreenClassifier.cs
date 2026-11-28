using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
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
        // Identify before allocating decoded pixels. Refuse non-matching geometry.
        try{
            var info=Image.Identify(jpeg);
            if(info.Width!=width||info.Height!=height)throw new InvalidDataException("Unexpected screenshot geometry.");
            using var decoded=Image.Load<Rgb24>(jpeg);
            if(decoded.Width!=width||decoded.Height!=height||decoded.Frames.Count!=1)throw new InvalidDataException("Unexpected decoded geometry.");
            var p=decoded[274,24];
            return RegionAnalysis.CompareColorLegacy2026(new Rgb24Frame(1,1,new byte[]{p.R,p.G,p.B}),
                new(new(0,0,1,1),new(2,2,2),2)).Matches;
        }catch(UnknownImageFormatException e){throw new InvalidDataException("Unknown screenshot format.",e);}
        catch(InvalidImageContentException e){throw new InvalidDataException("Malformed screenshot.",e);}
    }
}
