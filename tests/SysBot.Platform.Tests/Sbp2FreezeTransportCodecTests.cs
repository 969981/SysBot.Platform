using System.Buffers.Binary;
using NUnit.Framework;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class Sbp2FreezeTransportCodecTests
{
    private static Sbp2FreezeMapRequest Count=>new(Sbp2FreezeMapOperation.Count,new(1,2),3,0,0,default);
    private static void U32(byte[] b,int o,uint n)=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o),n);
    private static void U64(byte[] b,int o,ulong n)=>BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(o),n);
    private static byte[] Snapshot(){
        var b=new byte[Sbp2FreezeTransportCodec.SnapshotSize];
        U32(b,4,1);U64(b,8,1);U64(b,16,2);U64(b,24,3);U64(b,32,4);U32(b,40,1);U32(b,44,4);
        U64(b,48,8);U32(b,56,4);new byte[]{1,2,3,4}.CopyTo(b,48+255*16);return b;
    }
    [Test] public void FullSnapshotReturnsExactData(){
        var s=Sbp2FreezeTransportCodec.DecodeSnapshot(Snapshot(),Count);
        Assert.That(s.Items.Count,Is.EqualTo(1));Assert.That(s.Items[0].Offset,Is.EqualTo(8ul));
        Assert.That(s.Items[0].Data,Is.EqualTo(new byte[]{1,2,3,4}));
    }
    [TestCase(60)]
    [TestCase(64)]
    [TestCase(69663)]
    public void RejectsReservedAndPadding(int offset){
        var b=Snapshot();b[offset]=1;
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeTransportCodec.DecodeSnapshot(b,Count));
    }
    [Test] public void RejectsOverlappingSnapshot(){
        var b=Snapshot();U32(b,40,2);U32(b,44,8);U64(b,64,10);U32(b,72,4);
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeTransportCodec.DecodeSnapshot(b,Count));
    }
    [Test] public void IdentityEchoMustMatchExpectedPidAndTitle(){
        var b=new byte[48];U64(b,0,1);U64(b,8,2);U64(b,16,3);U64(b,24,4);U64(b,32,5);U64(b,40,6);
        Assert.That(Sbp2FreezeTransportCodec.DecodeIdentity(b,5,6).Process,Is.EqualTo(3ul));
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeTransportCodec.DecodeIdentity(b,7,6));
        Assert.That(Sbp2FreezeTransportCodec.EncodeIdentity(5,6,false)[0],Is.EqualTo(1));
    }
    [Test] public void NegotiationRequiresIdentityWriteAckAndSnapshotCapacity(){
        var b=new byte[16];U32(b,0,8192);U32(b,4,2097152);
        Assert.Throws<InvalidDataException>(()=>Sbp2PayloadCodec.DecodeNegotiation(b));
        U32(b,0,8192+256+32);U32(b,4,65536);
        Assert.Throws<InvalidDataException>(()=>Sbp2PayloadCodec.DecodeNegotiation(b));
        U32(b,4,69664);Assert.That(Sbp2PayloadCodec.DecodeNegotiation(b).Capabilities.HasFlag(Sbp2Capability.FreezeOwnership),Is.True);
    }
}
