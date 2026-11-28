using System.Buffers.Binary;
using NUnit.Framework;
using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class FreezeMapV2CommitJournalTests
{
    [Test] public async Task RestartQueriesOnlyStatusAndDoesNotReissueCommit()
    {
        string root=Path.Combine(Path.GetTempPath(),"v2-journal-"+Guid.NewGuid().ToString("N"));
        try{
            var store=new OrderCheckpointStore(Path.Combine(root,"orders"));
            var key=new Sbp2FreezeDeviceKey(new(1,2),3,4,5).ToString();
            var record=store.Create("order",key);
            record=store.Advance(record.OrderId,key,record.Revision,DeliveryCheckpoint.MutationInFlight,"staging intent");
            var m=new Sbp2FreezeMapV2Manifest(new(1,2),3,8,new(6,7),4096,5,123);
            var devices=new DeviceLifecycleCoordinator(Path.Combine(root,"devices"));
            using(var lease=devices.Open("switch","order")){
                var journal=new FreezeMapV2CommitJournal(Path.Combine(root,"journal"),store);
                journal.RecordBeforeCommit(lease,record,m);
                Assert.Throws<IOException>(()=>journal.RecordBeforeCommit(lease,record,m));
            }
            using var restored=devices.Open("switch","order");
            var resumed=new FreezeMapV2CommitJournal(Path.Combine(root,"journal"),new(Path.Combine(root,"orders")));
            int calls=0;
            var unresolved=await resumed.ReconcileAsync(restored,(q,ct)=>{
                calls++;Assert.That(q.Operation,Is.EqualTo(Sbp2FreezeMapV2Operation.Status));
                var b=Sbp2FreezeMapV2CodecTests.CommittedAck(m);
                BinaryPrimitives.WriteUInt32LittleEndian(b,4);b.AsSpan(4,4).Clear();b.AsSpan(72,16).Clear();
                return Task.FromResult(b);
            });
            Assert.That(unresolved,Is.EqualTo(record));
            var confirmed=await resumed.ReconcileAsync(restored,(q,ct)=>{
                calls++;Assert.That(q.Operation,Is.EqualTo(Sbp2FreezeMapV2Operation.Status));Assert.That(q.Manifest,Is.EqualTo(m));
                return Task.FromResult(Sbp2FreezeMapV2CodecTests.CommittedAck(m));
            });
            Assert.That(calls,Is.EqualTo(2));Assert.That(confirmed.Checkpoint,Is.EqualTo(DeliveryCheckpoint.MutationConfirmed));
            Assert.That(store.Load("order"),Is.EqualTo(confirmed));
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
