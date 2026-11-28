using NUnit.Framework;
using SkiaSharp;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class AcnhLoadingScreenClassifierTests
{
    private static byte[] Frame(byte value,int width=1280,int height=720){
        using var image=new SKBitmap(width,height);
        image.Erase(new SKColor(value,value,value));
        using var encoded=image.Encode(SKEncodedImageFormat.Jpeg,100)??throw new InvalidDataException("Fixture JPEG encoding failed.");
        return encoded.ToArray();
    }
    [TestCase(0,true)]
    [TestCase(2,true)]
    [TestCase(4,true)]
    [TestCase(8,false)]
    [TestCase(180,false)]
    public void RealJpegUsesSourceDerivedColorRule(byte value,bool expected)
    {
        Assert.That(new AcnhLoadingScreenClassifier(1280,720).IsLoading(Frame(value)),Is.EqualTo(expected));
    }
    [Test]
    public void RejectsWrongGeometryAndCorruptEnvelope()
    {
        var c=new AcnhLoadingScreenClassifier(1280,720);
        Assert.Throws<InvalidDataException>(()=>c.IsLoading(Frame(2,640,480)));
        Assert.Throws<InvalidDataException>(()=>c.IsLoading(new byte[]{255,216,0,255,217}));
        Assert.Throws<InvalidDataException>(()=>c.IsLoading(new byte[]{1,2,3}));
        Assert.Throws<ArgumentOutOfRangeException>(()=>new AcnhLoadingScreenClassifier(274,720));
    }
}
