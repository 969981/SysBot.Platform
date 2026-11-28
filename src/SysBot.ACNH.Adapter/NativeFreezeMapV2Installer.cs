using System.Security.Cryptography;
using System.Buffers.Binary;
using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Explicit maintenance operation, not a delivery or automatic recovery.
/// Caller owns an exclusive device lifecycle, bound native identity, quiescent
/// game and authorization to replace the ENTIRE current freeze table.
/// Persist manifest before Begin; any uncertain result stops without replay.
/// Success confirms installed table only, not worker RAM writes.</summary>
public sealed class NativeFreezeMapV2Installer(Sbp2SwitchTransport transport,OrderCheckpointStore store,FreezeMapV2CommitJournal journal)
{
    public async Task<OrderCheckpointRecord> InstallAsync(DeviceLifecycleCoordinator.DeviceLifecycleLease lease,
        OrderCheckpointRecord expected,ulong offset,ReadOnlyMemory<byte> map,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(lease);ArgumentNullException.ThrowIfNull(expected);
        if(map.IsEmpty||map.Length>Sbp2FreezeMapV2Codec.MaxBytes||offset>ulong.MaxValue-(ulong)(map.Length-1))
            throw new ArgumentException("Invalid complete map.");
        byte[] bytes=map.ToArray();
        var key=Sbp2FreezeDeviceKey.Parse(expected.DeviceIdentity);
        lease.RequireOrder(expected.OrderId);
        if(store.Load(expected.OrderId)!=expected||expected.Checkpoint!=DeliveryCheckpoint.BeforeMutation||expected.Freeze.State!=FreezeLeaseState.None)
            throw new InvalidOperationException("Fresh maintenance order required.");
        if(transport.Negotiated is not {} negotiation||(negotiation.Capabilities&Sbp2Capability.FreezeMapV2)==0)
            throw new NotSupportedException("V2 capability required.");
        var identity=await transport.FreezeIdentityAsync(key.Pid,key.Title,false,ct).ConfigureAwait(false);
        if(Sbp2FreezeDeviceKey.FromIdentity(identity)!=key||identity.Generation==ulong.MaxValue)throw new IOException("Native identity/generation changed.");
        byte[] token=RandomNumberGenerator.GetBytes(16);
        var nonce=new FreezeNonce(BinaryPrimitives.ReadUInt64LittleEndian(token),BinaryPrimitives.ReadUInt64LittleEndian(token.AsSpan(8)));
        var m=new Sbp2FreezeMapV2Manifest(key.Boot,key.Process,identity.Generation,nonce,offset,(uint)bytes.Length,Sbp2FreezeMapV2Codec.ComputeCrc32(bytes));
        _=Sbp2FreezeMapV2Codec.Encode(new(Sbp2FreezeMapV2Operation.Begin,m,0,default));
        ct.ThrowIfCancellationRequested();lease.RequireOrder(expected.OrderId);
        var pending=store.Advance(expected.OrderId,expected.DeviceIdentity,expected.Revision,DeliveryCheckpoint.MutationInFlight,"V2 full replacement intent");
        journal.RecordBeforeCommit(lease,pending,m); // before any staging mutation
        async Task Send(Sbp2FreezeMapV2Operation op,Sbp2FreezeMapV2State state,uint index=0,ReadOnlyMemory<byte> data=default)
        {
            ct.ThrowIfCancellationRequested();lease.RequireOrder(pending.OrderId);
            if(store.Load(pending.OrderId)!=pending)throw new InvalidOperationException("Maintenance checkpoint changed.");
            var a=await transport.FreezeMapV2Async(new(op,m,index,data),ct).ConfigureAwait(false);
            if(a.Result!=Sbp2FreezeMapV2Result.Ok||a.State!=state)throw new IOException("V2 operation not confirmed; preserve intent.");
        }
        await Send(Sbp2FreezeMapV2Operation.Begin,Sbp2FreezeMapV2State.Staging).ConfigureAwait(false);
        for(int pos=0;pos<bytes.Length;pos+=Sbp2FreezeMapV2Codec.ChunkSize)
            await Send(Sbp2FreezeMapV2Operation.Stage,Sbp2FreezeMapV2State.Staging,(uint)(pos/Sbp2FreezeMapV2Codec.ChunkSize),
                bytes.AsMemory(pos,Math.Min(Sbp2FreezeMapV2Codec.ChunkSize,bytes.Length-pos))).ConfigureAwait(false);
        await Send(Sbp2FreezeMapV2Operation.Verify,Sbp2FreezeMapV2State.Verified).ConfigureAwait(false);
        await Send(Sbp2FreezeMapV2Operation.Commit,Sbp2FreezeMapV2State.Committed).ConfigureAwait(false);
        var confirmed=await ReconcileAsync(lease,ct).ConfigureAwait(false);
        if(confirmed.Checkpoint!=DeliveryCheckpoint.MutationConfirmed)throw new IOException("V2 current map not verified.");
        return confirmed;
    }
    public Task<OrderCheckpointRecord> ReconcileAsync(DeviceLifecycleCoordinator.DeviceLifecycleLease lease,CancellationToken ct=default)
        =>journal.ReconcileAsync(lease,async(q,t)=>{
            var record=store.Load(lease.OrderId)??throw new InvalidOperationException("Order missing.");
            var key=Sbp2FreezeDeviceKey.Parse(record.DeviceIdentity);
            var observed=await transport.FreezeIdentityAsync(key.Pid,key.Title,false,t).ConfigureAwait(false);
            if(Sbp2FreezeDeviceKey.FromIdentity(observed)!=key)throw new IOException("Native identity changed; do not reconcile.");
            return await transport.FreezeMapV2ExchangeAsync(q,t).ConfigureAwait(false);
        },ct);
}
