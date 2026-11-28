using NUnit.Framework;
using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class NativeFreezeMapPlanTests
{
    [Test] public void RejectsOriginalFullFieldBeforeIo(){
        Assert.Throws<ArgumentException>(()=>NativeFreezeMapPlan.Create(0,new byte[43008*8]));
        Assert.Throws<ArgumentException>(()=>NativeFreezeMapPlan.Create(0,new byte[256],1));
        Assert.Throws<ArgumentException>(()=>NativeFreezeMapPlan.Create(ulong.MaxValue,new byte[2]));
    }
    [Test] public void HandlesFinalPartialChunkAndExactSnapshot(){
        var data=new byte[]{1,2,3,4,5};var plan=NativeFreezeMapPlan.Create(100,data,3);
        data[0]=99;
        Assert.That(plan.Count,Is.EqualTo(2));Assert.That(plan.Bytes,Is.EqualTo(5));
        var ack=new Sbp2FreezeMapAck(Sbp2FreezeMapResult.Observed,Sbp2FreezeEvidence.Active,new(1,2),3,4,2,5);
        var snapshot=new Sbp2FreezeSnapshot(ack,new[]{new Sbp2FreezeSnapshotItem(103,new byte[]{4,5}),new Sbp2FreezeSnapshotItem(100,new byte[]{1,2,3})});
        Assert.That(plan.Matches(snapshot,2),Is.True);
        Assert.That(plan.Matches(snapshot,1),Is.False);
        snapshot.Items[1].Data[0]=99;Assert.That(plan.Matches(snapshot,2),Is.False);
    }
    [Test] public void AcceptsExactBudget(){
        var plan=NativeFreezeMapPlan.Create(0,new byte[65536]);
        Assert.That(plan.Count,Is.EqualTo(16));
        Assert.That(plan.Bytes,Is.EqualTo(65536));
    }
}
