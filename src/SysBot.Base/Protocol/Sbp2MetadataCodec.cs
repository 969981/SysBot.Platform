using System;
using System.Buffers.Binary;
using System.IO;
using SysBot.Base;

namespace SysBot.Base.Protocol;

public sealed record Sbp2DeviceIdentity(ulong ProcessId,ulong TitleId,ulong TitleVersion,ulong MainBase,ulong HeapBase,string BuildId);
public static class Sbp2MetadataCodec
{
    public static Sbp2DeviceIdentity DecodeIdentity(ReadOnlySpan<byte> data)
    {
        if(data.Length!=72)throw new InvalidDataException("Invalid identity size.");
        ulong pid=BinaryPrimitives.ReadUInt64LittleEndian(data),title=BinaryPrimitives.ReadUInt64LittleEndian(data[8..]);
        ulong main=BinaryPrimitives.ReadUInt64LittleEndian(data[24..]),heap=BinaryPrimitives.ReadUInt64LittleEndian(data[32..]);
        if(pid==0 || title==0 || main==0 || heap==0)throw new InvalidDataException("Incomplete identity.");
        return new(pid,title,BinaryPrimitives.ReadUInt64LittleEndian(data[16..]),main,heap,Convert.ToHexString(data[40..]));
    }
    public static FirmwarePerformanceSnapshot DecodeMetrics(ReadOnlySpan<byte> data)
    {
        if(data.Length!=120)throw new InvalidDataException("Invalid metrics size.");
        var stages=new FirmwareStageMetrics[7];
        for(int i=0;i<7;i++)stages[i]=new(BinaryPrimitives.ReadUInt64LittleEndian(data[(16*i)..]),BinaryPrimitives.ReadUInt64LittleEndian(data[(16*i+8)..]));
        return new(stages[0],stages[1],stages[2],stages[3],stages[4],stages[5],stages[6],BinaryPrimitives.ReadUInt64LittleEndian(data[112..]));
    }
}
