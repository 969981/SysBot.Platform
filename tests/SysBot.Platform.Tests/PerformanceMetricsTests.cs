using System.IO;
using System.Text;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class PerformanceMetricsTests
{
    [Test]
    public async Task MetricsAreOptInAndFirmwareExtensionRequiresCapability()
    {
        string frame = "M1" + string.Concat(Enumerable.Range(1,15).Select(i => i.ToString("x16")));
        var endpoint = new FakeUsbEndpoint
        {
            Respond = cmd => cmd switch
            {
                "getCapabilities" => Encoding.ASCII.GetBytes("platform=1;protocol=1;mode=usb;metrics=1\0"),
                "getPerformanceMetrics" => Encoding.ASCII.GetBytes(frame + "\0"),
                _ when cmd.StartsWith("peekMain ") => new byte[]{1,2},
                _ => throw new InvalidDataException(cmd)
            }
        };
        using var c = new SwitchClient(new SwitchTransport(new SwitchUSBAsync(1,endpoint),BotbaseProfile.PlatformUsb1));
        c.Connect();
        await c.Memory.ReadMainAsync(0x10,2);
        Assert.That(c.Performance.Snapshot().Operations,Is.Zero);
        c.Performance.Enabled=true;
        await c.Memory.ReadMainAsync(0x10,2);
        var snapshot=c.Performance.Snapshot();
        Assert.That(snapshot.Operations,Is.EqualTo(1));
        Assert.That(snapshot.ResponseBytes,Is.EqualTo(2));
        var firmware=await c.Device.GetPerformanceMetricsAsync();
        Assert.That(firmware.Dispatch.Count,Is.EqualTo(1));
        Assert.That(firmware.Sink.Nanoseconds,Is.EqualTo(14));
        Assert.That(firmware.FailureEvents,Is.EqualTo(15));
        endpoint.Respond = _ => "platform=1;protocol=1;mode=usb\0"u8.ToArray();
        Assert.ThrowsAsync<NotSupportedException>(async ()=>await c.Device.GetPerformanceMetricsAsync());
        Assert.That(endpoint.Commands.Count(x=>x=="getPerformanceMetrics"),Is.EqualTo(1));
        Assert.Throws<InvalidDataException>(()=>FirmwarePerformanceSnapshot.Parse("M1"));
    }

    [Test]
    public void LegacyNeverProbesExtension()
    {
        var endpoint=new FakeUsbEndpoint();
        using var c=new SwitchClient(new SwitchTransport(new SwitchUSBAsync(1,endpoint)));
        c.Connect();
        Assert.ThrowsAsync<NotSupportedException>(async ()=>await c.Device.GetPerformanceMetricsAsync());
        Assert.That(endpoint.Commands,Is.Empty);
    }
}
