using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class FreezePauseLeaseTests
{
    private string directory=null!;
    [SetUp] public void SetUp()=>directory=Path.Combine(Path.GetTempPath(),"acnh-freeze-"+Guid.NewGuid().ToString("N"));
    [TearDown] public void TearDown(){if(Directory.Exists(directory))Directory.Delete(directory,true);}
    private sealed class Backend(OrderCheckpointStore store):IVerifiedFreezeBackend
    {
        public string? Owner;
        public int Acquires,Releases,Observes;
        public bool DropAcquireAck,DropReleaseAck;
        public bool CheckIntent=true;
        public string OrderId="order";
        public Task<VerifiedFreezeState> AcquireAsync(string identity,string token,CancellationToken ct){
            ct.ThrowIfCancellationRequested();Acquires++;
            if(CheckIntent){
                var record=store.Load(OrderId)!;Assert.That(record.Freeze.State,Is.EqualTo(FreezeLeaseState.AcquirePending));
                Assert.That(record.Freeze.Token,Is.EqualTo(token));Assert.That(record.DeviceIdentity,Is.EqualTo(identity));
            }
            if(Owner!=null)return Task.FromResult(VerifiedFreezeState.PausedByOther);
            Owner=token;
            if(DropAcquireAck)throw new IOException("Lost acquire ACK");
            return Task.FromResult(VerifiedFreezeState.PausedByThisToken);
        }
        public Task<VerifiedFreezeState> ReleaseAsync(string identity,string token,CancellationToken ct){
            ct.ThrowIfCancellationRequested();Releases++;
            var record=store.Load(OrderId)!;Assert.That(record.Freeze.State,Is.EqualTo(FreezeLeaseState.ReleasePending));
            Assert.That(record.Freeze.Token,Is.EqualTo(token));Assert.That(record.DeviceIdentity,Is.EqualTo(identity));
            if(Owner!=token)return Task.FromResult(Owner==null?VerifiedFreezeState.Unknown:VerifiedFreezeState.PausedByOther);
            Owner=null;if(DropReleaseAck)throw new IOException("Lost release ACK");
            return Task.FromResult(VerifiedFreezeState.Active);
        }
        public Task<VerifiedFreezeState> ObserveAsync(string identity,string token,CancellationToken ct){
            ct.ThrowIfCancellationRequested();Observes++;
            return Task.FromResult(Owner==null?VerifiedFreezeState.Active:Owner==token?VerifiedFreezeState.PausedByThisToken:VerifiedFreezeState.PausedByOther);
        }
    }
    [Test]
    public async Task VerifiedLeaseRequiresPersistedIntentBeforeAcquireAndRelease()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device-epoch");var b=new Backend(s);
        var lease=new FreezePauseLease(s,b);var owned=await lease.AcquireAsync(r);
        Assert.That(owned.Freeze.State,Is.EqualTo(FreezeLeaseState.OwnedPaused));
        Assert.That(b.Owner,Is.EqualTo(owned.Freeze.Token));
        var reopened=new FreezePauseLease(new OrderCheckpointStore(directory),b);
        Assert.That(await reopened.ObserveAsync(owned),Is.EqualTo(VerifiedFreezeState.PausedByThisToken));
        var released=await reopened.ReleaseAsync(owned);
        Assert.That(released.Freeze.State,Is.EqualTo(FreezeLeaseState.Released));
        Assert.That(b.Owner,Is.Null);Assert.That(b.Releases,Is.EqualTo(1));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>await reopened.ReleaseAsync(owned));
        Assert.That(b.Releases,Is.EqualTo(1));
    }
    [Test]
    public async Task OtherOwnerNeverUnpausedOrClaimed()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device");var b=new Backend(s){Owner="other"};
        var lease=new FreezePauseLease(s,b);var uncertain=await lease.AcquireAsync(r);
        Assert.That(uncertain.Freeze.State,Is.EqualTo(FreezeLeaseState.Uncertain));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>await lease.ReleaseAsync(uncertain));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>await lease.ReconcileActiveAsync(uncertain));
        Assert.That(b.Owner,Is.EqualTo("other"));Assert.That(b.Releases,Is.Zero);
        Assert.Throws<InvalidOperationException>(()=>s.Advance(r.OrderId,r.DeviceIdentity,uncertain.Revision,DeliveryCheckpoint.MutationInFlight,"must not advance"));
    }
    [Test]
    public async Task AcquireAckLossPreservesUnknownWithoutAutomaticRelease()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device");var b=new Backend(s){DropAcquireAck=true};
        var lease=new FreezePauseLease(s,b);
        Assert.ThrowsAsync<IOException>(async()=>await lease.AcquireAsync(r));
        var loaded=new OrderCheckpointStore(directory).Load("order")!;
        Assert.That(loaded.Freeze.State,Is.EqualTo(FreezeLeaseState.Uncertain));
        Assert.That(b.Owner,Is.EqualTo(loaded.Freeze.Token));Assert.That(b.Acquires,Is.EqualTo(1));
        Assert.That(await lease.ObserveAsync(loaded),Is.EqualTo(VerifiedFreezeState.PausedByThisToken));
        Assert.ThrowsAsync<InvalidOperationException>(async()=>await lease.AcquireAsync(loaded));
        Assert.That(b.Acquires,Is.EqualTo(1));Assert.That(b.Releases,Is.Zero);
    }
    [Test]
    public async Task ReleaseAckLossReconcilesByObservationWithoutReplay()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device");var b=new Backend(s){DropReleaseAck=true};
        var lease=new FreezePauseLease(s,b);var owned=await lease.AcquireAsync(r);
        Assert.ThrowsAsync<IOException>(async()=>await lease.ReleaseAsync(owned));
        var unknown=s.Load("order")!;
        Assert.That(unknown.Freeze.State,Is.EqualTo(FreezeLeaseState.Uncertain));
        Assert.That(b.Releases,Is.EqualTo(1));
        var reconciled=await new FreezePauseLease(new OrderCheckpointStore(directory),b).ReconcileActiveAsync(unknown);
        Assert.That(reconciled.Freeze.State,Is.EqualTo(FreezeLeaseState.Released));
        Assert.That(b.Releases,Is.EqualTo(1));Assert.That(b.Observes,Is.EqualTo(1));
    }
    [Test]
    public async Task CommittedOrderCannotAcquireAndOwnedPauseBlocksCommit()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device");var b=new Backend(s);
        var lease=new FreezePauseLease(s,b);
        r=await lease.AcquireAsync(r);
        foreach(var next in new[]{DeliveryCheckpoint.MutationInFlight,DeliveryCheckpoint.MutationConfirmed,DeliveryCheckpoint.DeliveryInProgress})
            r=s.Advance(r.OrderId,r.DeviceIdentity,r.Revision,next,"checkpoint");
        Assert.Throws<InvalidOperationException>(()=>s.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryCommitted,"commit"));
        r=await lease.ReleaseAsync(r);r=s.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryCommitted,"commit");
        Assert.ThrowsAsync<InvalidOperationException>(async()=>await lease.AcquireAsync(r));
        Assert.That(b.Acquires,Is.EqualTo(1));
    }
}
