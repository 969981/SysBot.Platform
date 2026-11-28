using System;
using System.Buffers.Binary;
using System.IO;

namespace SysBot.Base.Protocol;

// Experimental payload contract only: no negotiated command or capability yet.
public readonly record struct FreezeNonce(ulong Low,ulong High)
{
    public bool IsZero=>Low==0&&High==0;
}
public enum Sbp2FreezeOperation:uint { Observe=0,Acquire=1,Release=2 }
public enum Sbp2FreezeEvidence:uint { Unknown=0,Active=1,Idle=2,Owned=3,Other=4 }
public enum Sbp2FreezeResult:uint { Observed=0,Applied=1,IdentityMismatch=2,Stale=3,Conflict=4,Ineligible=5,Fault=6 }
public readonly record struct Sbp2FreezeRequest(Sbp2FreezeOperation Operation,FreezeNonce Boot,ulong Process,ulong Generation,FreezeNonce Token);
public readonly record struct Sbp2FreezeAck(Sbp2FreezeResult Result,Sbp2FreezeEvidence Evidence,FreezeNonce Boot,ulong Process,ulong Generation,FreezeNonce Token);
public static class Sbp2FreezeOwnershipCodec
{
    public const int WireSize=56;
    private static void Put64(Span<byte> b,int offset,ulong v)=>BinaryPrimitives.WriteUInt64LittleEndian(b[offset..],v);
    private static ulong Get64(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadUInt64LittleEndian(b[offset..]);
    private static void Validate(Sbp2FreezeRequest r)
    {
        if(!Enum.IsDefined(r.Operation)||r.Boot.IsZero||r.Process==0||r.Token.IsZero||((r.Operation==Sbp2FreezeOperation.Observe)!=(r.Generation==0)))
            throw new ArgumentException("Invalid freeze ownership request.");
    }
    public static byte[] Encode(Sbp2FreezeRequest r)
    {
        Validate(r);var b=new byte[WireSize];
        BinaryPrimitives.WriteUInt32LittleEndian(b,(uint)r.Operation);
        Put64(b,8,r.Boot.Low);Put64(b,16,r.Boot.High);Put64(b,24,r.Process);Put64(b,32,r.Generation);Put64(b,40,r.Token.Low);Put64(b,48,r.Token.High);
        return b;
    }
    public static Sbp2FreezeAck Decode(ReadOnlySpan<byte> b,Sbp2FreezeRequest request)
    {
        Validate(request);
        if(b.Length!=WireSize)throw new InvalidDataException("Invalid freeze ACK size.");
        var a=new Sbp2FreezeAck((Sbp2FreezeResult)BinaryPrimitives.ReadUInt32LittleEndian(b),(Sbp2FreezeEvidence)BinaryPrimitives.ReadUInt32LittleEndian(b[4..]),
            new(Get64(b,8),Get64(b,16)),Get64(b,24),Get64(b,32),new(Get64(b,40),Get64(b,48)));
        if(!Enum.IsDefined(a.Result)||!Enum.IsDefined(a.Evidence)||a.Boot.IsZero||a.Process==0||a.Generation==0||a.Token!=request.Token)
            throw new InvalidDataException("Invalid freeze ACK fields.");
        bool same=a.Boot==request.Boot&&a.Process==request.Process;
        if((a.Result==Sbp2FreezeResult.IdentityMismatch)==same)
            throw new InvalidDataException("Inconsistent freeze identity result.");
        if(a.Result is Sbp2FreezeResult.IdentityMismatch or Sbp2FreezeResult.Fault){
            if(a.Evidence!=Sbp2FreezeEvidence.Unknown)throw new InvalidDataException("Unverified freeze evidence.");
            return a;
        }
        if(a.Evidence==Sbp2FreezeEvidence.Unknown)throw new InvalidDataException("Missing freeze evidence.");
        if(request.Operation==Sbp2FreezeOperation.Observe){
            if(a.Result!=Sbp2FreezeResult.Observed)throw new InvalidDataException("Unexpected observe result.");
        }else if(a.Result==Sbp2FreezeResult.Applied){
            if(request.Generation==ulong.MaxValue||a.Generation!=request.Generation+1||
                a.Evidence!=(request.Operation==Sbp2FreezeOperation.Acquire?Sbp2FreezeEvidence.Owned:Sbp2FreezeEvidence.Active))
                throw new InvalidDataException("Unverified mutation ACK.");
        }else if(a.Result==Sbp2FreezeResult.Stale){
            if(a.Generation==request.Generation)throw new InvalidDataException("Inconsistent stale generation.");
        }else if(a.Result is Sbp2FreezeResult.Conflict or Sbp2FreezeResult.Ineligible){
            if(a.Generation!=request.Generation)throw new InvalidDataException("Unverified rejection generation.");
            if(a.Result==Sbp2FreezeResult.Ineligible&&(request.Operation!=Sbp2FreezeOperation.Acquire||a.Evidence!=Sbp2FreezeEvidence.Idle))
                throw new InvalidDataException("Invalid eligibility evidence.");
            if(a.Result==Sbp2FreezeResult.Conflict&&(request.Operation==Sbp2FreezeOperation.Acquire?a.Evidence is not (Sbp2FreezeEvidence.Other or Sbp2FreezeEvidence.Owned):a.Evidence==Sbp2FreezeEvidence.Owned))
                throw new InvalidDataException("Invalid ownership conflict.");
        }else throw new InvalidDataException("Unexpected freeze mutation result.");
        return a;
    }
}
