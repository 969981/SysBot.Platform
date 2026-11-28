using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SysBot.Base;

public enum BotbaseProfile { OriginalTcp25, KoiTcp25, KoiUsb25, PlatformTcp1, PlatformUsb1 }
public enum CommandAvailability { StaticCandidate, Unsupported, KnownDefect }

/// <summary>Explicit selection only; version 2.5 does not identify a firmware family.</summary>
public sealed class BotbaseCapabilities
{
    private static readonly HashSet<string> TimeCommands = new(StringComparer.Ordinal)
        { "getSwitchTime", "setSwitchTime", "resetSwitchTime" };
    private static readonly HashSet<string> NativeCommands = new(
        ("peek peekAbsolute peekMain peekMulti peekAbsoluteMulti peekMainMulti poke pokeAbsolute pokeMain " +
         "pointer pointerAll pointerRelative pointerPeek pointerPeekMulti pointerPoke click clickSeq clickCancel press release setStick detachController " +
         "key keyMod keyMulti touch touchHold touchDraw touchCancel freeze unFreeze freezeCount freezeClear freezePause freezeUnpause " +
         "pixelPeek screenOff screenOn getVersion getTitleID getTitleVersion getSystemLanguage getBuildID getHeapBase getMainNsoBase isProgramRunning game charge fdCount configure " +
         "getSwitchTime setSwitchTime resetSwitchTime").Split(' '), StringComparer.Ordinal);
    private static readonly HashSet<string> ReadCommands = new(
        ("peek peekAbsolute peekMain peekMulti peekAbsoluteMulti peekMainMulti pointer pointerAll pointerRelative pointerPeek pointerPeekMulti " +
         "freezeCount pixelPeek getVersion getTitleID getTitleVersion getSystemLanguage getBuildID getHeapBase getMainNsoBase isProgramRunning game charge fdCount").Split(' '),
        StringComparer.Ordinal);
    public BotbaseCapabilities(BotbaseProfile profile)
    {
        if (!Enum.IsDefined(profile)) throw new ArgumentOutOfRangeException(nameof(profile));
        Profile = profile;
    }
    public BotbaseProfile Profile { get; }
    public bool UseCRLF => Profile is not (BotbaseProfile.KoiUsb25 or BotbaseProfile.PlatformUsb1);
    public bool IsPlatform => Profile is BotbaseProfile.PlatformTcp1 or BotbaseProfile.PlatformUsb1;
    public CommandAvailability GetAvailability(string command)
    {
        if (command is "getCapabilities" or "getProtocolVersion")
            return IsPlatform ? CommandAvailability.StaticCandidate : CommandAvailability.Unsupported;
        if (!NativeCommands.Contains(command) || (Profile == BotbaseProfile.OriginalTcp25 && TimeCommands.Contains(command)))
            return CommandAvailability.Unsupported;
        if (Profile == BotbaseProfile.KoiUsb25 && command is "getBuildID" or "freezeCount")
            return CommandAvailability.KnownDefect;
        return CommandAvailability.StaticCandidate;
    }
    public bool IsReadOnly(string command) => ReadCommands.Contains(command) || (IsPlatform && command is "getCapabilities" or "getProtocolVersion");
    public bool ExpectsReply(string command) => IsReadOnly(command) || TimeCommands.Contains(command);
}

public interface ISwitchTransport
{
    BotbaseCapabilities Capabilities { get; }
    bool Connected { get; }
    void Connect();
    void Disconnect();
    Task SendAsync(byte[] command, bool allowMutation, CancellationToken token);
    Task<byte[]> QueryAsync(byte[] command, bool allowMutation, CancellationToken token);
    Task<byte[]> QueryBytesAsync(byte[] command, int expectedBytes, CancellationToken token);
    Task<byte[]> CaptureScreenAsync(CancellationToken token) => throw new NotSupportedException();
}

/// <summary>Adapter over the existing transaction engines; no automatic probing or replay.
/// Raw QueryAsync returns the native wire representation, including TCP LF.
/// QueryBytesAsync normalizes bounded fixed-length HEX/binary memory data.</summary>
public sealed class SwitchTransport : ISwitchTransport
{
    private readonly ISwitchConnectionAsync connection;
    public SwitchTransport(SwitchConnectionConfig config, BotbaseProfile profile)
    {
        ArgumentNullException.ThrowIfNull(config);
        Capabilities = new(profile);
        if (config.UseCRLF != Capabilities.UseCRLF)
            throw new ArgumentException("Firmware profile and transport differ.", nameof(profile));
        connection = config.CreateAsynchronous();
    }
    public SwitchTransport(SwitchUSBAsync usb) : this(usb, BotbaseProfile.KoiUsb25) { }
    public SwitchTransport(SwitchUSBAsync usb, BotbaseProfile profile)
    {
        connection = usb ?? throw new ArgumentNullException(nameof(usb));
        Capabilities = new(profile);
        if (Capabilities.UseCRLF) throw new ArgumentException("USB profile required.", nameof(profile));
    }
    public void ConfigureTcpSocketPerformance(bool noDelay, int? receiveBufferBytes = null, int? sendBufferBytes = null)
    {
        if (connection is not SwitchSocketAsync tcp) throw new NotSupportedException("TCP transport required.");
        tcp.ConfigureSocketPerformance(noDelay, receiveBufferBytes, sendBufferBytes);
    }
    public BotbaseCapabilities Capabilities { get; }
    public bool Connected => connection.Connected &&
        (connection is not SwitchSocketAsync tcp || !tcp.IsTransportDesynchronized);
    public void Connect() => connection.Connect();
    public void Disconnect() => connection.Disconnect();
    private static byte[] Snapshot(byte[] command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Length == 0 || command.Length >= TransportBounds.MaxCommandBytes)
            throw new ArgumentOutOfRangeException(nameof(command));
        return (byte[])command.Clone();
    }
    private string Validate(byte[] command, bool expectsReply, bool allowMutation)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Length == 0 || command.Length >= TransportBounds.MaxCommandBytes)
            throw new ArgumentOutOfRangeException(nameof(command));
        var span = command.AsSpan();
        if (Capabilities.UseCRLF)
        {
            if (span.Length < 3 || span[^1] != 10 || span[^2] != 13) throw new ArgumentException("TCP command requires CRLF.");
            span = span[..^2];
        }
        foreach (byte b in span)
            if (b < 32 || b > 126) throw new ArgumentException("Only one printable ASCII command is permitted.");
        int separator = span.IndexOf((byte)' ');
        var name = Encoding.ASCII.GetString(separator < 0 ? span : span[..separator]);
        if (Capabilities.GetAvailability(name) != CommandAvailability.StaticCandidate)
            throw new NotSupportedException($"Command {name} unavailable in {Capabilities.Profile}.");
        if (Capabilities.ExpectsReply(name) != expectsReply)
            throw new ArgumentException("Request response mode does not match command.");
        if (!Capabilities.IsReadOnly(name) && !allowMutation)
            throw new InvalidOperationException("Explicit mutation authorization is required.");
        // Echo/debug output is incompatible with untagged transaction pairing.
        if (name == "configure")
        {
            string[] parts = Encoding.ASCII.GetString(span).Split(' ');
            if (parts.Length != 3) throw new ArgumentException("Invalid configure command.");
            if ((parts[1] is "echoCommands" or "printDebugResultCodes") && parts[2] != "0")
                throw new NotSupportedException("Echo and debug output are not supported by this transaction adapter.");
        }
        return name;
    }
    public Task SendAsync(byte[] command, bool allowMutation, CancellationToken token)
        => SendOwnedAsync(Snapshot(command), allowMutation, token);

    internal Task SendOwnedAsync(byte[] command, bool allowMutation, CancellationToken token)
    {
        Validate(command, false, allowMutation);
        return connection switch
        {
            SwitchSocketAsync tcp => tcp.SendOwnedAsync(command, token).AsTask(),
            SwitchUSBAsync usb => usb.SendOwnedAsync(command, token),
            _ => throw new NotSupportedException()
        };
    }
    public Task<byte[]> QueryAsync(byte[] command, bool allowMutation, CancellationToken token)
        => QueryOwnedAsync(Snapshot(command), allowMutation, token);

    internal Task<byte[]> QueryOwnedAsync(byte[] command, bool allowMutation, CancellationToken token)
    {
        string name = Validate(command, true, allowMutation);
        if (name is "peek" or "peekAbsolute" or "peekMain" or "peekMulti" or "peekAbsoluteMulti" or "peekMainMulti" or "pointerPeek" or "pointerPeekMulti" or "pixelPeek")
            throw new NotSupportedException("Use a fixed-length memory query or a dedicated legacy SDK method; variable-sized metadata requires its own codec.");
        if (name == "game")
        {
            string sub = Encoding.ASCII.GetString(command).TrimEnd('\r', '\n');
            int max = sub switch
            {
                "game version" => 18, "game rating" => 16,
                "game author" => 258, "game name" => 514,
                "game icon" when Capabilities.UseCRLF || Capabilities.IsPlatform => 262145,
                "game icon" => throw new NotSupportedException("Koi USB icon length includes uninitialized tail."),
                _ => throw new ArgumentException("Unknown game metadata field.")
            };
            return connection switch
            {
                SwitchSocketAsync tcp => tcp.QueryBoundedLineAsync(command, max, token),
                SwitchUSBAsync usb => usb.QueryBoundedAsync(command, max, token),
                _ => throw new NotSupportedException()
            };
        }
        return connection switch
        {
            SwitchSocketAsync tcp => tcp.QueryBoundedLineAsync(command, 256, token),
            SwitchUSBAsync usb => usb.QueryBoundedAsync(command, 256, token),
            _ => throw new NotSupportedException()
        };
    }
    public Task<byte[]> CaptureScreenAsync(CancellationToken token) => connection switch
    {
        SwitchSocketAsync tcp => tcp.PixelPeek(token),
        SwitchUSBAsync usb => usb.PixelPeek(token),
        _ => throw new NotSupportedException()
    };
    public Task<byte[]> QueryBytesAsync(byte[] command, int expectedBytes, CancellationToken token)
        => QueryBytesOwnedAsync(Snapshot(command), expectedBytes, token);

    internal Task<byte[]> QueryBytesOwnedAsync(byte[] command, int expectedBytes, CancellationToken token)
    {
        string name = Validate(command, true, false);
        if (name is not ("peek" or "peekAbsolute" or "peekMain" or "peekMulti" or "peekAbsoluteMulti" or "peekMainMulti" or "pointerPeek" or "pointerPeekMulti"))
            throw new ArgumentException("Not a fixed-length memory command.");
        if (expectedBytes <= 0 || expectedBytes > TransportBounds.MaxFrameBytes)
            throw new ArgumentOutOfRangeException(nameof(expectedBytes));
        if (Capabilities.IsPlatform && expectedBytes > 2 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(expectedBytes), "Platform firmware caps replies at 2 MiB.");
        WireArguments.ValidateFixedRead(command, name, expectedBytes);
        return connection switch
        {
            SwitchSocketAsync tcp => tcp.QueryFixedBytesAsync(command, expectedBytes, token),
            SwitchUSBAsync usb => usb.QueryFixedBytesAsync(command, expectedBytes, token),
            _ => throw new NotSupportedException()
        };
    }
}
