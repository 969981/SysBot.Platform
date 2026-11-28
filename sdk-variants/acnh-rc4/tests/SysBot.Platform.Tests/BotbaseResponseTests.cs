using System;
using System.IO;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class BotbaseResponseTests
{
    [Test]
    public void NativeNumericTypesMatchBothTransports()
    {
        Assert.That(BotbaseResponse.HexUInt64("0100000000000001\n"u8, true), Is.EqualTo(0x0100000000000001UL));
        Assert.That(BotbaseResponse.HexUInt64(new byte[] {1,0,0,0,0,0,0,1}, false), Is.EqualTo(0x0100000000000001UL));
        Assert.That(BotbaseResponse.Int32("-1\r\n"u8, true), Is.EqualTo(-1));
        Assert.That(BotbaseResponse.Int32(new byte[] {255,255,255,255}, false), Is.EqualTo(-1));
        Assert.That(BotbaseResponse.Boolean("1\n"u8, true), Is.True);
        Assert.That(BotbaseResponse.Boolean(new byte[] {0}, false), Is.False);
        Assert.That(BotbaseResponse.FreezeCount("0A\n"u8, true), Is.EqualTo(10));
        Assert.That(BotbaseResponse.BatteryPercent("81\n"u8, true), Is.EqualTo(81));
    }

    [Test]
    public void IdentityAndImageResponsesAreStrict()
    {
        Assert.That(BotbaseResponse.BuildId("0123456789ABCDEF\n"u8, true), Has.Length.EqualTo(8));
        Assert.That(BotbaseResponse.GameIcon("FFD8FFD9\n"u8, true), Is.EqualTo(new byte[] {255,216,255,217}));
        Assert.That(BotbaseResponse.Text("2.5\0"u8, false, 32), Is.EqualTo("2.5"));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.HexUInt64("1234\n"u8, true));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.BuildId("0123\n"u8, true));
        Assert.Throws<NotSupportedException>(() => BotbaseResponse.BuildId(new byte[] {1}, false));
        Assert.Throws<NotSupportedException>(() => BotbaseResponse.GameIcon(new byte[] {1}, false));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.Text(new byte[] {0xff, 0}, false, 32));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.Text("2.5"u8, false, 32));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.Int32("\n"u8, true));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.Boolean("2\n"u8, true));
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.BatteryPercent("101\n"u8, true));
    }

    [Test]
    public void ClockMixedWidthErrorsAreNotReportedAsSuccess()
    {
        Assert.That(BotbaseResponse.ClockTime("0\n"u8, true).ErrorOrAmbiguous, Is.True);
        Assert.That(BotbaseResponse.ClockTime(new byte[] {0,0}, false).ErrorOrAmbiguous, Is.True);
        Assert.That(BotbaseResponse.ClockTime("100\n"u8, true).Value, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(100)));
        Assert.That(BotbaseResponse.ClockTime(new byte[] {100,0,0,0,0,0,0,0}, false).Value, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(100)));
        Assert.That(BotbaseResponse.ClockResult(new byte[] {0,0,0,0}, false, true), Is.False);
        Assert.That(BotbaseResponse.ClockResult(new byte[] {1,0}, false), Is.True);
        Assert.Throws<InvalidDataException>(() => BotbaseResponse.ClockResult(new byte[] {1,0,0,0}, false, true));
    }
}
