using System.Buffers.Binary;
using NUnit.Framework;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class Sbp2FreezeMapCodecTests
{
    private static Sbp2FreezeMapRequest Put=>new(Sbp2FreezeMapOperation.Put,new(1,2),3,4,8,new byte[]{1,2,3,4});
    private static byte[] Ack(uint result=1,uint evidence=1,ulong generation=5,uint count=1,uint bytes=4){
        var b=Sbp2FreezeMapCodec.Encode(Put).AsSpan(0,48).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(b,result);BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4),evidence);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(32),generation);BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(40),count);BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(44),bytes);return b;
    }
    [Test] public void SharedNativeVector(){
        var b=Sbp2FreezeMapCodec.Encode(Put);
        Assert.That(Convert.ToHexString(b),Is.EqualTo("01000000040000000100000000000000020000000000000003000000000000000400000000000000080000000000000001020304"));
        Assert.That(Sbp2FreezeMapCodec.Decode(Ack(),Put).Generation,Is.EqualTo(5));
    }
    [TestCase(1u,1u,4ul,1u,4u)]
    [TestCase(1u,2u,5ul,1u,4u)]
    [TestCase(1u,1u,5ul,0u,0u)]
    [TestCase(1u,1u,5ul,256u,256u)]
    [TestCase(1u,1u,5ul,1u,65537u)]
    [TestCase(3u,1u,4ul,1u,4u)]
    [TestCase(7u,1u,4ul,1u,4u)]
    public void RejectsInvalidAck(uint result,uint evidence,ulong generation,uint count,uint bytes)
        =>Assert.Throws<InvalidDataException>(()=>Sbp2FreezeMapCodec.Decode(Ack(result,evidence,generation,count,bytes),Put));
    [Test] public void RejectsInvalidPut(){
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeMapCodec.Encode(Put with{Offset=ulong.MaxValue}));
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeMapCodec.Encode(Put with{Generation=0}));
        Assert.Throws<ArgumentException>(()=>Sbp2FreezeMapCodec.Encode(Put with{Data=new byte[4097]}));
    }
    [Test] public void CountAndClearRequireDifferentGenerations(){
        var count=Put with{Operation=Sbp2FreezeMapOperation.Count,Offset=0,Data=default,Generation=0};
        var clear=count with{Operation=Sbp2FreezeMapOperation.Clear,Generation=4};
        Assert.That(Sbp2FreezeMapCodec.Encode(count).Length,Is.EqualTo(48));
        Assert.That(Sbp2FreezeMapCodec.Decode(Ack(0,2,4,0,0),count).Count,Is.Zero);
        Assert.That(Sbp2FreezeMapCodec.Decode(Ack(1,2,5,0,0),clear).Count,Is.Zero);
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeMapCodec.Decode(Ack(),clear));
    }
    [Test] public void ForeignIdentityCannotClaimApplied(){
        var b=Ack();b[8]=9;Assert.Throws<InvalidDataException>(()=>Sbp2FreezeMapCodec.Decode(b,Put));
        b=Ack(2,0,4,0,0);b[8]=9;Assert.That(Sbp2FreezeMapCodec.Decode(b,Put).Result,Is.EqualTo(Sbp2FreezeMapResult.IdentityMismatch));
    }
}
