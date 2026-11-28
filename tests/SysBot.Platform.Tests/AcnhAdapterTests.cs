using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class AcnhAdapterTests
{
    [Test]
    public void DecoderBridgeValidatesEnvelopeAndReturnedDimensions()
    {
        var jpeg=new byte[]{255,216,255,217};
        var bridge=new DelegateJpegDecoder(bytes=>new RgbFrame(1,1,new byte[]{1,2,3}));
        Assert.That(bridge.Decode(jpeg).Pixels.Length,Is.EqualTo(3));
        Assert.Throws<InvalidDataException>(()=>bridge.Decode(new byte[4]));
        var broken=new DelegateJpegDecoder(_=>new RgbFrame(1,1,new byte[2]));
        Assert.Throws<InvalidDataException>(()=>broken.Decode(jpeg));
    }
    [Test]
    public void RegionComparisonUsesActualRgbChannels()
    {
        var reference=new RgbFrame(2,2,new byte[12]);
        byte[] bytes={0,0,0,0,20,0,0,0,0,0,0,4};
        var actual=new RgbFrame(2,2,bytes);
        Assert.That(RegionMatcher.Compare(actual,reference,new(0,0,2,2),4).Fraction,Is.EqualTo(.75));
        Assert.That(RegionMatcher.Compare(actual,reference,new(1,0,1,2),4).Fraction,Is.EqualTo(.5));
        Assert.That(RegionMatcher.Compare(actual,reference,new(0,0,2,2),20).Fraction,Is.EqualTo(1));
        Assert.Throws<ArgumentException>(()=>RegionMatcher.Compare(actual,reference,new(1,0,2,2),4));
        Assert.Throws<ArgumentException>(()=>RegionMatcher.Compare(new(2,2,new byte[11]),reference,new(0,0,1,1),0));
    }
}
