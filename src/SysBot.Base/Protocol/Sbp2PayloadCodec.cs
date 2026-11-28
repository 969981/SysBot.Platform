using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace SysBot.Base.Protocol;

public enum Sbp2MemoryBase : uint { Main=0, Heap=1, Absolute=2 }
public readonly record struct Sbp2Range(ulong Offset,uint Length);
public readonly record struct Sbp2Pointer(uint Length,long[] Jumps);
public readonly record struct Sbp2Negotiation(Sbp2Capability Capabilities,uint MaxPayload);

public static class Sbp2PayloadCodec
{
    public const int MaxBatch=40, MaxJumps=65;
    internal const Sbp2Capability ReadCapabilities=Sbp2Capability.ReadMemory|Sbp2Capability.ReadBatch|
        Sbp2Capability.ReadPointer|Sbp2Capability.PointerPrefixReuse;
    private static uint U32(ReadOnlySpan<byte> data)=>BinaryPrimitives.ReadUInt32LittleEndian(data);
    private static ulong U64(ReadOnlySpan<byte> data)=>BinaryPrimitives.ReadUInt64LittleEndian(data);
    private static void Put(Span<byte> data,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(data,value);
    internal static bool Limit(uint value)=>value>=16 && value<=Sbp2FrameCodec.MaxPayload;
    private static bool RangeOk(uint kind,ulong address,uint size,uint limit)
    {
        ulong max=kind==1?uint.MaxValue:ulong.MaxValue;
        return kind<=2 && size!=0 && size<=limit && address<=max && size-1<=max-address;
    }
    public static byte[] EncodeHello(Sbp2Capability requested,uint maxPayload)
    {
        if(!Limit(maxPayload)) throw new ArgumentOutOfRangeException(nameof(maxPayload));
        byte[] data=new byte[8]; Put(data,(uint)requested); Put(data.AsSpan(4),maxPayload); return data;
    }
    public static Sbp2Negotiation DecodeNegotiation(ReadOnlySpan<byte> data)
    {
        if(data.Length!=16 || U64(data[8..])!=0 || !Limit(U32(data[4..])))
            throw new InvalidDataException("Invalid negotiation payload.");
        var value=(Sbp2Capability)U32(data);
        if((value&Sbp2Capability.PointerPrefixReuse)!=0 && (value&Sbp2Capability.ReadPointer)==0)
            throw new InvalidDataException("Invalid capability dependency.");
        if((value&Sbp2Capability.FreezeOwnership)!=0&&((value&(Sbp2Capability.DeviceIdentity|Sbp2Capability.WriteAck))!=(Sbp2Capability.DeviceIdentity|Sbp2Capability.WriteAck)||U32(data[4..])<Sbp2FreezeTransportCodec.SnapshotSize))
            throw new InvalidDataException("Invalid Freeze capability dependency.");
        if((value&Sbp2Capability.FreezeMapV2)!=0&&((value&Sbp2Capability.FreezeOwnership)==0||U32(data[4..])<Sbp2FreezeMapV2Codec.HeaderSize+Sbp2FreezeMapV2Codec.ChunkSize))throw new InvalidDataException("Invalid V2 capability dependency.");
        return new(value,U32(data[4..]));
    }
    public static byte[] EncodeRead(Sbp2MemoryBase kind,Sbp2Range range)
    {
        if(!RangeOk((uint)kind,range.Offset,range.Length,Sbp2FrameCodec.MaxPayload)) throw new ArgumentException("Invalid range.");
        byte[] data=new byte[12]; BinaryPrimitives.WriteUInt64LittleEndian(data,range.Offset); Put(data.AsSpan(8),range.Length); return data;
    }
    public static byte[] EncodeBatch(Sbp2MemoryBase kind,IReadOnlyList<Sbp2Range> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        if(ranges.Count<1 || ranges.Count>MaxBatch) throw new ArgumentException("Invalid range count.");
        byte[] data=new byte[8+ranges.Count*12]; Put(data,(uint)kind); Put(data.AsSpan(4),(uint)ranges.Count);
        for(int i=0;i<ranges.Count;i++){
            var range=ranges[i];
            if(!RangeOk((uint)kind,range.Offset,range.Length,Sbp2FrameCodec.MaxPayload))throw new ArgumentException("Invalid range.");
            var target=data.AsSpan(8+i*12,12);BinaryPrimitives.WriteUInt64LittleEndian(target,range.Offset);Put(target[8..],range.Length);
        }
        if(!TryReadSize(Sbp2Command.ReadBatch,data,Sbp2FrameCodec.MaxPayload,out _,out _)) throw new ArgumentException("Invalid batch size.");
        return data;
    }
    internal static byte[] EncodeOrderedBatch(Sbp2MemoryBase kind,ReadOnlySpan<SysBot.Base.MemoryReadRange> ranges)
    {
        if(ranges.Length is <1 or >MaxBatch)throw new ArgumentException("Invalid range count.");
        byte[] data=new byte[8+12*ranges.Length];Put(data,(uint)kind);Put(data.AsSpan(4),(uint)ranges.Length);
        for(int i=0;i<ranges.Length;i++){
            var range=ranges[i];
            if(range.Length<=0||!RangeOk((uint)kind,range.Offset,(uint)range.Length,Sbp2FrameCodec.MaxPayload))throw new ArgumentException("Invalid range.");
            var target=data.AsSpan(8+12*i,12);BinaryPrimitives.WriteUInt64LittleEndian(target,range.Offset);Put(target[8..],(uint)range.Length);
        }
        if(!TryReadSize(Sbp2Command.ReadBatch,data,Sbp2FrameCodec.MaxPayload,out _,out _))throw new ArgumentException("Invalid batch size.");
        return data;
    }
    private static int PointerSize(Sbp2Pointer pointer)
    {
        if(pointer.Jumps is null || pointer.Jumps.Length<2 || pointer.Jumps.Length>MaxJumps || pointer.Length==0 || pointer.Length>Sbp2FrameCodec.MaxPayload)
            throw new ArgumentException("Invalid pointer chain.");
        return 8+8*pointer.Jumps.Length;
    }
    private static void PutPointer(Span<byte> data,Sbp2Pointer pointer)
    {
        Put(data,pointer.Length); Put(data[4..],(uint)pointer.Jumps.Length);
        for(int i=0;i<pointer.Jumps.Length;i++) BinaryPrimitives.WriteInt64LittleEndian(data[(8+8*i)..],pointer.Jumps[i]);
    }
    public static byte[] EncodePointer(Sbp2Pointer pointer)
    {
        byte[] data=new byte[4+PointerSize(pointer)]; PutPointer(data.AsSpan(4),pointer); return data;
    }
    public static byte[] EncodePointerBatch(IReadOnlyList<Sbp2Pointer> pointers,bool reusePrefix=false)
    {
        ArgumentNullException.ThrowIfNull(pointers);
        if(pointers.Count<1 || pointers.Count>MaxBatch) throw new ArgumentException("Invalid pointer count.");
        int length=8; foreach(var p in pointers) length+=PointerSize(p);
        byte[] data=new byte[length]; Put(data,reusePrefix?1u:0u); Put(data.AsSpan(4),(uint)pointers.Count);
        int pos=8; foreach(var p in pointers){PutPointer(data.AsSpan(pos),p);pos+=PointerSize(p);}
        if(!TryReadSize(Sbp2Command.ReadPointerBatch,data,Sbp2FrameCodec.MaxPayload,out _,out _)) throw new ArgumentException("Invalid pointer batch size.");
        return data;
    }
    public static bool TryReadSize(Sbp2Command command,ReadOnlySpan<byte> data,uint limit,out uint bytes,out bool reuse)
    {
        bytes=0; reuse=false;
        if(data.IsEmpty || data.Length>limit || limit>Sbp2FrameCodec.MaxPayload) return false;
        if(command is Sbp2Command.ReadMain or Sbp2Command.ReadHeap or Sbp2Command.ReadAbsolute)
        {
            if(data.Length!=12) return false;
            uint size=U32(data[8..]); if(!RangeOk((uint)command-(uint)Sbp2Command.ReadMain,U64(data),size,limit))return false;
            bytes=size;return true;
        }
        uint total=0;
        if(command==Sbp2Command.ReadBatch)
        {
            if(data.Length<8)return false;
            uint kind=U32(data),count=U32(data[4..]);
            if(count==0 || count>MaxBatch || data.Length!=8+12*count)return false;
            for(int i=0;i<count;i++){var entry=data[(8+12*i)..];uint size=U32(entry[8..]);if(!RangeOk(kind,U64(entry),size,limit-total))return false;total+=size;}
        }
        else if(command is Sbp2Command.ReadPointer or Sbp2Command.ReadPointerBatch)
        {
            if(data.Length<8)return false;
            uint flags=U32(data),count=command==Sbp2Command.ReadPointer?1:U32(data[4..]);
            if(flags>1 || (command==Sbp2Command.ReadPointer && flags!=0) || count==0 || count>MaxBatch)return false;
            int pos=command==Sbp2Command.ReadPointer?4:8;
            for(int i=0;i<count;i++)
            {
                if(data.Length-pos<8)return false;
                uint size=U32(data[pos..]),depth=U32(data[(pos+4)..]);pos+=8;
                if(size==0 || size>limit-total || depth<2 || depth>MaxJumps || data.Length-pos<8*depth)return false;
                total+=size;pos+=(int)depth*8;
            }
            if(pos!=data.Length)return false;reuse=flags==1;
        }
        else return false;
        bytes=total;return true;
    }
}
