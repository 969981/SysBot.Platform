using SysBot.Base.Protocol;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SysBot.Base;

/// <summary>Transport-independent typed facade. Mutations are opt-in, never retried.
/// A completed send is not a device acknowledgement. Caller owns lifecycle and identity checks.</summary>
public sealed class SwitchClient : IDisposable
{
    private readonly ISwitchTransport transport;
    private readonly bool allowMutation;
    private bool disposed;
    public SwitchClient(SwitchConnectionConfig config, BotbaseProfile profile, bool allowMutation = false)
        : this(new BotbaseCapabilities(profile).IsBinary ? new Sbp2SwitchTransport(config,profile,allowMutation) : new SwitchTransport(config, profile), allowMutation) { }
    public SwitchClient(ISwitchTransport transport, bool allowMutation = false)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.allowMutation = allowMutation;
        Memory = new(this); Pointer = new(this); Device = new(this);
        Controller = new(this); Keyboard = new(this); Touch = new(this);
        Freeze = new(this); Screen = new(this); Configuration = new(this); Clock = new(this);
    }
    public BotbaseCapabilities Capabilities => transport.Capabilities;
    public PerformanceMetrics Performance { get; } = new();
    public bool Connected => !disposed && transport.Connected;
    public MemoryApi Memory { get; }
    public PointerApi Pointer { get; }
    public DeviceApi Device { get; }
    public ControllerApi Controller { get; }
    public KeyboardApi Keyboard { get; }
    public TouchApi Touch { get; }
    public FreezeApi Freeze { get; }
    public ScreenApi Screen { get; }
    public ConfigurationApi Configuration { get; }
    public ClockApi Clock { get; }
    public void Connect() { Check(); transport.Connect(); }
    public void Disconnect() { Check(); transport.Disconnect(); }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        transport.Disconnect();
    }
    private void Check() => ObjectDisposedException.ThrowIf(disposed, this);
    private bool Tcp => Capabilities.UseCRLF;
    private Sbp2SwitchTransport? Binary => transport as Sbp2SwitchTransport;
    private Task<byte[]> BinaryRead(Sbp2Command command,byte[] payload,CancellationToken token)
    {
        Check();
        var binary=Binary ?? throw new NotSupportedException();
        return Performance.Enabled ? Performance.ObserveAsync(()=>binary.ReadAsync(command,payload,token)) : binary.ReadAsync(command,payload,token);
    }
    public Sbp2Negotiation? BinaryNegotiation => Binary?.Negotiated;
    private Task Send(byte[] bytes, CancellationToken token)
    {
        Check();
        if (!allowMutation) throw new InvalidOperationException("This client is read-only.");
        return Performance.Enabled ? Performance.ObserveSendAsync(() => transport.SendAsync(bytes, true, token)) : transport.SendAsync(bytes, true, token);
    }
    private Task<byte[]> Query(byte[] bytes, CancellationToken token, bool mutation = false)
    {
        Check();
        if (mutation && !allowMutation) throw new InvalidOperationException("This client is read-only.");
        return Performance.Enabled ? Performance.ObserveAsync(() => transport.QueryAsync(bytes, mutation && allowMutation, token)) : transport.QueryAsync(bytes, mutation && allowMutation, token);
    }
    private Task<byte[]> Read(byte[] bytes, int count, CancellationToken token)
    {
        Check();
        return Performance.Enabled ? Performance.ObserveAsync(() => transport.QueryBytesAsync(bytes, count, token)) : transport.QueryBytesAsync(bytes, count, token);
    }
    private static void ValidateWrite(SwitchOffsetType type, ulong address, int length)
    {
        TransportBounds.ValidateMemoryRange(type, address, length);
        if (length is < 1 or > 0x1000)
            throw new ArgumentOutOfRangeException(nameof(length), "One unacknowledged write is limited to 4 KiB.");
    }
    private static long[] Chain(IEnumerable<long> jumps, int min)
    {
        ArgumentNullException.ThrowIfNull(jumps);
        long[] values = jumps.Take(65).ToArray();
        if (values.Length < min || values.Length > 64) throw new ArgumentException("Invalid pointer chain.");
        return values;
    }
    public sealed class MemoryApi(SwitchClient c)
    {
        public Task<byte[]> ReadHeapAsync(uint offset, int count, CancellationToken token = default)
            => c.Binary is not null ? c.BinaryRead(Sbp2Command.ReadHeap,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Heap,new(offset,checked((uint)count))),token)
                : c.Read(SwitchCommand.Peek(offset, count, c.Tcp), count, token);
        public Task<byte[]> ReadMainAsync(ulong offset, int count, CancellationToken token = default)
            => c.Binary is not null ? c.BinaryRead(Sbp2Command.ReadMain,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Main,new(offset,checked((uint)count))),token)
                : c.Read(SwitchCommand.PeekMain(offset, count, c.Tcp), count, token);
        public Task<byte[]> ReadAbsoluteAsync(ulong address, int count, CancellationToken token = default)
            => c.Binary is not null ? c.BinaryRead(Sbp2Command.ReadAbsolute,Sbp2PayloadCodec.EncodeRead(Sbp2MemoryBase.Absolute,new(address,checked((uint)count))),token)
                : c.Read(SwitchCommand.PeekAbsolute(address, count, c.Tcp), count, token);
        public Task<byte[]> ReadMultiAsync(SwitchOffsetType type, IReadOnlyDictionary<ulong, int> offsets, CancellationToken token = default)
        {
            var snapshot = offsets.ToDictionary(x => x.Key, x => x.Value);
            int length = TransportBounds.ValidateMulti(type, snapshot);
            if(c.Binary is not null)
            {
                var kind=type switch { SwitchOffsetType.Main=>Sbp2MemoryBase.Main,SwitchOffsetType.Heap=>Sbp2MemoryBase.Heap,SwitchOffsetType.Absolute=>Sbp2MemoryBase.Absolute,_=>throw new ArgumentOutOfRangeException(nameof(type)) };
                return c.BinaryRead(Sbp2Command.ReadBatch,Sbp2PayloadCodec.EncodeBatch(kind,snapshot.Select(x=>new Sbp2Range(x.Key,checked((uint)x.Value))).ToArray()),token);
            }
            byte[] cmd = type switch
            {
                SwitchOffsetType.Heap => SwitchCommand.PeekMulti(snapshot, c.Tcp),
                SwitchOffsetType.Main => SwitchCommand.PeekMainMulti(snapshot, c.Tcp),
                SwitchOffsetType.Absolute => SwitchCommand.PeekAbsoluteMulti(snapshot, c.Tcp),
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };
            return c.Read(cmd, length, token);
        }
        /// <summary>Returns bytes concatenated in caller order. Takes a bounded synchronous snapshot
        /// before transport I/O. Legacy rejects repeated starting offsets; SBP/2 preserves them.</summary>
        public Task<byte[]> ReadOrderedRangesAsync(SwitchOffsetType type,IReadOnlyList<MemoryReadRange> ranges,CancellationToken token=default)
        {
            c.Check();token.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(ranges);
            if(!Enum.IsDefined(type))throw new ArgumentOutOfRangeException(nameof(type));
            int count=ranges.Count;
            if(count is <1 or >40)throw new ArgumentException("Expected 1..40 ranges.",nameof(ranges));
            var snapshot=new MemoryReadRange[count];
            int total=0;
            for(int i=0;i<count;i++){
                var range=ranges[i];
                if(range.Length<=0)throw new ArgumentOutOfRangeException(nameof(ranges));
                TransportBounds.ValidateMemoryRange(type,range.Offset,range.Length);
                total=checked(total+range.Length);
                if(total>TransportBounds.MaxFrameBytes)throw new ArgumentOutOfRangeException(nameof(ranges));
                snapshot[i]=range;
            }
            if(c.Binary is not null){
                var kind=type switch{SwitchOffsetType.Main=>Sbp2MemoryBase.Main,SwitchOffsetType.Heap=>Sbp2MemoryBase.Heap,_=>Sbp2MemoryBase.Absolute};
                return c.BinaryRead(Sbp2Command.ReadBatch,Sbp2PayloadCodec.EncodeOrderedBatch(kind,snapshot),token);
            }
            if(c.Capabilities.IsPlatform&&total>2*1024*1024)throw new ArgumentOutOfRangeException(nameof(ranges));
            var cmd=SwitchCommand.PeekOrdered(type,snapshot,c.Tcp);
            return c.Read(cmd,total,token);
        }
        public Task<Sbp2WriteAcknowledgement> WriteAcknowledgedAsync(Sbp2DeviceIdentity expected,IReadOnlyList<Sbp2WriteItem> items,bool verify=true,CancellationToken token=default)
        {
            c.Check();
            if(!c.allowMutation)throw new InvalidOperationException("This client is read-only.");
            var binary=c.Binary??throw new NotSupportedException("SBP/2 binary profile required.");
            return binary.WriteAcknowledgedAsync(expected,items,verify,token);
        }
        public Task WriteHeapAsync(uint offset, byte[] data, CancellationToken token = default)
        { ValidateWrite(SwitchOffsetType.Heap, offset, data.Length); return c.Send(SwitchCommand.Poke(offset, data, c.Tcp), token); }
        public Task WriteMainAsync(ulong offset, byte[] data, CancellationToken token = default)
        { ValidateWrite(SwitchOffsetType.Main, offset, data.Length); return c.Send(SwitchCommand.PokeMain(offset, data, c.Tcp), token); }
        public Task WriteAbsoluteAsync(ulong address, byte[] data, CancellationToken token = default)
        { ValidateWrite(SwitchOffsetType.Absolute, address, data.Length); return c.Send(SwitchCommand.PokeAbsolute(address, data, c.Tcp), token); }
    }
    public sealed class PointerApi(SwitchClient c)
    {
        public async Task<ulong> ResolveAsync(IEnumerable<long> jumps, CancellationToken token = default)
            => BotbaseResponse.HexUInt64(await c.Query(SwitchCommand.Pointer(Chain(jumps, 1), c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<ulong> ResolveAllAsync(IEnumerable<long> jumps, CancellationToken token = default)
            => BotbaseResponse.HexUInt64(await c.Query(SwitchCommand.PointerAll(Chain(jumps, 2), c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<ulong> ResolveRelativeAsync(IEnumerable<long> jumps, CancellationToken token = default)
            => BotbaseResponse.HexUInt64(await c.Query(SwitchCommand.PointerRelative(Chain(jumps, 2), c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public Task<byte[]> ReadAsync(IEnumerable<long> jumps, int count, CancellationToken token = default)
            => c.Binary is not null ? c.BinaryRead(Sbp2Command.ReadPointer,Sbp2PayloadCodec.EncodePointer(new(checked((uint)count),Chain(jumps,2))),token)
                : c.Read(SwitchCommand.PointerPeek(Chain(jumps, 2), count, c.Tcp), count, token);
        public Task<byte[]> ReadMultiAsync(IEnumerable<(int Length, IEnumerable<long> Jumps)> chains, CancellationToken token = default)
        {
            var values = chains.Take(41).Select(x => (x.Length, Jumps: (IEnumerable<long>)Chain(x.Jumps, 2))).ToArray();
            if(c.Binary is not null) return c.BinaryRead(Sbp2Command.ReadPointerBatch,
                Sbp2PayloadCodec.EncodePointerBatch(values.Select(x=>new Sbp2Pointer(checked((uint)x.Length),x.Jumps.ToArray())).ToArray()),token);
            byte[] command = SwitchCommand.PointerPeekMulti(values, c.Tcp);
            return c.Read(command, values.Sum(x => x.Length), token);
        }
        public Task<byte[]> ReadBinaryBatchAsync(IReadOnlyList<Sbp2Pointer> chains,bool reusePrefix=false,CancellationToken token=default)
            => c.BinaryRead(Sbp2Command.ReadPointerBatch,Sbp2PayloadCodec.EncodePointerBatch(chains,reusePrefix),token);
        public Task WriteAsync(IEnumerable<long> jumps, byte[] data, CancellationToken token = default)
        {
            ValidateWrite(SwitchOffsetType.Absolute, 0, data.Length);
            return c.Send(SwitchCommand.PointerPoke(Chain(jumps, 2), data, c.Tcp), token);
        }
    }
    public sealed class DeviceApi(SwitchClient c)
    {
        private byte[] Extension(string command) => System.Text.Encoding.ASCII.GetBytes(command + (c.Tcp ? "\r\n" : ""));
        public async Task<Sbp2RuntimeMetrics> GetRuntimeMetricsAsync(CancellationToken token=default)
        {
            c.Check();
            var binary=c.Binary??throw new NotSupportedException("Binary profile required.");
            return Sbp2MetadataCodec.DecodeRuntimeMetrics(await binary.MetadataAsync(Sbp2Command.GetRuntimeMetrics,token).ConfigureAwait(false));
        }
        public async Task<Sbp2DeviceIdentity> GetBinaryIdentityAsync(CancellationToken token=default)
        {
            c.Check();
            var binary=c.Binary??throw new NotSupportedException("Binary profile required.");
            var data=await (c.Performance.Enabled?c.Performance.ObserveAsync(()=>binary.MetadataAsync(Sbp2Command.GetDeviceIdentity,token)):binary.MetadataAsync(Sbp2Command.GetDeviceIdentity,token)).ConfigureAwait(false);
            return Sbp2MetadataCodec.DecodeIdentity(data);
        }
        public async Task<FirmwarePerformanceSnapshot> GetPerformanceMetricsAsync(CancellationToken token = default)
        {
            c.Check();
            if(c.Binary is not null)return Sbp2MetadataCodec.DecodeMetrics(await c.Binary.MetadataAsync(Sbp2Command.GetPerformanceMetrics,token).ConfigureAwait(false));
            if (!c.Capabilities.IsPlatform) throw new NotSupportedException("Platform firmware required.");
            string caps = await GetCapabilitiesAsync(token).ConfigureAwait(false);
            if (!caps.Split(';').Contains("metrics=1", StringComparer.Ordinal))
                throw new NotSupportedException("Firmware metrics not advertised.");
            var frame = await c.Query(Extension("getPerformanceMetrics"), token).ConfigureAwait(false);
            return FirmwarePerformanceSnapshot.Parse(BotbaseResponse.Text(frame, c.Tcp, 242));
        }
        public async Task<string> GetProtocolVersionAsync(CancellationToken token = default)
            => BotbaseResponse.Text(await c.Query(Extension("getProtocolVersion"), token).ConfigureAwait(false), c.Tcp, 16);
        public async Task<string> GetCapabilitiesAsync(CancellationToken token = default)
            => BotbaseResponse.Text(await c.Query(Extension("getCapabilities"), token).ConfigureAwait(false), c.Tcp, 255);
        public async Task<string> GetVersionAsync(CancellationToken token = default)
            => BotbaseResponse.Text(await c.Query(SwitchCommand.GetBotbaseVersion(c.Tcp), token).ConfigureAwait(false), c.Tcp, 32);
        public async Task<ulong> GetTitleIdAsync(CancellationToken token = default)
            => c.Binary is not null ? (await GetBinaryIdentityAsync(token).ConfigureAwait(false)).TitleId : BotbaseResponse.HexUInt64(await c.Query(SwitchCommand.GetTitleID(c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<ulong> GetTitleVersionAsync(CancellationToken token = default)
            => c.Binary is not null ? (await GetBinaryIdentityAsync(token).ConfigureAwait(false)).TitleVersion : BotbaseResponse.HexUInt64(await c.Query(SwitchCommand.GetTitleVersion(c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<byte[]> GetBuildIdAsync(CancellationToken token = default)
            => c.Binary is not null ? Convert.FromHexString((await GetBinaryIdentityAsync(token).ConfigureAwait(false)).BuildId[..16]) : BotbaseResponse.BuildId(await c.Query(SwitchCommand.GetBuildID(c.Tcp), token).ConfigureAwait(false), c.Tcp, c.Capabilities.IsPlatform);
        public async Task<ulong> GetHeapBaseAsync(CancellationToken token = default)
            => c.Binary is not null ? (await GetBinaryIdentityAsync(token).ConfigureAwait(false)).HeapBase : BotbaseResponse.HexUInt64(await c.Query(SwitchCommand.GetHeapBase(c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<ulong> GetMainBaseAsync(CancellationToken token = default)
            => c.Binary is not null ? (await GetBinaryIdentityAsync(token).ConfigureAwait(false)).MainBase : BotbaseResponse.HexUInt64(await c.Query(SwitchCommand.GetMainNsoBase(c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<int> GetLanguageAsync(CancellationToken token = default)
            => BotbaseResponse.Int32(await c.Query(SwitchCommand.GetSystemLanguage(c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<int> GetBatteryPercentAsync(CancellationToken token = default)
            => BotbaseResponse.BatteryPercent(await c.Query(SwitchCommand.GetCharge(c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<int> GetFileDescriptorCountAsync(CancellationToken token = default)
            => BotbaseResponse.Int32(await c.Query(SwitchCommand.GetFdCount(c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<bool> IsProgramRunningAsync(ulong id, CancellationToken token = default)
            => BotbaseResponse.Boolean(await c.Query(SwitchCommand.IsProgramRunning(id, c.Tcp), token).ConfigureAwait(false), c.Tcp);
        private async Task<string> GameText(string field, int width, CancellationToken token)
            => BotbaseResponse.Text(await c.Query(SwitchCommand.GetGameInfo(field, c.Tcp), token).ConfigureAwait(false), c.Tcp, width - 1, width);
        public Task<string> GetGameVersionAsync(CancellationToken token = default) => GameText("version", 17, token);
        public Task<string> GetGameNameAsync(CancellationToken token = default) => GameText("name", 513, token);
        public Task<string> GetGameAuthorAsync(CancellationToken token = default) => GameText("author", 257, token);
        public async Task<int> GetGameRatingAsync(CancellationToken token = default)
            => BotbaseResponse.Int32(await c.Query(SwitchCommand.GetGameInfo("rating", c.Tcp), token).ConfigureAwait(false), c.Tcp);
        public async Task<byte[]> GetGameIconAsync(CancellationToken token = default)
            => BotbaseResponse.GameIcon(await c.Query(SwitchCommand.GetGameInfo("icon", c.Tcp), token).ConfigureAwait(false), c.Tcp, c.Capabilities.IsPlatform);
    }
    public sealed class ControllerApi(SwitchClient c)
    {
        /// <summary>Explicit binary lease operations. Refresh before the two-second firmware lease expires.</summary>
        public Task<Sbp2ControllerResult> AcquireBinaryAsync(CancellationToken token=default)=>BinaryCommand(Sbp2ControllerOperation.Acquire,default,token);
        public Task<Sbp2ControllerResult> SetBinaryStateAsync(Sbp2ControllerState state,CancellationToken token=default)=>BinaryCommand(Sbp2ControllerOperation.SetState,state,token);
        public Task<Sbp2ControllerResult> ResetBinaryAsync(CancellationToken token=default)=>BinaryCommand(Sbp2ControllerOperation.Reset,default,token);
        public Task<Sbp2ControllerResult> ReleaseBinaryAsync(CancellationToken token=default)=>BinaryCommand(Sbp2ControllerOperation.Release,default,token);
        /// <summary>Requires an acquired lease; ends neutral and releases ownership.</summary>
        public Task<Sbp2ControllerResult> SequenceBinaryAsync(IReadOnlyList<Sbp2ControllerStep> steps,CancellationToken token=default)
        {
            c.Check();if(!c.allowMutation)throw new InvalidOperationException("This client is read-only.");
            return (c.Binary??throw new NotSupportedException("Binary profile required.")).ControllerSequenceAsync(steps,token);
        }
        private Task<Sbp2ControllerResult> BinaryCommand(Sbp2ControllerOperation op,Sbp2ControllerState state,CancellationToken token)
        {
            c.Check();if(!c.allowMutation)throw new InvalidOperationException("This client is read-only.");
            return (c.Binary??throw new NotSupportedException("Binary profile required.")).ControllerAsync(op,state,token);
        }
        private static SwitchButton Button(SwitchButton b) => Enum.IsDefined(b) ? b : throw new ArgumentOutOfRangeException(nameof(b));
        public Task ClickAsync(SwitchButton b, CancellationToken token = default) => c.Send(SwitchCommand.Click(Button(b), c.Tcp), token);
        public Task PressAsync(SwitchButton b, CancellationToken token = default) => c.Send(SwitchCommand.Hold(Button(b), c.Tcp), token);
        public Task ReleaseAsync(SwitchButton b, CancellationToken token = default) => c.Send(SwitchCommand.Release(Button(b), c.Tcp), token);
        public Task SetStickAsync(SwitchStick stick, short x, short y, CancellationToken token = default)
        {
            if (!Enum.IsDefined(stick)) throw new ArgumentOutOfRangeException(nameof(stick));
            return c.Send(SwitchCommand.SetStick(stick, x, y, c.Tcp), token);
        }
        public Task SequenceAsync(string sequence, CancellationToken token = default) => c.Send(SwitchCommand.ClickSequence(sequence, c.Tcp), token);
        public Task CancelSequenceAsync(CancellationToken token = default) => c.Send(SwitchCommand.ClickCancel(c.Tcp), token);
        public Task DetachAsync(CancellationToken token = default) => c.Send(SwitchCommand.DetachController(c.Tcp), token);
    }
    public sealed class KeyboardApi(SwitchClient c)
    {
        public Task TypeAsync(IEnumerable<HidKeyboardKey> keys, CancellationToken token = default)
        {
            var values = keys.Take(257).ToArray();
            if (values.Length is < 1 or > 256 || values.Any(x => (int)x is < 4 or > 231))
                throw new ArgumentException("Invalid keyboard keys.");
            return c.Send(SwitchCommand.TypeMultipleKeys(values, c.Tcp), token);
        }
        public Task SimultaneousAsync(IEnumerable<HidKeyboardKey> keys, CancellationToken token = default) => c.Send(SwitchCommand.KeyMulti(keys, c.Tcp), token);
        public Task ModifiedAsync(IEnumerable<(HidKeyboardKey Key, int Modifier)> keys, CancellationToken token = default) => c.Send(SwitchCommand.KeyMod(keys, c.Tcp), token);
    }
    public sealed class TouchApi(SwitchClient c)
    {
        public Task TapAsync(IEnumerable<(int X, int Y)> points, CancellationToken token = default) => c.Send(SwitchCommand.Touch(points, c.Tcp), token);
        public Task HoldAsync(int x, int y, int ms, CancellationToken token = default) => c.Send(SwitchCommand.TouchHold(x, y, ms, c.Tcp), token);
        public Task DrawAsync(IEnumerable<(int X, int Y)> points, CancellationToken token = default) => c.Send(SwitchCommand.TouchDraw(points, c.Tcp), token);
        public Task CancelAsync(CancellationToken token = default) => c.Send(SwitchCommand.TouchCancel(c.Tcp), token);
    }
    public sealed class FreezeApi(SwitchClient c)
    {
        /// <summary>Legacy freeze address is a heap-relative offset, not an absolute address.</summary>
        public Task AddAsync(ulong address, byte[] data, CancellationToken token = default) => c.Send(SwitchCommand.Freeze(address, data, c.Tcp), token);
        /// <summary>Legacy freeze address is a heap-relative offset.</summary>
        public Task RemoveAsync(ulong address, CancellationToken token = default) => c.Send(SwitchCommand.UnFreeze(address, c.Tcp), token);
        public async Task<int> CountAsync(CancellationToken token = default)
            => BotbaseResponse.FreezeCount(await c.Query(SwitchCommand.FreezeCount(c.Tcp), token).ConfigureAwait(false), c.Tcp, c.Capabilities.IsPlatform);
        public Task ClearAsync(CancellationToken token = default) => c.Send(SwitchCommand.FreezeClear(c.Tcp), token);
        public Task PauseAsync(CancellationToken token = default) => c.Send(SwitchCommand.FreezePause(c.Tcp), token);
        public Task ResumeAsync(CancellationToken token = default) => c.Send(SwitchCommand.FreezeUnpause(c.Tcp), token);
    }
    public sealed class ScreenApi(SwitchClient c)
    {
        public async Task<byte[]> CaptureAsync(CancellationToken token = default)
        {
            c.Check();
            byte[] jpeg = await (c.Binary is not null?c.Binary.CaptureScreenAsync(token):c.transport.CaptureScreenAsync(token)).ConfigureAwait(false);
            if (jpeg.Length < 4 || jpeg[0] != 255 || jpeg[1] != 216 || jpeg[^2] != 255 || jpeg[^1] != 217)
                throw new InvalidDataException("Response is not a complete JPEG envelope.");
            return jpeg;
        }
        public Task SetStateAsync(ScreenState state, CancellationToken token = default)
        {
            if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
            return c.Send(SwitchCommand.SetScreen(state, c.Tcp), token);
        }
    }
    public sealed class ConfigurationApi(SwitchClient c)
    {
        public Task SetAsync(SwitchConfigureParameter parameter, int value, CancellationToken token = default)
        {
            if (!Enum.IsDefined(parameter) || value < 0) throw new ArgumentOutOfRangeException();
            if (parameter is SwitchConfigureParameter.echoCommands or SwitchConfigureParameter.printDebugResultCodes && value != 0)
                throw new NotSupportedException("Echo/debug output breaks transaction pairing.");
            return c.Send(SwitchCommand.Configure(parameter, value, c.Tcp), token);
        }
    }
    public sealed class ClockApi(SwitchClient c)
    {
        public async Task<ClockReading> GetAsync(CancellationToken token = default)
            => BotbaseResponse.ClockTime(await c.Query(SwitchCommand.GetSwitchTime(c.Tcp), token, true).ConfigureAwait(false), c.Tcp);
        public async Task<bool> SetAsync(DateTimeOffset value, CancellationToken token = default)
            => BotbaseResponse.ClockResult(await c.Query(SwitchCommand.SetSwitchTime(value.ToUnixTimeSeconds(), c.Tcp), token, true).ConfigureAwait(false), c.Tcp, true);
        public async Task<bool> ResetAsync(CancellationToken token = default)
            => BotbaseResponse.ClockResult(await c.Query(SwitchCommand.ResetSwitchTime(c.Tcp), token, true).ConfigureAwait(false), c.Tcp);
    }
}
