using System.Buffers.Binary;
using System.Globalization;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Stable persisted identity from explicit firmware bind. Generation is deliberately
/// excluded: it changes on each mutation. Never substitute an IP, PID or connection epoch.</summary>
public readonly record struct Sbp2FreezeDeviceKey(FreezeNonce Boot,ulong Process,ulong Pid,ulong Title)
{
    public static Sbp2FreezeDeviceKey FromIdentity(Sbp2FreezeIdentity id)
    {
        var key=new Sbp2FreezeDeviceKey(id.Boot,id.Process,id.Pid,id.Title);
        if(!key.Valid||id.Generation==0)throw new ArgumentException("Invalid device identity.");
        return key;
    }
    private bool Valid=>!Boot.IsZero&&Process!=0&&Pid!=0&&Title!=0;
    public override string ToString()=>FormattableString.Invariant($"sbp2-freeze-v1:{Boot.Low:X16}:{Boot.High:X16}:{Process:X16}:{Pid:X16}:{Title:X16}");
    public static Sbp2FreezeDeviceKey Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var p=value.Split(':');
        if(p.Length!=6||p[0]!="sbp2-freeze-v1")throw new ArgumentException("Persisted native Freeze identity required.");
        ulong Read(int i)=>p[i].Length==16&&ulong.TryParse(p[i],NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var v)
            ?v:throw new ArgumentException("Invalid device identity field.");
        var key=new Sbp2FreezeDeviceKey(new(Read(1),Read(2)),Read(3),Read(4),Read(5));
        if(!key.Valid||key.ToString()!=value)throw new ArgumentException("Invalid or noncanonical device identity.");
        return key;
    }
}

/// <summary>Native SBP/2 backend; never binds or reconnects on behalf of an order.
/// Caller owns an exclusive device lifecycle including other clients and in-flight requests.
/// All mutations use device-side generation CAS; a rejected mutation is not success.
/// No retry, legacy fallback or automatic release.</summary>
public sealed class Sbp2VerifiedFreezeBackend : IVerifiedFreezeBackend
{
    private readonly Sbp2SwitchTransport transport;
    public Sbp2VerifiedFreezeBackend(Sbp2SwitchTransport transport)
        =>this.transport=transport??throw new ArgumentNullException(nameof(transport));
    private static FreezeNonce Token(string value)
    {
        if(!Guid.TryParseExact(value,"N",out var id)||id==Guid.Empty)throw new ArgumentException("Persisted nonzero owner token required.");
        // Guid string bytes, not Guid.ToByteArray mixed-endian layout.
        byte[] b=Convert.FromHexString(id.ToString("N"));
        return new(BinaryPrimitives.ReadUInt64LittleEndian(b),BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(8)));
    }
    private static VerifiedFreezeState Evidence(Sbp2FreezeAck a)=>a.Evidence switch{
        Sbp2FreezeEvidence.Active=>VerifiedFreezeState.Active,
        Sbp2FreezeEvidence.Owned=>VerifiedFreezeState.PausedByThisToken,
        Sbp2FreezeEvidence.Other=>VerifiedFreezeState.PausedByOther,
        _=>VerifiedFreezeState.Unknown
    };
    private async Task<Sbp2FreezeAck?> ObserveCore(Sbp2FreezeDeviceKey key,FreezeNonce owner,CancellationToken ct)
    {
        // Observe the existing bind, never create one. Compare all persisted fields.
        var id=await transport.FreezeIdentityAsync(key.Pid,key.Title,bind:false,token:ct).ConfigureAwait(false);
        if(Sbp2FreezeDeviceKey.FromIdentity(id)!=key)return null;
        var a=await transport.FreezeOwnershipAsync(new(Sbp2FreezeOperation.Observe,key.Boot,key.Process,0,owner),ct).ConfigureAwait(false);
        return a.Result==Sbp2FreezeResult.Observed?a:null;
    }
    public async Task<VerifiedFreezeState> ObserveAsync(string deviceIdentity,string token,CancellationToken cancellation)
    {
        var a=await ObserveCore(Sbp2FreezeDeviceKey.Parse(deviceIdentity),Token(token),cancellation).ConfigureAwait(false);
        return a is { } result?Evidence(result):VerifiedFreezeState.Unknown;
    }
    private async Task<VerifiedFreezeState> ChangeAsync(string identity,string token,Sbp2FreezeOperation operation,CancellationToken ct)
    {
        var key=Sbp2FreezeDeviceKey.Parse(identity);var owner=Token(token);
        var prior=await ObserveCore(key,owner,ct).ConfigureAwait(false);
        var required=operation==Sbp2FreezeOperation.Acquire?Sbp2FreezeEvidence.Active:Sbp2FreezeEvidence.Owned;
        if(prior is not { } observed)return VerifiedFreezeState.Unknown;
        if(observed.Evidence!=required)return observed.Evidence==Sbp2FreezeEvidence.Other?VerifiedFreezeState.PausedByOther:VerifiedFreezeState.Unknown;
        ct.ThrowIfCancellationRequested();
        var a=await transport.FreezeOwnershipAsync(new(operation,key.Boot,key.Process,observed.Generation,owner),ct).ConfigureAwait(false);
        return a.Result==Sbp2FreezeResult.Applied?Evidence(a):VerifiedFreezeState.Unknown;
    }
    public Task<VerifiedFreezeState> AcquireAsync(string deviceIdentity,string token,CancellationToken cancellation)
        =>ChangeAsync(deviceIdentity,token,Sbp2FreezeOperation.Acquire,cancellation);
    public Task<VerifiedFreezeState> ReleaseAsync(string deviceIdentity,string token,CancellationToken cancellation)
        =>ChangeAsync(deviceIdentity,token,Sbp2FreezeOperation.Release,cancellation);
}
