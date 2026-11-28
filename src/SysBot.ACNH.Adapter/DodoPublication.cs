using System.Text.Json.Serialization;

namespace SysBot.ACNH.Adapter;

/// <summary>Opaque downstream recipient identifier, explicitly provisioned by caller.
/// The operation ID is the downstream idempotency key. No code stored locally.</summary>
public sealed record DodoPublicationIntent([property:JsonRequired] Guid OperationId,[property:JsonRequired] Guid RecipientId,
    [property:JsonRequired] string OrderId,[property:JsonRequired] string DeviceIdentity,
    [property:JsonRequired] long OrderRevision,[property:JsonRequired] string PlanHash);
/// <summary>Trusted downstream assertion: this exact operation delivered the currently
/// supplied code to the bound recipient. Must derive from durable downstream evidence,
/// not a generic HTTP success, timeout or local memory. No code in receipt.</summary>
public sealed record DodoPublicationReceipt(DodoPublicationIntent Intent,bool ConfirmedForCurrentCode);
public sealed record DodoPublicationResult(DodoSessionEvidence Evidence,Guid? OperationId,bool Confirmed);
/// <summary>For publish, send exactly once with the provided operation ID. For reconcile,
/// query only and compare against the original delivered code. Implementations must
/// not log the supplied code. The adapter cannot authenticate callback behavior.</summary>
public delegate Task<DodoPublicationReceipt?> DodoPublicationAction(DodoPublicationIntent intent,string currentCode,CancellationToken token);
