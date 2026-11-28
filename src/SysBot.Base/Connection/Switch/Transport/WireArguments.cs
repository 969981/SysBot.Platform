using System;
using System.Globalization;
using System.Text;

namespace SysBot.Base;

internal static class WireArguments
{
    private static ulong Unsigned(string text)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.Parse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return ulong.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    private static int Length(string value)
    {
        ulong n = Unsigned(value);
        if (n == 0 || n > TransportBounds.MaxFrameBytes) throw new ArgumentOutOfRangeException(nameof(value));
        return (int)n;
    }

    private static void Jump(string value)
    {
        // The SDK's native pointer encoder emits signed decimal values. Raw hex
        // jumps are deliberately not accepted by this strict adapter yet.
        if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            throw new ArgumentException("Pointer jumps must be signed decimal.");
    }

    internal static void ValidateFixedRead(byte[] command, string name, int expected)
    {
        string[] args = Encoding.ASCII.GetString(command).TrimEnd('\r', '\n').Split(' ');
        int total = 0;
        if (name is "pointerPeek" or "pointerPeekMulti")
        {
            int start = 1, chains = 0;
            for (int i = 1; i <= args.Length; i++)
            {
                if (i != args.Length && args[i] != "*") continue;
                int count = i - start;
                if (count < 3 || count > 65 || ++chains > (name == "pointerPeek" ? 1 : 40))
                    throw new ArgumentException("Invalid pointer chain count or width.");
                total = checked(total + Length(args[start]));
                for (int j = start + 1; j < i; j++) Jump(args[j]);
                start = i + 1;
            }
        }
        else
        {
            bool multi = name.EndsWith("Multi", StringComparison.Ordinal);
            if (args.Length < 3 || args.Length % 2 == 0 || (!multi && args.Length != 3))
                throw new ArgumentException("Invalid memory argument count.");
            var type = name.StartsWith("peekAbsolute", StringComparison.Ordinal) ? SwitchOffsetType.Absolute :
                name.StartsWith("peekMain", StringComparison.Ordinal) ? SwitchOffsetType.Main : SwitchOffsetType.Heap;
            for (int i = 1; i < args.Length; i += 2)
            {
                ulong address = Unsigned(args[i]);
                int length = Length(args[i + 1]);
                TransportBounds.ValidateMemoryRange(type, address, length);
                total = checked(total + length);
            }
        }
        if (total != expected) throw new ArgumentException("Expected response length differs from requested memory size.");
    }
}
