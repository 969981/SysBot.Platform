using System;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.IO;

namespace SysBot.Base.Protocol;

public enum Sbp2ControllerOperation : uint { Acquire=0, SetState=1, Reset=2, Release=3 }
[Flags]
public enum Sbp2Buttons : uint
{
    None=0,A=1,B=2,X=4,Y=8,LeftStick=16,RightStick=32,L=64,R=128,ZL=256,ZR=512,
    Plus=1024,Minus=2048,DLeft=4096,DUp=8192,DRight=16384,DDown=32768
}
public readonly record struct Sbp2ControllerState(Sbp2Buttons Buttons, int LeftX=0,int LeftY=0,int RightX=0,int RightY=0);
public readonly record struct Sbp2ControllerStep(int DurationMs,Sbp2ControllerState State);
public enum Sbp2ControllerResult : uint { Applied=0, Busy=1, NotOwner=2, DeviceFault=3 }
public sealed class Sbp2HidOutcomeUnknownException : IOException
{
    public uint RequestId {get;}
    public uint SessionEpoch {get;}
    public Sbp2HidOutcomeUnknownException(uint id,uint epoch,Exception inner):base("HID outcome unknown; do not replay. Device lease will expire if not renewed.",inner)
    { RequestId=id;SessionEpoch=epoch; }
}
public static class Sbp2HidCodec
{
    public static byte[] Encode(Sbp2ControllerOperation operation,Sbp2ControllerState state=default)
    {
        var b=new byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(b,(uint)operation);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4),(uint)state.Buttons);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8),state.LeftX);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12),state.LeftY);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16),state.RightX);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(20),state.RightY);
        if(!Validate(b))throw new ArgumentException("Invalid controller operation/state.");
        return b;
    }
    public static bool Validate(ReadOnlySpan<byte> b)
    {
        if(b.Length!=24)return false;
        uint op=BinaryPrimitives.ReadUInt32LittleEndian(b),mask=BinaryPrimitives.ReadUInt32LittleEndian(b[4..]);
        if(op>3||mask>65535||(op!=1&&mask!=0))return false;
        for(int i=8;i<24;i+=4){
            int v=BinaryPrimitives.ReadInt32LittleEndian(b[i..]);
            if(v< -32767||v>32767||(op!=1&&v!=0))return false;
        }
        return true;
    }
    public static byte[] EncodeSequence(IReadOnlyList<Sbp2ControllerStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        int count=steps.Count;
        if(count<1||count>16)throw new ArgumentException("Sequence requires 1..16 steps.");
        byte[] body=new byte[4+24*count];BinaryPrimitives.WriteUInt32LittleEndian(body,(uint)count);
        for(int i=0;i<count;i++){
            var step=steps[i];var item=Encode(Sbp2ControllerOperation.SetState,step.State);
            BinaryPrimitives.WriteInt32LittleEndian(item,step.DurationMs);item.CopyTo(body,4+24*i);
        }
        if(!ValidateSequence(body))throw new ArgumentException("Invalid sequence duration or state.");
        return body;
    }
    public static bool ValidateSequence(ReadOnlySpan<byte> body)
    {
        if(body.Length<28)return false;
        uint count=BinaryPrimitives.ReadUInt32LittleEndian(body);
        if(count<1||count>16||body.Length!=4+24*count)return false;
        int total=0;Span<byte> state=stackalloc byte[24];
        for(int i=0;i<(int)count;i++){
            var step=body.Slice(4+24*i,24);int ms=BinaryPrimitives.ReadInt32LittleEndian(step);
            if(ms<1||ms>250||(total+=ms)>1000)return false;
            step.CopyTo(state);BinaryPrimitives.WriteUInt32LittleEndian(state,1);
            if(!Validate(state))return false;
        }
        return true;
    }
    public static Sbp2ControllerResult Decode(ReadOnlySpan<byte> b)
    {
        if(b.Length!=4)throw new InvalidDataException("Invalid HID ACK length.");
        uint result=BinaryPrimitives.ReadUInt32LittleEndian(b);
        if(result>3)throw new InvalidDataException("Unknown HID ACK.");
        return (Sbp2ControllerResult)result;
    }
}
