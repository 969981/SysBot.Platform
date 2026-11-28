using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class TcpConnectionLifecycleTests
{
    [Test]
    public async Task RepeatedConnectionAndGracefulCloseDoNotRaceWaitHandleDisposal()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var bot = SwitchSocketAsync.CreateInstance(new SwitchConnectionConfig
        {
            Protocol = SwitchProtocol.WiFi, IP = "127.0.0.1",
            Port = ((IPEndPoint)listener.LocalEndpoint).Port
        });
        try
        {
            for (int i = 0; i < 40; i++)
            {
                timeout.Token.ThrowIfCancellationRequested();
                bot.Connect();
                using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
                Assert.That(bot.Connected, Is.True);
                bot.Disconnect();
                Assert.That(bot.Connected, Is.False);
            }
        }
        finally
        {
            bot.Disconnect();
            listener.Stop();
        }
    }
}
