using NUnit.Framework;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class Sbp2WriteCodecTests
{
    private static Sbp2DeviceIdentity Expected=>new(1,2,0,3,4,new string('A',64));
    [Test]
    public void EncodeAndValidateWholeBatch()
    {
        var body=Sbp2WriteCodec.Encode(Expected,new[]{new Sbp2WriteItem(16,new byte[]{1}),new Sbp2WriteItem(18,new byte[]{2})},true);
        Assert.That(body,Has.Length.EqualTo(106));
        Assert.That(Sbp2WriteCodec.TryValidate(Sbp2Command.WriteBatch,body,1024,out int count,out bool verify),Is.True);
        Assert.That(count,Is.EqualTo(2));Assert.That(verify,Is.True);
        Assert.That(Sbp2WriteCodec.TryValidate(Sbp2Command.WriteMemory,body,1024,out _,out _),Is.False);
        Assert.Throws<ArgumentException>(()=>Sbp2WriteCodec.Encode(Expected,new[]{new Sbp2WriteItem(16,new byte[2]),new Sbp2WriteItem(17,new byte[1])},true));
        Assert.Throws<ArgumentException>(()=>Sbp2WriteCodec.Encode(Expected,new[]{new Sbp2WriteItem(ulong.MaxValue,new byte[2])},true));
    }
    [Test]
    public void AckDoesNotHidePartialOrUncertainOutcome()
    {
        var result=Sbp2WriteCodec.Decode(Convert.FromHexString("02000000020000000200000003000000"),2,true);
        Assert.That(result.AllSucceeded,Is.False);
        Assert.That(result.Items,Is.EqualTo(new[]{Sbp2WriteItemStatus.Verified,Sbp2WriteItemStatus.OutcomeUnknown}));
        Assert.Throws<InvalidDataException>(()=>Sbp2WriteCodec.Decode(Convert.FromHexString("00000000020000000200000003000000"),2,true));
        Assert.Throws<InvalidDataException>(()=>Sbp2WriteCodec.Decode(Convert.FromHexString("01000000020000000200000000000000"),2,true));
    }
}
