using System;
using System.Buffers;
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
        var header = new byte[4];
        WriteRequestHeader(header, payloadLength);
        return header;
    }

    internal static void WriteRequestHeader(Span<byte> header, int payloadLength)
    {
        if (payloadLength <= 0 || payloadLength >= TransportBounds.MaxCommandBytes)
            throw new ArgumentOutOfRangeException(nameof(payloadLength));
        BinaryPrimitives.WriteInt32LittleEndian(header, checked(payloadLength + 2));
    }

    // Reader receives buffer, offset, count, remaining timeout in milliseconds.
    public static byte[] ReadFrame(Func<byte[], int, int, int, int> read, int timeoutMs = 5000,
        int maxBytes = MaxResponseBytes, CancellationToken token = default)
        => ReadFrame(read, new byte[4], timeoutMs, maxBytes, token);

    internal static byte[] ReadFrame(Func<byte[], int, int, int, int> read, byte[] header,
        int timeoutMs = 5000, int maxBytes = MaxResponseBytes, CancellationToken token = default)
    {
        long started = Start(read, timeoutMs, maxBytes);
        int size = ReadSize(read, header, started, timeoutMs, maxBytes, token);
        byte[] result = new byte[size];
        Exact(read, result, size, started, timeoutMs, token);
        return result;
    }

    // Default raw reads stage into a rented buffer, publishing only on success.
    // The explicit direct mode permits a partially modified destination on error.
    internal static int ReadInto(Func<byte[], int, int, int, int> read, byte[] header,
        byte[] destination, bool direct, int timeoutMs = 5000, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        long started = Start(read, timeoutMs, MaxResponseBytes);
        int size = ReadSize(read, header, started, timeoutMs, MaxResponseBytes, token);
        if (size > destination.Length) throw new InvalidDataException("USB response exceeds destination.");
        if (direct || size == 0)
        {
            Exact(read, destination, size, started, timeoutMs, token);
            return size;
        }
        byte[] temporary = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            Exact(read, temporary, size, started, timeoutMs, token);
            temporary.AsSpan(0, size).CopyTo(destination);
            return size;
        }
        finally { ArrayPool<byte>.Shared.Return(temporary, clearArray: true); }
    }

    private static long Start(Func<byte[], int, int, int, int> read, int timeoutMs, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (timeoutMs <= 0 || maxBytes < 0 || maxBytes > MaxResponseBytes)
            throw new ArgumentOutOfRangeException();
        return Stopwatch.GetTimestamp();
    }

    private static int ReadSize(Func<byte[], int, int, int, int> read, byte[] header, long started,
        int timeoutMs, int maxBytes, CancellationToken token)
    {
        Exact(read, header, 4, started, timeoutMs, token);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size < 0 || size > maxBytes) throw new InvalidDataException("USB response length outside permitted range.");
        return size;
    }

    private static readonly double TimestampMilliseconds = 1000d / Stopwatch.Frequency;
    private static double ElapsedMilliseconds(long started) => (Stopwatch.GetTimestamp() - started) * TimestampMilliseconds;

    private static void Exact(Func<byte[], int, int, int, int> read, byte[] target, int length, long started,
        int timeoutMs, CancellationToken token)
    {
        int offset = 0;
        while (offset < length)
        {
            token.ThrowIfCancellationRequested();
            int remaining = timeoutMs - (int)Math.Min(ElapsedMilliseconds(started), int.MaxValue);
            if (remaining <= 0) throw new TimeoutException("USB frame deadline exceeded.");
            int n = read(target, offset, length - offset, remaining);
            if (n <= 0 || n > length - offset) throw new IOException("Invalid USB transfer progress.");
            offset += n;
        }
        token.ThrowIfCancellationRequested();
        if (ElapsedMilliseconds(started) >= timeoutMs)
            throw new TimeoutException("USB frame deadline exceeded.");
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
        DecodePayload(frame, bytes, null);
        return bytes;
    }

    internal static void DecodeHexInto(ReadOnlySpan<byte> frame, Span<byte> destination, string? commandName)
    {
        if (destination.Length > TransportBounds.MaxFrameBytes || frame.Length != checked(destination.Length * 2 + 1) || frame[^1] != (byte)'\n')
            throw new InvalidDataException("Unexpected TCP hex frame length or missing LF.");
        DecodePayload(frame, destination, commandName);
    }

    private const int ScalarHexMaxBytes = 16;
    private static void DecodePayload(ReadOnlySpan<byte> frame, Span<byte> bytes, string? commandName)
    {
        // .NET's UTF-8 HEX decoder selects vectorized implementations when supported.
        // The scalar path preserves the original exact bad-character diagnostic.
        if (bytes.Length > ScalarHexMaxBytes)
        {
            OperationStatus status = Convert.FromHexString(frame[..^1], bytes, out int consumed, out int written);
            if (status == OperationStatus.Done && consumed == frame.Length - 1 && written == bytes.Length)
                return;
        }

        static int Nibble(byte ch)
        {
            if (ch >= '0' && ch <= '9') return ch - '0';
            if (ch >= 'a' && ch <= 'f') return ch - 'a' + 10;
            if (ch >= 'A' && ch <= 'F') return ch - 'A' + 10;
            return -1;
        }
        for (int i = 0; i < bytes.Length; i++)
        {
            int high = Nibble(frame[2 * i]), low = Nibble(frame[2 * i + 1]);
            if ((high | low) < 0)
            {
                if (commandName is null) throw new InvalidDataException("Invalid TCP hexadecimal payload.");
                int bad = 2 * i + (high < 0 ? 0 : 1);
                throw new InvalidDataException($"Malformed sys-botbase hex response at character {bad}; command={commandName}; frameConsumed=true; reconnect not required.");
            }
            bytes[i] = (byte)((high << 4) | low);
        }
    }
}
