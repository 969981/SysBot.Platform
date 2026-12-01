using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

public enum DropFreezeAttribution { Unresolved, IdleAtSamples, FreezeMayAffectField }
/// <summary>Observed freeze ownership is not causal proof. Idle at discrete
/// samples cannot exclude other writes or an unsampled intervention.</summary>
public static class DropFreezeAttributionPolicy
{
    public static DropFreezeAttribution Assess(params Sbp2FreezeEvidence[] observations)
    {
        if(observations is null||observations.Length==0||
            observations.Any(x=>!Enum.IsDefined(x)||x==Sbp2FreezeEvidence.Unknown))
            return DropFreezeAttribution.Unresolved;
        return observations.All(x=>x==Sbp2FreezeEvidence.Idle)?DropFreezeAttribution.IdleAtSamples:DropFreezeAttribution.FreezeMayAffectField;
    }
}
public sealed record DropAttributionEvidence(DropSnapshotEvidence Bytes,DropFreezeAttribution Freeze)
{
    // Even exact return to baseline and sampled idle are not proof of collection.
    public bool CollectionProven=>false;
}

/// <summary>Explicit build-provisioned heap regions. Never uses guessed game offsets.
/// The complete selected field region must include all affected extension records.</summary>
public sealed record DropSnapshotProfile(string BuildId,uint FieldOffset,int FieldBytes,uint InventoryOffset)
{
    public void Validate(uint onlineOffset,uint codeOffset)
    {
        if(BuildId is not {Length:64}||!BuildId.All(Uri.IsHexDigit)||BuildId.All(c=>c=='0')||
            FieldBytes is <8 or >1048576||FieldBytes%8!=0||FieldOffset==0||InventoryOffset==0||onlineOffset==0||codeOffset==0)
            throw new ArgumentException("Invalid explicit snapshot profile.");
        var ranges=new (ulong Start,ulong End)[]{
            (FieldOffset,(ulong)FieldOffset+(uint)FieldBytes),
            (InventoryOffset,(ulong)InventoryOffset+DropSnapshotVerifier.InventoryBytes),
            (onlineOffset,(ulong)onlineOffset+1),(codeOffset,(ulong)codeOffset+5)};
        for(int i=0;i<ranges.Length;i++){
            if(ranges[i].End>(ulong)uint.MaxValue+1)throw new ArgumentException("Snapshot range overflow.");
            for(int j=0;j<i;j++)if(ranges[i].Start<ranges[j].End&&ranges[j].Start<ranges[i].End)
                throw new ArgumentException("Overlapping snapshot regions.");
        }
    }
}
/// <summary>Ephemeral sampled bytes. No raw field or inventory data in serialization.
/// These are stable sampled values, not an atomic game snapshot or collection proof.</summary>
public sealed class DropNativeSnapshot
{
    public Guid CaptureId{get;}=Guid.NewGuid();
    public Guid TrackingId{get;}
    public Guid SessionId{get;}
    public Guid? OperationId{get;}
    public long OrderRevision{get;}
    public DropBatchPhase Phase{get;}
    public DropSnapshotProfile Profile{get;}
    public Sbp2FreezeEvidence FreezeBefore{get;}
    public Sbp2FreezeEvidence FreezeAfter{get;}
    internal byte[] Field{get;}
    internal byte[] Inventory{get;}
    internal DropNativeSnapshot(VisitorLifecycleJournal j,long revision,DropSnapshotProfile profile,byte[] field,byte[] inventory,
        Sbp2FreezeEvidence freezeBefore,Sbp2FreezeEvidence freezeAfter)
    {
        var batch=j.DropBatch??throw new InvalidOperationException("Drop plan missing.");
        TrackingId=j.TrackingId;SessionId=j.SessionId;OperationId=batch.OperationId;
        OrderRevision=revision;Phase=batch.Phase;Profile=profile;Field=field;Inventory=inventory;
        FreezeBefore=freezeBefore;FreezeAfter=freezeAfter;
    }
    /// <summary>Compare ordered baseline, pending-placement and placed samples
    /// from the same tracked lifetime and region. Returns byte evidence only.</summary>
    public static DropSnapshotEvidence Assess(DropNativeSnapshot baseline,DropNativeSnapshot placement,
        DropNativeSnapshot current,IEnumerable<FieldSlotExpectation> expected)
    {
        ArgumentNullException.ThrowIfNull(baseline);ArgumentNullException.ThrowIfNull(placement);ArgumentNullException.ThrowIfNull(current);
        if(baseline.Phase!=DropBatchPhase.AwaitDrop||baseline.OperationId.HasValue||
            placement.Phase!=DropBatchPhase.DropPending||placement.OperationId is null||
            current.Phase!=DropBatchPhase.Placed||current.OperationId!=placement.OperationId||
            baseline.TrackingId!=placement.TrackingId||baseline.TrackingId!=current.TrackingId||
            baseline.SessionId!=placement.SessionId||baseline.SessionId!=current.SessionId||
            baseline.Profile!=placement.Profile||baseline.Profile!=current.Profile||
            baseline.OrderRevision>=placement.OrderRevision||placement.OrderRevision>=current.OrderRevision)
            throw new InvalidOperationException("Snapshot lifecycle or region mismatch.");
        return DropSnapshotVerifier.Assess(baseline.Field,placement.Field,current.Field,expected,baseline.Inventory,current.Inventory);
    }
    /// <summary>Separate field/inventory equality from observed freeze interference risk.</summary>
    public static DropAttributionEvidence AssessAttribution(DropNativeSnapshot baseline,DropNativeSnapshot placement,
        DropNativeSnapshot current,IEnumerable<FieldSlotExpectation> expected)
    {
        var bytes=Assess(baseline,placement,current,expected);
        return new(bytes,DropFreezeAttributionPolicy.Assess(baseline.FreezeBefore,baseline.FreezeAfter,
            placement.FreezeBefore,placement.FreezeAfter,current.FreezeBefore,current.FreezeAfter));
    }
    /// <summary>Separate placement bytes from sampled freeze interference risk.
    /// Even an exact placement does not authorize a collection receipt.</summary>
    public static DropAttributionEvidence AssessPlacementAttribution(DropNativeSnapshot baseline,DropNativeSnapshot placement,
        IEnumerable<FieldSlotExpectation> expected)
    {
        var bytes=AssessPlacement(baseline,placement,expected);
        return new(bytes,DropFreezeAttributionPolicy.Assess(baseline.FreezeBefore,baseline.FreezeAfter,
            placement.FreezeBefore,placement.FreezeAfter));
    }
    /// <summary>Placement-only byte evidence before accepting a downstream receipt.</summary>
    public static DropSnapshotEvidence AssessPlacement(DropNativeSnapshot baseline,DropNativeSnapshot placement,
        IEnumerable<FieldSlotExpectation> expected)
    {
        ArgumentNullException.ThrowIfNull(baseline);ArgumentNullException.ThrowIfNull(placement);
        if(baseline.Phase!=DropBatchPhase.AwaitDrop||baseline.OperationId.HasValue||
            placement.Phase!=DropBatchPhase.DropPending||placement.OperationId is null||
            baseline.TrackingId!=placement.TrackingId||baseline.SessionId!=placement.SessionId||
            baseline.Profile!=placement.Profile||baseline.OrderRevision>=placement.OrderRevision)
            throw new InvalidOperationException("Placement snapshot lifecycle or region mismatch.");
        return DropSnapshotVerifier.Assess(baseline.Field,placement.Field,placement.Field,expected,baseline.Inventory,placement.Inventory);
    }
}
/// <summary>Bounded double-sampling with scene and verified session checks.
/// Does not retry or hide faults; no mutation or authorization.</summary>
public sealed class DropNativeSnapshotReader(
    Func<CancellationToken,Task<bool>> verifySession,
    Func<CancellationToken,Task<AcnhSceneState>> readScene,
    Func<CancellationToken,Task<byte[]>> readField,
    Func<CancellationToken,Task<byte[]>> readInventory)
{
    private readonly SemaphoreSlim gate=new(1,1);
    internal async Task<(byte[] Field,byte[] Inventory)> ReadAsync(int fieldBytes,CancellationToken ct)
    {
        if(fieldBytes is <8 or >1048576||fieldBytes%8!=0)throw new ArgumentOutOfRangeException(nameof(fieldBytes));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
            async Task Scene(){
                if(await readScene(ct).ConfigureAwait(false)!=AcnhSceneState.Overworld)
                    throw new InvalidDataException("Stable overworld required.");
                ct.ThrowIfCancellationRequested();
            }
            async Task<byte[]> Read(Func<CancellationToken,Task<byte[]>> read,int size){
                var data=await read(ct).ConfigureAwait(false);ct.ThrowIfCancellationRequested();
                if(data is null||data.Length!=size)throw new InvalidDataException("Snapshot read length mismatch.");
                return data.ToArray();
            }
            if(!await verifySession(ct).ConfigureAwait(false))throw new InvalidDataException("Session not verified.");
            await Scene().ConfigureAwait(false);
            var a=await Read(readField,fieldBytes).ConfigureAwait(false);
            var inv=await Read(readInventory,DropSnapshotVerifier.InventoryBytes).ConfigureAwait(false);
            await Scene().ConfigureAwait(false);
            var b=await Read(readField,fieldBytes).ConfigureAwait(false);
            var inv2=await Read(readInventory,DropSnapshotVerifier.InventoryBytes).ConfigureAwait(false);
            await Scene().ConfigureAwait(false);
            if(!a.AsSpan().SequenceEqual(b)||!DropSnapshotVerifier.InventoryRestored(inv,inv2))
                throw new InvalidDataException("Snapshot changed or inventory metadata invalid.");
            if(!await verifySession(ct).ConfigureAwait(false))throw new InvalidDataException("Session changed during snapshot.");
            ct.ThrowIfCancellationRequested();return(a,inv);
        }finally{gate.Release();}
    }
}
