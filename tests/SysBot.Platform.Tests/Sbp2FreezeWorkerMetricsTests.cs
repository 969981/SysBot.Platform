using System.Buffers.Binary;
using NUnit.Framework;
using SysBot.Base.Protocol;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class Sbp2FreezeWorkerMetricsTests
{
    [Test] public void DecodeExactVerifiedGeneration()
    {
        ulong[] v={1,0,344064,84,84,1234,1234,1234,344064,0,344064,2,2,0,0,84,0,1};
        byte[] b=new byte[144];for(int i=0;i<v.Length;i++)BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(i*8),v[i]);
        var m=Sbp2FreezeWorkerMetrics.Decode(b);
        Assert.That(m.CurrentGenerationVerified,Is.True);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(96),3);
        Assert.That(Sbp2FreezeWorkerMetrics.Decode(b).CurrentGenerationVerified,Is.False);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(136),4);
        Assert.That(Sbp2FreezeWorkerMetrics.Decode(b).CurrentGenerationVerified,Is.False);
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(80),0);
        Assert.Throws<InvalidDataException>(()=>Sbp2FreezeWorkerMetrics.Decode(b));
    }
}
