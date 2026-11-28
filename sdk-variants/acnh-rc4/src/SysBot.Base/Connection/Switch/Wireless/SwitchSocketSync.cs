using System;
using System.Threading;

namespace SysBot.Base;

/// <summary>Blocking compatibility facade over the same TCP transaction engine.</summary>
public sealed class SwitchSocketSync(IWirelessConnectionConfig cfg)
    : SwitchSocketAsync(cfg, DefaultResponseTimeout), ISwitchConnectionSync
{
    public ulong GetHeapBase() => GetHeapBaseAsync(CancellationToken.None).GetAwaiter().GetResult();
    public ulong GetMainNsoBase() => GetMainNsoBaseAsync(CancellationToken.None).GetAwaiter().GetResult();
    public byte[] ReadBytes(uint offset, int length) => ReadBytesAsync(offset, length, CancellationToken.None).GetAwaiter().GetResult();
    public byte[] ReadBytesAbsolute(ulong offset, int length) => ReadBytesAbsoluteAsync(offset, length, CancellationToken.None).GetAwaiter().GetResult();
    public byte[] ReadBytesMain(ulong offset, int length) => ReadBytesMainAsync(offset, length, CancellationToken.None).GetAwaiter().GetResult();
    public int Send(byte[] buffer) => SendAsync(buffer, CancellationToken.None).GetAwaiter().GetResult();
    public void WriteBytes(ReadOnlySpan<byte> data, uint offset) => WriteBytesAsync(data.ToArray(), offset, CancellationToken.None).GetAwaiter().GetResult();
    public void WriteBytesAbsolute(ReadOnlySpan<byte> data, ulong offset) => WriteBytesAbsoluteAsync(data.ToArray(), offset, CancellationToken.None).GetAwaiter().GetResult();
    public void WriteBytesMain(ReadOnlySpan<byte> data, ulong offset) => WriteBytesMainAsync(data.ToArray(), offset, CancellationToken.None).GetAwaiter().GetResult();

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
