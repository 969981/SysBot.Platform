using System;
using System.Buffers.Binary;
using System.Diagnostics;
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

[TestFixture, Explicit("Extended offline acceptance only")]
public sealed class Rc3SoakTests
{
    private const int Epochs=20, PerEpoch=500;
    private static byte[] Pattern(int n,int seed)
    {
        var data=new byte[n];
        for(int i=0;i<n;i++) data[i]=(byte)(i*31+seed);
        return data;
    }
    private static void Match(byte[] actual,byte[] expected)
    {
        Assert.That(actual.AsSpan().SequenceEqual(expected),Is.True,"Payload mismatch");
    }
    private static async Task<string> ReadLine(NetworkStream stream,CancellationToken token)
    {
        var one=new byte[1];
        var line=new StringBuilder();
        while(line.Length<512)
        {
            if(await stream.ReadAsync(one.AsMemory(),token)==0) throw new EndOfStreamException();
            if(one[0]==10) return line.ToString().TrimEnd('\r');
            line.Append((char)one[0]);
        }
        throw new InvalidDataException("Unexpected command length");
    }
    [Test]
    public async Task Tcp_10000Reads_20Sessions()
    {
        using var stop=new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var ct=stop.Token;
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var bot=SwitchSocketAsync.CreateInstance(new SwitchConnectionConfig{Protocol=SwitchProtocol.WiFi,IP="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port});
        bot.ConfigureReadPerformance(BotbaseProfile.PlatformTcp1,4096,true);
        var watch=Stopwatch.StartNew();
        long received=0;
        try
        {
            for(int epoch=0;epoch<Epochs;epoch++)
            {
                bot.Connect();
                using var peer=await listener.AcceptTcpClientAsync(ct);
                peer.NoDelay=true;
                using var stream=peer.GetStream();
                int session=epoch;
                var server=Task.Run(async ()=>{
                    for(int j=0;j<PerEpoch;j++)
                    {
                        int size=(j%4) switch {0=>8,1=>344,2=>448,_=>4096};
                        ulong address=0x1000UL+(ulong)j*4096;
                        string expected=FormattableString.Invariant($"peekMain 0x{address:X16} {size}");
                        Assert.That(await ReadLine(stream,ct),Is.EqualTo(expected));
                        byte[] frame=Encoding.ASCII.GetBytes(Convert.ToHexString(Pattern(size,session*7+j))+"\n");
                        int first=Math.Min(7,frame.Length);
                        await stream.WriteAsync(frame.AsMemory(0,first),ct);
                        await stream.WriteAsync(frame.AsMemory(first),ct);
                    }
                },ct);
                for(int j=0;j<PerEpoch;j++)
                {
                    int size=(j%4) switch {0=>8,1=>344,2=>448,_=>4096};
                    byte[] actual=await bot.ReadBytesMainAsync(0x1000UL+(ulong)j*4096,size,ct);
                    Match(actual,Pattern(size,epoch*7+j));
                    received+=size;
                }
                await server;
                Assert.That(bot.IsTransportDesynchronized,Is.False);
                bot.Disconnect();
            }
        }
        finally {bot.Disconnect();listener.Stop();}
        TestContext.Progress.WriteLine($"TCP soak: {Epochs*PerEpoch} reads; {Epochs} sessions; {received} verified bytes; elapsed_ms={watch.ElapsedMilliseconds}; hardware_verified=false");
    }
    [Test]
    public async Task Usb_10000Reads_20Sessions()
    {
        using var stop=new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var ct=stop.Token;
        var ep=new FakeUsbEndpoint{ReadFragment=512};
        var bot=new SwitchUSBAsync(1,ep);
        // Production default read pacing preserved for this test.
        var watch=Stopwatch.StartNew();
        long received=0;
        try
        {
            for(int epoch=0;epoch<Epochs;epoch++)
            {
                int j=0,session=epoch;
                ep.Respond=cmd=>{
                    int size=(j%4) switch {0=>8,1=>344,2=>448,_=>4096};
                    ulong address=0x1000UL+(ulong)j*4096;
                    Assert.That(cmd,Is.EqualTo(FormattableString.Invariant($"peekMain 0x{address:X16} {size}")));
                    return Pattern(size,session*7+j++);
                };
                bot.Connect();
                for(int i=0;i<PerEpoch;i++)
                {
                    int size=(i%4) switch {0=>8,1=>344,2=>448,_=>4096};
                    byte[] actual=await bot.ReadBytesMainAsync(0x1000UL+(ulong)i*4096,size,ct);
                    Match(actual,Pattern(size,epoch*7+i));
                    received+=size;
                }
                Assert.That(j,Is.EqualTo(PerEpoch));
                bot.Disconnect();
            }
            Assert.That(ep.OpenCount,Is.EqualTo(Epochs));
            Assert.That(ep.CloseCount,Is.EqualTo(Epochs));
            Assert.That(ep.Commands.Count,Is.EqualTo(Epochs*PerEpoch));
        }
        finally {bot.Disconnect();}
        TestContext.Progress.WriteLine($"USB soak: {Epochs*PerEpoch} reads; {Epochs} sessions; {received} verified bytes; elapsed_ms={watch.ElapsedMilliseconds}; hardware_verified=false");
    }
}
