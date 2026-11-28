using System;
using System.Buffers.Binary;
using System.IO;

namespace SysBot.Base.Protocol;

public readonly record struct Sbp2FreezeIdentity(FreezeNonce Boot,ulong Process,ulong Generation,ulong Pid,ulong Title);
public readonly record struct Sbp2FreezeReadback(FreezeNonce Boot,ulong Process,ulong Generation,ulong VerifiedGeneration,uint Count,uint Bytes)
{
    public bool Verified=>Generation!=0&&VerifiedGeneration==Generation;
}
public static class Sbp2FreezeReceiptCodec
{
    private static ulong U64(ReadOnlySpan<byte> p,int o)=>BinaryPrimitives.ReadUInt64LittleEndian(p[o..]);
    private static uint U32(ReadOnlySpan<byte> p,int o)=>BinaryPrimitives.ReadUInt32LittleEndian(p[o..]);
    private static void Put(byte[] p,int o,ulong n)=>BinaryPrimitives.WriteUInt64LittleEndian(p.AsSpan(o),n);
    public static byte[] EncodeIdentity(ulong pid,ulong title,bool bind)
    {
        if(pid==0||title==0)throw new ArgumentException("Expected PID and title required.");
        var p=new byte[24];p[0]=bind?(byte)0:(byte)1;Put(p,8,pid);Put(p,16,title);return p;
    }
    public static Sbp2FreezeIdentity DecodeIdentity(ReadOnlySpan<byte> p,ulong pid,ulong title)
    {
        if(p.Length!=48)throw new InvalidDataException("Invalid freeze identity length.");
        var value=new Sbp2FreezeIdentity(new(U64(p,0),U64(p,8)),U64(p,16),U64(p,24),U64(p,32),U64(p,40));
        if(value.Boot.IsZero||value.Process==0||value.Generation==0||value.Pid!=pid||value.Title!=title)
            throw new InvalidDataException("Invalid freeze identity receipt.");
        return value;
    }
    public static byte[] EncodeReadback(FreezeNonce boot,ulong process,ulong generation)
    {
        if(boot.IsZero||process==0||generation==0)throw new ArgumentException("Invalid readback identity.");
        var p=new byte[32];Put(p,0,boot.Low);Put(p,8,boot.High);Put(p,16,process);Put(p,24,generation);return p;
    }
    public static Sbp2FreezeReadback DecodeReadback(ReadOnlySpan<byte> p,FreezeNonce boot,ulong process,ulong generation,uint expectedBytes)
    {
        if(expectedBytes==0||expectedBytes>Sbp2FreezeMapV2Codec.MaxBytes)throw new ArgumentOutOfRangeException(nameof(expectedBytes));
        if(p.Length!=48)throw new InvalidDataException("Invalid readback receipt length.");
        var value=new Sbp2FreezeReadback(new(U64(p,0),U64(p,8)),U64(p,16),U64(p,24),U64(p,32),U32(p,40),U32(p,44));
        if(boot.IsZero||process==0||generation==0||value.Boot!=boot||value.Process!=process||value.Generation!=generation||
           (value.VerifiedGeneration!=0&&value.VerifiedGeneration!=generation)||value.Bytes!=expectedBytes||
           value.Count!=(expectedBytes+Sbp2FreezeMapV2Codec.ChunkSize-1)/Sbp2FreezeMapV2Codec.ChunkSize)
            throw new InvalidDataException("Invalid or mismatched freeze readback receipt.");
        return value;
    }
}
public sealed class Sbp2FreezeOutcomeUnknownException(uint requestId,uint sessionEpoch,Exception inner)
    :IOException("Freeze mutation outcome is unknown. Reconnect explicitly and observe; do not replay.",inner)
{
    public uint RequestId{get;}=requestId;
    public uint SessionEpoch{get;}=sessionEpoch;
}
