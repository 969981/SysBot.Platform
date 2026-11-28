using SysBot.Base;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Exact captured position/rotation bytes, associated with a verified game identity.
/// No built-in game offsets or anchor coordinates; caller provisions the correct captures.</summary>
public sealed class AirportAnchorVerifier
{
    private readonly SwitchClient client;
    private readonly Func<CancellationToken,Task<string?>> readIdentity;
    private readonly string expectedIdentity;
    private readonly long[] chain;
    private readonly SafePointerResolver resolver;
    private readonly byte[][] inside,outside;
    private readonly SemaphoreSlim gate=new(1,1);
    public AirportAnchorVerifier(SwitchClient client,IEnumerable<long> coordinateJumps,
        string expectedIdentity,Func<CancellationToken,Task<string?>> readIdentity,
        IEnumerable<byte[]> insideAnchors,IEnumerable<byte[]> outsideAnchors)
    {
        this.client=client??throw new ArgumentNullException(nameof(client));
        if(!client.Capabilities.IsBinary&&!client.Capabilities.IsTcp)throw new NotSupportedException("Anchor verifier supports legacy TCP and SBP/2.");
        if(string.IsNullOrWhiteSpace(expectedIdentity)||expectedIdentity.Length>256)throw new ArgumentException("Verified game/connection identity required.");
        this.expectedIdentity=expectedIdentity;this.readIdentity=readIdentity??throw new ArgumentNullException(nameof(readIdentity));
        chain=SafePointerResolver.Snapshot(coordinateJumps);resolver=new(client);
        inside=Copy(insideAnchors);outside=Copy(outsideAnchors);
        if(inside.Any(a=>outside.Any(b=>a.AsSpan().SequenceEqual(b))))throw new ArgumentException("Inside and outside anchor sets overlap.");
    }
    private static byte[][] Copy(IEnumerable<byte[]> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var copy=values.Take(33).Select(a=>{
            if(a==null||a.Length!=16||a.Take(12).All(x=>x==0))throw new ArgumentException("Invalid 16-byte captured anchor.");
            return (byte[])a.Clone();
        }).ToArray();
        if(copy.Length is <1 or >32)throw new ArgumentException("Expected 1..32 anchors per destination.");
        return copy;
    }
    private async Task CheckIdentity(CancellationToken token)
    {
        if(!client.Connected||!string.Equals(await readIdentity(token).ConfigureAwait(false),expectedIdentity,StringComparison.Ordinal)||!client.Connected)
            throw new IOException("Anchor device/game identity not verified.");
    }
    private async Task<byte[]?> ReadSample(CancellationToken token)
    {
        byte[] data;
        if(client.Capabilities.IsBinary){
            data=await client.Pointer.ReadAsync(chain,64,token).ConfigureAwait(false);
        }else{
            ulong? address=await resolver.ResolveAddressAsync(chain,0,64,token).ConfigureAwait(false);
            if(address is null)return null;
            data=await client.Memory.ReadAbsoluteAsync(address.Value,64,token).ConfigureAwait(false);
            ulong? after=await resolver.ResolveAddressAsync(chain,0,64,token).ConfigureAwait(false);
            if(after!=address)return null;
        }
        if(data.Length!=64)throw new InvalidDataException("Anchor sample length mismatch.");
        byte[] anchor=new byte[16];data.AsSpan(0,12).CopyTo(anchor);data.AsSpan(60,4).CopyTo(anchor.AsSpan(12));
        return anchor;
    }
    /// <summary>Two independent read-only samples; moving or unrecognized position is not Match.
    /// This is exact anchor evidence, not proof of arbitrary points inside a building.
    /// Caller must own device lifecycle and provide a fresh identity callback.</summary>
    public async Task<DestinationEvidence> VerifyAsync(AirportDirection direction,CancellationToken token=default)
    {
        if(!Enum.IsDefined(direction))throw new ArgumentOutOfRangeException(nameof(direction));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try{
            await CheckIdentity(token).ConfigureAwait(false);
            byte[]? first,second;
            try{
                first=await ReadSample(token).ConfigureAwait(false);
                second=first is null?null:await ReadSample(token).ConfigureAwait(false);
            }catch(InvalidDataException ex) when(!client.Capabilities.IsBinary&&client.Connected&&LegacyReadFailure.FromException(ex)?.Kind==LegacyReadFailureKind.EmptyResponse){
                first=second=null;
            }catch(Sbp2CommandException ex) when(client.Capabilities.IsBinary&&client.Connected&&ex.Status==Sbp2Status.ReadFailed){
                first=second=null;
            }
            token.ThrowIfCancellationRequested();await CheckIdentity(token).ConfigureAwait(false);token.ThrowIfCancellationRequested();
            if(first is null||second is null||!first.AsSpan().SequenceEqual(second))return DestinationEvidence.Unknown;
            var target=direction==AirportDirection.Enter?inside:outside;
            var opposite=direction==AirportDirection.Enter?outside:inside;
            if(target.Any(a=>a.AsSpan().SequenceEqual(first)))return DestinationEvidence.Match;
            if(opposite.Any(a=>a.AsSpan().SequenceEqual(first)))return DestinationEvidence.Mismatch;
            return DestinationEvidence.Unknown;
        }finally{gate.Release();}
    }
}
