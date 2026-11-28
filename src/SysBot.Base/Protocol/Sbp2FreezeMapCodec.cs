using System;
using System.Buffers.Binary;
using System.IO;

namespace SysBot.Base.Protocol;

public enum Sbp2FreezeMapOperation:uint { Count=0,Put=1,Remove=2,Clear=3 }
public enum Sbp2FreezeMapResult:uint { Observed=0,Applied=1,IdentityMismatch=2,Stale=3,Fenced=4,Invalid=5,Limit=6,Fault=7,NotFound=8 }
public readonly record struct Sbp2FreezeMapRequest(Sbp2FreezeMapOperation Operation,FreezeNonce Boot,ulong Process,ulong Generation,ulong Offset,ReadOnlyMemory<byte> Data);
public readonly record struct Sbp2FreezeMapAck(Sbp2FreezeMapResult Result,Sbp2FreezeEvidence Evidence,FreezeNonce Boot,ulong Process,ulong Generation,uint Count,uint Bytes);
// Candidate payload only. No transport registration or capability.
public static class Sbp2FreezeMapCodec
{
    public const int HeaderSize=48,MaxItemBytes=4096,MaxTotalBytes=65536,MaxCount=255;
    private static void Put64(Span<byte> b,int o,ulong n)=>BinaryPrimitives.WriteUInt64LittleEndian(b[o..],n);
    private static ulong Get64(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt64LittleEndian(b[o..]);
    private static uint Get32(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
    private static void Validate(Sbp2FreezeMapRequest q)
    {
        if(!Enum.IsDefined(q.Operation)||q.Boot.IsZero||q.Process==0||q.Data.Length>MaxItemBytes)
            throw new ArgumentException("Invalid freeze map request.");
        bool valid=q.Operation switch{
            Sbp2FreezeMapOperation.Count=>q.Generation==0&&q.Offset==0&&q.Data.IsEmpty,
            Sbp2FreezeMapOperation.Put=>q.Generation!=0&&!q.Data.IsEmpty&&q.Offset<=ulong.MaxValue-(ulong)(q.Data.Length-1),
            Sbp2FreezeMapOperation.Remove=>q.Generation!=0&&q.Data.IsEmpty,
            Sbp2FreezeMapOperation.Clear=>q.Generation!=0&&q.Offset==0&&q.Data.IsEmpty,
            _=>false};
        if(!valid)throw new ArgumentException("Invalid freeze map operation payload.");
    }
    public static byte[] Encode(Sbp2FreezeMapRequest q)
    {
        Validate(q);var b=new byte[HeaderSize+q.Data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(b,(uint)q.Operation);BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4),(uint)q.Data.Length);
        Put64(b,8,q.Boot.Low);Put64(b,16,q.Boot.High);Put64(b,24,q.Process);Put64(b,32,q.Generation);Put64(b,40,q.Offset);
        q.Data.Span.CopyTo(b.AsSpan(HeaderSize));return b;
    }
    public static Sbp2FreezeMapAck Decode(ReadOnlySpan<byte> b,Sbp2FreezeMapRequest q)
    {
        Validate(q);if(b.Length!=HeaderSize)throw new InvalidDataException("Invalid map ACK size.");
        var a=new Sbp2FreezeMapAck((Sbp2FreezeMapResult)Get32(b,0),(Sbp2FreezeEvidence)Get32(b,4),new(Get64(b,8),Get64(b,16)),Get64(b,24),Get64(b,32),Get32(b,40),Get32(b,44));
        if(!Enum.IsDefined(a.Result)||!Enum.IsDefined(a.Evidence)||a.Boot.IsZero||a.Process==0||a.Generation==0||
            a.Count>MaxCount||a.Bytes>MaxTotalBytes||a.Bytes<a.Count||a.Bytes>(ulong)a.Count*MaxItemBytes||a.Evidence==Sbp2FreezeEvidence.Owned)
            throw new InvalidDataException("Invalid map ACK fields.");
        bool same=a.Boot==q.Boot&&a.Process==q.Process;
        if((a.Result==Sbp2FreezeMapResult.IdentityMismatch)==same)throw new InvalidDataException("Inconsistent map identity.");
        if(a.Result is Sbp2FreezeMapResult.IdentityMismatch or Sbp2FreezeMapResult.Fault){
            if(a.Evidence!=Sbp2FreezeEvidence.Unknown||a.Count!=0||a.Bytes!=0)throw new InvalidDataException("Unverified map evidence.");
            return a;
        }
        if(a.Evidence==Sbp2FreezeEvidence.Unknown||(a.Evidence==Sbp2FreezeEvidence.Idle&&a.Count!=0)||(a.Evidence==Sbp2FreezeEvidence.Active&&a.Count==0))
            throw new InvalidDataException("Inconsistent freeze map state.");
        if(q.Operation==Sbp2FreezeMapOperation.Count){
            if(a.Result!=Sbp2FreezeMapResult.Observed)throw new InvalidDataException("Unexpected count result.");
        }else if(a.Result==Sbp2FreezeMapResult.Applied){
            if(q.Generation==ulong.MaxValue||a.Generation!=q.Generation+1||a.Evidence is not (Sbp2FreezeEvidence.Active or Sbp2FreezeEvidence.Idle)||
                (q.Operation==Sbp2FreezeMapOperation.Put&&a.Count==0)||(q.Operation==Sbp2FreezeMapOperation.Clear&&a.Count!=0))
                throw new InvalidDataException("Inconsistent map mutation ACK.");
        }else if(a.Result==Sbp2FreezeMapResult.Stale){
            if(a.Generation==q.Generation)throw new InvalidDataException("Inconsistent map stale ACK.");
        }else if(a.Result is Sbp2FreezeMapResult.Fenced or Sbp2FreezeMapResult.Invalid or Sbp2FreezeMapResult.Limit or Sbp2FreezeMapResult.NotFound){
            if(a.Generation!=q.Generation|| (a.Result==Sbp2FreezeMapResult.Fenced&&a.Evidence!=Sbp2FreezeEvidence.Other)||
                (a.Result==Sbp2FreezeMapResult.NotFound&&q.Operation!=Sbp2FreezeMapOperation.Remove))
                throw new InvalidDataException("Inconsistent map rejection.");
        }else throw new InvalidDataException("Unexpected mutation result.");
        return a;
    }
}
