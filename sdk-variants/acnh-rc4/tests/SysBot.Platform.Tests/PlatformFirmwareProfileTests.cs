using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class PlatformFirmwareProfileTests
{
    [Test]
    public void LegacyProfilesDoNotClaimPlatformExtensions()
    {
        var legacy = new BotbaseCapabilities(BotbaseProfile.KoiUsb25);
        var next = new BotbaseCapabilities(BotbaseProfile.PlatformUsb1);
        Assert.That(legacy.GetAvailability("getCapabilities"), Is.EqualTo(CommandAvailability.Unsupported));
        Assert.That(legacy.GetAvailability("getBuildID"), Is.EqualTo(CommandAvailability.KnownDefect));
        Assert.That(next.GetAvailability("getCapabilities"), Is.EqualTo(CommandAvailability.StaticCandidate));
        Assert.That(next.GetAvailability("getBuildID"), Is.EqualTo(CommandAvailability.StaticCandidate));
        Assert.That(next.IsReadOnly("getProtocolVersion"), Is.True);
        Assert.That(next.UseCRLF, Is.False);
    }

    [Test]
    public async Task FixedUsbResponsesThroughRealSdkAndMockEndpoint()
    {
        byte[] build = {1,2,3,4,5,6,7,8};
        byte[] icon = {255,216,255,217};
        var endpoint = new FakeUsbEndpoint
        {
            Respond = cmd => cmd switch
            {
                "getCapabilities" => Encoding.ASCII.GetBytes("platform=1;protocol=1;mode=usb\0"),
                "getProtocolVersion" => new byte[] {49,0},
                "getBuildID" => build,
                "freezeCount" => new byte[] {3,0,0,0},
                "game icon" => icon,
                _ => throw new InvalidDataException(cmd)
            }
        };
        using var client = new SwitchClient(new SwitchTransport(new SwitchUSBAsync(1, endpoint), BotbaseProfile.PlatformUsb1));
        client.Connect();
        Assert.That(await client.Device.GetProtocolVersionAsync(), Is.EqualTo("1"));
        Assert.That(await client.Device.GetCapabilitiesAsync(), Does.Contain("mode=usb"));
        Assert.That(await client.Device.GetBuildIdAsync(), Is.EqualTo(build));
        Assert.That(await client.Freeze.CountAsync(), Is.EqualTo(3));
        Assert.That(await client.Device.GetGameIconAsync(), Is.EqualTo(icon));
        Assert.That(endpoint.Commands.Count, Is.EqualTo(5));
    }

    [Test]
    public void InvalidCandidateResponseDoesNotDecodeAsSuccess()
    {
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.BuildId(new byte[1], false, true));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.FreezeCount(new byte[0], false, true));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.GameIcon(new byte[0], false, true));
    }
}
