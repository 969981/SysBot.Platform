using LibUsbDotNet;
using LibUsbDotNet.Main;
using System;
using System.IO;

namespace SysBot.Base;

/// <summary>One USB endpoint pair. Open must establish a fresh session; Close discards it.
/// Read returns actual progress, Write returns actual bytes accepted. Errors throw.
/// No implicit replay, and no device operations may occur before Open.</summary>
public interface IUsbEndpointChannel
{
    bool IsOpen { get; }
    void Open();
    void Close();
    int Read(byte[] buffer, int offset, int count, int timeoutMs);
    int Write(byte[] buffer, int timeoutMs);
}

internal sealed class LibUsbEndpointChannel(int port) : IUsbEndpointChannel
{
    private static readonly object Registry = new();
    private UsbDevice? device;
    private UsbEndpointReader? reader;
    private UsbEndpointWriter? writer;
    public bool IsOpen => device is { IsOpen: true } && reader != null && writer != null;

    public void Open()
    {
        if (IsOpen) return;
        Close();
        try
        {
            lock (Registry)
            {
                foreach (var item in UsbDevice.AllLibUsbDevices)
                {
                    if (item is not UsbRegistry ur || ur.Vid != 0x057E || ur.Pid != 0x3000) continue;
                    ur.DeviceProperties.TryGetValue("Address", out var address);
                    if (port.ToString() != address?.ToString()) continue;
                    device = ur.Device;
                    break;
                }
            }
            if (device is not IUsbDevice usb) throw new IOException("USB device not found or using WinUSB; use libusbK.");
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
            reader = device.OpenEndpointReader(ReadEndpointID.Ep01);
            writer = device.OpenEndpointWriter(WriteEndpointID.Ep01);
            if (!IsOpen) throw new IOException("USB endpoints unavailable.");
        }
        catch { Close(); throw; }
    }

    public void Close()
    {
        try
        {
            try { reader?.Dispose(); }
            finally { writer?.Dispose(); }
        }
        finally
        {
            reader = null;
            writer = null;
            try
            {
                if (device is { IsOpen: true } x)
                {
                    try { if (x is IUsbDevice usb) usb.ReleaseInterface(0); }
                    finally { x.Close(); }
                }
            }
            finally { device = null; }
        }
    }

    public int Read(byte[] buffer, int offset, int count, int timeoutMs)
    {
        if (!IsOpen || reader == null) throw new IOException("USB endpoint closed.");
        var ec = reader.Read(buffer, offset, Math.Min(reader.ReadBufferSize, count), timeoutMs, out int n);
        if (ec != ErrorCode.None) throw new IOException("USB read failed: " + UsbDevice.LastErrorString);
        return n;
    }

    public int Write(byte[] buffer, int timeoutMs)
    {
        if (!IsOpen || writer == null) throw new IOException("USB endpoint closed.");
        var ec = writer.Write(buffer, timeoutMs, out int n);
        if (ec != ErrorCode.None) throw new IOException("USB write failed: " + UsbDevice.LastErrorString);
        return n;
    }
}
