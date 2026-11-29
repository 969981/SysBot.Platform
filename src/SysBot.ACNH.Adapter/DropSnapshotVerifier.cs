using System.Buffers.Binary;

namespace SysBot.ACNH.Adapter;

public enum FieldTransitionEvidence { Unknown, ExactPlannedPlacement, ReturnedToBaseline }
public sealed record FieldSlotExpectation(int Slot,byte[] Baseline,byte[] Placed);
public sealed record DropSnapshotEvidence(FieldTransitionEvidence Field,bool InventoryRestored);

/// <summary>Pure byte evidence for caller-provisioned exact build/region/records.
/// Never asserts recipient identity, pickup, stack quantity or a fresh device sample.
/// Caller must establish stable independent captures, freeze/cleanup isolation, and
/// all affected extension tiles. No inferred empty item ID or game writes.</summary>
public static class DropSnapshotVerifier
{
    public const int ItemRecordBytes=8,InventoryBytes=368;
    private const int MaxFieldBytes=1024*1024;
    public static DropSnapshotEvidence Assess(byte[] baseline,byte[] placement,byte[] current,
        IEnumerable<FieldSlotExpectation> expected,byte[] inventoryBefore,byte[] inventoryAfter)
    {
        ArgumentNullException.ThrowIfNull(baseline);ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(current);ArgumentNullException.ThrowIfNull(expected);
        bool restored=InventoryRestored(inventoryBefore,inventoryAfter);
        DropSnapshotEvidence Unknown()=>new(FieldTransitionEvidence.Unknown,restored);
        if(baseline.Length is <ItemRecordBytes or >MaxFieldBytes||baseline.Length%ItemRecordBytes!=0||
            placement.Length!=baseline.Length||current.Length!=baseline.Length)return Unknown();
        var plan=expected.Take(10001).ToArray();
        if(plan.Length is <1 or >10000)return Unknown();
        var slots=new Dictionary<int,FieldSlotExpectation>();
        foreach(var e in plan){
            if(e is null||e.Slot<0||e.Slot>=baseline.Length/ItemRecordBytes||
                e.Baseline is not {Length:ItemRecordBytes}||e.Placed is not {Length:ItemRecordBytes}||
                e.Baseline.AsSpan().SequenceEqual(e.Placed)||!slots.TryAdd(e.Slot,e))return Unknown();
        }
        for(int i=0;i<baseline.Length/ItemRecordBytes;i++){
            var a=baseline.AsSpan(i*ItemRecordBytes,ItemRecordBytes);
            var b=placement.AsSpan(i*ItemRecordBytes,ItemRecordBytes);
            if(slots.TryGetValue(i,out var e)){
                if(!a.SequenceEqual(e.Baseline)||!b.SequenceEqual(e.Placed))return Unknown();
            }else if(!a.SequenceEqual(b))return Unknown();
        }
        if(current.AsSpan().SequenceEqual(placement))return new(FieldTransitionEvidence.ExactPlannedPlacement,restored);
        if(current.AsSpan().SequenceEqual(baseline))return new(FieldTransitionEvidence.ReturnedToBaseline,restored);
        return Unknown();
    }
    /// <summary>Exact full 368-byte candidate inventory comparison, including pocket
    /// counts and wheel bindings. Validates the pinned upstream shape, not item legality.
    /// A match does not authenticate the captures or establish restoration causality.</summary>
    public static bool InventoryRestored(byte[]? before,byte[]? after)
        =>ValidInventory(before)&&ValidInventory(after)&&before!.AsSpan().SequenceEqual(after);
    private static bool ValidInventory(byte[]? bytes)
    {
        if(bytes is not {Length:InventoryBytes})return false;
        uint bag=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(160,4));
        if(bag>20||bag%10!=0||BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(344,4))!=20)return false;
        var bound=new HashSet<byte>();
        foreach(int start in new[]{164,348})
            for(int i=0;i<20;i++){
                byte b=bytes[start+i];
                if(b!=0xff&&(b>7||!bound.Add(b)))return false;
            }
        return true;
    }
}
