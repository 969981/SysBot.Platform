using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace SysBot.Base.Protocol;

public readonly record struct Sbp2WriteItem(ulong Address, byte[] Data);
public enum Sbp2WriteItemStatus : uint { NotAttempted=0, Executed=1, Verified=2, OutcomeUnknown=3, VerificationFailed=4 }
public enum Sbp2WriteOutcome : uint { AllSucceeded=0, IdentityRejected=1, Stopped=2 }
public sealed record Sbp2WriteAcknowledgement(Sbp2WriteOutcome Outcome,IReadOnlyList<Sbp2WriteItemStatus> Items)
{
    public bool AllSucceeded => Outcome==Sbp2WriteOutcome.AllSucceeded;
}
/// <summary>The request might have mutated memory. Never replay without explicit reconciliation.</summary>
public sealed class Sbp2WriteOutcomeUnknownException : IOException
{
    public Sbp2WriteOutcomeUnknownException(uint requestId,uint epoch,Exception inner)
        : base("SBP/2 write outcome unknown; reconcile actual state before further writes.",inner)
    { RequestId=requestId; SessionEpoch=epoch; }
    public uint RequestId { get; }
    public uint SessionEpoch { get; }
}
public static class Sbp2WriteCodec
{
    public const int MaxRequest=21128, MaxItem=4096;
    private static uint U32(ReadOnlySpan<byte> p)=>BinaryPrimitives.ReadUInt32LittleEndian(p);
    private static ulong U64(ReadOnlySpan<byte> p)=>BinaryPrimitives.ReadUInt64LittleEndian(p);
    private static void Put32(Span<byte> p,uint n)=>BinaryPrimitives.WriteUInt32LittleEndian(p,n);
    private static void Put64(Span<byte> p,ulong n)=>BinaryPrimitives.WriteUInt64LittleEndian(p,n);

    public static byte[] Encode(Sbp2DeviceIdentity expected,IReadOnlyList<Sbp2WriteItem> items,bool verify)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(items);
        if(items.Count is <1 or >40)throw new ArgumentException("Invalid write count.");
        if(expected.ProcessId==0||expected.TitleId==0||expected.MainBase==0||expected.HeapBase==0||expected.BuildId.Length!=64)
            throw new ArgumentException("Complete expected identity required.");
        var snapshot=new Sbp2WriteItem[items.Count];
        int size=80;
        for(int i=0;i<snapshot.Length;i++){
            var item=items[i];
            if(item.Data is null||item.Data.Length is <1 or >MaxItem)throw new ArgumentException("Invalid write size.");
            if(size>MaxRequest-12-item.Data.Length)throw new ArgumentException("Write batch exceeds request cap.");
            size+=12+item.Data.Length;snapshot[i]=item;
        }
        byte[] body=new byte[size];
        Put64(body,expected.ProcessId);Put64(body.AsSpan(8),expected.TitleId);Put64(body.AsSpan(16),expected.TitleVersion);
        Put64(body.AsSpan(24),expected.MainBase);Put64(body.AsSpan(32),expected.HeapBase);
        Convert.FromHexString(expected.BuildId).CopyTo(body,40);
        Put32(body.AsSpan(72),verify?1u:0u);Put32(body.AsSpan(76),(uint)snapshot.Length);
        int pos=80;
        foreach(var item in snapshot){
            Put64(body.AsSpan(pos),item.Address);Put32(body.AsSpan(pos+8),(uint)item.Data.Length);
            item.Data.CopyTo(body,pos+12);pos+=12+item.Data.Length;
        }
        if(!TryValidate(Sbp2Command.WriteBatch,body,MaxRequest,out _,out _))throw new ArgumentException("Invalid or overlapping write ranges.");
        return body;
    }
    public static bool TryValidate(Sbp2Command command,ReadOnlySpan<byte> data,uint limit,out int count,out bool verify)
    {
        count=0;verify=false;
        if(command is not (Sbp2Command.WriteMemory or Sbp2Command.WriteBatch)||data.Length<93||data.Length>MaxRequest||data.Length>limit)return false;
        if(U64(data)==0||U64(data[8..])==0||U64(data[24..])==0||U64(data[32..])==0)return false;
        uint flags=U32(data[72..]),n=U32(data[76..]);
        if(flags>1||n==0||n>40||(command==Sbp2Command.WriteMemory&&n!=1))return false;
        Span<ulong> starts=stackalloc ulong[40],ends=stackalloc ulong[40];
        int pos=80;
        for(int i=0;i<(int)n;i++){
            if(data.Length-pos<12)return false;
            ulong addr=U64(data[pos..]);uint len=U32(data[(pos+8)..]);pos+=12;
            if(addr==0||len==0||len>MaxItem||len>data.Length-pos||len-1>ulong.MaxValue-addr)return false;
            ulong end=addr+len-1;
            for(int j=0;j<i;j++)if(addr<=ends[j]&&starts[j]<=end)return false;
            starts[i]=addr;ends[i]=end;pos+=(int)len;
        }
        if(pos!=data.Length||8+4*n>limit)return false;
        count=(int)n;verify=flags==1;return true;
    }
    public static Sbp2WriteAcknowledgement Decode(ReadOnlySpan<byte> body,int expectedCount,bool verify)
    {
        if(expectedCount is <1 or >40||body.Length!=8+4*expectedCount||U32(body[4..])!=expectedCount)
            throw new InvalidDataException("Invalid write ACK length/count.");
        var outcome=(Sbp2WriteOutcome)U32(body);
        if(!Enum.IsDefined(outcome))throw new InvalidDataException("Invalid ACK outcome.");
        var items=new Sbp2WriteItemStatus[expectedCount];
        bool stopped=false;
        var success=verify?Sbp2WriteItemStatus.Verified:Sbp2WriteItemStatus.Executed;
        for(int i=0;i<items.Length;i++){
            var item=(Sbp2WriteItemStatus)U32(body[(8+4*i)..]);
            if(!Enum.IsDefined(item)||(stopped&&item!=Sbp2WriteItemStatus.NotAttempted)||
                (item==Sbp2WriteItemStatus.Executed&&verify)||(item==Sbp2WriteItemStatus.Verified&&!verify)||
                (item==Sbp2WriteItemStatus.VerificationFailed&&!verify))throw new InvalidDataException("Invalid item ACK.");
            if(item!=success)stopped=true;
            if(outcome==Sbp2WriteOutcome.IdentityRejected&&item!=Sbp2WriteItemStatus.NotAttempted)throw new InvalidDataException("Identity rejection contains executed item.");
            items[i]=item;
        }
        if((outcome==Sbp2WriteOutcome.AllSucceeded&&stopped)||(outcome==Sbp2WriteOutcome.Stopped&&!stopped))
            throw new InvalidDataException("Inconsistent ACK outcome.");
        return new(outcome,Array.AsReadOnly(items));
    }
}
