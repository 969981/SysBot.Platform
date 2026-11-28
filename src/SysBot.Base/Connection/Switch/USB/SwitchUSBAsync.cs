using System;
using System.Collections.Generic;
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
    public SwitchUSBAsync(int Port) : base(Port) { }
    public SwitchUSBAsync(int port, IUsbEndpointChannel endpoint) : base(port, endpoint) { }
    private readonly UsbIoWorker? worker;
    public SwitchUSBAsync(int port,bool dedicatedIo) : base(port) { if(dedicatedIo)worker=new(); }
    public SwitchUSBAsync(int port,IUsbEndpointChannel endpoint,bool dedicatedIo) : base(port,endpoint) { if(dedicatedIo)worker=new(); }
    public bool DedicatedIoEnabled=>worker!=null;
    private Task<T> Schedule<T>(Func<T> action,CancellationToken token)
    {
        long generation=CaptureGeneration();
        if(worker==null)return Task.Run(()=>ExecuteForGeneration(generation,action,token),token);
        return worker.Submit(()=>ExecuteForGeneration(generation,action,token),token);
    }
    private Task Schedule(Action action,CancellationToken token)
        => Schedule(()=>{action();return true;},token);

    internal Task<byte[]> QueryFixedBytesAsync(byte[] command, int length, CancellationToken token)
        => Schedule(() => Exchange(command, token, length), token);

    public Task<string> GetBotbaseVersion(CancellationToken token)
    {
        return Schedule(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetBotbaseVersion(false), token);
            return Encoding.UTF8.GetString(baseBytes).Trim('\0');
        }, token);
    }

    public Task<string> GetGameInfo(string info, CancellationToken token)
    {
        return Schedule(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetGameInfo(info, false), token);
            return Encoding.UTF8.GetString(baseBytes).Trim('\0');
        }, token);
    }

    public Task<ulong> GetHeapBaseAsync(CancellationToken token)
    {
        return Schedule(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetHeapBase(false), token, 8);
            return BitConverter.ToUInt64(baseBytes, 0);
        }, token);
    }

    public Task<ulong> GetMainNsoBaseAsync(CancellationToken token)
    {
        return Schedule(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetMainNsoBase(false), token, 8);
            return BitConverter.ToUInt64(baseBytes, 0);
        }, token);
    }

    public Task<string> GetTitleID(CancellationToken token)
    {
        return Schedule(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.GetTitleID(false), token, 8);
            return BitConverter.ToUInt64(baseBytes, 0).ToString("X16").Trim();
        }, token);
    }

    public Task<bool> IsProgramRunning(ulong pid, CancellationToken token)
    {
        return Schedule(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.IsProgramRunning(pid, false), token, 1);
            return baseBytes.Length == 1 && BitConverter.ToBoolean(baseBytes, 0);
        }, token);
    }

    public Task<byte[]> PixelPeek(CancellationToken token)
    {
        return Schedule(() =>
        {
            return Exchange(SwitchCommand.PixelPeek(false), token);
        }, token);
    }

    public Task<ulong> PointerAll(IEnumerable<long> jumps, CancellationToken token)
    {
        return Schedule(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.PointerAll(jumps, false), token, 8);
            return BitConverter.ToUInt64(baseBytes, 0);
        }, token);
    }

    public Task<byte[]> PointerPeek(int size, IEnumerable<long> jumps, CancellationToken token)
    {
        return Schedule(() =>
        {
            if (size < 0 || size > TransportBounds.MaxFrameBytes) throw new ArgumentOutOfRangeException(nameof(size));
            if (size == 0) return Array.Empty<byte>();
            return Exchange(SwitchCommand.PointerPeek(jumps, size, false), token, size);
        }, token);
    }

    public Task PointerPoke(byte[] data, IEnumerable<long> jumps, CancellationToken token)
    {
        return Schedule(() => SendWithCancellation(SwitchCommand.PointerPoke(jumps, data, false), token), token);
    }

    public Task<ulong> PointerRelative(IEnumerable<long> jumps, CancellationToken token)
    {
        return Schedule(() =>
        {
            byte[] baseBytes = Exchange(SwitchCommand.PointerRelative(jumps, false), token, 8);
            return BitConverter.ToUInt64(baseBytes, 0);
        }, token);
    }

    public Task<byte[]> ReadBytesAbsoluteAsync(ulong offset, int length, CancellationToken token) => Schedule(() => Read(Absolute, offset, length, token), token);

    public Task<byte[]> ReadBytesAbsoluteMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => Schedule(() => ReadMulti(Absolute, offsetSizes, token), token);

    public Task<byte[]> ReadBytesAsync(uint offset, int length, CancellationToken token) => Schedule(() => Read(Heap, offset, length, token), token);

    public Task<byte[]> ReadBytesMainAsync(ulong offset, int length, CancellationToken token) => Schedule(() => Read(Main, offset, length, token), token);

    public Task<byte[]> ReadBytesMainMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => Schedule(() => ReadMulti(Main, offsetSizes, token), token);

    public Task<byte[]> ReadBytesMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => Schedule(() => ReadMulti(Heap, offsetSizes, token), token);

    public Task<byte[]> ReadRaw(byte[] command, int length, CancellationToken token)
    {
        return Schedule(() =>
        {
            return Exchange(command, token);
        }, token);
    }

    public ValueTask<int> SendAsync(byte[] data, CancellationToken token)
    {
        var res = Schedule(() => SendWithCancellation(data, token), token);
        return new ValueTask<int>(res);
    }

    public Task SendRaw(byte[] command, CancellationToken token)
    {
        return Schedule(() => SendWithCancellation(command, token), token);
    }

    public Task WriteBytesAbsoluteAsync(byte[] data, ulong offset, CancellationToken token) => Schedule(() => Write(Absolute, data, offset, token), token);

    public Task WriteBytesAsync(byte[] data, uint offset, CancellationToken token) => Schedule(() => Write(Heap, data, offset, token), token);

    public Task WriteBytesMainAsync(byte[] data, ulong offset, CancellationToken token) => Schedule(() => Write(Main, data, offset, token), token);
}
