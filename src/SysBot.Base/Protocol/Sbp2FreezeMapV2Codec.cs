using System;
using System.Buffers.Binary;

namespace SysBot.Base.Protocol;

/// <summary>Candidate payload only. Not negotiated or callable over live SBP/2.</summary>
public enum Sbp2FreezeMapV2Operation:uint { Begin=0,Stage=1,Status=2,Verify=3,Commit=4,Abort=5 }
public readonly record struct Sbp2FreezeMapV2Manifest(FreezeNonce Boot,ulong Process,ulong Generation,FreezeNonce Token,ulong Offset,uint Total,uint Crc32);
public readonly record struct Sbp2FreezeMapV2Request(Sbp2FreezeMapV2Operation Operation,Sbp2FreezeMapV2Manifest Manifest,uint Index,ReadOnlyMemory<byte> Data);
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
}
