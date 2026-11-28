namespace SysBot.ACNH.Adapter;

/// <summary>Bridges an application's existing real JPEG decoder without adding
/// an image library dependency to SysBot.Base or taking ownership of its license.</summary>
public sealed class DelegateJpegDecoder(Func<ReadOnlyMemory<byte>,RgbFrame> decode):IJpegDecoder
{
    private readonly Func<ReadOnlyMemory<byte>,RgbFrame> decode=decode??throw new ArgumentNullException(nameof(decode));
    public RgbFrame Decode(ReadOnlyMemory<byte> jpeg)
    {
        if(jpeg.Length<4||jpeg.Length>512000||jpeg.Span[0]!=255||jpeg.Span[1]!=216||jpeg.Span[^2]!=255||jpeg.Span[^1]!=217)
            throw new InvalidDataException("Invalid JPEG envelope.");
        var frame=decode(jpeg);
        if(frame.Width<1||frame.Height<1||frame.Width>4096||frame.Height>4096||frame.Pixels.Length!=checked(frame.Width*frame.Height*3))
            throw new InvalidDataException("Decoder returned invalid RGB24 dimensions.");
        return frame;
    }
}
