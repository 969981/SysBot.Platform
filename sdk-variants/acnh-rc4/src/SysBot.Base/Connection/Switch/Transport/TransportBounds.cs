using System;
using System.Collections.Generic;

namespace SysBot.Base;

internal static class TransportBounds
{
    internal const int MaxFrameBytes = 16 * 1024 * 1024;
    internal const int MaxCommandBytes = 22016;
    internal static void ValidateMemoryRange(SwitchOffsetType type, ulong address, int length)
    {
        if (length < 0 || length > MaxFrameBytes) throw new ArgumentOutOfRangeException(nameof(length));
        ulong limit = type == SwitchOffsetType.Heap ? uint.MaxValue : ulong.MaxValue;
        if (address > limit || (length > 0 && (ulong)(length - 1) > limit - address))
            throw new ArgumentOutOfRangeException(nameof(address), "Memory range wraps the address space.");
    }
    internal static int ValidateMulti(SwitchOffsetType type, IReadOnlyDictionary<ulong, int> offsets)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        int total = 0;
        foreach (var pair in offsets)
        {
            ValidateMemoryRange(type, pair.Key, pair.Value);
            total = checked(total + pair.Value);
            if (total > MaxFrameBytes) throw new ArgumentOutOfRangeException(nameof(offsets));
        }
        return total;
    }
}
