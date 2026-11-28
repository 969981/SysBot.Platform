using NUnit.Framework;
using SysBot.Base;
using SysBot.Platform.Imaging;

namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class GeneralUtilitiesTests
{
    [Test]
    public void OffsetDelegatesAndArrayOverloadsPreserveWireBytes()
    {
        byte[] data={0x12,0xAB};ulong address=0x1234;
        foreach(var t in Enum.GetValues<SwitchOffsetType>()){
            ICommandBuilder builder=t switch{SwitchOffsetType.Heap=>SwitchOffsetTypeUtil.Heap,SwitchOffsetType.Main=>SwitchOffsetTypeUtil.Main,_=>SwitchOffsetTypeUtil.Absolute};
            foreach(bool crlf in new[]{true,false}){
                var offsets=new Dictionary<ulong,int>{{address,2}};
                Assert.That(t.GetReadMethod(crlf)(address,2),Is.EqualTo(builder.Peek(address,2,crlf)));
                Assert.That(t.GetReadMultiMethod(crlf)(offsets),Is.EqualTo(builder.PeekMulti(offsets,crlf)));
                Assert.That(t.GetWriteMethod(crlf)(address,data),Is.EqualTo(builder.Poke(address,data,crlf)));
                Assert.That(SwitchCommand.Poke((uint)address,data,crlf),Is.EqualTo(SwitchCommand.Poke((uint)address,data.AsSpan(),crlf)));
                Assert.That(SwitchCommand.PokeMain(address,data,crlf),Is.EqualTo(SwitchCommand.PokeMain(address,data.AsSpan(),crlf)));
                Assert.That(SwitchCommand.PokeAbsolute(address,data,crlf),Is.EqualTo(SwitchCommand.PokeAbsolute(address,data.AsSpan(),crlf)));
            }
        }
        Assert.Throws<ArgumentOutOfRangeException>(()=>SwitchOffsetType.Heap.GetReadMethod()(0x100000000,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>((SwitchOffsetType)99).GetReadMethod());
    }
    [Test]
    public void MeanAndPixelMatchersAreDistinctAndBounded()
    {
        var frame=new Rgb24Frame(2,1,new byte[]{0,100,200,200,100,0});
        var whole=new ImageRegion(0,0,2,1);
        var target=new RgbColor(100,100,100);
        var color=RegionAnalysis.CompareColor(frame,new(whole,target,0));
        Assert.That(color.Mean,Is.EqualTo(new MeanRgb(100,100,100)));
        Assert.That(color.Distance,Is.Zero);
        Assert.That(color.Matches,Is.True);
        var refFrame=new Rgb24Frame(2,1,new byte[]{100,100,100,100,100,100});
        Assert.That(RegionAnalysis.ComparePixels(frame,refFrame,whole,0).Fraction,Is.Zero);
        Assert.That(RegionAnalysis.AllRegionsMatch(frame,new[]{new ColorRegionRule(new(0,0,1,1),new(0,100,200),0),new ColorRegionRule(new(1,0,1,1),new(200,100,0),0)}),Is.True);
        Assert.That(RegionAnalysis.AllRegionsMatch(frame,new[]{new ColorRegionRule(whole,target,0),new ColorRegionRule(new(0,0,1,1),target,0)}),Is.False);
        Assert.Throws<ArgumentException>(()=>RegionAnalysis.AllRegionsMatch(frame,Array.Empty<ColorRegionRule>()));
        Assert.Throws<ArgumentException>(()=>RegionAnalysis.Average(frame,new(1,0,2,1)));
        Assert.Throws<ArgumentException>(()=>RegionAnalysis.Average(new(2,1,new byte[5]),whole));
        Assert.Throws<ArgumentOutOfRangeException>(()=>RegionAnalysis.CompareColor(frame,new(whole,target,256)));
        Assert.That(new MeanRgb(101,102,103).Distance(target),Is.EqualTo(6));
    }
}
