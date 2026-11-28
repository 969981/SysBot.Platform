using System;
using System.Collections.Generic;

namespace SysBot.Base;

public static class SwitchOffsetTypeExtensions
{
    private static ICommandBuilder Builder(SwitchOffsetType type) => type switch
    {
        SwitchOffsetType.Heap => SwitchOffsetTypeUtil.Heap,
        SwitchOffsetType.Main => SwitchOffsetTypeUtil.Main,
        SwitchOffsetType.Absolute => SwitchOffsetTypeUtil.Absolute,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    // Typed immutable target: never execute arbitrary user delegates to infer a USB address domain.
    private sealed class LegacyEncoder(SwitchOffsetType type, bool crlf)
    {
        public ICommandBuilder Builder { get; } = SwitchOffsetTypeExtensions.Builder(type);
        public bool CrLf { get; } = crlf;
        public byte[] Read(ulong offset, int length)
        {
            TransportBounds.ValidateMemoryRange(Builder.Type, offset, length);
            return Builder.Peek(offset, length, CrLf);
        }
        public byte[] ReadMulti(IReadOnlyDictionary<ulong, int> offsets)
        {
            TransportBounds.ValidateMulti(Builder.Type, offsets);
            return Builder.PeekMulti(offsets, CrLf);
        }
        public byte[] Write(ulong offset, byte[] data)
        {
            ArgumentNullException.ThrowIfNull(data);
            TransportBounds.ValidateMemoryRange(Builder.Type, offset, data.Length);
            return Builder.Poke(offset, data, CrLf);
        }
    }

    public static Func<ulong, int, byte[]> GetReadMethod(this SwitchOffsetType type, bool crlf = true)
        => new LegacyEncoder(type, crlf).Read;
    public static Func<IReadOnlyDictionary<ulong, int>, byte[]> GetReadMultiMethod(this SwitchOffsetType type, bool crlf = true)
        => new LegacyEncoder(type, crlf).ReadMulti;
    public static Func<ulong, byte[], byte[]> GetWriteMethod(this SwitchOffsetType type, bool crlf = true)
        => new LegacyEncoder(type, crlf).Write;

    internal static ICommandBuilder RequireUsbBuilder(Func<ulong, int, byte[]> encoder)
        => encoder?.Target is LegacyEncoder e && !e.CrLf && encoder.Equals((Func<ulong,int,byte[]>)e.Read)
            ? e.Builder : throw new NotSupportedException("USB requires an SDK-issued non-CRLF read delegate.");
    internal static ICommandBuilder RequireUsbBuilder(Func<IReadOnlyDictionary<ulong, int>, byte[]> encoder)
        => encoder?.Target is LegacyEncoder e && !e.CrLf && encoder.Equals((Func<IReadOnlyDictionary<ulong,int>,byte[]>)e.ReadMulti)
            ? e.Builder : throw new NotSupportedException("USB requires an SDK-issued non-CRLF multi-read delegate.");
    internal static ICommandBuilder RequireUsbBuilder(Func<ulong, byte[], byte[]> encoder)
        => encoder?.Target is LegacyEncoder e && !e.CrLf && encoder.Equals((Func<ulong,byte[],byte[]>)e.Write)
            ? e.Builder : throw new NotSupportedException("USB requires an SDK-issued non-CRLF write delegate.");
}
