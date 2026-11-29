using System.Text;

namespace SysBot.ACNH.Adapter;

public enum VisitorRosterOutcome { Unknown, Stable }
/// <summary>Redacted occupancy evidence only, not proof of guest identity or delivered items.</summary>
public sealed record VisitorRosterEvidence(VisitorRosterOutcome Outcome,AcnhSceneState Scene,int? GuestCount)
{
    public bool Stable=>Outcome==VisitorRosterOutcome.Stable;
}

/// <summary>Read-only candidate for the upstream eight-slot, 20-byte UTF-16LE
/// name layout. Caller provisions exact build/stride and stable session identity.
/// Two identical roster reads bracketed by scene checks and independently verified
/// Dodo evidence. Does not clear arrival memory, retain names or authorize delivery.</summary>
public sealed class VisitorRosterVerifier
{
    public const int SlotCount=8,NameBytes=20;
    private static readonly UnicodeEncoding StrictUnicode=new(false,false,true);
    private readonly Func<CancellationToken,Task<AcnhSceneState>> scene;
    private readonly Func<CancellationToken,Task<byte[]>> roster;
    private readonly DodoSessionVerifier dodo;
    private readonly int stride;
    private readonly SemaphoreSlim gate=new(1,1);
    public static int ReadLength(int stride)
    {
        if(stride is <NameBytes or >4096)throw new ArgumentOutOfRangeException(nameof(stride));
        return checked((SlotCount-1)*stride+NameBytes);
    }
    public VisitorRosterVerifier(int stride,Func<CancellationToken,Task<AcnhSceneState>> readScene,
        Func<CancellationToken,Task<byte[]>> readRoster,DodoSessionVerifier dodo)
    {
        _=ReadLength(stride);this.stride=stride;
        scene=readScene??throw new ArgumentNullException(nameof(readScene));
        roster=readRoster??throw new ArgumentNullException(nameof(readRoster));
        this.dodo=dodo??throw new ArgumentNullException(nameof(dodo));
    }
    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length!=NameBytes)throw new InvalidDataException("Visitor name field size mismatch.");
        // Ignore padding after first UTF-16 NUL, but reject malformed pre-NUL UTF-16.
        int end=0;while(end<NameBytes&&(bytes[end]!=0||bytes[end+1]!=0))end+=2;
        return StrictUnicode.GetString(bytes[..end]);
    }
    internal static string[]? ParseRoster(byte[]? bytes,int stride)
    {
        if(bytes is null||bytes.Length!=ReadLength(stride))return null;
        try{
            var names=new string[SlotCount];
            for(int i=0;i<SlotCount;i++){
                names[i]=Decode(bytes.AsSpan(i*stride,NameBytes));
                if(names[i].Length>0&&(string.IsNullOrWhiteSpace(names[i])||names[i].Any(char.IsControl)))return null;
            }
            return names;
        }catch(DecoderFallbackException){return null;}
    }
    public async Task<VisitorRosterEvidence> ObserveAsync(string expectedDevice,string expectedCode,string hostName,CancellationToken token=default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedDevice);
        if(!DodoSessionVerifier.IsValidCode(expectedCode))throw new ArgumentException("Expected valid Dodo code.");
        if(string.IsNullOrWhiteSpace(hostName)||hostName.Length>10||hostName.Any(char.IsControl))
            throw new ArgumentException("Exact host name required.");
        await gate.WaitAsync(token).ConfigureAwait(false);
        try{
            static VisitorRosterEvidence Unknown()=>new(VisitorRosterOutcome.Unknown,AcnhSceneState.Unknown,null);
            if(!(await dodo.VerifyAsync(expectedDevice,expectedCode,token).ConfigureAwait(false)).Verified)return Unknown();
            token.ThrowIfCancellationRequested();
            var s1=await scene(token).ConfigureAwait(false);token.ThrowIfCancellationRequested();
            if(s1 is not (AcnhSceneState.Overworld or AcnhSceneState.UserArriveLeaving))return Unknown();
            var a=ParseRoster(await roster(token).ConfigureAwait(false),stride);token.ThrowIfCancellationRequested();
            var s2=await scene(token).ConfigureAwait(false);token.ThrowIfCancellationRequested();
            if(a is null||s1!=s2)return Unknown();
            var b=ParseRoster(await roster(token).ConfigureAwait(false),stride);token.ThrowIfCancellationRequested();
            var s3=await scene(token).ConfigureAwait(false);token.ThrowIfCancellationRequested();
            if(b is null||s1!=s3||!a.SequenceEqual(b,StringComparer.Ordinal))return Unknown();
            var occupied=a.Where(n=>n.Length>0).ToArray();
            if(occupied.Count(n=>n==hostName)!=1||occupied.Distinct(StringComparer.Ordinal).Count()!=occupied.Length)return Unknown();
            if(!(await dodo.VerifyAsync(expectedDevice,expectedCode,token).ConfigureAwait(false)).Verified)return Unknown();
            token.ThrowIfCancellationRequested();
            return new(VisitorRosterOutcome.Stable,s1,occupied.Length-1);
        }finally{gate.Release();}
    }
}

public enum VisitorLifecyclePhase { AwaitBaseline, AwaitArrival, ArrivalTransition, GuestPresent, DepartureTransition, DepartureObserved, ReconciliationRequired }
/// <summary>In-memory advisory sequence for a single guest on an otherwise empty island.
/// Arrival/leave scene flag alone is ambiguous. Require host-only baseline, transition,
/// stable one-guest overworld, another transition, then host-only overworld. Unknown,
/// multiple guests, unexpected occupancy or missed transition is terminal reconciliation.
/// No automatic input, notification, order advancement or delivery authorization.</summary>
public sealed class VisitorLifecycleMonitor
{
    public VisitorLifecyclePhase Phase{get;private set;}=VisitorLifecyclePhase.AwaitBaseline;
    public VisitorLifecyclePhase Observe(VisitorRosterEvidence evidence)=>Phase=Next(Phase,evidence);
    internal static VisitorLifecyclePhase Next(VisitorLifecyclePhase phase,VisitorRosterEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if(phase is VisitorLifecyclePhase.DepartureObserved or VisitorLifecyclePhase.ReconciliationRequired)return phase;
        if(!evidence.Stable||evidence.GuestCount is not (0 or 1)||
            evidence.Scene is not (AcnhSceneState.Overworld or AcnhSceneState.UserArriveLeaving))
            return VisitorLifecyclePhase.ReconciliationRequired;
        bool transition=evidence.Scene==AcnhSceneState.UserArriveLeaving, guest=evidence.GuestCount==1;
        return phase switch{
            VisitorLifecyclePhase.AwaitBaseline when !transition&&!guest=>VisitorLifecyclePhase.AwaitArrival,
            VisitorLifecyclePhase.AwaitArrival when !transition&&!guest=>phase,
            VisitorLifecyclePhase.AwaitArrival when transition=>VisitorLifecyclePhase.ArrivalTransition,
            VisitorLifecyclePhase.ArrivalTransition when transition=>phase,
            VisitorLifecyclePhase.ArrivalTransition when guest=>VisitorLifecyclePhase.GuestPresent,
            VisitorLifecyclePhase.GuestPresent when !transition&&guest=>phase,
            VisitorLifecyclePhase.GuestPresent when transition=>VisitorLifecyclePhase.DepartureTransition,
            VisitorLifecyclePhase.DepartureTransition when transition=>phase,
            VisitorLifecyclePhase.DepartureTransition when !guest=>VisitorLifecyclePhase.DepartureObserved,
            _=>VisitorLifecyclePhase.ReconciliationRequired
        };
    }
}
