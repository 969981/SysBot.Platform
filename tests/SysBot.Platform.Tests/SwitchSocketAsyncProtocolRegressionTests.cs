using System.Net;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

/// <summary>Offline TCP simulations only; does not communicate with a console.</summary>
[TestFixture]
public sealed class SwitchSocketAsyncProtocolRegressionTests
{
    private static (TcpListener Listener, SwitchSocketAsync Bot, CancellationTokenSource Cts) Setup(TimeSpan? responseTimeout = null)
    {
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var config = new SwitchConnectionConfig
        {
            IP = "127.0.0.1",
            Port = ((IPEndPoint)server.LocalEndpoint).Port,
            Protocol = SwitchProtocol.WiFi,
        };
        var bot = responseTimeout.HasValue ? SwitchSocketAsync.CreateInstance(config, responseTimeout.Value) : SwitchSocketAsync.CreateInstance(config);
        return (server, bot, new CancellationTokenSource(TimeSpan.FromSeconds(15)));
    }

    [Test]
    public async Task AllFourIdentityCommands_FragmentedCrLf_SurviveLegacyHints()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var replies = Task.Run(async () =>
                {
                    foreach (var (cmd, text) in new[]
                    {
                        ("getVersion", "2.5\r\n"),
                        ("getTitleID", ProtocolIdentityFixture.TitleId + "\r\n"),
                        ("game version", ProtocolIdentityFixture.GameVersion + "\r\n"),
                        ("getBuildID", ProtocolIdentityFixture.BuildId + "\r\n"),
                    })
                    {
                        Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo(cmd));
                        byte[] bytes = Encoding.ASCII.GetBytes(text);
                        await stream.WriteAsync(bytes.AsMemory(0, 1), cts.Token);
                        await Task.Yield();
                        await stream.WriteAsync(bytes.AsMemory(1), cts.Token);
                    }
                }, cts.Token);
                Assert.That(await bot.GetBotbaseVersion(cts.Token), Is.EqualTo("2.5"));
                Assert.That(await bot.GetTitleID(cts.Token), Is.EqualTo(ProtocolIdentityFixture.TitleId));
                Assert.That(await bot.GetGameInfo("version", cts.Token), Is.EqualTo(ProtocolIdentityFixture.GameVersion));
                var build = await bot.ReadRaw(SwitchCommand.GetBuildID(), 65, cts.Token);
                Assert.That(Encoding.ASCII.GetString(build).Trim(), Is.EqualTo(ProtocolIdentityFixture.BuildId));
                await replies;
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task OversizeLine_IsRejectedAndSocketCannotBeReusedUntilReconnect()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("getVersion"));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(new string('X', 256)), cts.Token);
                }, cts.Token);
                var ex = Assert.ThrowsAsync<IOException>(async () =>
                {
                    await bot.GetBotbaseVersion(cts.Token);
                });
                Assert.That(ex!.Message, Does.Contain("command=getVersion"));
                Assert.That(ex.Message, Does.Contain("receivedBytes=256"));
                await server;
                var desync = Assert.ThrowsAsync<IOException>(async () =>
                {
                    await bot.GetBotbaseVersion(cts.Token);
                });
                Assert.That(desync!.Message, Does.Contain("out of sync"));

                bot.Connect(); // forced fresh TCP socket after an untrusted frame
                using var peer2 = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream2 = peer2.GetStream();
                var recovered = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream2, cts.Token), Is.EqualTo("getVersion"));
                    await stream2.WriteAsync(Encoding.ASCII.GetBytes("2.5\n"), cts.Token);
                }, cts.Token);
                Assert.That(await bot.GetBotbaseVersion(cts.Token), Is.EqualTo("2.5"));
                await recovered;
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task MissingNewline_PeerEof_RecordsPartialByteCount()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("getVersion"));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("2.5"), cts.Token);
                    peer.Client.Shutdown(SocketShutdown.Send);
                }, cts.Token);
                var ex = Assert.ThrowsAsync<IOException>(async () =>
                {
                    await bot.GetBotbaseVersion(cts.Token);
                });
                Assert.That(ex!.Message, Does.Contain("receivedBytes=3"));
                await server;
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task PixelPeek_LargeFragmentedFrameReturnsExactBytes()
    {
        var (listener, bot, cts) = Setup();
        using(cts)
        {
            try
            {
                bot.DelayFactor = int.MaxValue;
                bot.BaseDelay = 0;
                bot.ConfigureSocketPerformance(true, 65536, 65536);
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                byte[] expected = new byte[32771];
                for(int i=0;i<expected.Length;i++) expected[i]=(byte)i;
                byte[] frame = Encoding.ASCII.GetBytes(Convert.ToHexString(expected)+"\n");
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream,cts.Token),Is.EqualTo("pixelPeek"));
                    for(int i=0;i<frame.Length;i+=777)
                        await stream.WriteAsync(frame.AsMemory(i,Math.Min(777,frame.Length-i)),cts.Token);
                },cts.Token);
                Assert.That(await bot.PixelPeek(cts.Token),Is.EqualTo(expected));
                await server;
                bot.ResetSocketPerformance();
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task FragmentedHexFrame_IsReassembledAcrossTcpReads()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream, cts.Token), Does.StartWith("peekAbsolute "));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("AA"), cts.Token);
                    await Task.Delay(10, cts.Token);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("BB"), cts.Token);
                    await Task.Delay(10, cts.Token);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("\n"), cts.Token);
                    Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("getVersion"));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("2.5\n"), cts.Token);
                }, cts.Token);

                Assert.That(await bot.ReadBytesAbsoluteAsync(0x123456780000UL, 2, cts.Token),
                    Is.EqualTo(new byte[] { 0xAA, 0xBB }));
                Assert.That(await bot.GetBotbaseVersion(cts.Token), Is.EqualTo("2.5"));
                await server;
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task ChunkedRead_DecodesIntoCorrectOffsetsAndMalformedFrameDoesNotPoison()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.MaximumTransferSize = 2;
                bot.BaseDelay = 0;
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    foreach (string reply in new[] { "01aB\n", "CD23\n", "45\n", "0G\n" })
                    {
                        Assert.That(await ReadLine(stream, cts.Token), Does.StartWith("peekAbsolute "));
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), cts.Token);
                    }
                    Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("getVersion"));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("2.5\n"), cts.Token);
                }, cts.Token);
                Assert.That(await bot.ReadBytesAbsoluteAsync(0x1000, 5, cts.Token),
                    Is.EqualTo(new byte[] { 1, 0xAB, 0xCD, 0x23, 0x45 }));
                var error = Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await bot.ReadBytesAbsoluteAsync(0x1000, 1, cts.Token));
                Assert.That(error!.Message, Does.Contain("character 1"));
                Assert.That(await bot.GetBotbaseVersion(cts.Token), Is.EqualTo("2.5"));
                await server;
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task OptInReadPerformance_UsesLargerBlocksAndResetKeepsLegacySettings()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.MaximumTransferSize = 2;
                Assert.Throws<NotSupportedException>(() => bot.ConfigureReadPerformance(BotbaseProfile.OriginalTcp25, 4));
                Assert.Throws<ArgumentOutOfRangeException>(() => bot.ConfigureReadPerformance(BotbaseProfile.PlatformTcp1, 2 * 1024 * 1024 + 1));
                bot.ConfigureReadPerformance(BotbaseProfile.PlatformTcp1, 4, true);
                Assert.That(bot.MaximumTransferSize, Is.EqualTo(2));
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    foreach (var (size,reply) in new[] { (4,"01020304\n"),(1,"05\n"),(2,"0102\n"),(2,"0304\n"),(1,"05\n") })
                    {
                        string line = await ReadLine(stream, cts.Token);
                        Assert.That(line, Does.StartWith("peekAbsolute "));
                        Assert.That(line.Split(' ')[^1], Is.EqualTo(size.ToString()));
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), cts.Token);
                    }
                }, cts.Token);
                Assert.That(await bot.ReadBytesAbsoluteAsync(0x1000,5,cts.Token), Is.EqualTo(new byte[]{1,2,3,4,5}));
                bot.ResetReadPerformance();
                Assert.That(await bot.ReadBytesAbsoluteAsync(0x1000,5,cts.Token), Is.EqualTo(new byte[]{1,2,3,4,5}));
                await server;
            }
            finally { listener.Stop(); }
        }
    }

    private static IEnumerable<TestCaseData> ChunkBoundaries()
    {
        foreach (int chunk in new[] { 128, 448, 1024, 4096, 16384, 65536, 2097152 })
            foreach (int length in new[] { chunk, chunk + 1, chunk * 2 - 1, chunk + 448 }.Distinct())
                yield return new TestCaseData(chunk, length);
    }

    [TestCaseSource(nameof(ChunkBoundaries))]
    public async Task OptInReadPerformance_ExactTailAndAddressBounds(int chunk, int length)
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.MaximumTransferSize = 448;
                bot.ConfigureReadPerformance(BotbaseProfile.PlatformTcp1, chunk, true);
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                using var stream = peer.GetStream();
                ulong address = ulong.MaxValue - (ulong)(length - 1);
                byte[] expected = Enumerable.Range(0, length).Select(i => (byte)(i * 31 + 7)).ToArray();
                var server = Task.Run(async () =>
                {
                    for (int i = 0; i < length; i += chunk)
                    {
                        int count = Math.Min(chunk, length - i);
                        Assert.That(await ReadLine(stream, cts.Token),
                            Is.EqualTo(FormattableString.Invariant($"peekAbsolute 0x{address + (ulong)i:X16} {count}")));
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(Convert.ToHexString(expected.AsSpan(i, count)) + "\n"), cts.Token);
                    }
                }, cts.Token);
                Assert.That(await bot.ReadBytesAbsoluteAsync(address, length, cts.Token), Is.EqualTo(expected));
                await server;
                Assert.That(bot.IsTransportDesynchronized, Is.False);
            }
            finally { bot.Disconnect(); listener.Stop(); }
        }
    }

    [Test]
    public async Task DisconnectReconnect_AbortsOldReadAndQueuedMutationWithoutPoisoningNewSocket()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var oldPeer = await listener.AcceptTcpClientAsync(cts.Token);
                using var oldStream = oldPeer.GetStream();
                var pending = bot.ReadBytesAbsoluteAsync(0x1000, 4, cts.Token);
                Assert.That(await ReadLine(oldStream, cts.Token), Is.EqualTo("peekAbsolute 0x0000000000001000 4"));
                // A partial frame keeps the original request active and the mutation queued.
                await oldStream.WriteAsync("0102"u8.ToArray(), cts.Token);
                var queued = bot.WriteBytesAbsoluteAsync(new byte[] { 0x55 }, 0x2000, cts.Token);
                Assert.That(queued.IsCompleted, Is.False);
                bot.Disconnect();
                bot.Connect();
                using var newPeer = await listener.AcceptTcpClientAsync(cts.Token);
                using var newStream = newPeer.GetStream();
                Assert.CatchAsync<Exception>(async () => { await pending; });
                var rejected = Assert.ThrowsAsync<IOException>(async () => await queued);
                Assert.That(rejected!.Message, Does.Contain("connection changed"));
                var fresh = bot.GetBotbaseVersion(cts.Token);
                Assert.That(await ReadLine(newStream, cts.Token), Is.EqualTo("getVersion"));
                await newStream.WriteAsync("2.5\n"u8.ToArray(), cts.Token);
                Assert.That(await fresh, Is.EqualTo("2.5"));
                Assert.That(bot.IsTransportDesynchronized, Is.False);
            }
            finally { bot.Disconnect(); listener.Stop(); }
        }
    }

    [Test]
    public async Task ResetDuringChunkedRead_DoesNotResumeOnNewConnection()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.MaximumTransferSize = 4;
                bot.BaseDelay = 1000;
                bot.Connect();
                using var oldPeer = await listener.AcceptTcpClientAsync(cts.Token);
                using var oldStream = oldPeer.GetStream();
                var pending = bot.ReadBytesMainAsync(0x100, 8, cts.Token);
                Assert.That(await ReadLine(oldStream, cts.Token), Is.EqualTo("peekMain 0x0000000000000100 4"));
                await oldStream.WriteAsync("01020304\n"u8.ToArray(), cts.Token);
                // Whether the first frame is still being consumed or the pacing delay
                // has begun, the second chunk must not be issued on the new socket.
                bot.Reset();
                using var newPeer = await listener.AcceptTcpClientAsync(cts.Token);
                using var newStream = newPeer.GetStream();
                Assert.CatchAsync<Exception>(async () => { await pending; });
                var fresh = bot.GetBotbaseVersion(cts.Token);
                Assert.That(await ReadLine(newStream, cts.Token), Is.EqualTo("getVersion"));
                await newStream.WriteAsync("2.5\n"u8.ToArray(), cts.Token);
                Assert.That(await fresh, Is.EqualTo("2.5"));
                Assert.That(bot.IsTransportDesynchronized, Is.False);
            }
            finally { bot.Disconnect(); listener.Stop(); }
        }
    }

    [Test]
    public async Task EarlyLfShortFrame_IsConsumedAndNextCommandRemainsSynchronized()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream, cts.Token), Does.StartWith("peekAbsolute "));
                    // A failed sys-botbase memory read can be represented by a short LF frame.
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("AA\n"), cts.Token);
                    Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("getVersion"));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("2.5\n"), cts.Token);
                }, cts.Token);

                var shortFrame = Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await bot.ReadBytesAbsoluteAsync(0x123456780000UL, 2, cts.Token));
                Assert.That(shortFrame!.Message, Does.Contain("complete but short"));
                Assert.That(shortFrame.Message, Does.Contain("stream remains synchronized"));
                Assert.That(bot.IsTransportDesynchronized, Is.False);

                Assert.That(await bot.GetBotbaseVersion(cts.Token), Is.EqualTo("2.5"));
                await server;
            }
            finally { listener.Stop(); }
        }
    }

    [TestCase("\n")]
    [TestCase("A\n")]
    [TestCase("AABB\n")]
    public async Task AcnhIssue110_CompleteFailedReadDoesNotPoisonNextRead(string failedReply)
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("peekAbsolute 0x0000000000001020 4"));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(failedReply), cts.Token);
                    Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("peekAbsolute 0x0000000000002020 4"));
                    await stream.WriteAsync("666606C0\n"u8.ToArray(), cts.Token);
                }, cts.Token);
                var error = Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await bot.ReadBytesAbsoluteAsync(0x1020, 4, cts.Token));
                Assert.That(error!.Message, Does.Contain("complete but short"));
                Assert.That(bot.IsTransportDesynchronized, Is.False);
                Assert.That(await bot.ReadBytesAbsoluteAsync(0x2020, 4, cts.Token),
                    Is.EqualTo(new byte[] { 0x66, 0x66, 0x06, 0xC0 }));
                await server;
            }
            finally { bot.Disconnect(); listener.Stop(); }
        }
    }

    [Test]
    public async Task AcnhIssue110_ZeroPointerAndLaterValidPointerRemainDistinct()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream, cts.Token), Does.StartWith("pointerAll "));
                    await stream.WriteAsync("0000000000000000\n"u8.ToArray(), cts.Token);
                    Assert.That(await ReadLine(stream, cts.Token), Does.StartWith("pointerAll "));
                    await stream.WriteAsync("0000000000002000\n"u8.ToArray(), cts.Token);
                    Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("peekAbsolute 0x0000000000002020 4"));
                    await stream.WriteAsync("666606C0\n"u8.ToArray(), cts.Token);
                }, cts.Token);
                Assert.That(await bot.PointerAll(new long[]{16,32}, cts.Token), Is.Zero);
                // Do not dereference 0 + 0x20; caller must re-resolve after loading.
                ulong resolved = await bot.PointerAll(new long[]{16,32}, cts.Token);
                Assert.That(resolved, Is.EqualTo(0x2000UL));
                Assert.That(await bot.ReadBytesAbsoluteAsync(resolved+0x20, 4, cts.Token),
                    Is.EqualTo(new byte[]{0x66,0x66,0x06,0xC0}));
                Assert.That(bot.IsTransportDesynchronized, Is.False);
                await server;
            }
            finally { bot.Disconnect(); listener.Stop(); }
        }
    }

    [Test]
    public async Task CancelMidBinaryFrame_PoisonsSocketUntilReconnect()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        using (var serverCts = new CancellationTokenSource())
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token))
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var partialSent = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream, cts.Token), Does.StartWith("peekAbsolute "));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("AABB"), serverCts.Token);
                    partialSent.TrySetResult(true);
                    await Task.Delay(Timeout.Infinite, serverCts.Token);
                }, serverCts.Token);

                var read = bot.ReadBytesAbsoluteAsync(0x123456780000UL, 2, readCts.Token);
                await partialSent.Task.WaitAsync(cts.Token);
                readCts.Cancel();
                Assert.CatchAsync<OperationCanceledException>(async () => await read);

                var blocked = Assert.ThrowsAsync<IOException>(async () =>
                    await bot.GetBotbaseVersion(cts.Token));
                Assert.That(blocked!.Message, Does.Contain("out of sync"));
                Assert.That(blocked.Message, Does.Contain("First failure: binary command=peekAbsolute"));

                serverCts.Cancel();
                try { await server; } catch (OperationCanceledException) { }

                // A fresh socket is the only supported recovery after an incomplete frame.
                bot.Connect();
                using var peer2 = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream2 = peer2.GetStream();
                var recovered = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream2, cts.Token), Is.EqualTo("getVersion"));
                    await stream2.WriteAsync(Encoding.ASCII.GetBytes("2.5\n"), cts.Token);
                }, cts.Token);
                Assert.That(await bot.GetBotbaseVersion(cts.Token), Is.EqualTo("2.5"));
                await recovered;
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task ConcurrentBinaryReads_AreSerializedAndKeepResponsesPaired()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    Assert.That(await ReadLine(stream, cts.Token), Does.StartWith("peekAbsolute "));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("AABB\n"), cts.Token);

                    // The second command must not be sent until the first response frame
                    // has been fully consumed and the command gate has been released.
                    Assert.That(await ReadLine(stream, cts.Token), Does.StartWith("peekAbsolute "));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("CCDD\n"), cts.Token);
                }, cts.Token);

                var first = bot.ReadBytesAbsoluteAsync(0x123456780000UL, 2, cts.Token);
                var second = bot.ReadBytesAbsoluteAsync(0x123456780010UL, 2, cts.Token);
                var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(2));
                await server.WaitAsync(TimeSpan.FromSeconds(2));

                var hex = results.Select(Convert.ToHexString).ToArray();
                Assert.That(hex, Is.EquivalentTo(new[] { "AABB", "CCDD" }));
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task MultipleClients_DoNotCrossIdentityResponses()
    {
        var (listener, bot1, cts) = Setup();
        using (cts)
        {
            try
            {
                var bot2 = SwitchSocketAsync.CreateInstance(new SwitchConnectionConfig
                {
                    IP = "127.0.0.1",
                    Port = ((IPEndPoint)listener.LocalEndpoint).Port,
                    Protocol = SwitchProtocol.WiFi,
                });
                bot1.Connect();
                using var peer1 = await listener.AcceptTcpClientAsync(cts.Token);
                bot2.Connect();
                using var peer2 = await listener.AcceptTcpClientAsync(cts.Token);
                await using var s1 = peer1.GetStream();
                await using var s2 = peer2.GetStream();

                async Task Respond(NetworkStream s)
                {
                    Assert.That(await ReadLine(s, cts.Token), Is.EqualTo("getTitleID"));
                    await s.WriteAsync(Encoding.ASCII.GetBytes(ProtocolIdentityFixture.TitleId + "\r\n"), cts.Token);
                }
                var respondents = Task.WhenAll(Respond(s1), Respond(s2));
                var identities = await Task.WhenAll(
                    bot1.GetTitleID(cts.Token), bot2.GetTitleID(cts.Token));
                await respondents;
                Assert.That(identities, Is.All.EqualTo(ProtocolIdentityFixture.TitleId));
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public async Task WriteChunks_RemainBelowSysbotInputLimit_WhenReadTransferIsWholeBox()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                bot.MaximumTransferSize = 0x5FA0;
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var server = Task.Run(async () =>
                {
                    for (int i = 0; i < 3; i++)
                    {
                        string? line = await reader.ReadLineAsync(cts.Token);
                        string prefix = $"pokeAbsolute 0x{0x123456780000UL + (ulong)(0x1000 * i):X16} 0x";
                        Assert.That(line, Does.StartWith(prefix));
                        Assert.That(line!.Length, Is.EqualTo(prefix.Length + 0x1000 * 2));
                        Assert.That(line.Length, Is.LessThan(22016));
                    }
                }, cts.Token);
                await bot.WriteBytesAbsoluteAsync(new byte[0x3000], 0x123456780000UL, cts.Token);
                await server;
            }
            finally { listener.Stop(); }
        }
    }


    [Test]
    public async Task ThreeSparsePokes_AreNewlineDelimitedAndReadBarrierWorks()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var server = Task.Run(async () =>
                {
                    // StreamReader handles the long per-line command while
                    // preserving any TCP coalescing boundaries.
                    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    ulong[] addresses = [0x123456780000UL, 0x123456780298UL, 0x1234567802F0UL];
                    int[] byteLengths = [0x296, 0x54, 8];
                    for (int i = 0; i < 3; i++)
                    {
                        string? line = await reader.ReadLineAsync(cts.Token);
                        string prefix = $"pokeAbsolute 0x{addresses[i]:X16} 0x";
                        Assert.That(line, Does.StartWith(prefix));
                        Assert.That(line!.Length, Is.EqualTo(prefix.Length + byteLengths[i] * 2));
                    }
                    Assert.That(await reader.ReadLineAsync(cts.Token),
                        Does.StartWith("peekAbsolute "));
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("AABB\n"), cts.Token);
                }, cts.Token);

                await bot.SendSparseAbsolutePokesAsync(
                [
                    new(0x123456780000UL, new byte[0x296]),
                    new(0x123456780298UL, new byte[0x54]),
                    new(0x1234567802F0UL, new byte[8]),
                ], cts.Token);
                Assert.That(await bot.ReadBytesAbsoluteAsync(0x123456780000UL, 2, cts.Token),
                    Is.EqualTo(new byte[] { 0xAA, 0xBB }));
                await server;
            }
            finally { listener.Stop(); }
        }
    }

    [Test]
    public void ThreeSparsePokes_RejectInvalidRangesWithoutConnecting()
    {
        var (_, bot, cts) = Setup();
        using (cts)
        {
            Assert.ThrowsAsync<ArgumentException>(async () =>
                await bot.SendSparseAbsolutePokesAsync(
                [
                    new(0x1000, new byte[8]),
                    new(0x1004, new byte[8]),
                    new(0x2000, new byte[8]),
                ], cts.Token));
        }
    }

    [Test]
    public async Task WaitingCommandCancellation_LeavesActiveFrameAndTransportUsable()
    {
        var (listener, bot, cts) = Setup();
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                int faults = 0;
                bot.TransportFaulted += () => Interlocked.Increment(ref faults);
                var active = bot.GetBotbaseVersion(cts.Token);
                Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("getVersion"));
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                var waiting = bot.GetTitleID(waitCts.Token);
                waitCts.Cancel();
                Assert.CatchAsync<OperationCanceledException>(async () => await waiting);
                await stream.WriteAsync(Encoding.ASCII.GetBytes("2.5\n"), cts.Token);
                Assert.That(await active, Is.EqualTo("2.5"));
                Assert.That(bot.IsTransportDesynchronized, Is.False);
                Assert.That(faults, Is.Zero);
                var next = bot.GetBotbaseVersion(cts.Token);
                Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("getVersion"));
                await stream.WriteAsync(Encoding.ASCII.GetBytes("2.5\n"), cts.Token);
                Assert.That(await next, Is.EqualTo("2.5"));
            }
            finally { bot.Disconnect(); listener.Stop(); }
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ResponseDeadline_QuarantinesOnceAndRequiresFreshSocket(bool binary)
    {
        var (listener, bot, cts) = Setup(TimeSpan.FromSeconds(1));
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                int faults = 0;
                bot.TransportFaulted += () => Interlocked.Increment(ref faults);
                Task read = binary ? bot.ReadBytesAbsoluteAsync(0x1000, 2, cts.Token)
                    : bot.GetBotbaseVersion(cts.Token);
                Assert.That(await ReadLine(stream, cts.Token), Does.StartWith(binary ? "peekAbsolute" : "getVersion"));
                await stream.WriteAsync(Encoding.ASCII.GetBytes(binary ? "AA" : "2."), cts.Token);
                Assert.ThrowsAsync<TimeoutException>(async () => await read);
                Assert.That(bot.IsTransportDesynchronized, Is.True);
                Assert.That(faults, Is.EqualTo(1));
                Assert.ThrowsAsync<IOException>(async () => await bot.GetBotbaseVersion(cts.Token));
                Assert.That(faults, Is.EqualTo(1));

                bot.Disconnect();
                bot.Connect();
                using var peer2 = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream2 = peer2.GetStream();
                Assert.That(bot.IsTransportDesynchronized, Is.False);
                var next = bot.GetBotbaseVersion(cts.Token);
                Assert.That(await ReadLine(stream2, cts.Token), Is.EqualTo("getVersion"));
                await stream2.WriteAsync(Encoding.ASCII.GetBytes("2.5\n"), cts.Token);
                Assert.That(await next, Is.EqualTo("2.5"));
            }
            finally { bot.Disconnect(); listener.Stop(); }
        }
    }

    [Test]
    public async Task PixelPeek_NoResponse_IsBoundedAndQuarantined()
    {
        var (listener, bot, cts) = Setup(TimeSpan.FromSeconds(1));
        using (cts)
        {
            try
            {
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(cts.Token);
                await using var stream = peer.GetStream();
                var read = bot.PixelPeek(cts.Token);
                Assert.That(await ReadLine(stream, cts.Token), Is.EqualTo("pixelPeek"));
                Assert.ThrowsAsync<TimeoutException>(async () => await read);
                Assert.That(bot.IsTransportDesynchronized, Is.True);
            }
            finally { bot.Disconnect(); listener.Stop(); }
        }
    }

    private static async Task<string> ReadLine(NetworkStream stream, CancellationToken token)
    {
        var data = new List<byte>();
        var buffer = new byte[1];
        while (data.Count < 256)
        {
            int n = await stream.ReadAsync(buffer, token);
            if (n == 0)
                throw new EndOfStreamException("Mock request did not end in newline.");
            if (buffer[0] == (byte)'\n')
                return Encoding.ASCII.GetString(data.ToArray()).TrimEnd('\r');
            data.Add(buffer[0]);
        }
        throw new InvalidDataException("Mock request line exceeds limit.");
    }
}
