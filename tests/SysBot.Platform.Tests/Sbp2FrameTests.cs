using NUnit.Framework;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class Sbp2FrameTests
{
    [Test]
    public void SharedVectorsMatchFirmwareCodec()
    {
        string path=Path.Combine(TestContext.CurrentContext.TestDirectory,"sbp2-header-vectors.tsv");
        var lines=File.ReadAllLines(path);
        Assert.That(lines.Length,Is.EqualTo(26));
        foreach(string line in lines)
        {
            string[] fields=line.Split('\t');
            byte[] input=Convert.FromHexString(fields[2]);
            bool ok=Sbp2FrameCodec.TryDecode(input,out var header);
            Assert.That(ok,Is.EqualTo(fields[1]=="1"),fields[0]);
            if(ok)
            {
                byte[] encoded=new byte[Sbp2FrameCodec.HeaderSize];
                Assert.That(Sbp2FrameCodec.TryEncode(header,encoded),Is.True,fields[0]);
                Assert.That(encoded,Is.EqualTo(input),fields[0]);
            }
        }
    }
    [Test]
    public void CorrelationRejectsWrongIdCommandAndEpoch()
    {
        var req=new Sbp2Header(0,5,(ushort)Sbp2Command.ReadMain,0,12,7);
        var res=req with { Flags=1,PayloadLength=4 };
        Assert.That(Sbp2FrameCodec.Matches(req,res),Is.True);
        Assert.That(Sbp2FrameCodec.Matches(req,res with { RequestId=6 }),Is.False);
        Assert.That(Sbp2FrameCodec.Matches(req,res with { SessionEpoch=8 }),Is.False);
        Assert.That(Sbp2FrameCodec.Matches(req,res with { Command=17 }),Is.False);
        var hello=req with { Command=1,SessionEpoch=0,PayloadLength=8 };
        Assert.That(Sbp2FrameCodec.Matches(hello,res with { Command=1,SessionEpoch=9 }),Is.True);
        Assert.That(Sbp2FrameCodec.IsKnownCommand(16),Is.True);
        Assert.That(Sbp2FrameCodec.IsKnownCommand(65535),Is.False);
    }
}
