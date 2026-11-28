namespace SysBot.Base;

/// <summary>
/// Contains details for communicating with another wireless device.
/// </summary>
public interface IWirelessConnectionConfig
{
    /// <summary> IP Address (X.X.X.X) </summary>
#if ACNH_LEGACY
    string IP { get; set; }
#else
    string IP { get; init; }
#endif

    /// <summary> Port </summary>
#if ACNH_LEGACY
    int Port { get; set; }
#else
    int Port { get; init; }
#endif
}
