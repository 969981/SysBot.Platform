using NUnit.Framework;
using SysBot.ACNH.Adapter;
using SysBot.Base.Protocol;
namespace SysBot.Platform.Tests;
[TestFixture]
public sealed class NativeHidSequenceTests
{
    [Test] public void PreservesContinuous400And600MsWithoutNeutralGap(){
        var motion=new Sbp2ControllerState(Sbp2Buttons.None,20000,20000);
        var steps=NativeHidSequence.Compile(new(400,motion),new(600,default));
        Assert.That(steps.Select(x=>x.DurationMs),Is.EqualTo(new[]{250,150,250,250,100}));
        Assert.That(steps.Take(2).All(x=>x.State==motion),Is.True);
        Assert.That(steps.Skip(2).All(x=>x.State==default),Is.True);
        Assert.That(Sbp2HidCodec.ValidateSequence(Sbp2HidCodec.EncodeSequence(steps)),Is.True);
        Assert.Throws<ArgumentException>(()=>NativeHidSequence.Compile(new Sbp2ControllerStep(1500,motion)));
    }
}
