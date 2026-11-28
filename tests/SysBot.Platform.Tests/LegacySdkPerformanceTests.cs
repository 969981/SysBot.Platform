using System;
using System.Linq;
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
