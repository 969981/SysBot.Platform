using LibUsbDotNet;
using LibUsbDotNet.Main;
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
    private static readonly object _registry = new();

    private readonly object _sync = new();

    private readonly int Port;

    private UsbEndpointReader? reader;

    private UsbDevice? SwDevice;

    private UsbEndpointWriter? writer;

    protected SwitchUSB(int port)
    {
        Port = port;
        Name = Label = $"USB-{port}";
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
            if (Connected && SwDevice is { IsOpen: true }) return;
            Disconnect();
            try
            {
                SwDevice = TryFindUSB() ?? throw new IOException("USB device not found.");
                if (SwDevice is not IUsbDevice usb)
                    throw new IOException("Device is using a WinUSB driver. Use libusbK and create a filter.");
                if (!usb.UsbRegistryInfo.IsAlive) usb.ResetDevice();
                if (usb.IsOpen) usb.Close();
                usb.Open();
                if (!usb.IsOpen) throw new IOException("USB device open failed.");
                usb.SetConfiguration(1);
                if (!usb.ClaimInterface(0))
                {
                    usb.ReleaseInterface(0);
                    if (!usb.ClaimInterface(0)) throw new IOException("USB interface claim failed.");
                }
                reader = SwDevice.OpenEndpointReader(ReadEndpointID.Ep01);
                writer = SwDevice.OpenEndpointWriter(WriteEndpointID.Ep01);
                if (reader == null || writer == null) throw new IOException("USB endpoints unavailable.");
                Connected = true;
            }
            catch
            {
                Disconnect();
                throw;
            }
        }
    }

    public void Disconnect()
    {
        lock (_sync)
        {
            Connected = false;
            try { reader?.Dispose(); } catch (Exception ex) { LogError(ex.Message); }
            try { writer?.Dispose(); } catch (Exception ex) { LogError(ex.Message); }
            reader = null;
            writer = null;
            try
            {
                if (SwDevice is { IsOpen: true } x)
                {
                    try { if (x is IUsbDevice usb) usb.ReleaseInterface(0); }
                    finally { x.Close(); }
                }
            }
            catch (Exception ex) { LogError(ex.Message); }
            finally { SwDevice = null; }
        }
    }

    public void Log(string message) => LogInfo(message);

    public void LogError(string message) => LogUtil.LogError(Label, message);

    public void LogInfo(string message) => LogUtil.LogInfo(Label, message);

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

    protected byte[] PixelPeekUSB() => ReadBulkUSB();

    // Every typed query sends and consumes the response under one lock.
    // Cancellation while waiting is checked before any bytes are sent.
    protected byte[] Exchange(byte[] command, CancellationToken token = default, int? expectedBytes = null)
    {
        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            SendInternal(command);
            try
            {
                byte[] data = ReadFrame(token);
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
            return SendInternal(command);
        }
    }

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

    private byte[] ReadFrame(CancellationToken token)
    {
        if (!Connected || reader == null) throw new IOException("USB device not connected.");
        Thread.Sleep(1);
        return UsbFrameCodec.ReadFrame((buffer, offset, count, timeout) =>
        {
            var ec = reader.Read(buffer, offset, Math.Min(reader.ReadBufferSize, count), timeout, out int n);
            if (ec != ErrorCode.None) throw new IOException("USB read failed: " + UsbDevice.LastErrorString);
            return n;
        }, token: token);
    }

    protected byte[] ReadMulti(ICommandBuilder b, IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token = default)
    {
        int total = TransportBounds.ValidateMulti(b.Type, offsetSizes);
        if (total == 0) return Array.Empty<byte>();
        return Exchange(b.PeekMulti(offsetSizes, false), token, total);
    }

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
                SendInternal(b.Poke(offset + (ulong)i, data.Slice(i, length), false));
                if (i + length < data.Length)
                    Thread.Sleep(chunkSize / DelayFactor + BaseDelay);
            }
        }
    }

    private int ReadInternal(byte[] buffer)
    {
        try
        {
            byte[] data = ReadFrame(CancellationToken.None);
            if (data.Length > buffer.Length) throw new InvalidDataException("USB response exceeds destination.");
            data.CopyTo(buffer, 0);
            return data.Length;
        }
        catch { Disconnect(); throw; }
    }

    private int SendInternal(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        byte[] header = UsbFrameCodec.RequestHeader(buffer.Length);
        // Legacy USB payload excludes CR/LF, firmware inserts them.
        if (Array.IndexOf(buffer, (byte)'\n') >= 0 || Array.IndexOf(buffer, (byte)'\r') >= 0)
            throw new ArgumentException("USB commands must be one unterminated payload.", nameof(buffer));
        if (!Connected || writer == null) throw new IOException("USB device not connected.");
        try
        {
            var ec = writer.Write(header, 2000, out int n);
            if (ec != ErrorCode.None || n != header.Length) throw new IOException("USB request header short write.");
            ec = writer.Write(buffer, 2000, out n);
            if (ec != ErrorCode.None || n != buffer.Length) throw new IOException("USB request payload short write.");
            return n;
        }
        catch { Disconnect(); throw; }
    }

    private UsbDevice? TryFindUSB()
    {
        lock (_registry)
        {
            foreach (var device in UsbDevice.AllLibUsbDevices)
            {
                if (device is not UsbRegistry ur)
                    continue;
                if (ur.Vid != 0x057E)
                    continue;
                if (ur.Pid != 0x3000)
                    continue;

                ur.DeviceProperties.TryGetValue("Address", out var addr);
                if (Port.ToString() != addr?.ToString())
                    continue;

                return ur.Device;
            }
        }
        return null;
    }

}
