using System;
using System.Collections.Generic;

namespace SysBot.Base;

public static class EchoUtil
{
    public static readonly List<Action<string>> Forwarders = [];

    public static void Echo(string message)
    {
        foreach (var fwd in Forwarders)
        {
            try
            {
                fwd(message);
            }
            catch (Exception ex)
            {
                LogUtil.LogInfoCore("Echo", $"Exception: {ex} occurred while trying to echo: {message} to the forwarder: {fwd}");
                LogUtil.LogSafe(ex, "Echo");
            }
        }
        LogUtil.LogInfoCore("Echo", message);
    }
}
