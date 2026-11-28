using System;
using System.Buffers.Binary;
using System.IO;
namespace SysBot.Base.Protocol;
public sealed record Sbp2FreezeWorkerMetrics(ulong Cycles,ulong Failed,ulong Bytes,ulong WriteCalls,ulong VerifyCalls,ulong TotalNs,ulong MaxNs,ulong LastNs,
    ulong ActiveBytes,ulong StagingBytes,ulong PeakPayload,ulong VerifiedGeneration,ulong CurrentGeneration,ulong LastError,ulong AllocationFailures,ulong ActiveCount,ulong StagingCount,ulong Mode)
{
    public bool CurrentGenerationVerified=>Mode==1&&CurrentGeneration!=0&&VerifiedGeneration==CurrentGeneration;
    public static Sbp2FreezeWorkerMetrics Decode(ReadOnlySpan<byte> data){
        if(data.Length!=144)throw new InvalidDataException("Invalid Freeze metrics size.");
        var v=new ulong[18];for(int i=0;i<18;i++)v[i]=BinaryPrimitives.ReadUInt64LittleEndian(data[(i*8)..]);
        if(v[1]>v[0]||v[6]>v[5]||v[7]>v[6]||v[8]>524288||v[9]>524288||v[10]>1048576||
           v[10]<v[8]+v[9]||v[11]>v[12]||v[15]>255||v[16]>128||v[17]>4)
            throw new InvalidDataException("Inconsistent Freeze metrics.");
        return new(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],v[9],v[10],v[11],v[12],v[13],v[14],v[15],v[16],v[17]);
    }
}
