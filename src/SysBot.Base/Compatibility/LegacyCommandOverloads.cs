using System;

namespace SysBot.Base;

public static partial class SwitchCommand
{
    // Retain the historical byte[] signatures without bypassing the RC3 encoder.
    public static byte[] Poke(uint offset, byte[] data, bool crlf = true)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Poke(offset, (ReadOnlySpan<byte>)data, crlf);
    }

    public static byte[] PokeAbsolute(ulong offset, byte[] data, bool crlf = true)
    {
        ArgumentNullException.ThrowIfNull(data);
        return PokeAbsolute(offset, (ReadOnlySpan<byte>)data, crlf);
    }

    public static byte[] PokeMain(ulong offset, byte[] data, bool crlf = true)
    {
        ArgumentNullException.ThrowIfNull(data);
        return PokeMain(offset, (ReadOnlySpan<byte>)data, crlf);
    }
}
