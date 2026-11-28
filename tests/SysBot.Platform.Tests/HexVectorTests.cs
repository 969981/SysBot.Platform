using System.Text;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class HexVectorTests
{
    [Test]
    public void AllBytesMixedCaseAndVectorTails()
    {
        var data=Enumerable.Range(0,256).Select(i=>(byte)i).ToArray();
        foreach(int n in new[]{0,1,7,15,16,17,31,32,33,63,64,65,255,256})
        {
            string h=Convert.ToHexString(data.AsSpan(0,n));
            var frame=Encoding.ASCII.GetBytes(string.Concat(h.Select((c,i)=>i%3==0?char.ToLowerInvariant(c):c))+"\n");
            byte[] target=new byte[n+2];
            target[0]=0xa5;target[^1]=0x5a;
            TcpFrameCodec.DecodeHexInto(frame,target.AsSpan(1,n));
            Assert.That(target.AsSpan(1,n).ToArray(),Is.EqualTo(data.AsSpan(0,n).ToArray()));
            Assert.That(target[0],Is.EqualTo(0xa5));Assert.That(target[^1],Is.EqualTo(0x5a));
            Assert.That(TcpFrameCodec.DecodeHex(frame,n),Is.EqualTo(data.AsSpan(0,n).ToArray()));
        }
    }
    [Test]
    public void EveryInvalidByteRejectedAtBothNibbles()
    {
        for(int b=0;b<256;b++){
            bool valid=b>='0'&&b<='9'||b>='A'&&b<='F'||b>='a'&&b<='f';
            if(valid)continue;
            foreach(int at in new[]{0,1,31,32,63,64,127,128,129}){
                var frame=Encoding.ASCII.GetBytes(new string('0',130)+"\n");
                frame[at]=(byte)b;
                Assert.Throws<InvalidDataException>(()=>TcpFrameCodec.DecodeHex(frame,65));
            }
        }
    }
}
