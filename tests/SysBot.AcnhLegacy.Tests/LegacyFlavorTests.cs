using System.Reflection;
using System.Text;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.AcnhLegacy.Tests;

public class LegacyFlavorTests
{
    [Test]
    public void LegacySendAndSetterSignaturesAreRealClrMembers()
    {
        foreach (var t in new[] { typeof(IConsoleConnectionAsync), typeof(SwitchSocketAsync), typeof(SwitchUSBAsync) })
            Assert.That(t.GetMethod("SendAsync", new[] { typeof(byte[]), typeof(CancellationToken) })!.ReturnType, Is.EqualTo(typeof(Task<int>)));
        foreach (var t in new[] { typeof(IWirelessConnectionConfig), typeof(SwitchConnectionConfig) })
        foreach (var name in new[] { "IP", "Port" })
            Assert.That(t.GetProperty(name)!.SetMethod!.ReturnParameter.GetRequiredCustomModifiers(), Is.Empty);
        IWirelessConnectionConfig cfg = new SwitchConnectionConfig();
        cfg.IP = "127.0.0.1";
        cfg.Port = 12345;
        Assert.That(cfg.IP, Is.EqualTo("127.0.0.1"));
        Assert.That(cfg.Port, Is.EqualTo(12345));
        Assert.That(typeof(ISwitchConnectionAsync).GetMethod("PixelPeek", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly), Is.Not.Null);
    }

    [Test]
    public void HistoricalEnumValuesProduceCorrectWireCommands()
    {
        Assert.That((int)SwitchConfigureParameter.pollRate, Is.EqualTo(3));
        Assert.That((int)SwitchConfigureParameter.keySleepTime, Is.EqualTo(4));
        Assert.That((int)SwitchConfigureParameter.controllerType, Is.EqualTo(5));
        Assert.That(Encoding.ASCII.GetString(SwitchCommand.Configure((SwitchConfigureParameter)3, 5)), Is.EqualTo("configure pollRate 5\r\n"));
        Assert.That(Encoding.ASCII.GetString(SwitchCommand.Configure((SwitchConfigureParameter)4, 7)), Is.EqualTo("configure keySleepTime 7\r\n"));
        Assert.That(Encoding.ASCII.GetString(SwitchCommand.Configure((SwitchConfigureParameter)5, 1)), Is.EqualTo("configure controllerType 1\r\n"));
    }
}
