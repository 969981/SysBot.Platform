using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using SysBot.Base;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class LegacySdkPerformanceTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void CommandEncodingPreservesBytesAndOwnership(bool crlf)
    {
        byte[] data=Enumerable.Range(0,4096).Select(i=>(byte)i).ToArray();
        string suffix=crlf?"\r\n":"";
        string hex=Convert.ToHexString(data);
        Assert.That(SwitchCommand.Poke(0x1234,data,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("poke 0x00001234 0x"+hex+suffix)));
        Assert.That(SwitchCommand.PokeMain(0x1234,data,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pokeMain 0x0000000000001234 0x"+hex+suffix)));
        Assert.That(SwitchCommand.PokeAbsolute(0x1234,data,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pokeAbsolute 0x0000000000001234 0x"+hex+suffix)));
        Assert.That(SwitchCommand.PointerPoke(new long[]{1,-2},data,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pointerPoke 0x"+hex+" 1 -2"+suffix)));
        byte[] first=SwitchCommand.GetBotbaseVersion(crlf); first[0]=0;
        Assert.That(SwitchCommand.GetBotbaseVersion(crlf),Is.EqualTo(Encoding.ASCII.GetBytes("getVersion"+suffix)));
    }
    [TestCase(false)]
    [TestCase(true)]
    public void MultiAndPointerEncodingPreserveOrderCultureAndSignedBounds(bool crlf)
    {
        var ranges = new Dictionary<ulong,int> { [ulong.MaxValue]=1, [0]=448, [0xAB]=16 };
        var chain = new long[] { long.MinValue, 0, 17, long.MaxValue };
        string suffix=crlf?"\r\n":"";
        string body=string.Concat(ranges.Select(z=>$" 0x{z.Key:X16} {z.Value}"));
        Assert.That(SwitchCommand.PeekMainMulti(ranges,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("peekMainMulti"+body+suffix)));
        Assert.That(SwitchCommand.PeekMulti(ranges,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("peekMulti"+body+suffix)));
        Assert.That(SwitchCommand.PeekAbsoluteMulti(ranges,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("peekAbsoluteMulti"+body+suffix)));
        string jumps=string.Concat(chain.Select(z=>$" {z}"));
        Assert.That(SwitchCommand.PointerPeek(chain,32,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pointerPeek 32"+jumps+suffix)));
        Assert.That(SwitchCommand.PointerAll(chain,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pointerAll"+jumps+suffix)));
        Assert.That(SwitchCommand.PointerRelative(chain,crlf),Is.EqualTo(Encoding.ASCII.GetBytes("pointerRelative"+jumps+suffix)));
    }

    [Test]
    public async Task MetricsRingIsBoundedAndDisabledDoesNotRecord()
    {
        var ep=new FakeUsbEndpoint{Respond=_=>new byte[]{1,2},ReadFragment=4};
        var usb=new SwitchUSBAsync(1,ep);
        usb.ConfigureReadPerformance(BotbaseProfile.PlatformUsb1,skipReadDelay:true);
        using var c=new SwitchClient(new SwitchTransport(usb,BotbaseProfile.PlatformUsb1));
        c.Connect();
        for(int i=0;i<100;++i) await c.Memory.ReadMainAsync(0,2);
        Assert.That(c.Performance.Snapshot().Operations,Is.Zero);
        c.Performance.Enabled=true;
        for(int i=0;i<1100;++i) Assert.That(await c.Memory.ReadMainAsync(0,2),Is.EqualTo(new byte[]{1,2}));
        var stats=c.Performance.Snapshot();
        Assert.That(stats.Operations,Is.EqualTo(1100));
        Assert.That(stats.SampleCount,Is.EqualTo(1024));
        Assert.That(stats.ResponseBytes,Is.EqualTo(2200));
        Assert.That(stats.Failures,Is.Zero);
        c.Performance.Enabled=false;
        await c.Memory.ReadMainAsync(0,2);
        Assert.That(c.Performance.Snapshot().Operations,Is.EqualTo(1100));
    }

    [Test]
    public async Task MetricsAreOptInAndCountReadOnlyQueries()
    {
        var ep=new FakeUsbEndpoint{Respond=_=>new byte[]{1,2}};
        using var c=new SwitchClient(new SwitchTransport(new SwitchUSBAsync(1,ep)));
        c.Connect();
        await c.Memory.ReadMainAsync(0,2);
        Assert.That(c.Performance.Snapshot().Operations,Is.Zero);
        c.Performance.Enabled=true;
        await c.Memory.ReadMainAsync(0,2);
        Assert.That(c.Performance.Snapshot().Operations,Is.EqualTo(1));
        Assert.That(c.Performance.Snapshot().ResponseBytes,Is.EqualTo(2));
    }
}
