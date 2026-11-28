using NUnit.Framework;
using SysBot.Base;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class OrderedRangeTests
{
    [Test]
    public async Task LegacyPreservesOrderAndValidatesBeforeTransmission()
    {
        var endpoint=new FakeUsbEndpoint{Respond=cmd=>{
            Assert.That(cmd,Is.EqualTo("peekMainMulti 0x0000000000000020 2 0x0000000000000010 1"));
            return new byte[]{2,3,1};
        }};
        using var client=new SwitchClient(new SwitchTransport(new SwitchUSBAsync(1,endpoint)));
        client.Connect();
        var ranges=new[]{new MemoryReadRange(0x20,2),new MemoryReadRange(0x10,1)};
        Assert.That(await client.Memory.ReadOrderedRangesAsync(SwitchOffsetType.Main,ranges),Is.EqualTo(new byte[]{2,3,1}));
        Assert.Throws<ArgumentException>(()=>client.Memory.ReadOrderedRangesAsync(SwitchOffsetType.Main,new[]{ranges[0],ranges[0]}));
        Assert.Throws<ArgumentOutOfRangeException>(()=>client.Memory.ReadOrderedRangesAsync(SwitchOffsetType.Heap,new[]{new MemoryReadRange(uint.MaxValue,2)}));
        Assert.Throws<ArgumentOutOfRangeException>(()=>client.Memory.ReadOrderedRangesAsync(SwitchOffsetType.Main,new[]{new MemoryReadRange(1,0)}));
        Assert.Throws<ArgumentException>(()=>client.Memory.ReadOrderedRangesAsync(SwitchOffsetType.Main,new MemoryReadRange[41]));
        Assert.That(endpoint.Commands.Count,Is.EqualTo(1));
    }
}
