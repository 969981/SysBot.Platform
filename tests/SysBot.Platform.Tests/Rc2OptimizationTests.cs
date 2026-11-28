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
    [Test]
    public void StreamingHexHandlesEveryFragmentBoundary()
    {
        byte[] frame="aB0123FF00\n"u8.ToArray();
        for(int split=0;split<=frame.Length;split++){
            var decoder=new StreamingHexFrame(frame.Length);
            if(split!=0)decoder.Append(frame.AsSpan(0,split));
            if(split!=frame.Length)decoder.Append(frame.AsSpan(split));
            Assert.That(decoder.Finish(),Is.EqualTo(new byte[]{171,1,35,255,0}));
        }
        var single=new StreamingHexFrame(frame.Length);
        foreach(byte b in frame)single.Append(new[]{b});
        Assert.That(single.Finish(),Is.EqualTo(new byte[]{171,1,35,255,0}));
        foreach(string invalid in new[]{"A\n","AZ\n","AB\nX","ABCD"}){
            var d=new StreamingHexFrame(invalid.Length);
            Assert.Throws<InvalidDataException>(()=>d.Append(Encoding.ASCII.GetBytes(invalid)));
            Assert.Throws<InvalidOperationException>(()=>d.Finish());
        }
    }
    [TestCase(0)]
    [TestCase(1)]
    public async Task UsbPacingPreservesFragmentedFramesAndFaultIsolation(int delay)
    {
        var endpoint=new FakeUsbEndpoint{ReadFragment=1,Respond=_=>new byte[]{1,2}};
        var usb=new SwitchUSBAsync(1,endpoint);
        Assert.That(usb.InitialReadDelayMilliseconds,Is.EqualTo(1));
        usb.InitialReadDelayMilliseconds=delay;usb.Connect();
        try{
            Assert.That(await usb.ReadBytesMainAsync(0x10,2,default),Is.EqualTo(new byte[]{1,2}));
            endpoint.ZeroRead=true;
            Assert.ThrowsAsync<IOException>(async()=>await usb.ReadBytesMainAsync(0x10,2,default));
            Assert.That(usb.Connected,Is.False);
            Assert.Throws<ArgumentOutOfRangeException>(()=>usb.InitialReadDelayMilliseconds=2);
        }finally{usb.Disconnect();}
    }
}
