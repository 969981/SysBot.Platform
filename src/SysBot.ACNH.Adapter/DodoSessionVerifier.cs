namespace SysBot.ACNH.Adapter;

public enum DodoCodeEvidence { Unknown, Invalid, Changed, Match, Mismatch, Stable }
/// <summary>Ephemeral read-only discovery result; code never appears in default
/// string/JSON representation. Explicit access is restricted to the adapter.</summary>
public sealed class DodoDiscovery
{
    private readonly string? code;
    public DodoSessionEvidence Evidence{get;}
    public bool Available=>Evidence.Device==DeviceObservation.Healthy&&Evidence.Session==SessionObservation.Active&&
        Evidence.Code==DodoCodeEvidence.Stable&&code is not null;
    internal DodoDiscovery(DodoSessionEvidence evidence,string? code=null){Evidence=evidence;this.code=code;}
    internal string RequireCode()=>Available?code!:throw new InvalidOperationException("Stable Dodo code unavailable.");
    public override string ToString()=> $"DodoDiscovery: {Evidence}; available={Available}";
}
public sealed record DodoSessionEvidence(DeviceObservation Device,SessionObservation Session,DodoCodeEvidence Code)
{
    public bool Verified=>Device==DeviceObservation.Healthy&&Session==SessionObservation.Active&&Code==DodoCodeEvidence.Match;
}
/// <summary>Read-only verification against a caller-provisioned identity and expected order code.
/// All callbacks must read current device state, honor cancellation and run under exclusive device
/// lifecycle ownership. Identity must include a non-reused game/process/connection incarnation.
/// No raw code in the result; no claim that a matching code uniquely identifies a network session.</summary>
public sealed class DodoSessionVerifier(
    Func<CancellationToken,Task<string?>> readIdentity,
    Func<CancellationToken,Task<byte[]>> readOnlineFlag,
    Func<CancellationToken,Task<byte[]>> readDodoCode)
{
    private readonly Func<CancellationToken,Task<string?>> identity=readIdentity??throw new ArgumentNullException(nameof(readIdentity));
    private readonly Func<CancellationToken,Task<byte[]>> online=readOnlineFlag??throw new ArgumentNullException(nameof(readOnlineFlag));
    private readonly Func<CancellationToken,Task<byte[]>> code=readDodoCode??throw new ArgumentNullException(nameof(readDodoCode));
    private readonly SemaphoreSlim gate=new(1,1);
    public static bool IsValidCode(string? value)=>value is {Length:5}&&value.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9');
    private static SessionObservation Decode(byte[]? b)=>b is {Length:1}?b[0] switch{0=>SessionObservation.Inactive,1=>SessionObservation.Active,_=>SessionObservation.Unknown}:SessionObservation.Unknown;
    private async Task<DeviceObservation> CheckIdentity(string expected,CancellationToken token)
    {
        var value=await identity(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return string.IsNullOrWhiteSpace(value)?DeviceObservation.Unknown:
            string.Equals(value,expected,StringComparison.Ordinal)?DeviceObservation.Healthy:DeviceObservation.IdentityMismatch;
    }
    public async Task<DodoSessionEvidence> VerifyAsync(string expectedIdentity,string? expectedCode,CancellationToken token=default)
        =>(await SampleAsync(expectedIdentity,expectedCode,false,token).ConfigureAwait(false)).Evidence;
    public Task<DodoDiscovery> DiscoverAsync(string expectedIdentity,CancellationToken token=default)
        =>SampleAsync(expectedIdentity,null,true,token);
    private async Task<DodoDiscovery> SampleAsync(string expectedIdentity,string? expectedCode,bool discover,CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedIdentity);
        if(expectedCode is not null&&!IsValidCode(expectedCode))throw new ArgumentException("Invalid expected Dodo code.",nameof(expectedCode));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try{
            DodoDiscovery Unknown(DeviceObservation d)=>new(new(d,SessionObservation.Unknown,DodoCodeEvidence.Unknown));
            var d=await CheckIdentity(expectedIdentity,token).ConfigureAwait(false);
            if(d!=DeviceObservation.Healthy)return Unknown(d);
            SessionObservation first=Decode(await online(token).ConfigureAwait(false));token.ThrowIfCancellationRequested();
            byte[]? a=first==SessionObservation.Active?(await code(token).ConfigureAwait(false))?.ToArray():null;
            token.ThrowIfCancellationRequested();
            d=await CheckIdentity(expectedIdentity,token).ConfigureAwait(false);
            if(d!=DeviceObservation.Healthy)return Unknown(d);
            SessionObservation second=Decode(await online(token).ConfigureAwait(false));token.ThrowIfCancellationRequested();
            byte[]? b=second==SessionObservation.Active?(await code(token).ConfigureAwait(false))?.ToArray():null;
            token.ThrowIfCancellationRequested();
            SessionObservation last=Decode(await online(token).ConfigureAwait(false));token.ThrowIfCancellationRequested();
            d=await CheckIdentity(expectedIdentity,token).ConfigureAwait(false);
            if(d!=DeviceObservation.Healthy)return Unknown(d);
            if(first!=second||second!=last||first==SessionObservation.Unknown)return Unknown(d);
            if(first==SessionObservation.Inactive)return new(new(d,first,DodoCodeEvidence.Unknown));
            static bool Valid(byte[]? x)=>x is {Length:5}&&x.All(c=>c is >= 65 and <= 90 or >= 48 and <= 57);
            if(!Valid(a)||!Valid(b))return new(new(d,first,DodoCodeEvidence.Invalid));
            if(!a!.AsSpan().SequenceEqual(b))return new(new(d,first,DodoCodeEvidence.Changed));
            if(discover)return new(new(d,first,DodoCodeEvidence.Stable),System.Text.Encoding.ASCII.GetString(a!));
            if(expectedCode is null)return new(new(d,first,DodoCodeEvidence.Unknown));
            return new(new(d,first,System.Text.Encoding.ASCII.GetString(a!)==expectedCode?DodoCodeEvidence.Match:DodoCodeEvidence.Mismatch));
        }finally{gate.Release();}
    }
}
