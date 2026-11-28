using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

public class AcnhLegacyCompatibilityTests
{
    [Test]
    public void LegacyPokeOverloadsPreserveWireBytes()
    {
        byte[] data = [0x01, 0xAB, 0xFF];
        foreach (bool crlf in new[] { false, true })
        {
            Assert.That(SwitchCommand.Poke(0x1234, data, crlf), Is.EqualTo(SwitchCommand.Poke(0x1234, (ReadOnlySpan<byte>)data, crlf)));
            Assert.That(SwitchCommand.PokeAbsolute(0x1234, data, crlf), Is.EqualTo(SwitchCommand.PokeAbsolute(0x1234, (ReadOnlySpan<byte>)data, crlf)));
            Assert.That(SwitchCommand.PokeMain(0x1234, data, crlf), Is.EqualTo(SwitchCommand.PokeMain(0x1234, (ReadOnlySpan<byte>)data, crlf)));
            foreach (SwitchOffsetType kind in new[] { SwitchOffsetType.Heap, SwitchOffsetType.Main, SwitchOffsetType.Absolute })
            {
                ICommandBuilder b = kind switch
                {
                    SwitchOffsetType.Heap => SwitchOffsetTypeUtil.Heap,
                    SwitchOffsetType.Main => SwitchOffsetTypeUtil.Main,
                    _ => SwitchOffsetTypeUtil.Absolute,
                };
                Assert.That(kind.GetReadMethod(crlf)(0x1234, 3), Is.EqualTo(b.Peek(0x1234, 3, crlf)));
                Assert.That(kind.GetWriteMethod(crlf)(0x1234, data), Is.EqualTo(b.Poke(0x1234, data, crlf)));
                var multi = new System.Collections.Generic.Dictionary<ulong,int> { [0x1234] = 3 };
                Assert.That(kind.GetReadMultiMethod(crlf)(multi), Is.EqualTo(b.PeekMulti(multi, crlf)));
            }
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => SwitchOffsetType.Heap.GetWriteMethod()(0x100000000UL, data));
        Assert.Throws<ArgumentNullException>(() => SwitchCommand.Poke(0x1234, (byte[])null!));
    }

    [Test]
    public void ExactHistoricalSignaturesExist()
    {
        Assert.That(typeof(SwitchSocketAsync).GetConstructor(new[] { typeof(IWirelessConnectionConfig) }), Is.Not.Null);
        Assert.That(typeof(SwitchCommand).GetMethod(nameof(SwitchCommand.Poke), new[] { typeof(uint), typeof(byte[]), typeof(bool) }), Is.Not.Null);
        foreach (var t in new[] { typeof(IConsoleConnectionSync), typeof(SwitchSocketSync), typeof(SwitchUSBSync) })
            Assert.That(t.GetMethod("WriteBytes", new[] { typeof(byte[]), typeof(uint) }), Is.Not.Null);
        foreach (var t in new[] { typeof(ISwitchConnectionSync), typeof(SwitchSocketSync), typeof(SwitchUSBSync) })
        {
            Assert.That(t.GetMethod("WriteBytesAbsolute", new[] { typeof(byte[]), typeof(ulong) }), Is.Not.Null);
            Assert.That(t.GetMethod("WriteBytesMain", new[] { typeof(byte[]), typeof(ulong) }), Is.Not.Null);
        }
        Assert.That(typeof(SysBot.Base.RecordUtil<>).GetMethod("Record", BindingFlags.Static | BindingFlags.Public), Is.Not.Null);
    }
}
