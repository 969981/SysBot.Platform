using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;

namespace SysBot.Base;

/// <summary>Strict, side-effect-free decoding of complete legacy wire responses.
/// A successful decode does not prove a device write succeeded.</summary>
public static class BotbaseResponse
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static ReadOnlySpan<byte> Line(ReadOnlySpan<byte> frame)
    {
        if (frame.IsEmpty || frame[^1] != 10) throw new InvalidDataException("Missing TCP LF.");
        var body = frame[..^1];
        if (!body.IsEmpty && body[^1] == 13) body = body[..^1];
        if (body.IsEmpty || body.IndexOfAny((byte)10, (byte)13, (byte)0) >= 0)
            throw new InvalidDataException("Empty or malformed TCP response.");
        return body;
    }
    private static void Exact(ReadOnlySpan<byte> data, int size)
    {
        if (data.Length != size) throw new InvalidDataException($"Expected {size} response bytes, got {data.Length}.");
    }
    private static string TextCore(ReadOnlySpan<byte> body)
    {
        try { return Utf8.GetString(body); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("Invalid UTF-8 response.", ex); }
    }
    public static string Text(ReadOnlySpan<byte> frame, bool tcp, int maxBytes, int? usbWidth = null)
    {
        var body = tcp ? Line(frame) : frame;
        if (!tcp)
        {
            if (usbWidth.HasValue) Exact(body, usbWidth.Value);
            int nul = body.IndexOf((byte)0);
            if (nul < 0) throw new InvalidDataException("USB string not terminated.");
            body = body[..nul];
        }
        if (body.IsEmpty || body.Length > maxBytes) throw new InvalidDataException("Text response length invalid.");
        return TextCore(body);
    }
    public static ulong HexUInt64(ReadOnlySpan<byte> frame, bool tcp)
    {
        if (!tcp) { Exact(frame, 8); return BinaryPrimitives.ReadUInt64LittleEndian(frame); }
        var body = Line(frame);
        Exact(body, 16);
        if (!ulong.TryParse(TextCore(body), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong value))
            throw new InvalidDataException("Invalid hexadecimal UInt64.");
        return value;
    }
    public static byte[] BuildId(ReadOnlySpan<byte> frame, bool tcp) => BuildId(frame, tcp, false);
    public static byte[] BuildId(ReadOnlySpan<byte> frame, bool tcp, bool platform)
    {
        if (!tcp) {
            if (!platform) throw new NotSupportedException("Koi USB BuildID is truncated upstream.");
            Exact(frame, 8); return frame.ToArray();
        }
        var body = Line(frame);
        Exact(body, 16);
        try { return Convert.FromHexString(TextCore(body)); }
        catch (FormatException ex) { throw new InvalidDataException("Malformed BuildID.", ex); }
    }
    public static int Int32(ReadOnlySpan<byte> frame, bool tcp)
    {
        if (!tcp) { Exact(frame, 4); return BinaryPrimitives.ReadInt32LittleEndian(frame); }
        if (!int.TryParse(TextCore(Line(frame)), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
            throw new InvalidDataException("Invalid decimal Int32.");
        return value;
    }
    public static bool Boolean(ReadOnlySpan<byte> frame, bool tcp)
    {
        if (tcp) frame = Line(frame);
        Exact(frame, 1);
        int value = tcp ? frame[0] - '0' : frame[0];
        return value switch { 0 => false, 1 => true, _ => throw new InvalidDataException("Invalid boolean.") };
    }
    public static int FreezeCount(ReadOnlySpan<byte> frame, bool tcp) => FreezeCount(frame, tcp, false);
    public static int FreezeCount(ReadOnlySpan<byte> frame, bool tcp, bool platform)
    {
        if (!tcp) {
            if (!platform) throw new NotSupportedException("Koi USB freezeCount has no response frame.");
            int value = Int32(frame, false);
            if (value < 0) throw new InvalidDataException("Invalid freeze count.");
            return value;
        }
        var body = Line(frame);
        if (body.Length < 2 || body.Length > 8 || !int.TryParse(TextCore(body), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int n) || n < 0)
            throw new InvalidDataException("Invalid freeze count.");
        return n;
    }
    public static int BatteryPercent(ReadOnlySpan<byte> frame, bool tcp)
    {
        int value = Int32(frame, tcp);
        if (value < 0 || value > 100) throw new InvalidDataException("Battery percent out of range.");
        return value;
    }
    public static bool ClockResult(ReadOnlySpan<byte> frame, bool tcp, bool allowWideFailure = false)
    {
        if (tcp) return Boolean(frame, true);
        if (allowWideFailure && frame.Length == 4 && BinaryPrimitives.ReadUInt32LittleEndian(frame) == 0) return false;
        Exact(frame, 2);
        return BinaryPrimitives.ReadUInt16LittleEndian(frame) switch
        { 0 => false, 1 => true, _ => throw new InvalidDataException("Invalid clock status.") };
    }
    public static ClockReading ClockTime(ReadOnlySpan<byte> frame, bool tcp)
    {
        if (!tcp && frame.Length == 2)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(frame) != 0) throw new InvalidDataException("Unexpected clock status.");
            return new(null, true);
        }
        long seconds;
        if (tcp)
        {
            if (!long.TryParse(TextCore(Line(frame)), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out seconds))
                throw new InvalidDataException("Invalid POSIX time.");
            if (seconds == 0) return new(null, true); // TCP error and epoch zero indistinguishable.
        }
        else { Exact(frame, 8); seconds = BinaryPrimitives.ReadInt64LittleEndian(frame); }
        try { return new(DateTimeOffset.FromUnixTimeSeconds(seconds), false); }
        catch (ArgumentOutOfRangeException ex) { throw new InvalidDataException("POSIX time outside supported range.", ex); }
    }
    public static byte[] GameIcon(ReadOnlySpan<byte> frame, bool tcp) => GameIcon(frame, tcp, false);
    public static byte[] GameIcon(ReadOnlySpan<byte> frame, bool tcp, bool platform)
    {
        if (!tcp) {
            if (!platform) throw new NotSupportedException("Koi USB icon length bug.");
            if (frame.IsEmpty || frame.Length > 131072) throw new InvalidDataException("Invalid icon length.");
            return frame.ToArray();
        }
        var body = Line(frame);
        if (body.Length > 262144 || body.Length % 2 != 0) throw new InvalidDataException("Malformed icon size.");
        try { return Convert.FromHexString(TextCore(body)); }
        catch (FormatException ex) { throw new InvalidDataException("Malformed icon HEX.", ex); }
    }
}
public readonly record struct ClockReading(DateTimeOffset? Value, bool ErrorOrAmbiguous);
