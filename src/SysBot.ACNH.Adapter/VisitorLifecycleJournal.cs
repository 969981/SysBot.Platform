using System.Text.Json.Serialization;

namespace SysBot.ACNH.Adapter;

/// <summary>Order-local, redacted observation journal. No names, network IDs, or Dodo
/// code. SessionId identifies one cooperative observation lifetime; never reuse after
/// reconnect/restart. Pending observation survives faults and blocks continuation.</summary>
public sealed record VisitorLifecycleJournal(
    [property:JsonRequired] Guid TrackingId,[property:JsonRequired] Guid PublicationId,
    [property:JsonRequired] Guid RecipientId,[property:JsonRequired] Guid SessionId,
    [property:JsonRequired] VisitorLifecyclePhase Phase,[property:JsonRequired] int Observations,
    [property:JsonRequired] Guid? PendingObservation,[property:JsonRequired] Guid? CompletionReceiptId)
{
    public DropBatchJournal? DropBatch{get;init;}
}

/// <summary>Explicit trusted downstream receipt contract, not physical verification.
/// Identity, actual collection and durable completion notification must be independently
/// verified by the caller. No claim that a guest count establishes any of these.</summary>
public sealed record VisitorCompletionReceipt(Guid ReceiptId,Guid TrackingId,Guid PublicationId,Guid RecipientId,
    bool IdentityVerified,bool CollectionVerified,bool CompletionNotificationConfirmed)
{
    public Guid? CollectionReceiptId{get;init;}
}
