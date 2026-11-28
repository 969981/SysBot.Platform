using System;
using System.Buffers.Binary;
using System.IO;
using SysBot.Base;

namespace SysBot.Base.Protocol;

public sealed record Sbp2DeviceIdentity(ulong ProcessId,ulong TitleId,ulong TitleVersion,ulong MainBase,ulong HeapBase,string BuildId);
/// <summary>Logical resource statistics, not physical process heap usage. Counters may overlap.</summary>
public sealed record Sbp2RuntimeMetrics(ulong LiveResponse,ulong PeakResponse,ulong LiveHeapResponse,ulong PeakHeapResponse,
    ulong LiveHeapRequest,ulong PeakHeapRequest,ulong ResponseAllocationFailures,ulong Queued,ulong Outstanding,
    ulong Reserved,ulong PeakOutstanding,ulong PeakReserved,ulong Admitted,ulong Completed,ulong Cancelled,
    ulong Running,ulong ActiveTransportSessions,ulong TotalTransportSessions);
public static class Sbp2MetadataCodec
{
    public static Sbp2RuntimeMetrics DecodeRuntimeMetrics(ReadOnlySpan<byte> data)
    {
        if(data.Length!=144)throw new InvalidDataException("Invalid runtime metrics size.");
        ulong[] v=new ulong[18];
        for(int i=0;i<v.Length;i++)v[i]=BinaryPrimitives.ReadUInt64LittleEndian(data[(8*i)..]);
        // Memory and scheduler snapshots are not globally atomic. Do not infer
        // exact cross-counter equalities, but reject impossible fixed limits.
        if(v[7]>3||v[8]>3||v[9]>Sbp2FrameCodec.MaxPayload||v[10]>3||v[11]>Sbp2FrameCodec.MaxPayload||v[15]>1||v[16]>3)
            throw new InvalidDataException("Runtime statistics exceed fixed scheduler limits.");
        return new(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],v[9],v[10],v[11],v[12],v[13],v[14],v[15],v[16],v[17]);
    }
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
