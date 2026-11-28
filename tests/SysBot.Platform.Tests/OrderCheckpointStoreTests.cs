using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class OrderCheckpointStoreTests
{
    private string directory=null!;
    [SetUp] public void SetUp()=>directory=Path.Combine(Path.GetTempPath(),"acnh-checkpoint-"+Guid.NewGuid().ToString("N"));
    [TearDown] public void TearDown(){if(Directory.Exists(directory))Directory.Delete(directory,true);}
    [Test]
    public void IntentSurvivesReopenAndStaleRevisionCannotAdvance()
    {
        var s=new OrderCheckpointStore(directory);var initial=s.Create("../order-42","device-epoch-1");
        var intent=s.Advance(initial.OrderId,initial.DeviceIdentity,initial.Revision,DeliveryCheckpoint.MutationInFlight,"Before external mutation");
        var reopened=new OrderCheckpointStore(directory);
        Assert.That(reopened.Load(initial.OrderId),Is.EqualTo(intent));
        Assert.Throws<InvalidOperationException>(()=>reopened.Create(initial.OrderId,initial.DeviceIdentity));
        Assert.Throws<InvalidOperationException>(()=>reopened.Advance(initial.OrderId,initial.DeviceIdentity,0,DeliveryCheckpoint.MutationConfirmed,"stale"));
        Assert.Throws<InvalidOperationException>(()=>reopened.Advance(initial.OrderId,"other-epoch",intent.Revision,DeliveryCheckpoint.MutationConfirmed,"wrong identity"));
        Assert.That(Directory.GetFiles(directory,"*.json"),Has.Length.EqualTo(1));
        Assert.That(Directory.GetFiles(directory,"*.tmp"),Is.Empty);
    }
    [Test]
    public void CannotSkipRewindOrReopenCommittedOrder()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device");
        Assert.Throws<InvalidOperationException>(()=>s.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.DeliveryCommitted,"skip"));
        foreach(var next in new[]{DeliveryCheckpoint.MutationInFlight,DeliveryCheckpoint.MutationConfirmed,DeliveryCheckpoint.DeliveryInProgress,DeliveryCheckpoint.DeliveryCommitted})
            r=s.Advance(r.OrderId,r.DeviceIdentity,r.Revision,next,"verified checkpoint");
        Assert.That(r.Revision,Is.EqualTo(4));
        Assert.Throws<InvalidOperationException>(()=>s.Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.BeforeMutation,"rewind"));
        Assert.Throws<InvalidOperationException>(()=>s.CountRecovery(r.OrderId,r.DeviceIdentity,r.Revision,3,"retry"));
        Assert.That(new OrderCheckpointStore(directory).Load("order")!.Checkpoint,Is.EqualTo(DeliveryCheckpoint.DeliveryCommitted));
    }
    [Test]
    public void RecoveryBudgetPersistsAndIsBounded()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device");
        for(int i=0;i<3;i++)r=new OrderCheckpointStore(directory).CountRecovery(r.OrderId,r.DeviceIdentity,r.Revision,3,"observed unavailable");
        Assert.That(r.RecoveryAttempts,Is.EqualTo(3));
        Assert.Throws<InvalidOperationException>(()=>s.CountRecovery(r.OrderId,r.DeviceIdentity,r.Revision,3,"extra"));
    }
    [TestCase("{")]
    [TestCase("{\"Schema\":1,\"OrderId\":\"order\",\"DeviceIdentity\":\"device\",\"Revision\":0,\"RecoveryAttempts\":0,\"Freeze\":{\"State\":\"None\",\"Token\":null},\"Evidence\":\"Created\",\"UpdatedUtc\":\"2026-11-28T00:00:00Z\"}")]
    public void CorruptionOrMissingCheckpointFieldNeverCreatesFreshOrder(string data)
    {
        var s=new OrderCheckpointStore(directory);s.Create("order","device");
        File.WriteAllText(Directory.GetFiles(directory,"*.json").Single(),data);
        Assert.Catch(()=>s.Load("order"));
        Assert.Catch(()=>s.Create("order","device"));
    }
    [Test]
    public async Task CompetingRevisionsHaveOnlyOneWinner()
    {
        var s=new OrderCheckpointStore(directory);var r=s.Create("order","device");
        async Task<bool> Attempt(){
            await Task.Yield();
            try{new OrderCheckpointStore(directory).Advance(r.OrderId,r.DeviceIdentity,r.Revision,DeliveryCheckpoint.MutationInFlight,"intent");return true;}
            catch(InvalidOperationException){return false;}catch(IOException){return false;}
        }
        var results=await Task.WhenAll(Task.Run(Attempt),Task.Run(Attempt));
        Assert.That(results.Count(x=>x),Is.EqualTo(1));
        Assert.That(s.Load("order")!.Revision,Is.EqualTo(1));
    }
}
