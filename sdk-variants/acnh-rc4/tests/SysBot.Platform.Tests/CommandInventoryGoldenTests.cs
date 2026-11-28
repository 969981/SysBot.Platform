using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class CommandInventoryGoldenTests
{
    // All 53 dispatch names. This verifies the host encoder, not console execution.
    private static IEnumerable<TestCaseData> Cases()
    {
        var offsets = new Dictionary<ulong, int> { [0x10] = 2 };
        var jumps = new long[] { 16, 8 };
        var data = new byte[] { 0xAB, 0xCD };
        var points = new[] { (100, 200), (300, 400) };
        var keys = new[] { (HidKeyboardKey)4, (HidKeyboardKey)5 };
        var modified = new[] { ((HidKeyboardKey)4, 1) };
        var chains = new[] { (2, (IEnumerable<long>)jumps) };
        (string Expected, Func<bool, byte[]> Encode)[] vectors =
        {
            ("peek 0x00000010 2", crlf => SwitchCommand.Peek(0x10, 2, crlf)),
            ("peekAbsolute 0x0000000000000010 2", crlf => SwitchCommand.PeekAbsolute(0x10, 2, crlf)),
            ("peekMain 0x0000000000000010 2", crlf => SwitchCommand.PeekMain(0x10, 2, crlf)),
            ("peekMulti 0x0000000000000010 2", crlf => SwitchCommand.PeekMulti(offsets, crlf)),
            ("peekAbsoluteMulti 0x0000000000000010 2", crlf => SwitchCommand.PeekAbsoluteMulti(offsets, crlf)),
            ("peekMainMulti 0x0000000000000010 2", crlf => SwitchCommand.PeekMainMulti(offsets, crlf)),
            ("poke 0x00000010 0xABCD", crlf => SwitchCommand.Poke(0x10, data, crlf)),
            ("pokeAbsolute 0x0000000000000010 0xABCD", crlf => SwitchCommand.PokeAbsolute(0x10, data, crlf)),
            ("pokeMain 0x0000000000000010 0xABCD", crlf => SwitchCommand.PokeMain(0x10, data, crlf)),
            ("pointer 16 8", crlf => SwitchCommand.Pointer(jumps, crlf)),
            ("pointerAll 16 8", crlf => SwitchCommand.PointerAll(jumps, crlf)),
            ("pointerRelative 16 8", crlf => SwitchCommand.PointerRelative(jumps, crlf)),
            ("pointerPeek 2 16 8", crlf => SwitchCommand.PointerPeek(jumps, 2, crlf)),
            ("pointerPeekMulti 2 16 8", crlf => SwitchCommand.PointerPeekMulti(chains, crlf)),
            ("pointerPoke 0xABCD 16 8", crlf => SwitchCommand.PointerPoke(jumps, data, crlf)),
            ("click A", crlf => SwitchCommand.Click(SwitchButton.A, crlf)),
            ("press A", crlf => SwitchCommand.Hold(SwitchButton.A, crlf)),
            ("release A", crlf => SwitchCommand.Release(SwitchButton.A, crlf)),
            ("setStick LEFT 100 -100", crlf => SwitchCommand.SetStick(SwitchStick.LEFT, 100, -100, crlf)),
            ("detachController", crlf => SwitchCommand.DetachController(crlf)),
            ("clickSeq A,W100,B", crlf => SwitchCommand.ClickSequence("A,W100,B", crlf)),
            ("clickCancel", crlf => SwitchCommand.ClickCancel(crlf)),
            ("key 4", crlf => SwitchCommand.TypeKey((HidKeyboardKey)4, crlf)),
            ("keyMod 4 1", crlf => SwitchCommand.KeyMod(modified, crlf)),
            ("keyMulti 4 5", crlf => SwitchCommand.KeyMulti(keys, crlf)),
            ("touch 100 200 300 400", crlf => SwitchCommand.Touch(points, crlf)),
            ("touchHold 100 200 15", crlf => SwitchCommand.TouchHold(100, 200, 15, crlf)),
            ("touchDraw 100 200 300 400", crlf => SwitchCommand.TouchDraw(points, crlf)),
            ("touchCancel", crlf => SwitchCommand.TouchCancel(crlf)),
            ("freeze 0x0000000000000010 0xABCD", crlf => SwitchCommand.Freeze(0x10, data, crlf)),
            ("unFreeze 0x0000000000000010", crlf => SwitchCommand.UnFreeze(0x10, crlf)),
            ("freezeCount", crlf => SwitchCommand.FreezeCount(crlf)),
            ("freezeClear", crlf => SwitchCommand.FreezeClear(crlf)),
            ("freezePause", crlf => SwitchCommand.FreezePause(crlf)),
            ("freezeUnpause", crlf => SwitchCommand.FreezeUnpause(crlf)),
            ("pixelPeek", crlf => SwitchCommand.PixelPeek(crlf)),
            ("screenOn", crlf => SwitchCommand.SetScreen(ScreenState.On, crlf)),
            ("screenOff", crlf => SwitchCommand.SetScreen(ScreenState.Off, crlf)),
            ("getVersion", crlf => SwitchCommand.GetBotbaseVersion(crlf)),
            ("getTitleID", crlf => SwitchCommand.GetTitleID(crlf)),
            ("getTitleVersion", crlf => SwitchCommand.GetTitleVersion(crlf)),
            ("getSystemLanguage", crlf => SwitchCommand.GetSystemLanguage(crlf)),
            ("getBuildID", crlf => SwitchCommand.GetBuildID(crlf)),
            ("getHeapBase", crlf => SwitchCommand.GetHeapBase(crlf)),
            ("getMainNsoBase", crlf => SwitchCommand.GetMainNsoBase(crlf)),
            ("isProgramRunning 0x0000000000000010", crlf => SwitchCommand.IsProgramRunning(0x10, crlf)),
            ("game version", crlf => SwitchCommand.GetGameInfo("version", crlf)),
            ("charge", crlf => SwitchCommand.GetCharge(crlf)),
            ("fdCount", crlf => SwitchCommand.GetFdCount(crlf)),
            ("configure freezeRate 3", crlf => SwitchCommand.Configure(SwitchConfigureParameter.freezeRate, 3, crlf)),
            ("getSwitchTime", crlf => SwitchCommand.GetSwitchTime(crlf)),
            ("setSwitchTime 100", crlf => SwitchCommand.SetSwitchTime(100, crlf)),
            ("resetSwitchTime", crlf => SwitchCommand.ResetSwitchTime(crlf))
        };
        foreach (var vector in vectors)
            yield return new TestCaseData(vector.Expected, vector.Encode).SetName("Wire_" + vector.Expected.Split(' ')[0]);
    }

    [TestCaseSource(nameof(Cases))]
    public void EncodeBothTransports(string expected, Func<bool, byte[]> encode)
    {
        Assert.That(Encoding.ASCII.GetString(encode(true)), Is.EqualTo(expected + "\r\n"));
        byte[] usb = encode(false);
        Assert.That(Encoding.ASCII.GetString(usb), Is.EqualTo(expected));
        Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(UsbFrameCodec.RequestHeader(usb.Length)), Is.EqualTo(usb.Length + 2));
    }

    [Test]
    public void FixedReadRejectsMismatchedLengthsAndOverflowBeforeIo()
    {
        var transport = new SwitchTransport(new SwitchConnectionConfig { IP = "127.0.0.1", Protocol = SwitchProtocol.WiFi }, BotbaseProfile.OriginalTcp25);
        Assert.Throws<ArgumentException>(() => transport.QueryBytesAsync(SwitchCommand.PeekMain(0x10, 8), 4, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => transport.QueryBytesAsync(SwitchCommand.PeekAbsolute(ulong.MaxValue, 2), 2, default));
        Assert.Throws<ArgumentException>(() => transport.QueryBytesAsync(Encoding.ASCII.GetBytes("pointerPeekMulti 2 16 8 *\r\n"), 2, default));
    }
}
