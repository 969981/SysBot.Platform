using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SysBot.Base;

public static partial class SwitchCommand
{
    internal static byte[] PeekOrdered(SwitchOffsetType type,ReadOnlySpan<MemoryReadRange> ranges,bool crlf)
    {
        string name=type switch{SwitchOffsetType.Heap=>"peekMulti",SwitchOffsetType.Main=>"peekMainMulti",SwitchOffsetType.Absolute=>"peekAbsoluteMulti",_=>throw new ArgumentOutOfRangeException(nameof(type))};
        if(ranges.Length is <1 or >40)throw new ArgumentException("Expected 1..40 ranges.");
        var result=new StringBuilder(name,checked(name.Length+ranges.Length*30+2));
        var seen=new HashSet<ulong>();
        foreach(var range in ranges){
            if(!seen.Add(range.Offset))throw new ArgumentException("Repeated starting offsets require SBP/2.");
            result.Append(" 0x").Append(range.Offset.ToString("X16",CultureInfo.InvariantCulture)).Append(' ').Append(range.Length.ToString(CultureInfo.InvariantCulture));
        }
        return CheckedEncode(result.ToString(),crlf);
    }
}
