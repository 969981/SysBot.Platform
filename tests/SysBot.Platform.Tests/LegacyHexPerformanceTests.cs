using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class LegacyHexPerformanceTests
{
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(15)]
    [TestCase(16)]
    [TestCase(17)]
    [TestCase(31)]
    [TestCase(32)]
    [TestCase(33)]
    [TestCase(448)]
    [TestCase(511)]
    [TestCase(512)]
    [TestCase(4097)]
    [TestCase(1048576)]
    public void RuntimeDecoderMatchesAllByteValuesAndMixedCase(int count)
    {
        byte[] expected = new byte[count];
        for(int i=0;i<count;++i) expected[i]=(byte)i;
        char[] chars = (Convert.ToHexString(expected)+"\n").ToCharArray();
        for(int i=0;i<chars.Length-1;i+=3) chars[i]=char.ToLowerInvariant(chars[i]);
        byte[] frame=Encoding.ASCII.GetBytes(chars);
        Assert.That(TcpFrameCodec.DecodeHex(frame,count),Is.EqualTo(expected));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(31)]
    [TestCase(32)]
    [TestCase(63)]
    [TestCase(64)]
    [TestCase(127)]
    public void MalformedPayloadIsRejectedAtVectorBoundaries(int index)
    {
        byte[] frame=Encoding.ASCII.GetBytes(new string('A',128)+"\n");
        frame[index]=(byte)'G';
        Assert.Throws<InvalidDataException>(()=>TcpFrameCodec.DecodeHex(frame,64));
    }
}
