namespace SysBot.Base;

/// <summary>
/// Valid configuration request types for the Nintendo Switch to be sent as a <see cref="SwitchCommand"/>.
/// </summary>
public enum SwitchConfigureParameter
{
    /// <summary>
    /// Amount of time (milliseconds) the sysmodule sleeps between loops.
    /// </summary>
    mainLoopSleepTime,

    /// <summary>
    /// Amount of time (milliseconds) the sysmodule holds a button before releasing when <see cref="SwitchCommand.Click"/> is requested.
    /// </summary>
    buttonClickSleepTime,

    /// <summary>
    /// sys-botbase Echoes the command request back after processing the command if this is set.
    /// </summary>
    echoCommands,

#if ACNH_LEGACY
    controllerType = 5,
#else
    controllerType = 3,
#endif

    /// <summary>
    /// Amount of time (milliseconds) Hid polling rate for virtual functions
    /// </summary>
#if ACNH_LEGACY
    pollRate = 3,
#else
    pollRate = 4,
#endif

    /// <summary>
    /// Amount of time (milliseconds) to sleep between Hid keypresses
    /// </summary>
#if ACNH_LEGACY
    keySleepTime = 4,
#else
    keySleepTime = 5,
#endif
    printDebugResultCodes = 6,
    fingerDiameter = 7,
    freezeRate = 8,
}
