using System.Reflection;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.AcnhLegacy.Tests;

public class LegacyExtensionAbiTests
{
    [Test]
    public void AddedMembersAreOptionalForOldImplementers()
    {
        Assert.That(typeof(IConsoleConnectionAsync).GetMethod("PixelPeek")!.IsAbstract, Is.False);
        foreach (var n in new[]{"GetBotbaseVersion","GetGameInfo","IsProgramRunning"})
            Assert.That(typeof(ISwitchConnectionAsync).GetMethod(n)!.IsAbstract, Is.False);
        Assert.That(typeof(IConsoleConnectionSync).GetMethod("WriteBytes", new[]{typeof(ReadOnlySpan<byte>), typeof(uint)})!.IsAbstract, Is.False);
        Assert.That(typeof(IConsoleConnectionSync).GetMethod("WriteBytes", new[]{typeof(byte[]), typeof(uint)})!.IsAbstract, Is.True);
        foreach (var n in new[]{"WriteBytesAbsolute","WriteBytesMain"})
            Assert.That(typeof(ISwitchConnectionSync).GetMethod(n,new[]{typeof(ReadOnlySpan<byte>), typeof(ulong)})!.IsAbstract, Is.False);
        Assert.That(typeof(RoutineExecutor<>).GetMethod("SetController")!.IsAbstract, Is.False);
        foreach (var t in new[]{typeof(SwitchUSBAsync),typeof(SwitchUSBSync)})
            Assert.That(t.GetConstructor(new[]{typeof(int)})!.GetParameters()[0].Name, Is.EqualTo("port"));
        Assert.That(typeof(BotSource<>).GetConstructors().Single().GetParameters()[0].Name, Is.EqualTo("bot"));
    }

    [Test]
    public void UsbDelegateSignaturesRejectUntrustedCommandsBeforeIo()
    {
        var usb = new SwitchUSBSync(0);
        Func<ulong,byte[],byte[]> invalid = (_, _) => throw new AssertionException("Arbitrary delegate was executed");
        Assert.Throws<NotSupportedException>(() => usb.WriteSmall(new byte[]{1}, 0, invalid));
        Assert.Throws<NotSupportedException>(() => usb.WriteSmall(new byte[]{1}, 0, SwitchOffsetType.Heap.GetWriteMethod(true)));
        Assert.Throws<ArgumentOutOfRangeException>(() => usb.WriteSmall(new byte[]{1,2}, uint.MaxValue, SwitchOffsetType.Heap.GetWriteMethod(false)));
        var t = typeof(SwitchUSB);
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        Assert.That(t.GetMethod("Read", flags, null, new[]{typeof(ulong),typeof(int),typeof(Func<ulong,int,byte[]>)}, null), Is.Not.Null);
        Assert.That(t.GetMethod("ReadMulti", flags, null, new[]{typeof(IReadOnlyDictionary<ulong,int>),typeof(Func<IReadOnlyDictionary<ulong,int>,byte[]>)}, null), Is.Not.Null);
        Assert.That(t.GetMethod("Write", flags, null, new[]{typeof(byte[]),typeof(ulong),typeof(Func<ulong,byte[],byte[]>)}, null), Is.Not.Null);
    }
}
