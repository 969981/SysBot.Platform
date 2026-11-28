using System.Buffers.Binary;
using SysBot.Base;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

public enum AcnhSceneState { Unavailable, Null, Overworld, UserArriveLeaving, Loading, Unknown }
public enum SceneUnavailableReason { None, NullPointer, LegacyEmptyResponse, BinaryReadFailed }
public sealed record SceneReadResult(AcnhSceneState State,uint? RawValue,int Attempts,SceneUnavailableReason UnavailableReason)
{
    public bool HasValue=>RawValue.HasValue;
}

/// <summary>Explicit, read-only, bounded polling for scene availability. No cached addresses,
/// auto-connect, write, HID, malformed-frame retry or implicit profile fallback.
/// Caller must select the correct game/version/chain and exclusively own device lifecycle.
/// Legacy TCP uses PointerAll then absolute read; binary resolves and reads in one request.
/// Legacy USB is not yet enabled for this recovery helper.</summary>
public sealed class SceneStateReader
{
    private readonly SwitchClient client;
    private readonly SafePointerResolver resolver;
    private readonly long[] chain;
    private readonly long[] binaryChain;
    private readonly long fieldOffset;
    private readonly int maxAttempts;
    private readonly TimeSpan pollDelay;
    private readonly TimeSpan deadline;
    private readonly SemaphoreSlim gate=new(1,1);

    public SceneStateReader(SwitchClient client,IEnumerable<long> coordinateJumps,long fieldOffset=0x20,
        int maxAttempts=3,TimeSpan? pollDelay=null,TimeSpan? deadline=null)
    {
        this.client=client??throw new ArgumentNullException(nameof(client));
        if(!client.Capabilities.IsBinary&&!client.Capabilities.IsTcp)throw new NotSupportedException("Scene recovery currently supports legacy TCP and SBP/2.");
        chain=SafePointerResolver.Snapshot(coordinateJumps);
        binaryChain=(long[])chain.Clone();
        binaryChain[^1]=checked(binaryChain[^1]+fieldOffset);
        this.fieldOffset=fieldOffset;
        if(maxAttempts is <1 or >10)throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        this.maxAttempts=maxAttempts;
        this.pollDelay=pollDelay??TimeSpan.FromMilliseconds(250);
        this.deadline=deadline??TimeSpan.FromSeconds(10);
        if(this.pollDelay<TimeSpan.Zero||this.pollDelay>TimeSpan.FromSeconds(2))throw new ArgumentOutOfRangeException(nameof(pollDelay));
        if(this.deadline<=TimeSpan.Zero||this.deadline>TimeSpan.FromSeconds(60))throw new ArgumentOutOfRangeException(nameof(deadline));
        resolver=new(client);
    }
    public static AcnhSceneState Decode(uint value)=>value switch{
        0=>AcnhSceneState.Null,
        0xC0066666=>AcnhSceneState.Overworld,
        0xBE200000=>AcnhSceneState.UserArriveLeaving,
        _ when (value&0xFFFF) is 0xC906 or 0xAC10 or 0x6B48=>AcnhSceneState.Loading,
        _=>AcnhSceneState.Unknown
    };
    public async Task<SceneReadResult> ReadAsync(CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(deadline);
        var ct=budget.Token;
        bool entered=false;
        try{
            await gate.WaitAsync(ct).ConfigureAwait(false);entered=true;
            SceneUnavailableReason reason=SceneUnavailableReason.None;
            for(int attempt=1;attempt<=maxAttempts;attempt++){
                ct.ThrowIfCancellationRequested();
                if(!client.Connected)throw new IOException("Scene connection unavailable; caller must reconnect.");
                try{
                    byte[]? data;
                    if(client.Capabilities.IsBinary){
                        data=await client.Pointer.ReadAsync(binaryChain,4,ct).ConfigureAwait(false);
                    }else{
                        ulong? address=await resolver.ResolveAddressAsync(chain,fieldOffset,4,ct).ConfigureAwait(false);
                        if(address is null){reason=SceneUnavailableReason.NullPointer;data=null;}
                        else data=await client.Memory.ReadAbsoluteAsync(address.Value,4,ct).ConfigureAwait(false);
                    }
                    ct.ThrowIfCancellationRequested();
                    if(!client.Connected)throw new IOException("Scene connection lost.");
                    if(data is not null){
                        if(data.Length!=4)throw new InvalidDataException("Scene value must contain exactly four bytes.");
                        uint value=BinaryPrimitives.ReadUInt32LittleEndian(data);
                        return new(Decode(value),value,attempt,SceneUnavailableReason.None);
                    }
                }
                catch(InvalidDataException ex) when(!client.Capabilities.IsBinary&&client.Connected&&LegacyReadFailure.FromException(ex)?.Kind==LegacyReadFailureKind.EmptyResponse){
                    reason=SceneUnavailableReason.LegacyEmptyResponse;
                }
                catch(Sbp2CommandException ex) when(client.Capabilities.IsBinary&&client.Connected&&ex.Status==Sbp2Status.ReadFailed){
                    reason=SceneUnavailableReason.BinaryReadFailed;
                }
                ct.ThrowIfCancellationRequested();
                if(!client.Connected)throw new IOException("Scene connection lost; no retry.");
                if(attempt==maxAttempts)return new(AcnhSceneState.Unavailable,null,attempt,reason);
                await Task.Delay(pollDelay,ct).ConfigureAwait(false);
            }
            throw new InvalidOperationException("Unreachable scene retry state.");
        }catch(OperationCanceledException ex) when(!token.IsCancellationRequested&&budget.IsCancellationRequested){
            throw new TimeoutException("Scene read deadline exceeded. Check connection before further I/O.",ex);
        }finally{if(entered)gate.Release();}
    }
}
