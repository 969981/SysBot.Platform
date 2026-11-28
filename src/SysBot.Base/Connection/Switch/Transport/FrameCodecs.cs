using System.Buffers;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Diagnostics;
using System.Threading;

namespace SysBot.Base;

/// <summary>Wire codecs for bounded, untagged legacy Botbase frames.</summary>
public static class UsbFrameCodec
{
    public const int MaxResponseBytes = 16 * 1024 * 1024;
    public static byte[] RequestHeader(int payloadLength)
    {
        if (payloadLength <= 0 || payloadLength >= TransportBounds.MaxCommandBytes)
            throw new ArgumentOutOfRangeException(nameof(payloadLength));
        var result = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(result, checked(payloadLength + 2));
        return result;
    }
    // Reader receives buffer, offset, count, remaining timeout in milliseconds.
    public static byte[] ReadFrame(Func<byte[], int, int, int, int> read, int timeoutMs = 5000,
        int maxBytes = MaxResponseBytes, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (timeoutMs <= 0 || maxBytes < 0 || maxBytes > MaxResponseBytes)
            throw new ArgumentOutOfRangeException();
        var timer = Stopwatch.StartNew();
        void Exact(byte[] target)
        {
            int offset = 0;
            while (offset < target.Length)
            {
                token.ThrowIfCancellationRequested();
                int remaining = timeoutMs - (int)Math.Min(timer.ElapsedMilliseconds, int.MaxValue);
                if (remaining <= 0) throw new TimeoutException("USB frame deadline exceeded.");
                int n = read(target, offset, target.Length - offset, remaining);
                if (n <= 0 || n > target.Length - offset) throw new IOException("Invalid USB transfer progress.");
                offset += n;
            }
            token.ThrowIfCancellationRequested();
            if (timer.ElapsedMilliseconds >= timeoutMs) throw new TimeoutException("USB frame deadline exceeded.");
        }
        byte[] header = new byte[4];
        Exact(header);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size < 0 || size > maxBytes) throw new InvalidDataException("USB response length outside permitted range.");
        byte[] result = new byte[size];
        Exact(result);
        return result;
    }
    public static byte[] RequireLength(byte[] data, int length)
    {
        if (data.Length != length) throw new InvalidDataException($"USB expected {length} bytes, received {data.Length}.");
        return data;
    }
}

public static class TcpFrameCodec
{
    // This codec is for a complete LF-terminated frame; transport owns framing and fault isolation.
    public static byte[] DecodeHex(ReadOnlySpan<byte> frame, int expectedBytes)
    {
        if (expectedBytes < 0 || expectedBytes > TransportBounds.MaxFrameBytes)
            throw new ArgumentOutOfRangeException(nameof(expectedBytes));
        if (frame.Length != checked(expectedBytes * 2 + 1) || frame[^1] != (byte)'\n')
            throw new InvalidDataException("Unexpected TCP hex frame length or missing LF.");
        var bytes = new byte[expectedBytes];
        DecodeHexInto(frame,bytes);
        return bytes;
    }

    /// <summary>Decode a complete LF frame into caller-owned exact-size storage.
    /// Destination content is undefined if the frame is invalid.</summary>
    public static void DecodeHexInto(ReadOnlySpan<byte> frame,Span<byte> destination)
    {
        if(destination.Length>TransportBounds.MaxFrameBytes)throw new ArgumentOutOfRangeException(nameof(destination));
        if(frame.Length!=checked(destination.Length*2+1)||frame[^1]!=(byte)'\n')
            throw new InvalidDataException("Unexpected TCP hex frame length or missing LF.");
        var status=Convert.FromHexString(frame[..^1],destination,out int consumed,out int written);
        if(status!=OperationStatus.Done||consumed!=frame.Length-1||written!=destination.Length)
            throw new InvalidDataException("Invalid TCP hexadecimal payload.");
    }
}
