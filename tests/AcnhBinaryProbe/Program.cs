using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SysBot.Base;
using SysBot.ACNHOrders;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

Console.WriteLine("SDK SHA256=" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(LogUtil).Assembly.Location))));
Console.WriteLine("Application SHA256=" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(CrossBotConfig).Assembly.Location))));
var cfg = new CrossBotConfig();
cfg.IP = "127.0.0.1";
cfg.Port = 6000;
Require(cfg.IP == "127.0.0.1" && cfg.Port == 6000, "Legacy mutable config failed.");
var log = new List<(string,string)>();
Action<string,string> listener = (message, identity) => log.Add((message, identity));
LogUtil.Forwarders.Add(listener);
try
{
    LogUtil.LogInfo("probe-info", "System");
    LogUtil.LogError("probe-error", "System");
    Require(log.SequenceEqual(new[] { ("probe-info", "System"), ("probe-error", "System") }), "Log argument order changed.");
}
finally { LogUtil.Forwarders.Remove(listener); }

using var img = new Image<Rgba32>(3, 2);
img[1,0] = new Rgba32(10,20,30,10);
img[2,0] = new Rgba32(13,23,33,100);
using var stream = new MemoryStream();
img.SaveAsPng(stream);
var screen = new SwitchScreenshot(stream.ToArray());
var compare = new RegionScreenshotComparer(1,0,2,1,new Rgba32(13,21,29,1),2);
Require(compare.Compare(screen), "Screenshot tolerance mismatch.");
Require(compare.CompareRange(screen) == 4, "Screenshot distance mismatch.");
compare.DeadZone = 1;
Require(!compare.Compare(screen), "Screenshot deadzone mismatch.");
Console.WriteLine("screenshot=" + compare.GetColorOfRect(screen));
Require(System.Text.Encoding.ASCII.GetString(SwitchCommand.Configure((SwitchConfigureParameter)3,5)) == "configure pollRate 5\r\n", "Legacy enum encoding changed.");
Require(System.Text.Encoding.ASCII.GetString(SwitchCommand.Poke(0x1234, new byte[]{1,0xab})) == "poke 0x00001234 0x01AB\r\n", "Poke encoding mismatch.");
// Resolve and JIT critical async state machines without invoking the application or touching devices.
var assembly = typeof(CrossBotConfig).Assembly;
foreach (var (typeName, methodName) in new[] { ("SysBot.ACNHOrders.CrossBot","EnterAirport"), ("SysBot.ACNHOrders.CrossBot","DodoRestoreLoop"), ("SysBot.ACNHOrders.BotRunner","RunFrom") })
{
    var type = assembly.GetType(typeName, throwOnError:true)!;
    var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)!;
    var stateMachine = method.GetCustomAttribute<AsyncStateMachineAttribute>()!.StateMachineType;
    RuntimeHelpers.PrepareMethod(stateMachine.GetMethod("MoveNext", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.MethodHandle);
    Console.WriteLine("JIT " + typeName + "." + methodName);
}
Console.WriteLine("OFFLINE LEGACY BINARY PROBE PASS");
