using System;
using System.IO;
using NUnit.Framework;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SysBot.Base;

namespace SysBot.Platform.Tests;

public class LegacyScreenshotTests
{
    private static byte[] Fixture()
    {
        using var img = new Image<Rgba32>(3, 2);
        img[1, 0] = new Rgba32(10, 20, 30, 10);
        img[2, 0] = new Rgba32(13, 23, 33, 100);
        using var stream = new MemoryStream();
        img.SaveAsPng(stream);
        return stream.ToArray();
    }

    [Test]
    public void RgbMeanToleranceAndDistanceMatchObservedLegacySemantics()
    {
        using var screen = new SwitchScreenshot(Fixture());
        var compare = new RegionScreenshotComparer(1, 0, 2, 1, new Rgba32(13, 21, 29, 1), 2);
        Assert.That(compare.GetColorOfRect(screen), Is.EqualTo(new Rgba32(11, 21, 31, 255)));
        Assert.That(compare.Compare(screen), Is.True);
        Assert.That(compare.CompareRange(screen), Is.EqualTo(4));
        compare.DeadZone = 1;
        Assert.That(compare.Compare(screen), Is.False);
        Assert.That(new RegionScreenshotComparer(1, 0, 1, 1, new Rgba32(10, 20, 30)).DeadZone, Is.EqualTo(15));
        Assert.That(new MultiRangeCompare<RegionScreenshotComparer>(new[] { compare }).Compare(screen), Is.False);
        Assert.That(new MultiRangeCompare<RegionScreenshotComparer>(Array.Empty<RegionScreenshotComparer>()).Compare(screen), Is.True);
    }

    [Test]
    public void InvalidRegionAndFrameFailExplicitly()
    {
        using var screen = new SwitchScreenshot(Fixture());
        var invalid = new RegionScreenshotComparer(2, 0, 2, 1, default);
        Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Compare(screen));
        Assert.Throws<ArgumentException>(() => new SwitchScreenshot(Array.Empty<byte>()));
    }
}
