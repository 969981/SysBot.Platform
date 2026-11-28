using System.Buffers.Binary;
using NUnit.Framework;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class Sbp2FreezeOwnershipCodecTests
{
    private static Sbp2FreezeRequest Request=>new(Sbp2FreezeOperation.Acquire,new(1,2),3,1,new(4,5));
    private static byte[] Ack(uint result=1,uint state=3,ulong generation=2)
    {
        var b=Sbp2FreezeOwnershipCodec.Encode(Request);
        BinaryPrimitives.WriteUInt32LittleEndian(b,result);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4),state);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(32),generation);
        return b;
    }
    [Test]
    public void SharedNativeWireVector()
    {
        Assert.That(Convert.ToHexString(Sbp2FreezeOwnershipCodec.Encode(Request)),Is.EqualTo("0100000000000000010000000000000002000000000000000300000000000000010000000000000004000000000000000500000000000000"));
        Assert.That(Sbp2FreezeOwnershipCodec.Decode(Ack(),Request).Evidence,Is.EqualTo(Sbp2FreezeEvidence.Owned));
    }
    [TestCase(55)]
    [TestCase(57)]
    public void RejectsWrongLength(int size)=>Assert.Throws<InvalidDataException>(()=>Sbp2FreezeOwnershipCodec.Decode(new byte[size],Request));
    [TestCase(1u,1u,2ul)]
    [TestCase(1u,3u,1ul)]
    [TestCase(3u,3u,1ul)]
    [TestCase(99u,3u,2ul)]
    [TestCase(0u,3u,2ul)]
    public void RejectsInconsistentAck(uint result,uint state,ulong generation)
        =>Assert.Throws<InvalidDataException>(()=>Sbp2FreezeOwnershipCodec.Decode(Ack(result,state,generation),Request));
    [Test]
    public void RejectsForeignTokenAndWrongIncarnation()
    {
        var b=Ack();b[40]=9;Assert.Throws<InvalidDataException>(()=>Sbp2FreezeOwnershipCodec.Decode(b,Request));
        b=Ack();b[8]=9;Assert.Throws<InvalidDataException>(()=>Sbp2FreezeOwnershipCodec.Decode(b,Request));
    }
    [Test]
    public void ObserveCanRecoverLostAckWithoutRepeatingMutation()
    {
        var r=Request with{Operation=Sbp2FreezeOperation.Observe,Generation=0};
        var a=Sbp2FreezeOwnershipCodec.Decode(Ack(0,3,2),r);
        Assert.That(a.Generation,Is.EqualTo(2));
        Assert.That(a.Evidence,Is.EqualTo(Sbp2FreezeEvidence.Owned));
        Assert.That(Sbp2FreezeOwnershipCodec.Decode(Ack(3,3,2),Request).Result,Is.EqualTo(Sbp2FreezeResult.Stale));
    }
    [Test]
    public void MismatchedIdentityCannotClaimOwnership()
    {
        var b=Ack(2,0,1);b[8]=9;
        Assert.That(Sbp2FreezeOwnershipCodec.Decode(b,Request).Evidence,Is.EqualTo(Sbp2FreezeEvidence.Unknown));
        b[4]=3;Assert.Throws<InvalidDataException>(()=>Sbp2FreezeOwnershipCodec.Decode(b,Request));
    }
    [Test]
    public void RejectsInvalidRequestGenerationOrToken()
    {
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeOwnershipCodec.Encode(Request with{Generation=0}));
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeOwnershipCodec.Encode(Request with{Token=default}));
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeOwnershipCodec.Encode(Request with{Operation=Sbp2FreezeOperation.Observe}));
    }
    [Test]
    public void ReleaseRequiresActiveVerifiedPostState()
    {
        var r=Request with{Operation=Sbp2FreezeOperation.Release,Generation=2};
        Assert.That(Sbp2FreezeOwnershipCodec.Decode(Ack(1,1,3),r).Evidence,Is.EqualTo(Sbp2FreezeEvidence.Active));
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeOwnershipCodec.Decode(Ack(1,3,3),r));
    }
}
