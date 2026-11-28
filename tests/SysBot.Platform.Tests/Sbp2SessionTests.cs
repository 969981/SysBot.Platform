using NUnit.Framework;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class Sbp2SessionTests
{
    [Test]
    public void SharedPayloadVectors()
    {
        var lines=File.ReadAllLines(Path.Combine(TestContext.CurrentContext.TestDirectory,"sbp2-payload-vectors.tsv"));
        Assert.That(lines.Length,Is.EqualTo(14));
        foreach(string line in lines)
        {
            var f=line.Split('\t');
            bool ok=Sbp2PayloadCodec.TryReadSize((Sbp2Command)ushort.Parse(f[1]),Convert.FromHexString(f[6]),uint.Parse(f[2]),out uint n,out bool reuse);
            Assert.That(ok,Is.EqualTo(f[3]=="1"),f[0]);
            if(ok){Assert.That(n,Is.EqualTo(uint.Parse(f[4])));Assert.That(reuse,Is.EqualTo(f[5]=="1"));}
        }
    }
    private static byte[] Selection()=>Convert.FromHexString("07000000000400000000000000000000");
    private static Sbp2ClientSession Connect()
    {
        var session=new Sbp2ClientSession();
        var h=session.BeginHello(Sbp2Capability.ReadMemory|Sbp2Capability.ReadBatch|Sbp2Capability.ReadPointer,2048,out var body);
        Assert.That(Convert.ToHexString(body),Is.EqualTo("0700000000080000"));
        Assert.That(session.Accept(h with{Flags=1,SessionEpoch=42,PayloadLength=16},Selection()),Is.EqualTo(Sbp2Status.Ok));
        return session;
    }
    [Test]
    public void SingleFlightAndCorrelation()
    {
        var session=Connect();
        var body=Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Main,new(256,4));
        Assert.That(Convert.ToHexString(body),Is.EqualTo("000100000000000004000000"));
        var r=session.BeginRead(Sbp2Command.ReadMain,body);
        Assert.That(r.RequestId,Is.EqualTo(2));Assert.That(r.SessionEpoch,Is.EqualTo(42));
        Assert.Throws<InvalidOperationException>(()=>session.BeginCapabilities());
        Assert.That(session.Accept(r with{Flags=1,Status=(ushort)Sbp2Status.ReadFailed,PayloadLength=0},Array.Empty<byte>()),Is.EqualTo(Sbp2Status.ReadFailed));
        r=session.BeginRead(Sbp2Command.ReadMain,body);
        Assert.Throws<InvalidDataException>(()=>session.Accept(r with{Flags=1,RequestId=1,PayloadLength=4},new byte[4]));
        Assert.That(session.Faulted,Is.True);
    }
    [Test]
    public void RejectsUnnegotiatedAndBadNegotiation()
    {
        var session=Connect();
        byte[] body=Sbp2PayloadCodec.EncodePointerBatch(new[]{new Sbp2Pointer(4,new long[]{16,-8})},true);
        Assert.Throws<NotSupportedException>(()=>session.BeginRead(Sbp2Command.ReadPointerBatch,body));
        Assert.Throws<NotSupportedException>(()=>session.BeginRead(Sbp2Command.WriteMemory,body));
        var fresh=new Sbp2ClientSession();
        var req=fresh.BeginHello(Sbp2Capability.ReadMemory,1024,out _);
        Assert.Throws<InvalidDataException>(()=>fresh.Accept(req with{Flags=1,SessionEpoch=1,PayloadLength=16},Selection()));
        Assert.That(fresh.Faulted,Is.True);
    }
}
