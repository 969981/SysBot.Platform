using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Immutable copy of a non-overlapping complete map within the negotiated
/// v1 protocol limits. Rejects oversized field maps before any device mutation.</summary>
public sealed class NativeFreezeMapPlan
{
    private readonly Sbp2FreezeSnapshotItem[] items;
    private NativeFreezeMapPlan(Sbp2FreezeSnapshotItem[] items,int bytes){this.items=items;Bytes=bytes;}
    public int Bytes{get;}
    public int Count=>items.Length;
    public static NativeFreezeMapPlan Create(ulong heapOffset,ReadOnlyMemory<byte> data,int chunkSize=4096)
    {
        if(data.IsEmpty||data.Length>Sbp2FreezeMapCodec.MaxTotalBytes||chunkSize<1||chunkSize>Sbp2FreezeMapCodec.MaxItemBytes||
            heapOffset>ulong.MaxValue-(ulong)(data.Length-1))
            throw new ArgumentException("Map exceeds native Freeze budget or invalid range; no partial initialization.");
        int count=(data.Length+chunkSize-1)/chunkSize;
        if(count>Sbp2FreezeMapCodec.MaxCount)throw new ArgumentException("Map exceeds native Freeze entry count.");
        var entries=new Sbp2FreezeSnapshotItem[count];
        for(int i=0;i<count;i++){
            int pos=i*chunkSize;
            entries[i]=new(heapOffset+(ulong)pos,data.Slice(pos,Math.Min(chunkSize,data.Length-pos)).ToArray());
        }
        return new(entries,data.Length);
    }
    internal Sbp2FreezeSnapshotItem Item(int index)=>new(items[index].Offset,items[index].Data.ToArray());
    public bool Matches(Sbp2FreezeSnapshot snapshot,int prefix)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if(prefix<0||prefix>Count)throw new ArgumentOutOfRangeException(nameof(prefix));
        if(snapshot.Ack.Result!=Sbp2FreezeMapResult.Observed||
            snapshot.Ack.Evidence!=(prefix==0?Sbp2FreezeEvidence.Idle:Sbp2FreezeEvidence.Active)||
            snapshot.Ack.Count!=prefix||snapshot.Items.Count!=prefix)return false;
        int bytes=0;
        for(int i=0;i<prefix;i++){
            var wanted=items[i];bytes+=wanted.Data.Length;
            if(snapshot.Items.Count(x=>x.Offset==wanted.Offset&&x.Data.AsSpan().SequenceEqual(wanted.Data))!=1)return false;
        }
        return snapshot.Ack.Bytes==bytes;
    }
}

/// <summary>Explicit bounded map provisioning for a previously bound identity.
/// Persists mutation intent before first Put; no clear, retry or rollback on failure.
/// A partial map remains active: only caller-approved maintenance on a quiescent
/// game, with all device clients drained, is permitted. Never run as automatic recovery.</summary>
public sealed class NativeFreezeMapProvisioner(Sbp2SwitchTransport transport,OrderCheckpointStore store)
{
    public async Task<OrderCheckpointRecord> ProvisionEmptyMapAsync(DeviceLifecycleCoordinator.DeviceLifecycleLease device,
        OrderCheckpointRecord expected,NativeFreezeMapPlan plan,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(device);ArgumentNullException.ThrowIfNull(expected);ArgumentNullException.ThrowIfNull(plan);
        device.RequireOrder(expected.OrderId);
        if(store.Load(expected.OrderId)!=expected||expected.Checkpoint!=DeliveryCheckpoint.BeforeMutation||expected.Freeze.State!=FreezeLeaseState.None)
            throw new InvalidOperationException("Fresh durable maintenance order required.");
        var key=Sbp2FreezeDeviceKey.Parse(expected.DeviceIdentity);
        var id=await transport.FreezeIdentityAsync(key.Pid,key.Title,false,ct).ConfigureAwait(false);
        if(Sbp2FreezeDeviceKey.FromIdentity(id)!=key)throw new IOException("Freeze identity changed.");
        var q=new Sbp2FreezeMapRequest(Sbp2FreezeMapOperation.Count,key.Boot,key.Process,0,0,default);
        var snapshot=await transport.FreezeSnapshotAsync(q,ct).ConfigureAwait(false);
        if(!plan.Matches(snapshot,0))throw new InvalidOperationException("Map is not verified empty; no automatic replace.");
        ulong generation=snapshot.Ack.Generation;
        if(generation>ulong.MaxValue-(ulong)plan.Count)throw new InvalidOperationException("Generation exhausted.");
        ct.ThrowIfCancellationRequested();device.RequireOrder(expected.OrderId);
        var pending=store.Advance(expected.OrderId,expected.DeviceIdentity,expected.Revision,DeliveryCheckpoint.MutationInFlight,"Native Freeze map initialization intent");
        for(int i=0;i<plan.Count;i++){
            ct.ThrowIfCancellationRequested();device.RequireOrder(expected.OrderId);
            if(store.Load(expected.OrderId)!=pending)throw new InvalidOperationException("Maintenance checkpoint changed.");
            var item=plan.Item(i);
            var a=await transport.FreezeMapAsync(new(Sbp2FreezeMapOperation.Put,key.Boot,key.Process,generation,item.Offset,item.Data),ct).ConfigureAwait(false);
            if(a.Result!=Sbp2FreezeMapResult.Applied||a.Count!=i+1||a.Evidence!=Sbp2FreezeEvidence.Active)
                throw new IOException("Map Put not verified; leave intent for operator reconciliation.");
            generation=a.Generation;
            snapshot=await transport.FreezeSnapshotAsync(q,ct).ConfigureAwait(false);
            if(snapshot.Ack.Generation!=generation||!plan.Matches(snapshot,i+1))
                throw new IOException("Map prefix readback mismatch; no replay.");
        }
        ct.ThrowIfCancellationRequested();device.RequireOrder(expected.OrderId);
        return store.Advance(pending.OrderId,pending.DeviceIdentity,pending.Revision,DeliveryCheckpoint.MutationConfirmed,"Native Freeze map exact snapshot verified");
    }
}
