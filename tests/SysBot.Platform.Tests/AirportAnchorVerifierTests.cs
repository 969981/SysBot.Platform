using System.Net;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;
using SysBot.Base;
using SysBot.ACNH.Adapter;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class AirportAnchorVerifierTests
{
    private static byte[] Inside()=>Enumerable.Range(1,16).Select(i=>(byte)i).ToArray();
    private static byte[] Outside()=>Enumerable.Range(17,16).Select(i=>(byte)i).ToArray();
    private const string Pointer="pointerAll 256 8";
    private const string Peek="peekAbsolute 0x0000000000001008 64";
    private static string Frame(byte[] anchor){
        var data=new byte[64];anchor.AsSpan(0,12).CopyTo(data);anchor.AsSpan(12,4).CopyTo(data.AsSpan(60));return Convert.ToHexString(data)+"\n";
    }
    private static (string,string)[] Sample(byte[] anchor)=>[(Pointer,"0000000000001008\n"),(Peek,Frame(anchor)),(Pointer,"0000000000001008\n")];
    private static async Task Replay((string Command,string Reply)[] script,Func<SwitchClient,Task> check)
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var server=Task.Run(async()=>{
            using var peer=await listener.AcceptTcpClientAsync(stop.Token);
            using var stream=peer.GetStream();using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
            foreach(var step in script){Assert.That(await reader.ReadLineAsync(stop.Token),Is.EqualTo(step.Command));await stream.WriteAsync(Encoding.ASCII.GetBytes(step.Reply),stop.Token);}
            Assert.That(await reader.ReadLineAsync(stop.Token),Is.Null);
        });
        try{
            using(var c=new SwitchClient(new SwitchConnectionConfig{IP="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port,Protocol=SwitchProtocol.WiFi},BotbaseProfile.PlatformTcp1)){
                c.Connect();await check(c);
            }
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }finally{stop.Cancel();listener.Stop();}
    }
    private static AirportAnchorVerifier Verifier(SwitchClient c,Func<CancellationToken,Task<string?>>? identity=null)
        =>new(c,new long[]{256,8},"game-epoch",identity??(_=>Task.FromResult<string?>("game-epoch")),[Inside()],[Outside()]);
    [TestCase(AirportDirection.Enter,DestinationEvidence.Match)]
    [TestCase(AirportDirection.Exit,DestinationEvidence.Mismatch)]
    public async Task StableExactAnchorEvidenceDependsOnDirection(AirportDirection direction,DestinationEvidence expected)
    {
        await Replay([..Sample(Inside()),..Sample(Inside())],async c=>Assert.That(await Verifier(c).VerifyAsync(direction),Is.EqualTo(expected)));
    }
    [Test]
    public async Task MovementOrUnknownPositionNeverMatches()
    {
        await Replay([..Sample(Inside()),..Sample(Outside())],async c=>Assert.That(await Verifier(c).VerifyAsync(AirportDirection.Enter),Is.EqualTo(DestinationEvidence.Unknown)));
    }
    [Test]
    public async Task PointerMovesDuringReadAndZeroPointerNeverMatches()
    {
        await Replay([(Pointer,"0000000000001008\n"),(Peek,Frame(Inside())),(Pointer,"0000000000002008\n")],async c=>Assert.That(await Verifier(c).VerifyAsync(AirportDirection.Enter),Is.EqualTo(DestinationEvidence.Unknown)));
        await Replay([(Pointer,"0000000000000000\n")],async c=>Assert.That(await Verifier(c).VerifyAsync(AirportDirection.Enter),Is.EqualTo(DestinationEvidence.Unknown)));
    }
    [Test]
    public async Task EmptyFrameIsUnknownButMalformedFrameThrows()
    {
        await Replay([(Pointer,"0000000000001008\n"),(Peek,"\n")],async c=>Assert.That(await Verifier(c).VerifyAsync(AirportDirection.Enter),Is.EqualTo(DestinationEvidence.Unknown)));
        await Replay([(Pointer,"0000000000001008\n"),(Peek,"GG\n")],async c=>{
            Assert.ThrowsAsync<InvalidDataException>(async()=>await Verifier(c).VerifyAsync(AirportDirection.Enter));await Task.CompletedTask;
        });
    }
    [Test]
    public async Task IdentityChangeAfterSamplesRejectsEvidence()
    {
        await Replay([..Sample(Inside()),..Sample(Inside())],async c=>{
            int calls=0;var v=Verifier(c,_=>Task.FromResult<string?>(++calls==1?"game-epoch":"other"));
            Assert.ThrowsAsync<IOException>(async()=>await v.VerifyAsync(AirportDirection.Enter));Assert.That(calls,Is.EqualTo(2));await Task.CompletedTask;
        });
    }
    [Test]
    public async Task OverlappingOrUninitializedAnchorsRejectedBeforeIo()
    {
        await Replay([],async c=>{
            Assert.Throws<ArgumentException>(()=>new AirportAnchorVerifier(c,new long[]{256,8},"game-epoch",_=>Task.FromResult<string?>("game-epoch"),[Inside()],[Inside()]));
            Assert.Throws<ArgumentException>(()=>new AirportAnchorVerifier(c,new long[]{256,8},"game-epoch",_=>Task.FromResult<string?>("game-epoch"),[new byte[16]],[Outside()]));
            await Task.CompletedTask;
        });
    }
}
