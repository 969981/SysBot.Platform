using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace SysBot.Base;

/// <summary>
/// Abstract class representing the communication over USB.
/// </summary>
public abstract class SwitchUSB : IConsoleConnection
{
    private readonly object _sync = new();
    private readonly IUsbEndpointChannel endpoint;
    private readonly Func<byte[], int, int, int, int> readEndpoint;
    private readonly byte[] requestHeader = new byte[4];
    private readonly byte[] responseHeader = new byte[4];
    private bool skipReadDelay;
    private bool directRawRead;
    private long sessionGeneration;

    // Capture before scheduling, verify under the same monitor as Open/Close.
    internal long CaptureSession() => Interlocked.Read(ref sessionGeneration);
    internal T InSession<T>(long generation, CancellationToken token, Func<T> operation)
    {
        // Do not wait indefinitely on a busy monitor after caller cancellation.
        // Non-cancellable calls keep the original blocking monitor path.
        if (token.CanBeCanceled)
        {
            token.ThrowIfCancellationRequested();
            while (!Monitor.TryEnter(_sync, 25))
                token.ThrowIfCancellationRequested();
        }
        else Monitor.Enter(_sync);
        try
        {
            token.ThrowIfCancellationRequested();
            if (generation != CaptureSession() || !Connected || !endpoint.IsOpen)
                throw new IOException("USB connection changed or is closed; queued request rejected.");
            return operation();
        }
        finally { Monitor.Exit(_sync); }
    }
    internal void InSession(long generation, CancellationToken token, Action operation)
        => InSession(generation, token, () => { operation(); return true; });

    protected SwitchUSB(int port) : this(port, new LibUsbEndpointChannel(port)) { }

    protected SwitchUSB(int port, IUsbEndpointChannel endpoint)
    {
        this.endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        readEndpoint = this.endpoint.Read;
        Name = Label = $"USB-{port}";
    }

    /// <summary>Explicit opt-in for a caller-confirmed Platform USB firmware.
    /// Direct raw reads may modify the caller's buffer on failure; discard it on error.
    /// No effect on writes, framing, transaction lock or response deadline.</summary>
    public void ConfigureReadPerformance(BotbaseProfile profile, bool skipReadDelay = false, bool directRawRead = false)
    {
        if (profile != BotbaseProfile.PlatformUsb1)
            throw new NotSupportedException("Explicit Platform USB firmware is required.");
        lock (_sync)
        {
            this.skipReadDelay = skipReadDelay;
            this.directRawRead = directRawRead;
        }
    }

    public void ResetReadPerformance()
    {
        lock (_sync) { skipReadDelay = false; directRawRead = false; }
    }

    public int BaseDelay { get; set; } = 1;

    public bool Connected { get; protected set; }

    public int DelayFactor { get; set; } = 1000;

    public string Label { get; set; }

    public int MaximumTransferSize { get; set; } = 0x1C0;

    public string Name { get; }

    public void Connect()
    {
        lock (_sync)
        {
            if (Connected && endpoint.IsOpen) return;
            Disconnect();
            try
            {
                endpoint.Open();
                if (!endpoint.IsOpen) throw new IOException("USB endpoint open failed.");
                Connected = true;
            }
            catch { Disconnect(); throw; }
        }
    }

    public void Disconnect()
    {
        lock (_sync)
        {
            Interlocked.Increment(ref sessionGeneration);
            Connected = false;
            try { endpoint.Close(); }
            catch (Exception ex) { LogError(ex.Message); }
        }
    }

    public void Log(string message) => LogInfo(message);

    public void LogError(string message) => LogUtil.LogErrorCore(Label, message);

    public void LogInfo(string message) => LogUtil.LogInfoCore(Label, message);

    public int Read(byte[] buffer)
    {
        lock (_sync)
            return ReadInternal(buffer);
    }

    public void Reset()
    {
        lock (_sync) { Disconnect(); Connect(); }
    }

    public int Send(byte[] buffer)
    {
        lock (_sync)
            return SendInternal(buffer);
    }

    public void WriteSmall(ICommandBuilder b, ReadOnlySpan<byte> data, ulong offset)
    {
        TransportBounds.ValidateMemoryRange(b.Type, offset, data.Length);
        if (data.Length > 0x1000) throw new ArgumentOutOfRangeException(nameof(data));
        lock (_sync)
        {
            var cmd = b.Poke(offset, data, false);
            SendInternal(cmd);
            Thread.Sleep(1);
        }
    }

#if ACNH_LEGACY
    // Compatibility for SDK-issued historical delegates only. Unknown delegates fail before I/O.
    protected byte[] Read(ulong offset, int length, Func<ulong, int, byte[]> method)
        => Read(SwitchOffsetTypeExtensions.RequireUsbBuilder(method), offset, length);
    protected byte[] ReadMulti(IReadOnlyDictionary<ulong, int> offsetSizes, Func<IReadOnlyDictionary<ulong, int>, byte[]> method)
        => ReadMulti(SwitchOffsetTypeExtensions.RequireUsbBuilder(method), offsetSizes);
    protected void Write(byte[] data, ulong offset, Func<ulong, byte[], byte[]> method)
    {
        ArgumentNullException.ThrowIfNull(data);
        Write(SwitchOffsetTypeExtensions.RequireUsbBuilder(method), data, offset);
    }
    public void WriteSmall(byte[] data, ulong offset, Func<ulong, byte[], byte[]> method)
    {
        ArgumentNullException.ThrowIfNull(data);
        WriteSmall(SwitchOffsetTypeExtensions.RequireUsbBuilder(method), data, offset);
    }
#endif

    protected byte[] PixelPeekUSB() => ReadBulkUSB();

    // Every typed query sends and consumes the response under one lock.
    // Cancellation while waiting is checked before any bytes are sent.
    protected byte[] Exchange(byte[] command, CancellationToken token = default, int? expectedBytes = null)
        => ExchangeBounded(command, token, expectedBytes ?? UsbFrameCodec.MaxResponseBytes, expectedBytes);

    // Bound the declared frame before allocating or reading its payload.
    internal byte[] ExchangeBounded(byte[] command, CancellationToken token, int maxBytes, int? expectedBytes = null)
    {
        if (maxBytes < 0 || maxBytes > UsbFrameCodec.MaxResponseBytes)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            SendInternal(command, token);
            try
            {
                byte[] data = ReadFrame(token, maxBytes);
                return expectedBytes.HasValue ? UsbFrameCodec.RequireLength(data, expectedBytes.Value) : data;
            }
            catch { Disconnect(); throw; }
        }
    }

    protected int SendWithCancellation(byte[] command, CancellationToken token)
    {
        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            return SendInternal(command, token);
        }
    }

    // Preserve the original protected CLR signature for previously compiled subclasses.
    protected byte[] Read(ICommandBuilder b, ulong offset, int length)
        => Read(b, offset, length, CancellationToken.None);

    protected byte[] Read(ICommandBuilder b, ulong offset, int length, CancellationToken token = default)
    {
        TransportBounds.ValidateMemoryRange(b.Type, offset, length);
        if (length == 0) return Array.Empty<byte>();
        return Exchange(b.Peek(offset, length, false), token, length);
    }

    protected byte[] ReadBulkUSB()
    {
        lock (_sync)
        {
            try { return ReadFrame(CancellationToken.None); }
            catch { Disconnect(); throw; }
        }
    }

    private byte[] ReadFrame(CancellationToken token, int maxBytes = UsbFrameCodec.MaxResponseBytes)
    {
        PrepareRead();
        return UsbFrameCodec.ReadFrame(readEndpoint, responseHeader, maxBytes: maxBytes, token: token);
    }

    private void PrepareRead()
    {
        if (!Connected || !endpoint.IsOpen) throw new IOException("USB device not connected.");
        if (!skipReadDelay) Thread.Sleep(1);
    }

    // Forward the legacy binary entry point to the same validated transaction engine.
    protected byte[] ReadMulti(ICommandBuilder b, IReadOnlyDictionary<ulong, int> offsetSizes)
        => ReadMulti(b, offsetSizes, CancellationToken.None);

    protected byte[] ReadMulti(ICommandBuilder b, IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token = default)
    {
        int total = TransportBounds.ValidateMulti(b.Type, offsetSizes);
        if (total == 0) return Array.Empty<byte>();
        return Exchange(b.PeekMulti(offsetSizes, false), token, total);
    }

    // Preserve the original binary entry point without duplicating write logic.
    protected void Write(ICommandBuilder b, ReadOnlySpan<byte> data, ulong offset)
        => Write(b, data, offset, CancellationToken.None);

    protected void Write(ICommandBuilder b, ReadOnlySpan<byte> data, ulong offset, CancellationToken token = default)
    {
        TransportBounds.ValidateMemoryRange(b.Type, offset, data.Length);
        if (MaximumTransferSize <= 0 || DelayFactor <= 0 || BaseDelay < 0)
            throw new InvalidOperationException("Invalid USB transfer settings.");
        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            int chunkSize = Math.Min(MaximumTransferSize, 0x1000);
            for (int i = 0; i < data.Length; i += chunkSize)
            {
                token.ThrowIfCancellationRequested();
                int length = Math.Min(chunkSize, data.Length - i);
                SendInternal(b.Poke(offset + (ulong)i, data.Slice(i, length), false), token);
                if (i + length < data.Length)
                {
                    int delay = chunkSize / DelayFactor + BaseDelay;
                    if (token.CanBeCanceled) { if (token.WaitHandle.WaitOne(delay)) token.ThrowIfCancellationRequested(); }
                    else Thread.Sleep(delay);
                }
            }
        }
    }

    private int ReadInternal(byte[] buffer)
    {
        try
        {
            PrepareRead();
            return UsbFrameCodec.ReadInto(readEndpoint, responseHeader, buffer, directRawRead);
        }
        catch { Disconnect(); throw; }
    }

    private int SendInternal(byte[] buffer, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        UsbFrameCodec.WriteRequestHeader(requestHeader, buffer.Length);
        // Legacy USB payload excludes CR/LF, firmware inserts them.
        if (Array.IndexOf(buffer, (byte)'\n') >= 0 || Array.IndexOf(buffer, (byte)'\r') >= 0)
            throw new ArgumentException("USB commands must be one unterminated payload.", nameof(buffer));
        if (!Connected || !endpoint.IsOpen) throw new IOException("USB device not connected.");
        token.ThrowIfCancellationRequested();
        try
        {
            int n = endpoint.Write(requestHeader, 2000);
            if (n != requestHeader.Length) throw new IOException("USB request header short write.");
            token.ThrowIfCancellationRequested();
            n = endpoint.Write(buffer, 2000);
            if (n != buffer.Length) throw new IOException("USB request payload short write.");
            token.ThrowIfCancellationRequested();
            return n;
        }
        catch { Disconnect(); throw; }
    }

}
