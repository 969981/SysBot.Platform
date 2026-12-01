using System.Buffers.Binary;
using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class DropSnapshotVerifierTests
{
    private static byte[] Inventory(){
        var bytes=new byte[368];BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(160,4),20);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(344,4),20);
        bytes.AsSpan(164,20).Fill(0xff);bytes.AsSpan(348,20).Fill(0xff);return bytes;
    }
    private static byte[] Baseline()=>new byte[32];
    private static byte[] Placement(){var b=Baseline();b[8]=42;b[16]=3;return b;}
    private static FieldSlotExpectation[] Plan()=>new[]{
        new FieldSlotExpectation(1,new byte[8],new byte[]{42,0,0,0,0,0,0,0}),
        new FieldSlotExpectation(2,new byte[8],new byte[]{3,0,0,0,0,0,0,0})};
    [Test] public void ExactPlacementAndInventoryRestorationAreSeparateEvidence(){
        var inv=Inventory();var p=Placement();
        var e=DropSnapshotVerifier.Assess(Baseline(),p,p,Plan(),inv,inv);
        Assert.That(e.Field,Is.EqualTo(FieldTransitionEvidence.ExactPlannedPlacement));Assert.That(e.InventoryRestored,Is.True);
    }
    [Test] public void ReturnToBaselineIsNotCollectionProof(){
        var inv=Inventory();
        var e=DropSnapshotVerifier.Assess(Baseline(),Placement(),Baseline(),Plan(),inv,inv);
        Assert.That(e.Field,Is.EqualTo(FieldTransitionEvidence.ReturnedToBaseline));
    }
    [Test] public void UnplannedChangeOrPartialRemovalIsUnknown(){
        var inv=Inventory();var p=Placement();var changed=(byte[])p.Clone();changed[0]=8;
        Assert.That(DropSnapshotVerifier.Assess(Baseline(),changed,changed,Plan(),inv,inv).Field,Is.EqualTo(FieldTransitionEvidence.Unknown));
        var partial=(byte[])p.Clone();partial[8]=0;
        Assert.That(DropSnapshotVerifier.Assess(Baseline(),p,partial,Plan(),inv,inv).Field,Is.EqualTo(FieldTransitionEvidence.Unknown));
    }
    [Test] public void DuplicatePlanOrWrongGeometryIsUnknown(){
        var inv=Inventory();var p=Placement();var plan=Plan();
        Assert.That(DropSnapshotVerifier.Assess(Baseline(),p,p,new[]{plan[0],plan[0]},inv,inv).Field,Is.EqualTo(FieldTransitionEvidence.Unknown));
        Assert.That(DropSnapshotVerifier.Assess(new byte[31],p,p,plan,inv,inv).Field,Is.EqualTo(FieldTransitionEvidence.Unknown));
    }
    [Test] public void InventoryMetadataMustAlsoBeRestored(){
        var a=Inventory();var b=(byte[])a.Clone();b[164]=1;
        Assert.That(DropSnapshotVerifier.InventoryRestored(a,b),Is.False);
        b[348]=1;Assert.That(DropSnapshotVerifier.InventoryRestored(b,b),Is.False);
        Assert.That(DropSnapshotVerifier.InventoryRestored(new byte[367],new byte[367]),Is.False);
    }
}
