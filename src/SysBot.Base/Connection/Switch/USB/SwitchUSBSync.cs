using System;
using static SysBot.Base.SwitchOffsetTypeUtil;

namespace SysBot.Base;

/// <summary>
/// Connection to a Nintendo Switch hosting the sys-module via USB.
/// </summary>
/// <remarks>
/// Interactions are performed synchronously.
/// </remarks>
public sealed class SwitchUSBSync : SwitchUSB, ISwitchConnectionSync
{
#if ACNH_LEGACY
    public SwitchUSBSync(int port) : base(port) { }
#else
    public SwitchUSBSync(int Port) : base(Port) { }
#endif
    public SwitchUSBSync(int port, IUsbEndpointChannel endpoint) : base(port, endpoint) { }

    public ulong GetHeapBase()
    {
        byte[] baseBytes = Exchange(SwitchCommand.GetHeapBase(false), expectedBytes: 8);
        return BitConverter.ToUInt64(baseBytes, 0);
    }

    public ulong GetMainNsoBase()
    {
        byte[] baseBytes = Exchange(SwitchCommand.GetMainNsoBase(false), expectedBytes: 8);
        return BitConverter.ToUInt64(baseBytes, 0);
    }

    public byte[] ReadBytes(uint offset, int length) => Read(Heap, offset, length);

    public byte[] ReadBytesAbsolute(ulong offset, int length) => Read(Absolute, offset, length);

    public byte[] ReadBytesMain(ulong offset, int length) => Read(Main, offset, length);

    public void WriteBytes(ReadOnlySpan<byte> data, uint offset) => Write(Heap, data, offset);

    public void WriteBytesAbsolute(ReadOnlySpan<byte> data, ulong offset) => Write(Absolute, data, offset);

    public void WriteBytesMain(ReadOnlySpan<byte> data, ulong offset) => Write(Main, data, offset);

    // Legacy CLR signatures; uses the existing bounded transport.
    public void WriteBytes(byte[] data, uint offset)
    {
        ArgumentNullException.ThrowIfNull(data);
        WriteBytes((ReadOnlySpan<byte>)data, offset);
    }

    public void WriteBytesAbsolute(byte[] data, ulong offset)
    {
        ArgumentNullException.ThrowIfNull(data);
        WriteBytesAbsolute((ReadOnlySpan<byte>)data, offset);
    }

    public void WriteBytesMain(byte[] data, ulong offset)
    {
        ArgumentNullException.ThrowIfNull(data);
        WriteBytesMain((ReadOnlySpan<byte>)data, offset);
    }
}
