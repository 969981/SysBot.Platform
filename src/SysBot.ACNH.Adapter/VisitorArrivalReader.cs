using System.Buffers.Binary;
using System.Text;

namespace SysBot.ACNH.Adapter;

public enum VisitorArrivalAssociation { Unknown, BaselineCaptured, ConsistentArrival, StaleOrMismatched }
/// <summary>Ephemeral game-local tuple. Not a person/account authentication result.
/// Never serialized or logged, never exported from the adapter.</summary>
internal sealed class VisitorArrivalCandidate
{
    internal string Name{get;}
    internal string Island{get;}
    internal uint PlayerId{get;}
    internal uint IslandId{get;}
    internal ulong NetworkId{get;}
    internal VisitorArrivalCandidate(string name,string island,uint player,uint islandId,ulong network)
    {Name=name;Island=island;PlayerId=player;IslandId=islandId;NetworkId=network;}
    internal bool Same(VisitorArrivalCandidate other)=>Name==other.Name&&Island==other.Island&&PlayerId==other.PlayerId&&IslandId==other.IslandId&&NetworkId==other.NetworkId;
    internal bool Complete=>!string.IsNullOrWhiteSpace(Name)&&!string.IsNullOrWhiteSpace(Island)&&PlayerId!=0&&IslandId!=0&&NetworkId!=0;
    public override string ToString()=>"[redacted game-local arrival]";
}
internal static class VisitorArrivalReader
{
    private static readonly UnicodeEncoding StrictUnicode=new(false,false,true);
    private static string Name(ReadOnlySpan<byte> data)
    {
        int end=0;while(end<data.Length&&(data[end]!=0||data[end+1]!=0))end+=2;
        var s=StrictUnicode.GetString(data[..end]);
        if(s.Any(char.IsControl))throw new InvalidDataException("Invalid arrival name encoding.");
        return s;
    }
    internal static VisitorArrivalCandidate Parse(byte[] data,byte[] network)
    {
        if(data is not {Length:52}||network is not {Length:8})throw new InvalidDataException("Arrival field size mismatch.");
        try{return new(Name(data.AsSpan(32,20)),Name(data.AsSpan(4,20)),
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(28,4)),
            BinaryPrimitives.ReadUInt32LittleEndian(data),BinaryPrimitives.ReadUInt64LittleEndian(network));}
        catch(DecoderFallbackException){throw new InvalidDataException("Invalid arrival field encoding.");}
    }
    internal static VisitorArrivalAssociation Associate(VisitorArrivalCandidate baseline,VisitorArrivalCandidate current,
        string? soleGuest,VisitorArrivalCandidate? previouslyAssociated)
    {
        if(!current.Complete||soleGuest is null||current.Name!=soleGuest||current.Same(baseline)||
            (previouslyAssociated is not null&&!current.Same(previouslyAssociated)))
            return VisitorArrivalAssociation.StaleOrMismatched;
        return VisitorArrivalAssociation.ConsistentArrival;
    }
    internal static async Task<(VisitorArrivalCandidate Candidate,string? Guest)> ReadAsync(int stride,string host,
        Func<CancellationToken,Task<bool>> session,Func<CancellationToken,Task<AcnhSceneState>> scene,
        Func<CancellationToken,Task<byte[]>> roster,Func<CancellationToken,Task<byte[]>> arrival,
        Func<CancellationToken,Task<byte[]>> network,CancellationToken ct)
    {
        async Task RequireScene(){
            if(await scene(ct).ConfigureAwait(false)!=AcnhSceneState.Overworld)throw new InvalidDataException("Arrival requires overworld.");
            ct.ThrowIfCancellationRequested();
        }
        async Task<(VisitorArrivalCandidate Candidate,string[] Names)> Sample(){
            var names=VisitorRosterVerifier.ParseRoster(await roster(ct).ConfigureAwait(false),stride)
                ??throw new InvalidDataException("Invalid roster.");
            var data=(await arrival(ct).ConfigureAwait(false)).ToArray();
            var nid=(await network(ct).ConfigureAwait(false)).ToArray();
            ct.ThrowIfCancellationRequested();return(Parse(data,nid),names);
        }
        if(!await session(ct).ConfigureAwait(false))throw new InvalidDataException("Unverified session.");
        await RequireScene().ConfigureAwait(false);
        var a=await Sample().ConfigureAwait(false);await RequireScene().ConfigureAwait(false);
        var b=await Sample().ConfigureAwait(false);await RequireScene().ConfigureAwait(false);
        if(!a.Candidate.Same(b.Candidate)||!a.Names.SequenceEqual(b.Names,StringComparer.Ordinal))
            throw new InvalidDataException("Arrival or roster changed during sampling.");
        var occupied=a.Names.Where(n=>n.Length>0).ToArray();
        if(occupied.Length is <1 or >2||occupied.Count(n=>n==host)!=1||occupied.Distinct(StringComparer.Ordinal).Count()!=occupied.Length)
            throw new InvalidDataException("Ambiguous arrival roster.");
        if(!await session(ct).ConfigureAwait(false))throw new InvalidDataException("Session changed.");
        ct.ThrowIfCancellationRequested();
        return(a.Candidate,occupied.SingleOrDefault(n=>n!=host));
    }
}
