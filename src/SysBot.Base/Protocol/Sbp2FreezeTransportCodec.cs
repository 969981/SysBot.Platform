using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace SysBot.Base.Protocol;

public readonly record struct Sbp2FreezeIdentity(FreezeNonce Boot,ulong Process,ulong Generation,ulong Pid,ulong Title);
public sealed record Sbp2FreezeSnapshotItem(ulong Offset,byte[] Data);
public sealed record Sbp2FreezeSnapshot(Sbp2FreezeMapAck Ack,IReadOnlyList<Sbp2FreezeSnapshotItem> Items);
public static class Sbp2FreezeTransportCodec
{
    public const int SnapshotSize=48+255*16+65536;
    private static ulong U64(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt64LittleEndian(b[o..]);
    private static uint U32(ReadOnlySpan<byte> b,int o)=>BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
    public static byte[] EncodeIdentity(ulong pid,ulong title,bool bind)
    {
        if(pid==0||title==0)throw new ArgumentException("Expected game identity required.");
        var b=new byte[24];b[0]=bind?(byte)0:(byte)1;
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(8),pid);BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(16),title);return b;
    }
    public static Sbp2FreezeIdentity DecodeIdentity(ReadOnlySpan<byte> b,ulong pid,ulong title)
    {
        if(b.Length!=48)throw new InvalidDataException("Invalid Freeze identity ACK length.");
        var v=new Sbp2FreezeIdentity(new(U64(b,0),U64(b,8)),U64(b,16),U64(b,24),U64(b,32),U64(b,40));
        if(v.Boot.IsZero||v.Process==0||v.Generation==0||v.Pid!=pid||v.Title!=title)throw new InvalidDataException("Invalid Freeze identity ACK.");
        return v;
    }
    public static Sbp2FreezeSnapshot DecodeSnapshot(ReadOnlySpan<byte> b,Sbp2FreezeMapRequest q)
    {
        if(b.Length!=SnapshotSize||q.Operation!=Sbp2FreezeMapOperation.Count)throw new InvalidDataException("Invalid snapshot.");
        var a=Sbp2FreezeMapCodec.Decode(b[..48],q);
        var items=new List<Sbp2FreezeSnapshotItem>();
        int pos=48+255*16,used=0;
        if(a.Result==Sbp2FreezeMapResult.Observed){
            for(int i=0;i<a.Count;i++){
                int o=48+16*i;ulong offset=U64(b,o);uint len=U32(b,o+8);
                if(len==0||len>4096||U32(b,o+12)!=0||offset>ulong.MaxValue-(len-1)||len>a.Bytes-used)throw new InvalidDataException("Invalid snapshot item.");
                foreach(var old in items)if(offset<=old.Offset?old.Offset-offset<len:offset-old.Offset<(ulong)old.Data.Length)
                    throw new InvalidDataException("Overlapping snapshot items.");
                items.Add(new(offset,b.Slice(pos+used,(int)len).ToArray()));used+=(int)len;
            }
            if(used!=a.Bytes)throw new InvalidDataException("Snapshot byte count mismatch.");
        }
        for(int i=48+16*items.Count;i<pos;i++)if(b[i]!=0)throw new InvalidDataException("Nonzero snapshot metadata padding.");
        for(int i=pos+used;i<b.Length;i++)if(b[i]!=0)throw new InvalidDataException("Nonzero snapshot data padding.");
        return new(a,items.AsReadOnly());
    }
}
