using System.Buffers.Binary;
using NUnit.Framework;
using SysBot.Base.Protocol;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class Sbp2FreezeMapV2CodecTests
{
    private static Sbp2FreezeMapV2Manifest Manifest(uint total)=>new(new(1,2),3,4,new(5,6),4096,total,0x12345678);
    [Test] public void KnownCrcAndFullField()
    {
        Assert.That(Sbp2FreezeMapV2Codec.ComputeCrc32("123456789"u8),Is.EqualTo(0xCBF43926u));
        Assert.That(Sbp2FreezeMapV2Codec.ExpectedChunk(344064,83),Is.EqualTo(4096));
        Assert.That(Sbp2FreezeMapV2Codec.ExpectedChunk(344064,84),Is.Zero);
    }
    [Test] public void ManifestWireAndFinalShortChunk()
    {
        var m=Manifest(4101);var q=new Sbp2FreezeMapV2Request(Sbp2FreezeMapV2Operation.Stage,m,1,new byte[]{1,2,3,4,5});
        byte[] b=Sbp2FreezeMapV2Codec.Encode(q);
        Assert.That(b.Length,Is.EqualTo(85));Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(b),Is.EqualTo(1u));
        Assert.That(BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(40)),Is.EqualTo(5ul));
        Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(64)),Is.EqualTo(4101u));
        Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(72)),Is.EqualTo(1u));
        Assert.That(b.AsSpan(76,4).ToArray(),Is.EqualTo(new byte[4]));
        Assert.That(b.AsSpan(80).ToArray(),Is.EqualTo(new byte[]{1,2,3,4,5}));
    }
    [Test] public void RejectsOversizeAndInvalidIndex()
    {
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeMapV2Codec.Encode(new(Sbp2FreezeMapV2Operation.Begin,Manifest(524289),0,default)));
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeMapV2Codec.Encode(new(Sbp2FreezeMapV2Operation.Stage,Manifest(5),1,new byte[5])));
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeMapV2Codec.Encode(new(Sbp2FreezeMapV2Operation.Commit,Manifest(5),0,new byte[1])));
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeMapV2Codec.Encode(new(Sbp2FreezeMapV2Operation.Begin,Manifest(5) with{Offset=ulong.MaxValue},0,default)));
    }

    internal static byte[] CommittedAck(Sbp2FreezeMapV2Manifest m)
    {
        var b=new byte[96];Sbp2FreezeMapV2Codec.Encode(new(Sbp2FreezeMapV2Operation.Status,m,0,default)).AsSpan(8,64).CopyTo(b.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4),3);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(72),m.Total);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(76),(m.Total+4095)/4096);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(80),m.Generation+1);return b;
    }
    [Test] public void StatusAcceptsOnlyMatchingCommitReceipt()
    {
        var m=Manifest(344064);var q=new Sbp2FreezeMapV2Request(Sbp2FreezeMapV2Operation.Status,m,0,default);
        var ack=Sbp2FreezeMapV2Codec.DecodeAck(CommittedAck(m),q);
        Assert.That(ack.State,Is.EqualTo(Sbp2FreezeMapV2State.Committed));
        Assert.That(ack.Count,Is.EqualTo(84));
        Assert.That(ack.CurrentGeneration,Is.EqualTo(5));
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeMapV2Codec.DecodeAck(CommittedAck(m with{Token=new(7,8)}),q));
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeMapV2Codec.DecodeAck(CommittedAck(m),q with{Operation=Sbp2FreezeMapV2Operation.Begin}));
    }
    [TestCase(72)]
    [TestCase(76)]
    [TestCase(80)]
    [TestCase(88)]
    public void RejectsInvalidReceiptFields(int offset)
    {
        var m=Manifest(5);var b=CommittedAck(m);b[offset]^=1;
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeMapV2Codec.DecodeAck(b,new(Sbp2FreezeMapV2Operation.Status,m,0,default)));
    }
}
