using System.Net;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

/// <summary>
/// Fully offline loopback sys-botbase simulation. It deliberately fragments
/// version/build/memory replies and overlaps identity and peek callers.
/// No HOME process, real Switch, or device writes are involved.
/// </summary>
[TestFixture]
public sealed class SwitchSocketAsyncTransactionTests
{
    [Test]
    public async Task ParallelIdentityAndPeekQueriesReceiveOnlyTheirOwnCompleteResponses()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var cfg = new SwitchConnectionConfig
        {
            Protocol = SwitchProtocol.WiFi,
            IP = "127.0.0.1",
            Port = port,
        };
        var botbase = SwitchSocketAsync.CreateInstance(cfg);
        botbase.Connect();
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        await using var stream = peer.GetStream();

        const int rounds = 6;
        var emulator = Task.Run(async () =>
        {
            for (int i = 0; i < rounds * 4; i++)
            {
                string command = await ReadLineAsync(stream, timeout.Token);
                string response = command switch
                {
                    "getTitleID" => ProtocolIdentityFixture.TitleId + "\n",
                    "game version" => ProtocolIdentityFixture.GameVersion + "\n",
                    "getBuildID" => ProtocolIdentityFixture.BuildId + "\n",
                    _ when command.StartsWith("peekMain ", StringComparison.Ordinal) =>
                        "01020304\n",
                    _ => throw new InvalidDataException("Unexpected command: " + command),
                };

                byte[] bytes = Encoding.ASCII.GetBytes(response);
                int firstPart = Math.Max(1, bytes.Length / 2);
                await stream.WriteAsync(bytes.AsMemory(0, firstPart), timeout.Token);
                await Task.Yield();
                await stream.WriteAsync(bytes.AsMemory(firstPart), timeout.Token);
            }
        }, timeout.Token);

        try
        {
            var calls = Enumerable.Range(0, rounds).Select(async _ =>
            {
                string title = await botbase.GetTitleID(timeout.Token);
                string version = await botbase.GetGameInfo("version", timeout.Token);
                byte[] buildRaw = await botbase.ReadRaw(
                    SwitchCommand.GetBuildID(), 65, timeout.Token);
                string build = Encoding.ASCII.GetString(buildRaw).Trim('\0', '\r', '\n', ' ');
                byte[] value = await botbase.ReadBytesMainAsync(0x100, 4, timeout.Token);
                Assert.Multiple(() =>
                {
                    Assert.That(title, Is.EqualTo(ProtocolIdentityFixture.TitleId));
                    Assert.That(version, Is.EqualTo(ProtocolIdentityFixture.GameVersion));
                    Assert.That(build, Is.EqualTo(ProtocolIdentityFixture.BuildId));
                    Assert.That(value, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
                });
            });

            await Task.WhenAll(calls);
            await emulator;
        }
        finally
        {
            try { botbase.Disconnect(); }
            catch (Exception) { /* cleanup only */ }
            listener.Stop();
        }
    }

    private static async Task<string> ReadLineAsync(
        NetworkStream stream, CancellationToken token)
    {
        var bytes = new List<byte>();
        byte[] one = new byte[1];
        while (bytes.Count < 256)
        {
            int count = await stream.ReadAsync(one, token);
            if (count == 0)
                throw new EndOfStreamException("Loopback command ended mid-line.");
            if (one[0] == (byte)'\n')
                return Encoding.ASCII.GetString(bytes.ToArray()).TrimEnd('\r');
            bytes.Add(one[0]);
        }
        throw new InvalidDataException("Loopback command exceeded 256 bytes.");
    }
}
