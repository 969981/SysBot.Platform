using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class UsbEndpointIntegrationTests
{
    private static byte[] U64(ulong value)
    {
        byte[] b = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, value);
        return b;
    }
    private static FakeUsbEndpoint Device() => new()
    {
        Respond = cmd => cmd switch
        {
            "getVersion" => "2.5\0"u8.ToArray(),
            "getTitleID" => U64(0x0100000000000001),
            "getMainNsoBase" => U64(0x1000),
            "getHeapBase" => U64(0x2000),
            "getTitleVersion" => U64(7),
            "charge" => new byte[] { 81, 0, 0, 0 },
            "isProgramRunning 0x0000000000000001" => new byte[] { 1 },
            "game name" => GameName(),
            "pixelPeek" => new byte[] { 255, 216, 255, 217 },
            _ when cmd.StartsWith("peekMain ") => new byte[] { 1, 2 },
            _ when cmd.StartsWith("pokeMain ") => null,
            _ => throw new InvalidDataException("Unexpected mock command: " + cmd)
        }
    };
    private static byte[] GameName()
    {
        byte[] b = new byte[513];
        Encoding.UTF8.GetBytes("测试游戏").CopyTo(b, 0);
        return b;
    }

    [Test]
    public async Task RealUsbEngineAndTypedClientShareEndpoint()
    {
        var endpoint = Device();
        var usb = new SwitchUSBAsync(1, endpoint);
        using var client = new SwitchClient(new SwitchTransport(usb));
        client.Connect();
        Assert.That(client.Connected, Is.True);
        Assert.That(await client.Device.GetVersionAsync(), Is.EqualTo("2.5"));
        Assert.That(await client.Device.GetTitleIdAsync(), Is.EqualTo(0x0100000000000001UL));
        Assert.That(await client.Device.GetTitleVersionAsync(), Is.EqualTo(7UL));
        Assert.That(await client.Device.GetBatteryPercentAsync(), Is.EqualTo(81));
        Assert.That(await client.Device.IsProgramRunningAsync(1), Is.True);
        Assert.That(await client.Device.GetGameNameAsync(), Is.EqualTo("测试游戏"));
        Assert.That(await client.Memory.ReadMainAsync(0x10, 2), Is.EqualTo(new byte[] { 1, 2 }));
        Assert.That(await client.Screen.CaptureAsync(), Is.EqualTo(new byte[] { 255, 216, 255, 217 }));
        int sent = endpoint.Commands.Count;
        Assert.ThrowsAsync<NotSupportedException>(async () => await client.Device.GetBuildIdAsync());
        Assert.ThrowsAsync<NotSupportedException>(async () => await client.Device.GetGameIconAsync());
        Assert.ThrowsAsync<NotSupportedException>(async () => await client.Freeze.CountAsync());
        Assert.ThrowsAsync<InvalidOperationException>(async () => await client.Clock.GetAsync());
        Assert.Throws<InvalidOperationException>(() => client.Memory.WriteMainAsync(0x10, new byte[] { 1 }));
        Assert.That(endpoint.Commands.Count, Is.EqualTo(sent));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RawRead_ReusesHeaderAndPreservesTail(bool direct)
    {
        var endpoint = Device();
        var usb = new SwitchUSBAsync(1, endpoint);
        Assert.Throws<NotSupportedException>(() => usb.ConfigureReadPerformance(BotbaseProfile.KoiUsb25, true, direct));
        usb.ConfigureReadPerformance(BotbaseProfile.PlatformUsb1, true, direct);
        usb.Connect();
        try
        {
            byte[] command = Encoding.ASCII.GetBytes("peekMain 0x10 2");
            for (int i = 0; i < 3; ++i)
            {
                Assert.That(usb.Send(command), Is.EqualTo(command.Length));
                byte[] destination = { 9, 9, 9, 9 };
                Assert.That(usb.Read(destination), Is.EqualTo(2));
                Assert.That(destination, Is.EqualTo(new byte[]{1,2,9,9}));
            }
            usb.ResetReadPerformance();
        }
        finally { usb.Disconnect(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RawRead_PartialFrameQuarantinesAndOnlyOptInModifiesDestination(bool direct)
    {
        var endpoint = Device();
        endpoint.TransformFrame = frame => frame[..5];
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.ConfigureReadPerformance(BotbaseProfile.PlatformUsb1, true, direct);
        usb.Connect();
        usb.Send(Encoding.ASCII.GetBytes("peekMain 0x10 2"));
        byte[] destination = { 9, 9, 9 };
        Assert.Catch<Exception>(() => usb.Read(destination));
        Assert.That(destination, Is.EqualTo(direct ? new byte[]{1,9,9} : new byte[]{9,9,9}));
        Assert.That(usb.Connected, Is.False);
        Assert.That(endpoint.IsOpen, Is.False);
    }

    [TestCase(1)]
    [TestCase(4096)]
    [TestCase(65536)]
    public async Task LargeUsbFrameMatchesFixtureAcrossEndpointFragments(int fragment)
    {
        byte[] expected = new byte[256 * 1024 + 17];
        for (int i = 0; i < expected.Length; ++i) expected[i] = (byte)i;
        var endpoint = new FakeUsbEndpoint { ReadFragment = fragment, Respond = _ => expected };
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.Connect();
        try
        {
            Assert.That(await usb.ReadBytesMainAsync(0x10, expected.Length, default), Is.EqualTo(expected));
            byte[] destination = new byte[expected.Length + 3];
            usb.ConfigureReadPerformance(BotbaseProfile.PlatformUsb1, true, true);
            usb.Send(Encoding.ASCII.GetBytes("peekMain 0x10 " + expected.Length));
            Assert.That(usb.Read(destination), Is.EqualTo(expected.Length));
            Assert.That(destination.AsSpan(0, expected.Length).SequenceEqual(expected), Is.True);
            Assert.That(endpoint.Commands.Count, Is.EqualTo(2));
        }
        finally { usb.Disconnect(); }
    }

    [Test]
    public async Task ConcurrentUsbQueriesNeverInterleaveRequestAndReply()
    {
        var endpoint = Device();
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.Connect();
        try
        {
            var calls = Enumerable.Range(0, 12).Select(async _ =>
            {
                Assert.That(await usb.GetTitleID(default), Is.EqualTo("0100000000000001"));
                Assert.That(await usb.GetHeapBaseAsync(default), Is.EqualTo(0x2000UL));
                Assert.That(await usb.ReadBytesMainAsync(0x10, 2, default), Is.EqualTo(new byte[] { 1, 2 }));
            });
            await Task.WhenAll(calls);
            Assert.That(endpoint.Commands.Count, Is.EqualTo(36));
        }
        finally { usb.Disconnect(); }
    }

    [TestCase(1)]
    [TestCase(2)]
    public void ShortHeaderOrPayloadWriteQuarantinesSession(int write)
    {
        var endpoint = Device();
        endpoint.ShortWriteAt = write;
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.Connect();
        Assert.ThrowsAsync<IOException>(async () => await usb.GetTitleID(default));
        Assert.That(usb.Connected, Is.False);
        Assert.That(endpoint.IsOpen, Is.False);
        Assert.That(endpoint.Commands, Is.Empty);
        Assert.ThrowsAsync<IOException>(async () => await usb.GetTitleID(default));
        endpoint.ShortWriteAt = -1;
        usb.Connect();
        Assert.That(usb.GetTitleID(default).GetAwaiter().GetResult(), Is.EqualTo("0100000000000001"));
        Assert.That(endpoint.OpenCount, Is.EqualTo(2));
        usb.Disconnect();
    }

    [TestCase("oversize")]
    [TestCase("short")]
    [TestCase("zero")]
    [TestCase("timeout")]
    public void BadResponseRequiresExplicitReconnect(string fault)
    {
        var endpoint = Device();
        if (fault == "oversize") endpoint.TransformFrame = _ => new byte[] { 1, 0, 0, 2 };
        if (fault == "short") endpoint.TransformFrame = data => data[..5];
        if (fault == "zero") endpoint.ZeroRead = true;
        if (fault == "timeout") endpoint.Respond = _ => null;
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.Connect();
        Assert.CatchAsync<Exception>(async () => await usb.GetTitleID(default));
        Assert.That(usb.Connected, Is.False);
        Assert.That(endpoint.IsOpen, Is.False);
        Assert.That(endpoint.Commands.Count, Is.EqualTo(1));
        Assert.CatchAsync<Exception>(async () => await usb.GetTitleID(default));
        Assert.That(endpoint.Commands.Count, Is.EqualTo(1));
    }

    [Test]
    public void CancellationAfterPartialResponseDiscardsSession()
    {
        using var cts = new CancellationTokenSource();
        var endpoint = Device();
        endpoint.OnRead = () => cts.Cancel();
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.Connect();
        Assert.CatchAsync<OperationCanceledException>(async () => await usb.GetTitleID(cts.Token));
        Assert.That(usb.Connected, Is.False);
        Assert.That(endpoint.IsOpen, Is.False);
    }

    [Test]
    public async Task CancellationBeforeSendDoesNotPoisonSession()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var endpoint = Device();
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.Connect();
        Assert.CatchAsync<OperationCanceledException>(async () => await usb.GetTitleID(cts.Token));
        Assert.That(endpoint.Commands, Is.Empty);
        Assert.That(usb.Connected, Is.True);
        Assert.That(await usb.GetTitleID(default), Is.EqualTo("0100000000000001"));
        usb.Disconnect();
    }

    [Test]
    public async Task NoReplyMutationDoesNotTriggerReadOrRetry()
    {
        var endpoint = Device();
        using var client = new SwitchClient(new SwitchTransport(new SwitchUSBAsync(1, endpoint)), allowMutation: true);
        client.Connect();
        await client.Memory.WriteMainAsync(0x10, new byte[] { 9 });
        Assert.That(endpoint.Commands.Single(), Is.EqualTo("pokeMain 0x0000000000000010 0x09"));
        Assert.That(await client.Memory.ReadMainAsync(0x10, 2), Is.EqualTo(new byte[] { 1, 2 }));
    }

    [Test]
    public async Task OldUsbQueueRejectedAfterFaultAndReconnect()
    {
        var endpoint = Device();
        var usb = new SwitchUSBAsync(1, endpoint);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        endpoint.OnRead = () => { entered.Set(); release.Wait(cts.Token); throw new IOException("Injected old session fault"); };
        usb.Connect();
        try
        {
            var active = usb.GetTitleID(cts.Token);
            Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
            var queued = usb.WriteBytesMainAsync(new byte[]{ 0x55 }, 0x10, cts.Token);
            release.Set();
            Assert.ThrowsAsync<IOException>(async () => await active);
            endpoint.OnRead = null;
            usb.Connect();
            var error = Assert.ThrowsAsync<IOException>(async () => await queued);
            Assert.That(error!.Message, Does.Contain("connection changed"));
            Assert.That(await usb.GetBotbaseVersion(cts.Token), Is.EqualTo("2.5"));
            Assert.That(endpoint.Commands, Is.EqualTo(new[]{"getTitleID","getVersion"}));
        }
        finally { release.Set(); usb.Disconnect(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task QueuedRawCommandUsesOwnedSnapshot(bool adapter)
    {
        var endpoint = Device();
        var usb = new SwitchUSBAsync(1, endpoint);
        var transport = new SwitchTransport(usb);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        endpoint.OnRead = () => { entered.Set(); release.Wait(cts.Token); };
        usb.Connect();
        try
        {
            var active = usb.GetTitleID(cts.Token);
            Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
            byte[] command = Encoding.ASCII.GetBytes("getVersion");
            Task<byte[]> pending = adapter ? transport.QueryAsync(command, false, cts.Token) : usb.ReadRaw(command, 256, cts.Token);
            command.AsSpan().Fill((byte)'X');
            release.Set();
            await active;
            Assert.That(await pending, Is.EqualTo("2.5\0"u8.ToArray()));
            Assert.That(endpoint.Commands, Is.EqualTo(new[]{"getTitleID","getVersion"}));
        }
        finally { release.Set(); usb.Disconnect(); }
    }

    [Test]
    public async Task QueuedCancellationDoesNotWaitForActiveUsbRead()
    {
        var endpoint = Device();
        var usb = new SwitchUSBAsync(1, endpoint);
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var cancel = new CancellationTokenSource();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        endpoint.OnRead = () => { entered.Set(); release.Wait(watchdog.Token); };
        usb.Connect();
        try
        {
            var active = usb.GetTitleID(watchdog.Token);
            Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
            var queued = usb.GetBotbaseVersion(cancel.Token);
            cancel.Cancel();
            var completed = await Task.WhenAny(queued, Task.Delay(TimeSpan.FromSeconds(3), watchdog.Token));
            Assert.That(completed, Is.SameAs(queued));
            Assert.CatchAsync<OperationCanceledException>(async () => await queued);
            Assert.That(active.IsCompleted, Is.False);
            release.Set();
            await active;
            Assert.That(endpoint.Commands, Is.EqualTo(new[]{"getTitleID"}));
            Assert.That(usb.Connected, Is.True);
        }
        finally { release.Set(); usb.Disconnect(); }
    }

    [Test]
    public void CancellationAfterHeaderDiscardsSessionBeforePayload()
    {
        var endpoint = Device();
        using var cts = new CancellationTokenSource();
        endpoint.OnWrite = () => cts.Cancel();
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.Connect();
        Assert.CatchAsync<OperationCanceledException>(async () => await usb.GetTitleID(cts.Token));
        Assert.That(endpoint.Commands, Is.Empty);
        Assert.That(usb.Connected, Is.False);
        Assert.That(endpoint.IsOpen, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OversizeHeaderRejectedBeforeReadingPayload(bool fixedRead)
    {
        var endpoint = Device();
        endpoint.Respond = _ => new byte[1024];
        endpoint.ReadFragment = 4;
        int reads = 0;
        endpoint.OnRead = () => reads++;
        var usb = new SwitchUSBAsync(1, endpoint);
        var transport = new SwitchTransport(usb);
        usb.Connect();
        Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            if (fixedRead) await usb.ReadBytesMainAsync(0x10, 2, default);
            else await transport.QueryAsync("getVersion"u8.ToArray(), false, default);
        });
        Assert.That(reads, Is.EqualTo(1), "Only the header should be consumed.");
        Assert.That(usb.Connected, Is.False);
    }

    [Test]
    public async Task LegacyRawLengthRemainsHint()
    {
        var endpoint = Device();
        endpoint.Respond = _ => new byte[1024];
        var usb = new SwitchUSBAsync(1, endpoint);
        usb.Connect();
        try { Assert.That((await usb.ReadRaw("getVersion"u8.ToArray(), 1, default)).Length, Is.EqualTo(1024)); }
        finally { usb.Disconnect(); }
    }

    [Test]
    public void SyncFacadeAndFailedOpenUseSameEngine()
    {
        var endpoint = Device();
        endpoint.FailOpen = true;
        var usb = new SwitchUSBSync(1, endpoint);
        Assert.Throws<IOException>(() => usb.Connect());
        Assert.That(usb.Connected, Is.False);
        endpoint.FailOpen = false;
        usb.Connect();
        Assert.That(usb.GetMainNsoBase(), Is.EqualTo(0x1000UL));
        Assert.That(usb.ReadBytesMain(0x10, 2), Is.EqualTo(new byte[] { 1, 2 }));
        usb.Reset();
        Assert.That(endpoint.OpenCount, Is.EqualTo(2));
        usb.Disconnect();
        Assert.That(usb.Connected, Is.False);
    }
}
