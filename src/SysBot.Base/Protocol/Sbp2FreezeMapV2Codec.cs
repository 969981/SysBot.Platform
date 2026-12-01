using System;
using System.Buffers.Binary;
using System.IO;

namespace SysBot.Base.Protocol;

/// <summary>Candidate payload only. Not negotiated or callable over live SBP/2.</summary>
public enum Sbp2FreezeMapV2Operation:uint { Begin=0,Stage=1,Status=2,Verify=3,Commit=4,Abort=5 }
public readonly record struct Sbp2FreezeMapV2Manifest(FreezeNonce Boot,ulong Process,ulong Generation,FreezeNonce Token,ulong Offset,uint Total,uint Crc32);
public readonly record struct Sbp2FreezeMapV2Request(Sbp2FreezeMapV2Operation Operation,Sbp2FreezeMapV2Manifest Manifest,uint Index,ReadOnlyMemory<byte> Data);
public enum Sbp2FreezeMapV2Result:uint { Ok=0,Invalid=1,Identity=2,Stale=3,Busy=4,Incomplete=5,Integrity=6,NoMemory=7,Fenced=8 }
public enum Sbp2FreezeMapV2State:uint { Unknown=0,Staging=1,Verified=2,Committed=3,Aborted=4 }
public readonly record struct Sbp2FreezeMapV2Ack(Sbp2FreezeMapV2Result Result,Sbp2FreezeMapV2State State,Sbp2FreezeMapV2Manifest Manifest,uint Received,uint Count,ulong CurrentGeneration);
public static class Sbp2FreezeMapV2Codec
{
    public const int HeaderSize=80,MaxBytes=512*1024,ChunkSize=4096;
    public static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        uint crc=uint.MaxValue;
        foreach(byte b in data){crc^=b;for(int j=0;j<8;j++)crc=(crc>>1)^(0xEDB88320u&(0u-(crc&1u)));}
        return ~crc;
    }
    public static int ExpectedChunk(uint total,uint index)
    {
        if(total==0||total>MaxBytes||index>=(total+ChunkSize-1)/ChunkSize)return 0;
        return (int)Math.Min((uint)ChunkSize,total-index*ChunkSize);
    }
    public static byte[] Encode(Sbp2FreezeMapV2Request q)
    {
        var m=q.Manifest;
        if(!Enum.IsDefined(q.Operation)||m.Boot.IsZero||m.Token.IsZero||m.Process==0||m.Generation==0||
            m.Total==0||m.Total>MaxBytes||m.Offset>ulong.MaxValue-(m.Total-1))
            throw new ArgumentException("Invalid V2 map manifest.");
        if(q.Operation==Sbp2FreezeMapV2Operation.Stage){
            if(q.Data.IsEmpty||q.Data.Length!=ExpectedChunk(m.Total,q.Index))throw new ArgumentException("Invalid staged chunk.");
        }else if(!q.Data.IsEmpty||q.Index!=0)throw new ArgumentException("Unexpected data or index.");
        var b=new byte[HeaderSize+q.Data.Length];
        void U32(int o,uint v)=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o),v);
        void U64(int o,ulong v)=>BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(o),v);
        U32(0,(uint)q.Operation);U32(4,(uint)q.Data.Length);U64(8,m.Boot.Low);U64(16,m.Boot.High);
        U64(24,m.Process);U64(32,m.Generation);U64(40,m.Token.Low);U64(48,m.Token.High);
        U64(56,m.Offset);U32(64,m.Total);U32(68,m.Crc32);U32(72,q.Index);
        q.Data.Span.CopyTo(b.AsSpan(HeaderSize));return b;
    }

    public const int AckSize=96;
    public static Sbp2FreezeMapV2Ack DecodeAck(ReadOnlySpan<byte> b,Sbp2FreezeMapV2Request q)
    {
        _=Encode(q);
        if(b.Length!=AckSize||BinaryPrimitives.ReadUInt64LittleEndian(b[88..])!=0)throw new InvalidDataException("Invalid V2 ACK length/reserved.");
        var result=(Sbp2FreezeMapV2Result)U32(b,0);var state=(Sbp2FreezeMapV2State)U32(b,4);
        var m=new Sbp2FreezeMapV2Manifest(new(U64(b,8),U64(b,16)),U64(b,24),U64(b,32),new(U64(b,40),U64(b,48)),U64(b,56),U32(b,64),U32(b,68));
        uint received=U32(b,72),count=U32(b,76);ulong gen=U64(b,80);
        if(!Enum.IsDefined(result)||!Enum.IsDefined(state)||m!=q.Manifest)throw new InvalidDataException("V2 ACK manifest mismatch.");
        if(result!=Sbp2FreezeMapV2Result.Ok){
            if(state!=Sbp2FreezeMapV2State.Unknown||received!=0||count!=0||gen!=0)throw new InvalidDataException("Rejected V2 ACK has unsupported evidence.");
        }else{
            uint full=(m.Total+ChunkSize-1)/ChunkSize;
            bool valid=state switch{
                Sbp2FreezeMapV2State.Staging=>gen==m.Generation&&count<=full&&received==Math.Min(m.Total,count*ChunkSize)&&
                    (q.Operation==Sbp2FreezeMapV2Operation.Status||
                    q.Operation==Sbp2FreezeMapV2Operation.Begin&&count==0||
                    q.Operation==Sbp2FreezeMapV2Operation.Stage&&count==q.Index+1),
                Sbp2FreezeMapV2State.Verified=>gen==m.Generation&&received==m.Total&&count==full&&q.Operation is Sbp2FreezeMapV2Operation.Verify or Sbp2FreezeMapV2Operation.Status,
                Sbp2FreezeMapV2State.Committed=>m.Generation<ulong.MaxValue&&gen==m.Generation+1&&received==m.Total&&count==full&&q.Operation is Sbp2FreezeMapV2Operation.Commit or Sbp2FreezeMapV2Operation.Status,
                Sbp2FreezeMapV2State.Aborted=>gen>=m.Generation&&received==0&&count==0&&q.Operation==Sbp2FreezeMapV2Operation.Abort,
                _=>false};
            if(!valid)throw new InvalidDataException("Inconsistent V2 ACK state.");
        }
        return new(result,state,m,received,count,gen);
    }
    private static uint U32(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
    private static ulong U64(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt64LittleEndian(b[o..]);
}
