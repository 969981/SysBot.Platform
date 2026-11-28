using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static SysBot.Base.SwitchOffsetTypeUtil;

namespace SysBot.Base;

/// <summary>
/// Connection to a Nintendo Switch hosting the sys-module via a socket (Wi-Fi).
/// </summary>
/// <remarks>
/// Interactions are performed asynchronously.
/// </remarks>
/// <summary>A single sys-botbase absolute poke, not a contiguous or whole-slot write.</summary>
public readonly record struct SwitchSparseAbsolutePoke(ulong Address, byte[] Data);

public class SwitchSocketAsync : SwitchSocket, ISwitchConnectionAsync
{
    // sys-botbase uses one untagged request/response stream per Wi-Fi socket.
    // An overlapping peek and getTitleID can steal each other's responses.
    private readonly SemaphoreSlim _commandGate = new(1, 1);
    // Owned by the existing gate; never exposed as returned data.
    private byte[]? smallReadFrame;
    private const int SmallReadFrameBytes = 1024;
    private Socket? faultedSocket;
    public bool IsTransportDesynchronized => ReferenceEquals(Connection, Volatile.Read(ref faultedSocket));
    public event Action? TransportFaulted;
    private TimeSpan _responseTimeout;
    private string? _firstTransportFailure;
    // Legacy per-command response sizes are hints, not protocol frame limits.
    private const int MaxTextResponseBytes = 256;
    // A dense Candidate batch can enqueue many unacknowledged pokeAbsolute
    // commands before its first identity/readback barrier. A 10s text response
    // cap caused getTitleID to time out after all 60 writes had been sent.
    // Keep a bounded deadline and fail closed on timeout; never re-send on
    // the same untagged socket after an ambiguous response.
    public static readonly TimeSpan DefaultResponseTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Identity handshake replies (botbase version, title ID, game version, build ID)
    /// are single short lines that a healthy sys-botbase answers in milliseconds.
    /// A connect that waits the data-transfer timeout for one of them looks like a
    /// hang, so the connect path narrows the per-command timeout to this value and
    /// restores <see cref="DefaultResponseTimeout"/> once identity is verified.
    /// </summary>
    public static readonly TimeSpan HandshakeResponseTimeout = TimeSpan.FromSeconds(3);
    /// <summary>
    /// Upper bound for a graceful socket close. A pending overlapped receive (left
    /// behind by a cancelled scan read) can make <c>BeginDisconnect</c> block
    /// indefinitely, so the close runs on a worker and is bounded by this value.
    /// </summary>
    internal static readonly TimeSpan GracefulDisconnectTimeout = TimeSpan.FromSeconds(5);
    private const int MaxPixelResponseBytes = 16 * 1024 * 1024;
    private const int DiagnosticPrefixBytes = 32;
    // Upstream sys-botbase input buffer: 344 * 32 * 2 = 22016 characters.
    private const int SafeWiFiWriteChunkBytes = 0x1000;

    private static string DescribeCommand(byte[] command)
    {
        int eol = Array.IndexOf(command, (byte)'\n');
        return Encoding.ASCII.GetString(command.AsSpan(0, Math.Min(eol < 0 ? command.Length : eol, 64))).TrimEnd('\r');
    }

    private static string ResponsePrefixHex(ReadOnlySpan<byte> data)
        => Convert.ToHexString(data[..Math.Min(data.Length, DiagnosticPrefixBytes)]);

    private void RequireCurrentSocket(Socket socket)
    {
        if (!ReferenceEquals(socket, Connection))
            throw new IOException("sys-botbase connection changed; old operation cannot continue on a new socket.");
    }

    private void RequireSynchronizedTransport(Socket socket)
    {
        lock (SocketLifecycleGate)
        {
            RequireCurrentSocket(socket);
            if (ReferenceEquals(socket, faultedSocket))
                throw new IOException(
                    "sys-botbase Wi-Fi response stream is out of sync; disconnect and reconnect before writing." +
                    (_firstTransportFailure is null ? string.Empty : " First failure: " + _firstTransportFailure));
        }
    }

    private void MarkTransportDesynchronized(Socket socket, string firstFailure)
    {
        lock (SocketLifecycleGate)
        {
            if (!ReferenceEquals(socket, Connection) || ReferenceEquals(socket, faultedSocket)) return;
            _firstTransportFailure = firstFailure;
            Volatile.Write(ref faultedSocket, socket);
        }
        // Advisory notification, outside the lifecycle lock. Never poison a newer
        // generation; observers should consult IsTransportDesynchronized.
        if (!ReferenceEquals(socket, Connection)) return;
        try { TransportFaulted?.Invoke(); }
        catch (Exception ex) { LogError("Transport fault observer failed: " + ex.GetType().Name); }
    }

    private CancellationTokenSource CreateIoDeadline(CancellationToken token)
    {
        if (!token.CanBeCanceled) return new CancellationTokenSource(_responseTimeout);
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_responseTimeout);
        return deadline;
    }

    private async Task SendCommandCoreAsync(Socket socket, byte[] command, CancellationToken token)
    {
        using var deadline = CreateIoDeadline(token);
        int sent = 0;
        try
        {
        while (sent < command.Length)
        {
            int count = await socket.SendAsync(command.AsMemory(sent), SocketFlags.None, deadline.Token)
                .ConfigureAwait(false);
            if (count <= 0)
                throw new IOException("sys-botbase socket closed during command transmission.");
            sent += count;
        }
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"sys-botbase command send timeout; sentBytes={sent}/{command.Length}.", ex);
        }
    }

    // A text command produces exactly one newline-terminated response.
    // The command gate guarantees no other command may be sent until this
    // frame is consumed. Receive a full available fragment instead of making
    // up to 65 one-byte Socket.ReceiveAsync calls per BuildID.
    private async Task<byte[]> ReadLineCoreAsync(Socket socket, int maxLength, string commandName, CancellationToken token)
    {
        byte[] response = new byte[maxLength];
        int received = 0;
        try
        {
            while (received < maxLength)
            {
                int start = received;
                int count = await socket.ReceiveAsync(
                    response.AsMemory(received, maxLength - received),
                    SocketFlags.None, token).ConfigureAwait(false);
                if (count <= 0)
                    throw new IOException("sys-botbase text response terminated early.");
                received += count;
                int eol = Array.IndexOf(response, (byte)'\n', start, count);
                if (eol >= 0)
                {
                    // Fail closed if a server unexpectedly sends multiple frames.
                    if (eol != received - 1)
                        throw new IOException("Unexpected trailing bytes after sys-botbase response newline.");
                    return response.AsSpan(0, received).ToArray();
                }
            }
            throw new IOException("sys-botbase text response exceeded its permitted line length.");
        }
        catch (IOException ex)
        {
            throw new IOException(
                $"sys-botbase text command={commandName}; maxBytes={maxLength}; receivedBytes={received}; " +
                $"prefixHex={ResponsePrefixHex(response.AsSpan(0, received))}; {ex.Message}", ex);
        }
        catch (OperationCanceledException)
        {
            LogError($"sys-botbase text timeout/cancel command={commandName}; " +
                $"maxBytes={maxLength}; receivedBytes={received}; " +
                $"prefixHex={ResponsePrefixHex(response.AsSpan(0, received))}");
            throw;
        }
    }

    /// <summary>Legacy constructor using the standard RC3 response deadline.</summary>
    public SwitchSocketAsync(IWirelessConnectionConfig cfg) : this(cfg, DefaultResponseTimeout) { }

    protected SwitchSocketAsync(IWirelessConnectionConfig cfg, TimeSpan responseTimeout) : base(cfg)
    {
        ResponseTimeout = responseTimeout;
    }

    /// <summary>
    /// Per-command response deadline. Data transfers keep <see cref="DefaultResponseTimeout"/>;
    /// the connect handshake narrows it so a silent console fails fast instead of
    /// consuming the whole connection budget on one command.
    /// </summary>
    public TimeSpan ResponseTimeout
    {
        get => _responseTimeout;
        set
        {
            if (value <= TimeSpan.Zero || value > TimeSpan.FromMinutes(10))
                throw new ArgumentOutOfRangeException(nameof(value));
            _responseTimeout = value;
        }
    }

    public static SwitchSocketAsync CreateInstance(IWirelessConnectionConfig cfg)
    {
        return new SwitchSocketAsync(cfg, DefaultResponseTimeout);
    }

    public static SwitchSocketAsync CreateInstance(IWirelessConnectionConfig cfg, TimeSpan responseTimeout) =>
        new SwitchSocketAsync(cfg, responseTimeout);

    public override void Connect()
    {
        lock (SocketLifecycleGate) ConnectCore();
    }

    private void ConnectCore()
    {
        if (!IsTransportDesynchronized && IsConnectionAlive())
        {
            Log("Already connected prior, skipping initial connection.");
            return;
        }

        // Never reuse an ambiguous stream even if Socket.Connected is true.
        Connection.Dispose();
        InitializeSocket();
        Log("Connecting to device...");
        try
        {
            ApplySocketPerformance();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                Connection.ConnectAsync(Info.IP, Info.Port, deadline.Token).AsTask().GetAwaiter().GetResult();
            }
            catch (OperationCanceledException ex) when (deadline.IsCancellationRequested)
            {
                throw new TimeoutException("Failed to connect to device within 5 seconds.", ex);
            }
            if (!Connection.Connected)
                throw new IOException("Failed to connect to device.");
        }
        catch
        {
            Connection.Dispose();
            InitializeSocket();
            throw;
        }
        _firstTransportFailure = null;
        Volatile.Write(ref faultedSocket, null);
        Log("Connected!");
        Label = Name;
    }

    public override void Disconnect()
    {
        lock (SocketLifecycleGate) DisconnectCore();
    }

    private void DisconnectCore()
    {
        Log("Disconnecting from device...");
        var socket = Connection;
        try
        {
            if (_commandGate.CurrentCount != 0 && !IsTransportDesynchronized && IsConnectionAlive())
            {
                // A cancelled background read can leave an overlapped receive pending.
                // BeginDisconnect then waits on that I/O forever, and because the call
                // blocks synchronously the WaitOne cap below is never reached: the
                // session hangs on "Disconnecting from device..." (observed when
                // disconnecting mid box-scan). Run the graceful close on a worker and
                // bound the whole operation; Dispose() in the finally always aborts it.
                var graceful = Task.Run(() =>
                {
                    using var deadline = new CancellationTokenSource(GracefulDisconnectTimeout);
                    try
                    {
                        socket.DisconnectAsync(false, deadline.Token).AsTask().GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException ex) when (deadline.IsCancellationRequested)
                    {
                        throw new TimeoutException(
                            $"Failed to disconnect from device within {GracefulDisconnectTimeout.TotalSeconds:0}s.", ex);
                    }
                    if (socket.Connected)
                        throw new IOException("Failed to disconnect from device.");
                });
                if (!graceful.Wait(GracefulDisconnectTimeout + TimeSpan.FromSeconds(1)))
                    throw new TimeoutException("Graceful disconnect stalled; forcing socket teardown.");
                graceful.GetAwaiter().GetResult();
            }
        }
        catch (Exception ex)
        {
            // Teardown is best-effort: the socket is discarded below regardless, so a
            // failed or stalled graceful close must not fail the disconnect request.
            Log($"Disconnect was not graceful: {ex.Message}");
        }
        finally
        {
            // Even a failed graceful disconnect discards the old socket.
            // Active I/O is aborted rather than waiting behind its command gate.
            // InitializeSocket publishes a new generation before disposing the old.
            InitializeSocket();
            Volatile.Write(ref faultedSocket, null);
            _firstTransportFailure = null;
        }
    }

    public async Task<string> GetBotbaseVersion(CancellationToken token)
    {
        // Allows up to 9 characters for version, and trims extra '\0' if unused.
        var bytes = await ReadRaw(SwitchCommand.GetBotbaseVersion(), 10, token).ConfigureAwait(false);
        return Encoding.ASCII.GetString(bytes).Trim('\0', '\r', '\n', ' ');
    }

    public async Task<string> GetGameInfo(string info, CancellationToken token)
    {
        var bytes = await ReadRaw(SwitchCommand.GetGameInfo(info), 17, token).ConfigureAwait(false);
        return Encoding.ASCII.GetString(bytes).Trim('\0', '\r', '\n', ' ');
    }

    public async Task<ulong> GetHeapBaseAsync(CancellationToken token)
    {
        var baseBytes = await ReadBytesFromCmdAsync(SwitchCommand.GetHeapBase(), sizeof(ulong), token).ConfigureAwait(false);
        Array.Reverse(baseBytes, 0, 8);
        return BitConverter.ToUInt64(baseBytes, 0);
    }

    public async Task<ulong> GetMainNsoBaseAsync(CancellationToken token)
    {
        byte[] baseBytes = await ReadBytesFromCmdAsync(SwitchCommand.GetMainNsoBase(), sizeof(ulong), token).ConfigureAwait(false);
        Array.Reverse(baseBytes, 0, 8);
        return BitConverter.ToUInt64(baseBytes, 0);
    }

    public async Task<string> GetTitleID(CancellationToken token)
    {
        var bytes = await ReadRaw(SwitchCommand.GetTitleID(), 17, token).ConfigureAwait(false);
        return Encoding.ASCII.GetString(bytes).Trim('\0', '\r', '\n', ' ');
    }

    public async Task<bool> IsProgramRunning(ulong pid, CancellationToken token)
    {
        var bytes = await ReadRaw(SwitchCommand.IsProgramRunning(pid), 17, token).ConfigureAwait(false);
        return ulong.TryParse(Encoding.ASCII.GetString(bytes).Trim(), out var value) && value == 1;
    }

    public async Task<byte[]> PixelPeek(CancellationToken token)
    {
        Socket socket = Connection;
        await _commandGate.WaitAsync(token).ConfigureAwait(false);
        // Cancellation before transmission is harmless, not a broken frame.
        if (token.IsCancellationRequested)
        {
            _commandGate.Release();
            token.ThrowIfCancellationRequested();
        }
        try
        {
            RequireSynchronizedTransport(socket);
            await SendCommandCoreAsync(socket, SwitchCommand.PixelPeek(), token).ConfigureAwait(false);
            await Task.Delay(((legacyPixelReceiveBuffer ?? socket.ReceiveBufferSize) / DelayFactor) + BaseDelay, token)
                .ConfigureAwait(false);
            byte[] result = await FlexRead(socket, token).ConfigureAwait(false);
            RequireCurrentSocket(socket);
            return result;
        }
        catch (Exception ex)
        {
            MarkTransportDesynchronized(socket, $"command failure={ex.GetType().Name}: {ex.Message}");
            throw;
        }
        finally { _commandGate.Release(); }
    }

    public async Task<ulong> PointerAll(IEnumerable<long> jumps, CancellationToken token)
    {
        var offsetBytes = await ReadBytesFromCmdAsync(SwitchCommand.PointerAll(jumps), sizeof(ulong), token).ConfigureAwait(false);
        Array.Reverse(offsetBytes, 0, 8);
        return BitConverter.ToUInt64(offsetBytes, 0);
    }

    public Task<byte[]> PointerPeek(int size, IEnumerable<long> jumps, CancellationToken token)
    {
        return ReadBytesFromCmdAsync(SwitchCommand.PointerPeek(jumps, size), size, token);
    }

    public async Task PointerPoke(byte[] data, IEnumerable<long> jumps, CancellationToken token)
    {
        await SendOwnedAsync(SwitchCommand.PointerPoke(jumps, data), token).ConfigureAwait(false);
    }

    public async Task<ulong> PointerRelative(IEnumerable<long> jumps, CancellationToken token)
    {
        var offsetBytes = await ReadBytesFromCmdAsync(SwitchCommand.PointerRelative(jumps), sizeof(ulong), token).ConfigureAwait(false);
        Array.Reverse(offsetBytes, 0, 8);
        return BitConverter.ToUInt64(offsetBytes, 0);
    }

    public Task<byte[]> ReadBytesAbsoluteAsync(ulong offset, int length, CancellationToken token) => Read(Absolute, offset, length, token);

    public Task<byte[]> ReadBytesAbsoluteMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => ReadMulti(Absolute, offsetSizes, token);

    public Task<byte[]> ReadBytesAsync(uint offset, int length, CancellationToken token) => Read(Heap, offset, length, token);

    public Task<byte[]> ReadBytesMainAsync(ulong offset, int length, CancellationToken token) => Read(Main, offset, length, token);

    public Task<byte[]> ReadBytesMainMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => ReadMulti(Main, offsetSizes, token);

    public Task<byte[]> ReadBytesMultiAsync(IReadOnlyDictionary<ulong, int> offsetSizes, CancellationToken token) => ReadMulti(Heap, offsetSizes, token);

    public Task<byte[]> ReadRaw(byte[] command, int length, CancellationToken token) =>
        ReadRawBounded((byte[])command.Clone(), length, MaxTextResponseBytes, token);

    // Explicit experimental-firmware diagnostic. Keep the ordinary text limit unchanged.
    public Task<byte[]> GetReadPerfLineAsync(CancellationToken token) =>
        ReadRawBounded(System.Text.Encoding.ASCII.GetBytes("getReadPerf\r\n"), 1024, 1024, token);

    internal Task<byte[]> QueryBoundedLineAsync(byte[] command, int maxLength, CancellationToken token)
    {
        if (maxLength <= 0 || maxLength > 262145) throw new ArgumentOutOfRangeException(nameof(maxLength));
        return ReadRawBounded(command, maxLength, maxLength, token);
    }

    private async Task<byte[]> ReadRawBounded(byte[] command, int length, int maxLength, CancellationToken token)
    {
        if (length <= 0 || length > maxLength)
            throw new ArgumentOutOfRangeException(nameof(length));
        string commandName = DescribeCommand(command);
        Socket socket = Connection;
        await _commandGate.WaitAsync(token).ConfigureAwait(false);
        // Cancellation before transmission is harmless, not a broken frame.
        if (token.IsCancellationRequested)
        {
            _commandGate.Release();
            token.ThrowIfCancellationRequested();
        }
        try
        {
            RequireSynchronizedTransport(socket);
            await SendCommandCoreAsync(socket, command, token).ConfigureAwait(false);
            // Read the complete newline-delimited reply, not only the legacy hint size.
            using var responseTimeout = CreateIoDeadline(token);
            byte[] reply;
            try
            {
                reply = await ReadLineCoreAsync(socket, maxLength, commandName, responseTimeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
                when (!token.IsCancellationRequested && responseTimeout.IsCancellationRequested)
            {
                // A transport-local timeout is not an explicit user cancellation.
                // The untagged TCP response stream must be discarded before reuse.
                throw new TimeoutException(
                    $"sys-botbase response timeout ({_responseTimeout.TotalSeconds}s): command={commandName}; " +
                    "socket response stream may be desynchronized; reconnect before further I/O.",
                    ex);
            }
            LogInfo($"sys-botbase text command={commandName}; hintBytes={length}; " +
                $"maxBytes={maxLength}; receivedBytes={reply.Length}; " +
                $"prefixHex={ResponsePrefixHex(reply)}");
            RequireCurrentSocket(socket);
            return reply;
        }
        catch (Exception ex)
        {
            // Preserve the FIRST broken frame, not the later 'out of sync' symptom.
            MarkTransportDesynchronized(socket,
                $"text command={commandName}; failure={ex.GetType().Name}: {ex.Message}");
            LogError($"sys-botbase text command={commandName}; hintBytes={length}; " +
                $"maxBytes={maxLength}; failure={ex.Message}");
            throw;
        }
        finally { _commandGate.Release(); }
    }

    public override void Reset()
    {
        // Explicit caller-owned reset only. Never replay an operation here.
        lock (SocketLifecycleGate)
        {
            // Preserve virtual lifecycle dispatch for existing subclasses.
            try { Disconnect(); }
            catch (Exception ex) { LogError("Graceful disconnect failed: " + ex.GetType().Name); }
            Connect();
        }
    }

    /// <summary> Serialize direct button and other no-response commands. </summary>
#if ACNH_LEGACY
    public Task<int> SendAsync(byte[] buffer, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return SendOwnedAsync((byte[])buffer.Clone(), token).AsTask();
    }
#else
    public ValueTask<int> SendAsync(byte[] buffer, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return SendOwnedAsync((byte[])buffer.Clone(), token);
    }
#endif

    internal async ValueTask<int> SendOwnedAsync(byte[] buffer, CancellationToken token)
    {
        Socket socket = Connection;
        await _commandGate.WaitAsync(token).ConfigureAwait(false);
        // Cancellation before transmission is harmless, not a broken frame.
        if (token.IsCancellationRequested)
        {
            _commandGate.Release();
            token.ThrowIfCancellationRequested();
        }
        try
        {
            RequireSynchronizedTransport(socket);
            await SendCommandCoreAsync(socket, buffer, token).ConfigureAwait(false);
            RequireCurrentSocket(socket);
            return buffer.Length;
        }
        catch (Exception ex)
        {
            MarkTransportDesynchronized(socket, $"command failure={ex.GetType().Name}: {ex.Message}");
            throw;
        }
        finally { _commandGate.Release(); }
    }

    public async Task SendRaw(byte[] command, CancellationToken token)
    {
        await SendAsync(command, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Transmit exactly three independent, newline-terminated pokeAbsolute commands
    /// in one serialized WiFi send. The stock sys-botbase parses/executes each
    /// newline separately. This does NOT turn three protected sparse regions
    /// into an unsafe contiguous memory write, nor imply completion/ACK.
    /// An independently verified readback is mandatory before MRK.
    /// </summary>
    public async Task SendSparseAbsolutePokesAsync(
        IReadOnlyList<SwitchSparseAbsolutePoke> writes, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(writes);
        if (writes.Count != 3)
            throw new ArgumentException("A sparse object-commit transaction requires exactly three independent pokes.", nameof(writes));

        byte[][] lines = new byte[writes.Count][];
        int total = 0;
        ulong priorEnd = 0;
        for (int i = 0; i < writes.Count; i++)
        {
            var w = writes[i];
            ArgumentNullException.ThrowIfNull(w.Data);
            if (w.Data.Length <= 0 || w.Data.Length > SafeWiFiWriteChunkBytes)
                throw new ArgumentOutOfRangeException(nameof(writes), "Every sparse poke must be within the safe single-line size.");
            if (w.Address > ulong.MaxValue - (ulong)w.Data.Length ||
                (i != 0 && w.Address < priorEnd))
                throw new ArgumentException("Sparse poke addresses must be ordered, disjoint and non-overflowing.", nameof(writes));
            priorEnd = w.Address + (ulong)w.Data.Length;
            byte[] cmd = Absolute.Poke(w.Address, w.Data);
            if (cmd.Length == 0 || cmd[^1] != (byte)'\n' || cmd.Length >= 22016)
                throw new InvalidDataException("Malformed sys-botbase pokeAbsolute line.");
            lines[i] = cmd;
            total = checked(total + cmd.Length);
        }
        if (total > 4 * 1024)
            throw new ArgumentOutOfRangeException(nameof(writes), "One sparse slot must fit in a bounded 4KiB send.");

        byte[] frame = new byte[total];
        int offset = 0;
        foreach (byte[] line in lines)
        {
            line.CopyTo(frame, offset);
            offset += line.Length;
        }

        Socket socket = Connection;
        await _commandGate.WaitAsync(token).ConfigureAwait(false);
        // Cancellation before transmission is harmless, not a broken frame.
        if (token.IsCancellationRequested)
        {
            _commandGate.Release();
            token.ThrowIfCancellationRequested();
        }
        try
        {
            RequireSynchronizedTransport(socket);
            await SendCommandCoreAsync(socket, frame, token).ConfigureAwait(false);
            RequireCurrentSocket(socket);
        }
        catch (Exception ex)
        {
            MarkTransportDesynchronized(socket, $"command failure={ex.GetType().Name}: {ex.Message}");
            throw;
        }
        finally { _commandGate.Release(); }
    }

    public Task WriteBytesAbsoluteAsync(byte[] data, ulong offset, CancellationToken token) => Write(Absolute, data, offset, token);

    public Task WriteBytesAsync(byte[] data, uint offset, CancellationToken token) => Write(Heap, data, offset, token);

    public Task WriteBytesMainAsync(byte[] data, ulong offset, CancellationToken token) => Write(Main, data, offset, token);

    private static byte[] DecodeResult(ReadOnlyMemory<byte> buffer, int length)
        => TcpFrameCodec.DecodeHex(buffer.Span, length);

    private static byte[] GetPoke(ICommandBuilder b, byte[] data, ulong offset, int i, int length)
    {
        var slice = data.AsSpan(i, length);
        return b.Poke(offset + (uint)i, slice);
    }

    private async Task<byte[]> FlexRead(Socket socket, CancellationToken token)
    {
        using var deadline = CreateIoDeadline(token);
        byte[] frame = ArrayPool<byte>.Shared.Rent(8192);
        int used = 0;
        try
        {
            while (used < MaxPixelResponseBytes)
            {
                if (used == frame.Length)
                {
                    byte[] next = ArrayPool<byte>.Shared.Rent(Math.Min(MaxPixelResponseBytes, checked(frame.Length * 2)));
                    frame.AsSpan(0, used).CopyTo(next);
                    ArrayPool<byte>.Shared.Return(frame, clearArray: true);
                    frame = next;
                }
                int limit = Math.Min(8192, Math.Min(frame.Length - used, MaxPixelResponseBytes - used));
                int received = await socket.ReceiveAsync(frame.AsMemory(used, limit),
                    SocketFlags.None, deadline.Token).ConfigureAwait(false);
                if (received <= 0) throw new IOException("PixelPeek response terminated early.");
                int lf = Array.IndexOf(frame, (byte)'\n', used, received);
                if (lf >= 0 && lf != used + received - 1)
                    throw new IOException("Unexpected trailing bytes after PixelPeek response.");
                used += received;
                if (lf >= 0)
                {
                    if ((used - 1) % 2 != 0) throw new InvalidDataException("Odd-length screenshot HEX frame.");
                    return TcpFrameCodec.DecodeHex(frame.AsSpan(0, used), (used - 1) / 2);
                }
            }
            throw new IOException("PixelPeek response exceeded its size limit.");
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException("PixelPeek response timed out.", ex);
        }
        finally { ArrayPool<byte>.Shared.Return(frame, clearArray: true); }
    }

    private sealed record TcpSocketSettings(bool NoDelay, int? ReceiveBytes, int? SendBytes);
    private TcpSocketSettings? socketSettings;
    private int? legacyPixelReceiveBuffer;

    /// <summary>Optional socket tuning, applied on the next fresh connection.
    /// Null buffer sizes preserve OS defaults. Does not modify command pacing.</summary>
    public void ConfigureSocketPerformance(bool noDelay, int? receiveBufferBytes = null, int? sendBufferBytes = null)
    {
        if (receiveBufferBytes is < 4096 or > 4*1024*1024)
            throw new ArgumentOutOfRangeException(nameof(receiveBufferBytes));
        if (sendBufferBytes is < 4096 or > 4*1024*1024)
            throw new ArgumentOutOfRangeException(nameof(sendBufferBytes));
        Volatile.Write(ref socketSettings, new TcpSocketSettings(noDelay, receiveBufferBytes, sendBufferBytes));
    }

    public void ResetSocketPerformance() => Volatile.Write(ref socketSettings, null);

    private void ApplySocketPerformance()
    {
        var settings = Volatile.Read(ref socketSettings);
        legacyPixelReceiveBuffer = settings?.ReceiveBytes.HasValue == true ? Connection.ReceiveBufferSize : null;
        if (settings is null) return;
        Connection.NoDelay = settings.NoDelay;
        if (settings.ReceiveBytes is int receive) Connection.ReceiveBufferSize = receive;
        if (settings.SendBytes is int send) Connection.SendBufferSize = send;
    }

    private sealed record ReadPerformanceSettings(int ChunkBytes, bool SkipDelay);
    private ReadPerformanceSettings? readPerformance;

    /// <summary>Explicit opt-in for a caller-confirmed Platform TCP firmware.
    /// Does not alter MaximumTransferSize, write pacing or the legacy default.
    /// Configure before starting I/O; no automatic firmware detection or replay.</summary>
    public void ConfigureReadPerformance(BotbaseProfile profile, int maxReadChunkBytes, bool skipInterChunkDelay = false)
    {
        if (profile != BotbaseProfile.PlatformTcp1)
            throw new NotSupportedException("Explicit Platform TCP firmware is required.");
        if (maxReadChunkBytes < 1 || maxReadChunkBytes > 2 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maxReadChunkBytes));
        Volatile.Write(ref readPerformance, new ReadPerformanceSettings(maxReadChunkBytes, skipInterChunkDelay));
    }

    public void ResetReadPerformance() => Volatile.Write(ref readPerformance, null);

    private async Task<byte[]> Read(ICommandBuilder b, ulong offset, int length, CancellationToken token)
    {
        TransportBounds.ValidateMemoryRange(b.Type, offset, length);
        if (MaximumTransferSize <= 0 || DelayFactor <= 0 || BaseDelay < 0)
            throw new InvalidOperationException("Invalid TCP transfer settings.");
        var performance = Volatile.Read(ref readPerformance);
        int readChunk = performance?.ChunkBytes ?? MaximumTransferSize;
        Socket socket = Connection;
        if (length <= readChunk)
        {
            var cmd = b.Peek(offset, length);
            return await ReadBytesFromCmdAsync(cmd, length, token, sessionSocket: socket).ConfigureAwait(false);
        }

        byte[] result = new byte[length];
        for (int i = 0; i < length; i += readChunk)
        {
            int len = Math.Min(readChunk, length - i);

            var cmd = b.Peek(offset + (uint)i, len);
            await ReadBytesFromCmdAsync(cmd, len, token, result, i, socket).ConfigureAwait(false);
            if (performance?.SkipDelay != true)
                await Task.Delay((readChunk / DelayFactor) + BaseDelay, token).ConfigureAwait(false);
            else
                token.ThrowIfCancellationRequested();
        }
        RequireCurrentSocket(socket);
        return result;
    }

    internal Task<byte[]> QueryFixedBytesAsync(byte[] command, int length, CancellationToken token)
        => ReadBytesFromCmdAsync(command, length, token);

    private async Task<byte[]> ReadBytesFromCmdAsync(byte[] cmd, int length, CancellationToken token, byte[]? destination = null, int destinationOffset = 0, Socket? sessionSocket = null)
    {
        if (length < 0 || length > TransportBounds.MaxFrameBytes)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (cmd.Length >= TransportBounds.MaxCommandBytes)
            throw new ArgumentOutOfRangeException(nameof(cmd), "Command exceeds legacy input buffer.");
        if (length == 0)
            return Array.Empty<byte>();
        if (destination is not null && (destinationOffset < 0 || destinationOffset > destination.Length - length))
            throw new ArgumentOutOfRangeException(nameof(destinationOffset));
        int size = checked(length * 2 + 1); // ASCII hex + newline

        Socket socket = sessionSocket ?? Connection;
        await _commandGate.WaitAsync(token).ConfigureAwait(false);
        // Cancellation before transmission is harmless, not a broken frame.
        if (token.IsCancellationRequested)
        {
            _commandGate.Release();
            token.ThrowIfCancellationRequested();
        }
        byte[]? buffer = null;
        bool pooled = false;
        bool completeFrameConsumed = false;
        int received = 0;
        try
        {
            pooled = size > SmallReadFrameBytes;
            buffer = pooled ? ArrayPool<byte>.Shared.Rent(size) : (smallReadFrame ??= new byte[SmallReadFrameBytes]);
            RequireSynchronizedTransport(socket);
            await SendCommandCoreAsync(socket, cmd, token).ConfigureAwait(false);

            using var responseTimeout = CreateIoDeadline(token);
            try
            {
                while (received < size)
                {
                    int start = received;
                    int count = await socket.ReceiveAsync(
                        buffer.AsMemory(received, size - received),
                        SocketFlags.None,
                        responseTimeout.Token).ConfigureAwait(false);
                    if (count <= 0)
                        throw new IOException(
                            $"sys-botbase binary response terminated early ({received}/{size}).");

                    int lf = Array.IndexOf(buffer, (byte)'\n', start, count);
                    if (lf >= 0)
                    {
                        int frameLength = lf + 1;
                        int trailingBytes = received + count - frameLength;
                        if (trailingBytes != 0)
                            throw new IOException(
                                $"sys-botbase binary response has {trailingBytes} unexpected byte(s) after LF.");

                        received = frameLength;
                        completeFrameConsumed = true;
                        if (frameLength != size)
                            throw new InvalidDataException(
                                $"sys-botbase returned a complete but short response frame: " +
                                $"command={DescribeCommand(cmd)}; expectedBytes={size}; receivedBytes={frameLength}; " +
                                $"prefixHex={ResponsePrefixHex(buffer.AsSpan(0, received))}. " +
                                "The LF boundary was consumed; the TCP stream remains synchronized.");

                        byte[] result = destination ?? new byte[length];
                        try
                        {
                            TcpFrameCodec.DecodeHexInto(buffer.AsSpan(0, size), result.AsSpan(destinationOffset, length), null);
                        }
                        catch (InvalidDataException)
                        {
                            // Diagnostic formatting and exact character index are needed only on failure.
                            TcpFrameCodec.DecodeHexInto(buffer.AsSpan(0, size), result.AsSpan(destinationOffset, length), DescribeCommand(cmd));
                            throw;
                        }
                        RequireCurrentSocket(socket);
                        return result;
                    }

                    received += count;
                }

                throw new IOException(
                    $"Malformed sys-botbase hex response (missing LF): command={DescribeCommand(cmd)}; " +
                    $"expectedBytes={size}; receivedBytes={received}; " +
                    $"prefixHex={ResponsePrefixHex(buffer.AsSpan(0, received))}.");
            }
            catch (OperationCanceledException ex)
                when (!token.IsCancellationRequested && responseTimeout.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"sys-botbase binary response timeout ({_responseTimeout.TotalSeconds}s): " +
                    $"command={DescribeCommand(cmd)}; expectedBytes={size}; receivedBytes={received}; " +
                    "the incomplete TCP frame was discarded; reconnect before further I/O.",
                    ex);
            }
        }
        catch (Exception ex)
        {
            // A short LF-terminated reply is a complete command frame: report the
            // failed memory read but preserve stream alignment. Partial/canceled/
            // malformed framing is ambiguous and permanently poisons this socket.
            if (!completeFrameConsumed)
                MarkTransportDesynchronized(socket,
                    $"binary command={DescribeCommand(cmd)}; receivedBytes={received}/{size}; " +
                    $"failure={ex.GetType().Name}: {ex.Message}");
            string prefix = buffer is null || received == 0
                ? string.Empty
                : ResponsePrefixHex(buffer.AsSpan(0, Math.Min(received, size)));
            LogError(
                $"sys-botbase binary command={DescribeCommand(cmd)}; expectedBytes={size}; " +
                $"receivedBytes={received}; frameConsumed={completeFrameConsumed}; " +
                $"prefixHex={prefix}; failure={ex.Message}");
            throw;
        }
        finally
        {
            if (buffer is not null)
            {
                if (pooled) ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
                else buffer.AsSpan(0, size).Clear();
            }
            _commandGate.Release();
        }
    }

    private Task<byte[]> ReadMulti(
        ICommandBuilder b,
        IReadOnlyDictionary<ulong, int> offsetSizes,
        CancellationToken token)
    {
        var totalSize = TransportBounds.ValidateMulti(b.Type, offsetSizes);
        var cmd = b.PeekMulti(offsetSizes);
        return ReadBytesFromCmdAsync(cmd, totalSize, token);
    }


    private async Task Write(ICommandBuilder b, byte[] data, ulong offset, CancellationToken token)
    {
        // MaximumTransferSize may be 0x5FA0 for reads; outgoing hex pokes must be smaller.
        TransportBounds.ValidateMemoryRange(b.Type, offset, data.Length);
        data = (byte[])data.Clone();
        if (DelayFactor <= 0) throw new InvalidOperationException("Invalid delay factor.");
        int writeChunkSize = Math.Min(MaximumTransferSize, SafeWiFiWriteChunkBytes);
        if (writeChunkSize <= 0)
            throw new InvalidOperationException("Invalid sys-botbase Wi-Fi write chunk size.");
        Socket socket = Connection;
        await _commandGate.WaitAsync(token).ConfigureAwait(false);
        // Cancellation before transmission is harmless, not a broken frame.
        if (token.IsCancellationRequested)
        {
            _commandGate.Release();
            token.ThrowIfCancellationRequested();
        }
        try
        {
            RequireSynchronizedTransport(socket);
            if (data.Length <= writeChunkSize)
            {
                await SendCommandCoreAsync(socket, b.Poke(offset, data), token).ConfigureAwait(false);
                RequireCurrentSocket(socket);
                return;
            }

            for (int i = 0; i < data.Length; i += writeChunkSize)
            {
                int length = Math.Min(writeChunkSize, data.Length - i);
                RequireCurrentSocket(socket);
                await SendCommandCoreAsync(socket, GetPoke(b, data, offset, i, length), token)
                    .ConfigureAwait(false);
                await Task.Delay((writeChunkSize / DelayFactor) + BaseDelay, token)
                    .ConfigureAwait(false);
            }
            RequireCurrentSocket(socket);
        }
        catch (Exception ex)
        {
            MarkTransportDesynchronized(socket, $"command failure={ex.GetType().Name}: {ex.Message}");
            throw;
        }
        finally { _commandGate.Release(); }
    }

}
