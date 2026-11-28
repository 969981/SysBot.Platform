using System.Reflection;
using NUnit.Framework;
using SysBot.Base;

namespace SysBot.AcnhLegacy.Tests;

public class LegacyLogTests
{
    [Test]
    public void HistoricalLogFieldAndArgumentOrder()
    {
        Assert.That(typeof(LogUtil).GetField("Forwarders")!.FieldType, Is.EqualTo(typeof(List<Action<string,string>>)));
        foreach (var name in new[] { "LogInfo", "LogError" })
        {
            var method = typeof(LogUtil).GetMethod(name, new[] { typeof(string), typeof(string) })!;
            Assert.That(method.GetParameters().Select(p => p.Name), Is.EqualTo(new[] { "message", "identity" }));
        }
        var actual = new List<(string,string)>();
        Action<string,string> handler = (message, identity) => actual.Add((message, identity));
        LogUtil.Forwarders.Add(handler);
        try
        {
            LogUtil.LogInfo("test-info", "System");
            LogUtil.LogError("test-error", "System");
            Assert.That(actual, Is.EqualTo(new[] { ("test-info", "System"), ("test-error", "System") }));
        }
        finally { LogUtil.Forwarders.Remove(handler); }
    }
}
