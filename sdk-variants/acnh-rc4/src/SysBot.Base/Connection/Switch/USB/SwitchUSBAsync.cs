using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static SysBot.Base.SwitchOffsetTypeUtil;

namespace SysBot.Base;

/// <summary>
/// Connection to a Nintendo Switch hosting the sys-module via USB.
/// </summary>
/// <remarks>
/// Interactions are performed asynchronously.
/// </remarks>
public sealed class SwitchUSBAsync : SwitchUSB, ISwitchConnectionAsync
{
#if ACNH_LEGACY
    public SwitchUSBAsync(int port) : base(port) { }
#else
    public SwitchUSBAsync(int Port) : base(Port) { }
#endif
    public SwitchUSBAsync(int port, IUsbEndpointChannel endpoint) : base(port, endpoint) { }

    private readonly UsbIoWorker? worker;
    public SwitchUSBAsync(int port, bool dedicatedIo) : base(port) { if (dedicatedIo) worker = new(); }
    public SwitchUSBAsync(int port, IUsbEndpointChannel endpoint, bool dedicatedIo) : base(port, endpoint) { if (dedicatedIo) worker = new(); }
    public bool DedicatedIoEnabled => worker != null;

    private Task<T> RunSession<T>(Func<T> action, CancellationToken token)
    {
        long generation = CaptureSession();
        return worker == null
            ? Task.Run(() => InSession(generation, token, action), token)
            : worker.Submit(() => InSession(generation, token, action), token);
    }
    private Task RunSession(Action action, CancellationToken token)
        => RunSession(() => { action(); return true; }, token);

    internal Task<byte[]> QueryFixedBytesAsync(byte[] command, int length, CancellationToken token)
        => RunSession(() => Exchange(command, token, length), token);

    public Task<string> GetBotbaseVersion(CancellationToken token)
    {
        return RunSession(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetBotbaseVersion(false), token);
            return Encoding.UTF8.GetString(baseBytes).Trim('\0');
        }, token);
    }

    public Task<string> GetGameInfo(string info, CancellationToken token)
    {
        return RunSession(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetGameInfo(info, false), token);
            return Encoding.UTF8.GetString(baseBytes).Trim('\0');
        }, token);
    }

    public Task<ulong> GetHeapBaseAsync(CancellationToken token)
    {
        return RunSession(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetHeapBase(false), token, 8);
            return BitConverter.ToUInt64(baseBytes, 0);
        }, token);
    }

    public Task<ulong> GetMainNsoBaseAsync(CancellationToken token)
    {
        return RunSession(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetMainNsoBase(false), token, 8);
            return BitConverter.ToUInt64(baseBytes, 0);
        }, token);
    }

    public Task<string> GetTitleID(CancellationToken token)
    {
        return RunSession(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetTitleID(false), token, 8);
            return BitConverter.ToUInt64(baseBytes, 0).ToString("X16").Trim();
        }, token);
    }

    public Task<bool> IsProgramRunning(ulong pid, CancellationToken token)
    {
        return RunSession(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.IsProgramRunning(pid, false), token, 1);
            return baseBytes.Length == 1 && BitConverter.ToBoolean(baseBytes, 0);
        }, token);
    }

    public Task<byte[]> PixelPeek(CancellationToken token)
    {
        return RunSession(() =>
        {
            return Exchange(SwitchCommand.PixelPeek(false), token);
        }, token);
    }

    public Task<ulong> PointerAll(IEnumerable<long> jumps, CancellationToken token)
    {
        byte[] command = SwitchCommand.PointerAll(jumps, false);
        return RunSession(() =>
        {
            byte[] baseBytes = Exchange(command, token, 8);
            return BitConverter.ToUInt64(baseBytes, 0);
        }, token);
    }

    public Task<byte[]> PointerPeek(int size, IEnumerable<long> jumps, CancellationToken token)
    {
        long[] snapshot = jumps.ToArray();
        return RunSession(() =>
        {
            if (size < 0 || size > TransportBounds.MaxFrameBytes) throw new ArgumentOutOfRangeException(nameof(size));
            if (size == 0) return Array.Empty<byte>();
            return Exchange(SwitchCommand.PointerPeek(snapshot, size, false), token, size);
        }, token);
    }

    public Task PointerPoke(byte[] data, IEnumerable<long> jumps, CancellationToken token)
    {
        byte[] command = SwitchCommand.PointerPoke(jumps, data, false);
        return RunSession(() => SendWithCancellation(command, token), token);
    }

    public Task<ulong> PointerRelative(IEnumerable<long> jumps, CancellationToken token)
    {
        byte[] command = SwitchCommand.PointerRelative(jumps, false);
        return RunSession(() =>
        {
            byte[] baseBytes = Exchange(command, token, 8);
            return BitConverter.ToUInt64(baseBytes, 0);
        }, token);
    }

    public Task<byte[]> ReadBytesAbsoluteAsync(ulong offset, int length, CancellationToken token) => RunSession(() => Read(Absolute, offset, length, token), token);

    public Task<byte[]> ReadBytesAbsoluteMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token)
    {
        var snapshot = offsetSizes.ToDictionary(x => x.Key, x => x.Value);
        return RunSession(() => ReadMulti(Absolute, snapshot, token), token);
    }

    public Task<byte[]> ReadBytesAsync(uint offset, int length, CancellationToken token) => RunSession(() => Read(Heap, offset, length, token), token);

    public Task<byte[]> ReadBytesMainAsync(ulong offset, int length, CancellationToken token) => RunSession(() => Read(Main, offset, length, token), token);

    public Task<byte[]> ReadBytesMainMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token)
    {
        var snapshot = offsetSizes.ToDictionary(x => x.Key, x => x.Value);
        return RunSession(() => ReadMulti(Main, snapshot, token), token);
    }

    public Task<byte[]> ReadBytesMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token)
    {
        var snapshot = offsetSizes.ToDictionary(x => x.Key, x => x.Value);
        return RunSession(() => ReadMulti(Heap, snapshot, token), token);
    }

    public Task<byte[]> ReadRaw(byte[] command, int length, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ReadRawOwned((byte[])command.Clone(), token);
    }

    // Legacy public ReadRaw length remains a hint. Typed adapter has a separate bound.
    internal Task<byte[]> ReadRawOwned(byte[] command, CancellationToken token)
        => RunSession(() => Exchange(command, token), token);
    internal Task<byte[]> QueryBoundedAsync(byte[] command, int maxBytes, CancellationToken token)
        => RunSession(() => ExchangeBounded(command, token, maxBytes), token);

#if ACNH_LEGACY
    public Task<int> SendAsync(byte[] data, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(data);
        return SendOwnedAsync((byte[])data.Clone(), token);
    }
#else
    public ValueTask<int> SendAsync(byte[] data, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new ValueTask<int>(SendOwnedAsync((byte[])data.Clone(), token));
    }
#endif
    internal Task<int> SendOwnedAsync(byte[] data, CancellationToken token)
        => RunSession(() => SendWithCancellation(data, token), token);

    public Task SendRaw(byte[] command, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(command);
        return SendOwnedAsync((byte[])command.Clone(), token);
    }

    public Task WriteBytesAbsoluteAsync(byte[] data, ulong offset, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(data);
        byte[] snapshot = (byte[])data.Clone();
        return RunSession(() => Write(Absolute, snapshot, offset, token), token);
    }

    public Task WriteBytesAsync(byte[] data, uint offset, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(data);
        byte[] snapshot = (byte[])data.Clone();
        return RunSession(() => Write(Heap, snapshot, offset, token), token);
    }

    public Task WriteBytesMainAsync(byte[] data, ulong offset, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(data);
        byte[] snapshot = (byte[])data.Clone();
        return RunSession(() => Write(Main, snapshot, offset, token), token);
    }
}
