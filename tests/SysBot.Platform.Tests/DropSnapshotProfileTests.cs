using NUnit.Framework;
using SysBot.ACNH.Adapter;

namespace SysBot.Platform.Tests;

[TestFixture]
public sealed class DropSnapshotProfileTests
{
    private static string Build=>new string('A',64);
    [Test] public void ValidExplicitSeparateRegions(){
        Assert.DoesNotThrow(()=>new DropSnapshotProfile(Build,0x1000,344064,0x90000).Validate(0xA0000,0xA0010));
    }
    [TestCase(0x1000u,7,0x90000u)]
    [TestCase(0x1000u,32,0x1008u)]
    [TestCase(0xfffffff8u,16,0x90000u)]
    [TestCase(0x1000u,1048584,0x200000u)]
    [TestCase(0xA0000u,8,0x90000u)]
    public void RejectsInvalidOrOverlappingRegion(uint field,int bytes,uint inventory){
        Assert.Throws<ArgumentException>(()=>new DropSnapshotProfile(Build,field,bytes,inventory).Validate(0xA0000,0xA0010));
    }
}
