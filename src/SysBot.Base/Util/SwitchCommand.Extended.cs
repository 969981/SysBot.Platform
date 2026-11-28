using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SysBot.Base;

/// <summary>Additional legacy command encoders; availability is determined by firmware profile.</summary>
public static partial class SwitchCommand
{
    // Additive historical encoder signatures. All encoding stays in the Span implementation.
    public static byte[] Poke(uint offset, byte[] data, bool crlf = true) => Poke(offset, (ReadOnlySpan<byte>)data, crlf);
    public static byte[] PokeMain(ulong offset, byte[] data, bool crlf = true) => PokeMain(offset, (ReadOnlySpan<byte>)data, crlf);
    public static byte[] PokeAbsolute(ulong offset, byte[] data, bool crlf = true) => PokeAbsolute(offset, (ReadOnlySpan<byte>)data, crlf);

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static byte[] CheckedEncode(string command, bool crlf)
    {
        if (command.Length == 0 || command.Length + (crlf ? 2 : 0) >= TransportBounds.MaxCommandBytes ||
            command.Any(c => c < 32 || c > 126))
            throw new ArgumentException("Invalid command length or non-ASCII/control character.");
        return Encode(command, crlf);
    }
    private static string Jumps(IEnumerable<long> jumps, int min)
    {
        ArgumentNullException.ThrowIfNull(jumps);
        var values = jumps.Take(65).ToArray();
        if (values.Length < min || values.Length > 64) throw new ArgumentException("Invalid pointer chain length.");
        return string.Join(" ", values.Select(Number));
    }
    public static byte[] Pointer(IEnumerable<long> jumps, bool crlf = true) =>
        CheckedEncode("pointer " + Jumps(jumps, 1), crlf);
    public static byte[] PointerPeekMulti(IEnumerable<(int Length, IEnumerable<long> Jumps)> chains, bool crlf = true)
    {
        ArgumentNullException.ThrowIfNull(chains);
        var parts = new List<string>();
        int total = 0;
        foreach (var chain in chains)
        {
            if (parts.Count >= 40 || chain.Length <= 0 || chain.Length > TransportBounds.MaxFrameBytes)
                throw new ArgumentOutOfRangeException(nameof(chains));
            total = checked(total + chain.Length);
            if (total > TransportBounds.MaxFrameBytes) throw new ArgumentOutOfRangeException(nameof(chains));
            parts.Add(Number(chain.Length) + " " + Jumps(chain.Jumps, 2));
        }
        if (parts.Count == 0) throw new ArgumentException("At least one pointer chain is required.");
        return CheckedEncode("pointerPeekMulti " + string.Join(" * ", parts), crlf);
    }
    // The sequence grammar is firmware-specific. Reject whitespace and framing injection.
    public static byte[] ClickSequence(string sequence, bool crlf = true)
    {
        if (string.IsNullOrEmpty(sequence) || sequence.Any(c => !(char.IsAsciiLetterOrDigit(c) || ",+-&%".Contains(c))))
            throw new ArgumentException("Invalid click sequence token.", nameof(sequence));
        return CheckedEncode("clickSeq " + sequence, crlf);
    }
    public static byte[] ClickCancel(bool crlf = true) => Encode("clickCancel", crlf);
    private static int KeyCode(HidKeyboardKey key)
    {
        int value = (int)key;
        if (value < 4 || value > 231) throw new ArgumentOutOfRangeException(nameof(key));
        return value;
    }
    public static byte[] KeyMulti(IEnumerable<HidKeyboardKey> keys, bool crlf = true)
    {
        var values = keys.Take(257).Select(KeyCode).ToArray();
        if (values.Length is < 1 or > 256) throw new ArgumentException("Invalid keyboard key count.");
        return CheckedEncode("keyMulti " + string.Join(" ", values), crlf);
    }
    public static byte[] KeyMod(IEnumerable<(HidKeyboardKey Key, int Modifier)> keys, bool crlf = true)
    {
        var values = keys.Take(257).Select(pair =>
        {
            if (pair.Modifier is < 0 or > 31) throw new ArgumentOutOfRangeException(nameof(keys));
            return Number(KeyCode(pair.Key)) + " " + Number(pair.Modifier);
        }).ToArray();
        if (values.Length is < 1 or > 256) throw new ArgumentException("Invalid keyboard key count.");
        return CheckedEncode("keyMod " + string.Join(" ", values), crlf);
    }
    private static string Point(int x, int y)
    {
        if (x is < 0 or > 1280 || y is < 0 or > 720) throw new ArgumentOutOfRangeException();
        return Number(x) + " " + Number(y);
    }
    private static byte[] Points(string command, IEnumerable<(int X, int Y)> points, bool crlf)
    {
        var values = points.Take(1025).Select(p => Point(p.X, p.Y)).ToArray();
        if (values.Length is < 1 or > 1024) throw new ArgumentException("Invalid touch point count.");
        return CheckedEncode(command + " " + string.Join(" ", values), crlf);
    }
    public static byte[] Touch(IEnumerable<(int X, int Y)> points, bool crlf = true) => Points("touch", points, crlf);
    public static byte[] TouchDraw(IEnumerable<(int X, int Y)> points, bool crlf = true) => Points("touchDraw", points, crlf);
    public static byte[] TouchHold(int x, int y, int milliseconds, bool crlf = true)
    {
        if (milliseconds < 15) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        return CheckedEncode("touchHold " + Point(x, y) + " " + Number(milliseconds), crlf);
    }
    public static byte[] TouchCancel(bool crlf = true) => Encode("touchCancel", crlf);
    /// <summary>Freeze a heap-relative offset (legacy firmware semantics), not an absolute address.</summary>
    public static byte[] Freeze(ulong address, ReadOnlySpan<byte> data, bool crlf = true)
    {
        if (data.Length is < 1 or > 0x1000) throw new ArgumentOutOfRangeException(nameof(data));
        TransportBounds.ValidateMemoryRange(SwitchOffsetType.Absolute, address, data.Length);
        return CheckedEncode($"freeze 0x{address:X16} 0x{ToHex(data)}", crlf);
    }
    /// <summary>Remove a heap-relative freeze offset.</summary>
    public static byte[] UnFreeze(ulong address, bool crlf = true) => Encode($"unFreeze 0x{address:X16}", crlf);
    public static byte[] FreezeCount(bool crlf = true) => Encode("freezeCount", crlf);
    public static byte[] FreezeClear(bool crlf = true) => Encode("freezeClear", crlf);
    public static byte[] FreezePause(bool crlf = true) => Encode("freezePause", crlf);
    public static byte[] FreezeUnpause(bool crlf = true) => Encode("freezeUnpause", crlf);
    public static byte[] GetTitleVersion(bool crlf = true) => Encode("getTitleVersion", crlf);
    public static byte[] GetSystemLanguage(bool crlf = true) => Encode("getSystemLanguage", crlf);
    public static byte[] GetCharge(bool crlf = true) => Encode("charge", crlf);
    public static byte[] GetFdCount(bool crlf = true) => Encode("fdCount", crlf);
    // All clock operations require explicit user authorization; even getSwitchTime may write.
    public static byte[] GetSwitchTime(bool crlf = true) => Encode("getSwitchTime", crlf);
    public static byte[] SetSwitchTime(long posixSeconds, bool crlf = true)
    {
        if (posixSeconds < 0) throw new ArgumentOutOfRangeException(nameof(posixSeconds));
        return Encode("setSwitchTime " + Number(posixSeconds), crlf);
    }
    public static byte[] ResetSwitchTime(bool crlf = true) => Encode("resetSwitchTime", crlf);
}
