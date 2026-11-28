using NUnit.Framework;
using SysBot.ACNH.Adapter;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class DeviceLifecycleCoordinatorTests
{
    private string root=null!;
    [SetUp] public void Setup()=>root=Path.Combine(Path.GetTempPath(),"acnh-device-"+Guid.NewGuid().ToString("N"));
    [TearDown] public void Cleanup(){if(Directory.Exists(root))Directory.Delete(root,true);}
    [Test] public void SameSlotExclusiveAcrossCoordinatorsAndReservationSurvivesDispose(){
        var a=new DeviceLifecycleCoordinator(root);var b=new DeviceLifecycleCoordinator(root);
        using(var lease=a.Open("switch-1","order-a")){
            Assert.Throws<IOException>(()=>b.Open("switch-1","order-a"));
            using var other=b.Open("switch-2","order-b");
            Assert.Throws<InvalidOperationException>(()=>lease.RequireOrder("order-b"));
        }
        Assert.Throws<InvalidOperationException>(()=>b.Open("switch-1","order-b"));
        using var resumed=b.Open("switch-1","order-a");resumed.RequireOrder("order-a");
    }
    [Test] public void OnlyCommittedCleanCheckpointCanClearReservation(){
        var a=new DeviceLifecycleCoordinator(root);
        var store=new OrderCheckpointStore(Path.Combine(root,"orders"));
        var r=store.Create("order-a","identity");
        using(var lease=a.Open("switch-1","order-a")){
            Assert.Throws<InvalidOperationException>(()=>lease.Complete(store));
            foreach(var next in new[]{DeliveryCheckpoint.MutationInFlight,DeliveryCheckpoint.MutationConfirmed,DeliveryCheckpoint.DeliveryInProgress,DeliveryCheckpoint.DeliveryCommitted})
                r=store.Advance(r.OrderId,r.DeviceIdentity,r.Revision,next,"verified");
            lease.Complete(store);
            Assert.Throws<InvalidOperationException>(()=>lease.RequireOrder("order-a"));
        }
        using var nextLease=a.Open("switch-1","order-b");
    }
    [Test] public void CorruptReservationCannotBeOverwritten(){
        var a=new DeviceLifecycleCoordinator(root);
        using(a.Open("switch-1","order-a")){}
        File.WriteAllText(Directory.GetFiles(root,"*.reservation").Single(),"{");
        Assert.Throws<System.Text.Json.JsonException>(()=>a.Open("switch-1","order-a"));
        Assert.Throws<System.Text.Json.JsonException>(()=>a.Open("switch-1","order-b"));
    }
    [Test] public void UnresolvedLegacyIntentBlocksNativeReservation(){
        var a=new DeviceLifecycleCoordinator(root);
        Directory.CreateDirectory(root);
        string key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("switch-1")));
        File.WriteAllText(Path.Combine(root,key+".legacy-intent"),"order-a");
        Assert.Throws<InvalidOperationException>(()=>a.Open("switch-1","order-a"));
        Assert.That(Directory.GetFiles(root,"*.reservation"),Is.Empty);
    }
}
