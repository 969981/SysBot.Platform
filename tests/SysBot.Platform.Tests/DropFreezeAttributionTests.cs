using NUnit.Framework;
using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class DropFreezeAttributionTests
{
    [TestCase(Sbp2FreezeEvidence.Idle,Sbp2FreezeEvidence.Idle,DropFreezeAttribution.IdleAtSamples)]
    [TestCase(Sbp2FreezeEvidence.Idle,Sbp2FreezeEvidence.Active,DropFreezeAttribution.FreezeMayAffectField)]
    [TestCase(Sbp2FreezeEvidence.Active,Sbp2FreezeEvidence.Active,DropFreezeAttribution.FreezeMayAffectField)]
    [TestCase(Sbp2FreezeEvidence.Idle,Sbp2FreezeEvidence.Owned,DropFreezeAttribution.FreezeMayAffectField)]
    [TestCase(Sbp2FreezeEvidence.Idle,Sbp2FreezeEvidence.Other,DropFreezeAttribution.FreezeMayAffectField)]
    [TestCase(Sbp2FreezeEvidence.Idle,Sbp2FreezeEvidence.Unknown,DropFreezeAttribution.Unresolved)]
    public void SamplesNeverProveCollection(Sbp2FreezeEvidence a,Sbp2FreezeEvidence b,DropFreezeAttribution expected)
    {
        var state=DropFreezeAttributionPolicy.Assess(a,b);
        Assert.That(state,Is.EqualTo(expected));
        Assert.That(new DropAttributionEvidence(new(FieldTransitionEvidence.ReturnedToBaseline,true),state).CollectionProven,Is.False);
    }
}
