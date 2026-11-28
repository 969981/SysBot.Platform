using System.Net;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;
using SysBot.Base;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class SceneStateReaderTests
{
    private const string Pointer="pointerAll 256 8";
    private const string Address1="peekAbsolute 0x0000000000001020 4";
    private const string Address2="peekAbsolute 0x0000000000002020 4";
    private const string Valid="666606C0\n";
    private static SceneStateReader Create(SwitchClient c,int attempts=3)
        =>new(c,new long[]{256,8},maxAttempts:attempts,pollDelay:TimeSpan.Zero);

    private static async Task Replay((string Command,string Response)[] script,Func<SwitchClient,Task> check)
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var commands=new List<string>();
        var server=Task.Run(async()=>{
            using var peer=await listener.AcceptTcpClientAsync(stop.Token);
            using var stream=peer.GetStream();using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
            foreach(var step in script){
                var line=await reader.ReadLineAsync(stop.Token);
                Assert.That(line,Is.EqualTo(step.Command));commands.Add(line!);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(step.Response),stop.Token);
            }
            // The tested client must not send extra commands after the script.
            string? extra=await reader.ReadLineAsync(stop.Token);
            Assert.That(extra,Is.Null);
        });
        try{
            using(var c=new SwitchClient(new SwitchConnectionConfig{IP="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port,Protocol=SwitchProtocol.WiFi},BotbaseProfile.PlatformTcp1)){
                c.Connect();await check(c);
            }
            await server.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(commands.Count,Is.EqualTo(script.Length));
        }finally{stop.Cancel();listener.Stop();}
    }
    [Test]
    public async Task NullPointerAndEmptyResponseResolveFreshBeforeRetry()
    {
        await Replay([(Pointer,"0000000000000000\n"),(Pointer,"0000000000001000\n"),(Address1,"\n"),(Pointer,"0000000000002000\n"),(Address2,Valid)],async c=>{
            var r=await Create(c).ReadAsync();
            Assert.That(r.State,Is.EqualTo(AcnhSceneState.Overworld));
            Assert.That(r.RawValue,Is.EqualTo(0xC0066666u));
            Assert.That(r.Attempts,Is.EqualTo(3));
            Assert.That(r.UnavailableReason,Is.EqualTo(SceneUnavailableReason.None));
        });
    }
    [Test]
    public async Task ExhaustedEmptyFrameIsUnavailableNotZero()
    {
        await Replay([(Pointer,"0000000000001000\n"),(Address1,"\n"),(Pointer,"0000000000002000\n"),(Address2,"\n")],async c=>{
            var r=await Create(c,2).ReadAsync();
            Assert.That(r.State,Is.EqualTo(AcnhSceneState.Unavailable));Assert.That(r.RawValue,Is.Null);
            Assert.That(r.Attempts,Is.EqualTo(2));Assert.That(r.UnavailableReason,Is.EqualTo(SceneUnavailableReason.LegacyEmptyResponse));
            Assert.That(c.Connected,Is.True);
        });
    }
    [TestCase("6666\n",LegacyReadFailureKind.ShortResponse)]
    [TestCase("GG6606C0\n",null)]
    public async Task MalformedNonemptyDataNeverRetries(string response,LegacyReadFailureKind? kind)
    {
        await Replay([(Pointer,"0000000000001000\n"),(Address1,response)],async c=>{
            var ex=Assert.ThrowsAsync<InvalidDataException>(async()=>await Create(c).ReadAsync());
            Assert.That(LegacyReadFailure.FromException(ex!)?.Kind,Is.EqualTo(kind));
            Assert.That(c.Connected,Is.True);
            await Task.CompletedTask;
        });
    }
    [Test]
    public async Task NullValueIsDifferentFromUnavailableAndDoesNotRetry()
    {
        await Replay([(Pointer,"0000000000001000\n"),(Address1,"00000000\n")],async c=>{
            var r=await Create(c).ReadAsync();Assert.That(r.State,Is.EqualTo(AcnhSceneState.Null));
            Assert.That(r.RawValue,Is.Zero);Assert.That(r.Attempts,Is.EqualTo(1));
        });
    }
    [Test]
    public async Task PointerOverflowNeverReads()
    {
        await Replay([(Pointer,"FFFFFFFFFFFFFFFF\n")],async c=>{
            Assert.ThrowsAsync<InvalidDataException>(async()=>await Create(c).ReadAsync());await Task.CompletedTask;
        });
    }
    [Test]
    public async Task CancellationBeforeIoSendsNothing()
    {
        await Replay([],async c=>{
            using var stop=new CancellationTokenSource();stop.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async()=>await Create(c).ReadAsync(stop.Token));await Task.CompletedTask;
        });
    }
    [Test]
    public void CheckedPointerAndStateClassification()
    {
        Assert.That(SafePointerResolver.CheckedAddress(0,32,4),Is.Null);
        Assert.That(SafePointerResolver.CheckedAddress(100,-20,4),Is.EqualTo(80UL));
        Assert.Throws<InvalidDataException>(()=>SafePointerResolver.CheckedAddress(1,long.MinValue,4));
        Assert.Throws<InvalidDataException>(()=>SafePointerResolver.CheckedAddress(ulong.MaxValue,0,4));
        Assert.That(SceneStateReader.Decode(0xBE200000),Is.EqualTo(AcnhSceneState.UserArriveLeaving));
        Assert.That(SceneStateReader.Decode(0x1234AC10),Is.EqualTo(AcnhSceneState.Loading));
        Assert.That(SceneStateReader.Decode(0x12345678),Is.EqualTo(AcnhSceneState.Unknown));
    }
}
