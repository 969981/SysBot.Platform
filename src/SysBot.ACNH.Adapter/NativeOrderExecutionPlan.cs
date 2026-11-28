using System.Security.Cryptography;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

public enum NativeOrderStepKind { WriteVerified=1, ControllerSequence=2, AssertHeap=3 }
/// <summary>Immutable input snapshots. No callbacks, raw commands or arbitrary script execution.</summary>
public sealed class NativeOrderStep
{
    internal NativeOrderStepKind Kind{get;}
    internal Sbp2WriteItem[] Writes{get;}
    internal Sbp2ControllerStep[] Controller{get;}
    internal uint Offset{get;}
    internal byte[] Expected{get;}
    private NativeOrderStep(NativeOrderStepKind kind,Sbp2WriteItem[] writes,Sbp2ControllerStep[] controller,uint offset,byte[] expected)
    {Kind=kind;Writes=writes;Controller=controller;Offset=offset;Expected=expected;}
    public static NativeOrderStep Write(IReadOnlyList<Sbp2WriteItem> values){
        ArgumentNullException.ThrowIfNull(values);
        if(values.Count is <1 or >40)throw new ArgumentException("Invalid write count.");
        return new(NativeOrderStepKind.WriteVerified,values.Select(x=>new Sbp2WriteItem(x.Address,x.Data.ToArray())).ToArray(),[],0,[]);
    }
    public static NativeOrderStep Hid(IReadOnlyList<Sbp2ControllerStep> values){
        ArgumentNullException.ThrowIfNull(values);var copy=values.ToArray();_=Sbp2HidCodec.EncodeSequence(copy);
        return new(NativeOrderStepKind.ControllerSequence,[],copy,0,[]);
    }
    public static NativeOrderStep AssertHeap(uint offset,ReadOnlySpan<byte> expected){
        if(expected.Length is <1 or >4096||offset>uint.MaxValue-(uint)(expected.Length-1))throw new ArgumentException("Invalid assertion range.");
        return new(NativeOrderStepKind.AssertHeap,[],[],offset,expected.ToArray());
    }
    internal byte[] Encode(Sbp2DeviceIdentity identity)=>Kind switch{
        NativeOrderStepKind.WriteVerified=>Sbp2WriteCodec.Encode(identity,Writes,true),
        NativeOrderStepKind.ControllerSequence=>Sbp2HidCodec.EncodeSequence(Controller),
        NativeOrderStepKind.AssertHeap=>Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(Offset,(uint)Expected.Length)).Concat(Expected).ToArray(),
        _=>throw new InvalidOperationException("Unknown plan step.")
    };
}
public sealed class NativeOrderExecutionPlan
{
    internal NativeOrderStep[] Steps{get;}
    public int Count=>Steps.Length;
    public NativeOrderExecutionPlan(IEnumerable<NativeOrderStep> steps){
        ArgumentNullException.ThrowIfNull(steps);Steps=steps.Take(257).ToArray();
        if(Steps.Length is <1 or >256||Steps.Any(x=>x is null)||Steps.All(x=>x.Kind==NativeOrderStepKind.AssertHeap))
            throw new ArgumentException("Bounded plan with at least one mutation required.");
    }
    internal string Digest(Sbp2DeviceIdentity identity){
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write(1);writer.Write(Count);
        foreach(var step in Steps){var bytes=step.Encode(identity);writer.Write((int)step.Kind);writer.Write(bytes.Length);writer.Write(bytes);}
        writer.Flush();return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }
}
