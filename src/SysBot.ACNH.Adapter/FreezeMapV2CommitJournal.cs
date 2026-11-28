using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Local immutable pre-commit intent. Caller holds exclusive device
/// lease and uses an identity-checked Status-only transport callback. Never
/// sends Commit, clears an intent or infers success from missing receipts.
/// File flush is not a directory fsync; no distributed durability guarantee.</summary>
public sealed class FreezeMapV2CommitJournal
{
    private readonly string root;
    private readonly OrderCheckpointStore orders;
    private sealed record Intent(int Schema,string OrderId,string Identity,long Revision,Sbp2FreezeMapV2Manifest Manifest);
    public FreezeMapV2CommitJournal(string directory,OrderCheckpointStore orders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);root=Path.GetFullPath(directory);Directory.CreateDirectory(root);
        this.orders=orders??throw new ArgumentNullException(nameof(orders));
    }
    private string PathFor(string order)=>Path.Combine(root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(order)))+".v2-commit");
    private static void Validate(OrderCheckpointRecord order,Sbp2FreezeMapV2Manifest m)
    {
        var key=Sbp2FreezeDeviceKey.Parse(order.DeviceIdentity);
        if(order.Checkpoint!=DeliveryCheckpoint.MutationInFlight||order.Freeze.State!=FreezeLeaseState.None||
            key.Boot!=m.Boot||key.Process!=m.Process||m.Generation==ulong.MaxValue)
            throw new InvalidOperationException("Current native maintenance intent and matching identity required.");
        _=Sbp2FreezeMapV2Codec.Encode(new(Sbp2FreezeMapV2Operation.Status,m,0,default));
    }
    public void RecordBeforeCommit(DeviceLifecycleCoordinator.DeviceLifecycleLease lease,OrderCheckpointRecord order,Sbp2FreezeMapV2Manifest m)
    {
        ArgumentNullException.ThrowIfNull(lease);ArgumentNullException.ThrowIfNull(order);
        lease.RequireOrder(order.OrderId);Validate(order,m);
        if(orders.Load(order.OrderId)!=order)throw new InvalidOperationException("Checkpoint changed.");
        using var stream=new FileStream(PathFor(order.OrderId),FileMode.CreateNew,FileAccess.Write,FileShare.None);
        JsonSerializer.Serialize(stream,new Intent(1,order.OrderId,order.DeviceIdentity,order.Revision,m));stream.Flush(true);
    }
    public async Task<OrderCheckpointRecord> ReconcileAsync(DeviceLifecycleCoordinator.DeviceLifecycleLease lease,
        Func<Sbp2FreezeMapV2Request,CancellationToken,Task<byte[]>> statusOnly,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(lease);ArgumentNullException.ThrowIfNull(statusOnly);
        lease.RequireOrder(lease.OrderId);
        var order=orders.Load(lease.OrderId)??throw new InvalidOperationException("Order missing.");
        Intent intent;
        using(var stream=new FileStream(PathFor(order.OrderId),FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(stream.Length is <1 or >8192)throw new InvalidDataException("Invalid V2 intent.");
            intent=JsonSerializer.Deserialize<Intent>(stream)??throw new InvalidDataException("V2 intent missing.");
        }
        if(intent.Schema!=1||intent.OrderId!=order.OrderId||intent.Identity!=order.DeviceIdentity||intent.Revision!=order.Revision)
            throw new InvalidDataException("V2 intent does not match current checkpoint.");
        Validate(order,intent.Manifest);
        ct.ThrowIfCancellationRequested();
        var q=new Sbp2FreezeMapV2Request(Sbp2FreezeMapV2Operation.Status,intent.Manifest,0,default);
        var ack=Sbp2FreezeMapV2Codec.DecodeAck(await statusOnly(q,ct).ConfigureAwait(false),q);
        ct.ThrowIfCancellationRequested();lease.RequireOrder(order.OrderId);
        if(orders.Load(order.OrderId)!=order)throw new InvalidOperationException("Checkpoint changed during status.");
        if(ack.Result!=Sbp2FreezeMapV2Result.Ok||ack.State!=Sbp2FreezeMapV2State.Committed)
            return order; // unresolved, never advance or replay
        return orders.Advance(order.OrderId,order.DeviceIdentity,order.Revision,DeliveryCheckpoint.MutationConfirmed,"V2 commit receipt and current map verified");
    }
}
