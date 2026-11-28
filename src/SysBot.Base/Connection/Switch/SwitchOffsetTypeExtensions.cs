using System;
using System.Collections.Generic;

namespace SysBot.Base;

/// <summary>Legacy command encoder selection. Does not send commands or grant mutation rights.</summary>
public static class SwitchOffsetTypeExtensions
{
    private static ICommandBuilder Select(SwitchOffsetType type) => type switch
    {
        SwitchOffsetType.Heap => SwitchOffsetTypeUtil.Heap,
        SwitchOffsetType.Main => SwitchOffsetTypeUtil.Main,
        SwitchOffsetType.Absolute => SwitchOffsetTypeUtil.Absolute,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
    private static void CheckOffset(SwitchOffsetType type,ulong offset)
    {
        if(type==SwitchOffsetType.Heap&&offset>uint.MaxValue)throw new ArgumentOutOfRangeException(nameof(offset));
    }
    public static Func<ulong,int,byte[]> GetReadMethod(this SwitchOffsetType type,bool crlf=true)
    {
        var builder=Select(type);
        return (offset,length)=>{CheckOffset(type,offset);return builder.Peek(offset,length,crlf);};
    }
    public static Func<IReadOnlyDictionary<ulong,int>,byte[]> GetReadMultiMethod(this SwitchOffsetType type,bool crlf=true)
    {
        var builder=Select(type);
        return offsets=>{
            ArgumentNullException.ThrowIfNull(offsets);
            foreach(var offset in offsets.Keys)CheckOffset(type,offset);
            return builder.PeekMulti(offsets,crlf);
        };
    }
    public static Func<ulong,byte[],byte[]> GetWriteMethod(this SwitchOffsetType type,bool crlf=true)
    {
        var builder=Select(type);
        return (offset,data)=>{CheckOffset(type,offset);return builder.Poke(offset,data,crlf);};
    }
}
