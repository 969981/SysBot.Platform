using System.Text;
using NUnit.Framework;
using SysBot.Base;
using SysBot.Platform.Imaging;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class Rc2OptimizationTests
{
    [Test]
    public void WireEncodingMatchesHistoricalFormat()
    {
        foreach(int size in new[]{0,1,7,32,255,4096}){
            var data=Enumerable.Range(0,size).Select(x=>(byte)x).ToArray();
            foreach(bool crlf in new[]{true,false}){
                string tail=crlf?"\r\n":"",hex=Convert.ToHexString(data);
                Assert.That(SwitchCommand.Poke(0x1234,data,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("poke 0x00001234 0x"+hex+tail)));
                Assert.That(SwitchCommand.PokeMain(0x1234,data,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pokeMain 0x0000000000001234 0x"+hex+tail)));
                Assert.That(SwitchCommand.PokeAbsolute(0x1234,data,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pokeAbsolute 0x0000000000001234 0x"+hex+tail)));
                Assert.That(SwitchCommand.PointerPoke(new long[]{-8,16},data,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pointerPoke 0x"+hex+" -8 16"+tail)));
            }
        }
    }
    [Test]
    public void HistoricalIntegerAverageAndInclusiveBounds()
    {
        var f=new Rgb24Frame(2,1,new byte[]{0,10,255,1,11,254});
        var r=new ImageRegion(0,0,2,1);
        Assert.That(RegionAnalysis.GetColorOfRect(f,r),Is.EqualTo(new RgbColor(0,10,254)));
        var rule=new ColorRegionRule(r,new(1,11,255),1);
        Assert.That(RegionAnalysis.CompareColorLegacy2026(f,rule).Matches,Is.True);
        Assert.That(RegionAnalysis.CompareColorLegacy2026(f,rule).Distance,Is.EqualTo(3));
        Assert.That(RegionAnalysis.CompareColorLegacy2026(f,new(r,new(0,10,254),0)).Matches,Is.True);
        Assert.That(RegionAnalysis.CompareColor(f,new(r,new(0,10,254),0)).Matches,Is.False);
        Assert.That(RegionAnalysis.AllRegionsMatchLegacy2026(f,new[]{rule,new ColorRegionRule(r,new(0,10,254),0)}),Is.True);
    }
}
