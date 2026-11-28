using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SysBot.Platform.Tests;

/// <summary>In-memory USB endpoint pair. Models request header + payload,
/// one framed response, fragments, failure injection and session reset.
/// No USB driver or device is touched.</summary>
internal sealed class FakeUsbEndpoint : SysBot.Base.IUsbEndpointChannel
{
    private readonly Queue<byte> pending = new();
    private int declared;
    private int writeCalls;
    public bool IsOpen { get; private set; }
    public int OpenCount { get; private set; }
    public int CloseCount { get; private set; }
    public int ReadFragment { get; set; } = 1;
    public int ShortWriteAt { get; set; } = -1;
    public bool ZeroRead { get; set; }
    public bool FailOpen { get; set; }
    public Action? OnRead { get; set; }
    public Action? OnWrite { get; set; }
    public List<string> Commands { get; } = new();
    public Func<string, byte[]?> Respond { get; set; } = _ => null;
    public Func<byte[], byte[]> TransformFrame { get; set; } = x => x;

    public void Open()
    {
        if (FailOpen) throw new IOException("Injected open failure.");
        IsOpen = true;
        OpenCount++;
        declared = 0;
        writeCalls = 0;
        pending.Clear();
    }
    public void Close()
    {
        if (IsOpen) CloseCount++;
        IsOpen = false;
        declared = 0;
        pending.Clear();
    }
    public int Write(byte[] buffer, int timeoutMs)
    {
        RequireOpen();
        if (++writeCalls == ShortWriteAt) return Math.Max(0, buffer.Length - 1);
        if (declared == 0)
        {
            if (pending.Count != 0) throw new IOException("New command while response remains pending.");
            if (buffer.Length != 4) throw new IOException("Invalid header width.");
            declared = BinaryPrimitives.ReadInt32LittleEndian(buffer);
            if (declared < 3) throw new IOException("Invalid request header.");
        }
        else
        {
            if (buffer.Length != declared - 2) throw new IOException("Invalid USB request length.");
            string cmd = Encoding.ASCII.GetString(buffer);
            if (cmd.Contains('\r') || cmd.Contains('\n')) throw new IOException("USB payload includes terminator.");
            declared = 0;
            Commands.Add(cmd);
            byte[]? response = Respond(cmd);
            if (response != null)
            {
                byte[] frame = new byte[4 + response.Length];
                BinaryPrimitives.WriteInt32LittleEndian(frame, response.Length);
                response.CopyTo(frame, 4);
                foreach (byte b in TransformFrame(frame)) pending.Enqueue(b);
            }
        }
        OnWrite?.Invoke();
        return buffer.Length;
    }
    public int Read(byte[] buffer, int offset, int count, int timeoutMs)
    {
        RequireOpen();
        if (ZeroRead) return 0;
        if (pending.Count == 0) throw new TimeoutException("No mock response.");
        int n = Math.Min(Math.Min(count, ReadFragment), pending.Count);
        for (int i = 0; i < n; i++) buffer[offset + i] = pending.Dequeue();
        OnRead?.Invoke();
        return n;
    }
    private void RequireOpen()
    {
        if (!IsOpen) throw new IOException("Mock endpoint closed.");
    }
}
