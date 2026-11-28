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

    public static Func<ulong, int, byte[]> GetReadMethod(this SwitchOffsetType type, bool crlf = true)
        => (offset, length) =>
        {
            if (type == SwitchOffsetType.Heap && offset > uint.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(offset));
            return Builder(type).Peek(offset, length, crlf);
        };

    public static Func<IReadOnlyDictionary<ulong, int>, byte[]> GetReadMultiMethod(this SwitchOffsetType type, bool crlf = true)
        => offsets => Builder(type).PeekMulti(offsets, crlf);

    public static Func<ulong, byte[], byte[]> GetWriteMethod(this SwitchOffsetType type, bool crlf = true)
        => (offset, data) =>
        {
            ArgumentNullException.ThrowIfNull(data);
            if (type == SwitchOffsetType.Heap && offset > uint.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(offset));
            return Builder(type).Poke(offset, data, crlf);
        };
}
