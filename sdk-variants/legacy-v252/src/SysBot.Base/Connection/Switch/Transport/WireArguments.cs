using System;
using System.Globalization;
using System.Text;

namespace SysBot.Base;

internal static class WireArguments
{
    private static ulong Unsigned(ReadOnlySpan<char> text)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.Parse(text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return ulong.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    private static int Length(ReadOnlySpan<char> value)
    {
        ulong n = Unsigned(value);
        if (n == 0 || n > TransportBounds.MaxFrameBytes) throw new ArgumentOutOfRangeException(nameof(value));
        return (int)n;
    }

    private static void Jump(ReadOnlySpan<char> value)
    {
        if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            throw new ArgumentException("Pointer jumps must be signed decimal.");
    }

    internal static void ValidateFixedRead(byte[] command, string name, int expected)
    {
        ReadOnlySpan<char> line = Encoding.ASCII.GetString(command).AsSpan().TrimEnd("\r\n".AsSpan());
        var args = line.Split(' ');
        args.MoveNext(); // command name already validated by transport
        int total = 0;
        if (name is "pointerPeek" or "pointerPeekMulti")
        {
            int chains = 0, width = 0;
            Span<Range> fields = stackalloc Range[65];
            while (true)
            {
                bool more = args.MoveNext();
                if (more && !line[args.Current].SequenceEqual("*"))
                {
                    if (width == fields.Length) throw new ArgumentException("Invalid pointer chain count or width.");
                    fields[width++] = args.Current;
                    continue;
                }
                if (width < 3 || ++chains > (name == "pointerPeek" ? 1 : 40))
                    throw new ArgumentException("Invalid pointer chain count or width.");
                total = checked(total + Length(line[fields[0]]));
                for (int k = 1; k < width; k++) Jump(line[fields[k]]);
                if (!more) break;
                width = 0;
            }
        }
        else
        {
            bool multi = name.EndsWith("Multi", StringComparison.Ordinal);
            var type = name.StartsWith("peekAbsolute", StringComparison.Ordinal) ? SwitchOffsetType.Absolute :
                name.StartsWith("peekMain", StringComparison.Ordinal) ? SwitchOffsetType.Main : SwitchOffsetType.Heap;
            // Count first: preserve argument-count rejection before parsing addresses.
            int count = 0;
            var check = line.Split(' ');
            check.MoveNext();
            while (check.MoveNext()) ++count;
            if (count < 2 || count % 2 != 0 || (!multi && count != 2))
                throw new ArgumentException("Invalid memory argument count.");
            while (args.MoveNext())
            {
                ulong address = Unsigned(line[args.Current]);
                args.MoveNext();
                int length = Length(line[args.Current]);
                TransportBounds.ValidateMemoryRange(type, address, length);
                total = checked(total + length);
            }
        }
        if (total != expected) throw new ArgumentException("Expected response length differs from requested memory size.");
    }
}
