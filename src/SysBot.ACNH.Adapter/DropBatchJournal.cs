using System.Text.Json.Serialization;

namespace SysBot.ACNH.Adapter;

public enum DropBatchPhase { AwaitDrop, DropPending, Placed, CollectionConfirmed }
/// <summary>Opaque canonical manifest digest supplied by downstream, fixed before delivery.
/// Units means the number of manifest entries, not stack quantity, tiles or item IDs.
/// No default game offsets, no game writes and no claim that a digest proves collection.</summary>
public sealed record DropBatchPlan([property:JsonRequired] string ManifestHash,[property:JsonRequired] int Units)
{
    internal void Validate(){
        if(ManifestHash is not {Length:64}||!ManifestHash.All(Uri.IsHexDigit)||Units is <1 or >10000)
            throw new ArgumentException("Explicit SHA256 manifest and bounded entry count required.");
    }
}
public sealed record DropBatchJournal([property:JsonRequired] DropBatchPlan Plan,[property:JsonRequired] DropBatchPhase Phase,
    [property:JsonRequired] Guid? OperationId,[property:JsonRequired] Guid? PlacementReceiptId,[property:JsonRequired] Guid? CollectionReceiptId)
{
    internal void Validate(){
        if(Plan is null)throw new InvalidDataException("Missing drop plan.");
        Plan.Validate();
        if(!Enum.IsDefined(Phase)||OperationId==Guid.Empty||PlacementReceiptId==Guid.Empty||CollectionReceiptId==Guid.Empty||
            OperationId.HasValue!=(Phase!=DropBatchPhase.AwaitDrop)||
            PlacementReceiptId.HasValue!=(Phase is DropBatchPhase.Placed or DropBatchPhase.CollectionConfirmed)||
            CollectionReceiptId.HasValue!=(Phase==DropBatchPhase.CollectionConfirmed)||
            (CollectionReceiptId.HasValue&&CollectionReceiptId==PlacementReceiptId))
            throw new InvalidDataException("Invalid drop batch receipt state.");
    }
}
/// <summary>Trusted independent downstream assertions, not acknowledgements of calls.
/// Placement requires exact manifest and restored original inventory, if modified.</summary>
public sealed record DropPlacementReceipt(Guid ReceiptId,Guid OperationId,Guid TrackingId,Guid RecipientId,
    string ManifestHash,int PlacedUnits,bool PlacementVerified,bool InventoryRestored);
/// <summary>Requires downstream evidence of actual collection by the bound recipient.
/// Map disappearance alone, cleanup, host pickup and freeze replacement do not qualify.</summary>
public sealed record DropCollectionReceipt(Guid ReceiptId,Guid OperationId,Guid TrackingId,Guid RecipientId,
    Guid PlacementReceiptId,string ManifestHash,int CollectedUnits,bool RecipientIdentityVerified,bool CollectionVerified);
