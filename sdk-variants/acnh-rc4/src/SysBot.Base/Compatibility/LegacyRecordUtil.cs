namespace SysBot.Base;

/// <summary>Compatibility namespace forwarding to the existing record writer.</summary>
public static class RecordUtil<T>
{
    public static void Record(string message) => Util.RecordUtil<T>.Record(message);
}
