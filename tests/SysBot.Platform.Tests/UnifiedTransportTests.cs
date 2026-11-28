using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class UnifiedTransportTests
{
    [Test]
    public void UsbHeaderAndFragmentedFrame()
    {
        Assert.That(UsbFrameCodec.RequestHeader(8), Is.EqualTo(new byte[] { 10, 0, 0, 0 }));
        byte[] wire = { 4, 0, 0, 0, 1, 2, 3, 4 };
        int position = 0;
        byte[] response = UsbFrameCodec.ReadFrame((target, offset, count, _) =>
        {
            int take = Math.Min(1, count);
            Array.Copy(wire, position, target, offset, take);
            position += take;
            return take;
        });
        Assert.That(response, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
    }

    [TestCase(-1)]
    [TestCase(16777217)]
    public void UsbInvalidLengthIsRejected(int size)
    {
        byte[] bytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes, size);
        Assert.Throws<InvalidDataException>(() => UsbFrameCodec.ReadFrame((b, o, c, _) =>
        { Array.Copy(bytes, 0, b, o, c); return c; }));
    }

    [Test]
    public void UsbZeroProgressAndShortPayloadAreRejected()
    {
        Assert.Throws<IOException>(() => UsbFrameCodec.ReadFrame((_, _, _, _) => 0));
        Assert.Throws<InvalidDataException>(() => UsbFrameCodec.RequireLength(new byte[1], 8));
    }

    [Test]
    public void UsbCancellationBeforeRead()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => UsbFrameCodec.ReadFrame((_, _, _, _) =>
            throw new Exception("Reader must not be invoked"), token: cts.Token));
    }

    [Test]
    public void TcpHexCodecRejectsMalformedFrame()
    {
        Assert.That(TcpFrameCodec.DecodeHex("01aF\n"u8, 2), Is.EqualTo(new byte[] { 1, 175 }));
        Assert.Throws<InvalidDataException>(() => TcpFrameCodec.DecodeHex("01\n"u8, 2));
        Assert.Throws<InvalidDataException>(() => TcpFrameCodec.DecodeHex("gg\n"u8, 1));
    }

    [Test]
    public void ProfilesRejectUnsupportedAndKnownDefects()
    {
        var original = new BotbaseCapabilities(BotbaseProfile.OriginalTcp25);
        var koi = new BotbaseCapabilities(BotbaseProfile.KoiUsb25);
        Assert.That(original.GetAvailability("getSwitchTime"), Is.EqualTo(CommandAvailability.Unsupported));
        Assert.That(koi.GetAvailability("getBuildID"), Is.EqualTo(CommandAvailability.KnownDefect));
        Assert.That(koi.GetAvailability("freezeCount"), Is.EqualTo(CommandAvailability.KnownDefect));
        Assert.That(koi.IsReadOnly("getSwitchTime"), Is.False);
        Assert.That(koi.GetAvailability("getReadPerf"), Is.EqualTo(CommandAvailability.Unsupported));
        Assert.That(koi.GetAvailability("peek"), Is.EqualTo(CommandAvailability.StaticCandidate));
    }

    [Test]
    public void ExtendedEncoderGoldenVectors()
    {
        string Text(byte[] b) => Encoding.ASCII.GetString(b);
        Assert.That(Text(SwitchCommand.Pointer(new long[] { 256, -8 })), Is.EqualTo("pointer 256 -8\r\n"));
        Assert.That(Text(SwitchCommand.PointerPeekMulti(new[] { (4, (System.Collections.Generic.IEnumerable<long>)new long[] { 256, 8 }), (8, (System.Collections.Generic.IEnumerable<long>)new long[] { 512, 16 }) }, false)), Is.EqualTo("pointerPeekMulti 4 256 8 * 8 512 16"));
        Assert.That(Text(SwitchCommand.ClickSequence("A,W100,B")), Is.EqualTo("clickSeq A,W100,B\r\n"));
        Assert.That(Text(SwitchCommand.TouchHold(100, 200, 15, false)), Is.EqualTo("touchHold 100 200 15"));
        Assert.That(Text(SwitchCommand.KeyMulti(new[] { (HidKeyboardKey)4, (HidKeyboardKey)5 })), Is.EqualTo("keyMulti 4 5\r\n"));
        Assert.That(Text(SwitchCommand.FreezeCount()), Is.EqualTo("freezeCount\r\n"));
        Assert.That(Text(SwitchCommand.Configure(SwitchConfigureParameter.freezeRate, 3)), Is.EqualTo("configure freezeRate 3\r\n"));
        Assert.That(Text(SwitchCommand.GetSystemLanguage(false)), Is.EqualTo("getSystemLanguage"));
        Assert.That(Text(SwitchCommand.SetSwitchTime(100, false)), Is.EqualTo("setSwitchTime 100"));
        Assert.Throws<ArgumentException>(() => SwitchCommand.ClickSequence("A\r\npeek"));
        Assert.Throws<ArgumentOutOfRangeException>(() => SwitchCommand.TouchHold(0, 0, 14));
        Assert.Throws<ArgumentOutOfRangeException>(() => SwitchCommand.Freeze(ulong.MaxValue, new byte[2]));
    }

    [Test]
    public void AdapterRejectsBeforeConnecting()
    {
        var transport = new SwitchTransport(new SwitchConnectionConfig { IP = "127.0.0.1", Protocol = SwitchProtocol.WiFi }, BotbaseProfile.OriginalTcp25);
        Assert.Throws<InvalidOperationException>(() => transport.SendAsync(SwitchCommand.Click(SwitchButton.A), false, CancellationToken.None));
        Assert.Throws<ArgumentException>(() => transport.SendAsync(SwitchCommand.GetTitleID(), true, CancellationToken.None));
        Assert.Throws<NotSupportedException>(() => transport.QueryAsync(SwitchCommand.GetSwitchTime(), true, CancellationToken.None));
        Assert.Throws<ArgumentException>(() => transport.QueryAsync(Encoding.ASCII.GetBytes("getVersion\r\ngetVersion\r\n"), false, CancellationToken.None));
    }

    [Test]
    public async Task SyncFacadeReassemblesTcpFragments()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var bot = new SwitchSocketSync(new SwitchConnectionConfig { IP = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port });
        try
        {
            bot.Connect();
            using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = peer.GetStream();
            var server = Task.Run(async () =>
            {
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                Assert.That(await reader.ReadLineAsync(timeout.Token), Does.StartWith("peekMain "));
                await stream.WriteAsync("01"u8.ToArray(), timeout.Token);
                await Task.Delay(10, timeout.Token);
                await stream.WriteAsync("02\n"u8.ToArray(), timeout.Token);
            }, timeout.Token);
            Assert.That(await Task.Run(() => bot.ReadBytesMain(0x100, 2), timeout.Token), Is.EqualTo(new byte[] { 1, 2 }));
            await server;
        }
        finally { bot.Disconnect(); listener.Stop(); }
    }
}
