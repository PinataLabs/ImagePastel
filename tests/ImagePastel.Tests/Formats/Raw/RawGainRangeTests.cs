// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

[Trait("Format", "Cr2")]
public class RawGainRangeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Each multiplier is a positive finite number, but the ratio of the highest to the lowest is not finite.
    public static TheoryData<float, float, float> OverflowingMultipliers => new()
    {
        { 1e-30F, 1, 1e30F },
        { 1e-45F, 1, 1 },
        { 1, 1e-45F, 1 },
        { float.MaxValue, 1, 0.5F },
    };

    [Theory]
    [MemberData(nameof(OverflowingMultipliers))]
    public void Develop_CustomMultipliersWhoseRatioOverflows_ThrowsArgumentException(float r, float g, float b)
    {
        var multipliers = new RawWhiteBalanceMultipliers(r, g, b);

        Assert.Throws<ArgumentException>(() => DevelopMosaic(null, Custom(multipliers)));
        Assert.Throws<ArgumentException>(() => DevelopPlanes(null, Custom(multipliers)));
    }

    [Theory]
    [MemberData(nameof(OverflowingMultipliers))]
    public void Develop_AsShotMultipliersWhoseRatioOverflows_ThrowsInvalidImageContentException(float r, float g, float b)
    {
        var multipliers = new RawWhiteBalanceMultipliers(r, g, b);

        Assert.Throws<InvalidImageContentException>(() => DevelopMosaic(multipliers, AsShot()));
        Assert.Throws<InvalidImageContentException>(() => DevelopPlanes(multipliers, AsShot()));
    }

    // The file is at fault whatever the exposure, because its multipliers fail at 0 EV too.
    [Theory]
    [InlineData(-16)]
    [InlineData(16)]
    public void Develop_AsShotMultipliersWhoseRatioOverflows_BlamesTheFileAtAnyExposure(float ev)
    {
        RawDevelopmentOptions options = AsShot();
        options.ExposureEv = ev;

        Assert.Throws<InvalidImageContentException>(() => DevelopMosaic(new RawWhiteBalanceMultipliers(1e-45F, 1, 1), options));
    }

    [Fact]
    public void Develop_ExposureThatOverflowsUsableMultipliers_ThrowsArgumentException()
    {
        var multipliers = new RawWhiteBalanceMultipliers(1, 1, 1e35F);
        RawDevelopmentOptions asShot = AsShot();
        asShot.ExposureEv = 16;
        RawDevelopmentOptions custom = Custom(multipliers);
        custom.ExposureEv = 16;

        Assert.Throws<ArgumentException>(() => DevelopMosaic(multipliers, asShot));
        Assert.Throws<ArgumentException>(() => DevelopMosaic(null, custom));
    }

    [Fact]
    public void Develop_AsShotMultipliersThatAreNotUsed_AreIgnored()
    {
        (float r, float g, float b) = DevelopMosaic(new RawWhiteBalanceMultipliers(1e-45F, 1, 1), Custom(new RawWhiteBalanceMultipliers(1, 1, 1)));

        Assert.Equal((0.5F, 0.5F, 0.5F), (r, g, b));
    }

    // Only the ratios matter, so tiny and huge multipliers that agree are as good as (1, 1, 1).
    [Theory]
    [InlineData(1e-45F)]
    [InlineData(1e-30F)]
    [InlineData(float.MaxValue)]
    public void Develop_ExtremeMultipliersThatAreEqual_DevelopAsNeutral(float multiplier)
    {
        var multipliers = new RawWhiteBalanceMultipliers(multiplier, multiplier, multiplier);

        Assert.Equal((0.5F, 0.5F, 0.5F), DevelopMosaic(null, Custom(multipliers)));
        Assert.Equal((0.5F, 0.5F, 0.5F), DevelopMosaic(multipliers, AsShot()));
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(-1000)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ExposureEv_ThatOverflows_ThrowsArgumentException(float ev)
        => Assert.ThrowsAny<ArgumentException>(() => new RawDevelopmentOptions { ExposureEv = ev });

    private static RawDevelopmentOptions AsShot() => new() { ColorSpace = RawOutputColorSpace.CameraRgb };

    private static RawDevelopmentOptions Custom(RawWhiteBalanceMultipliers multipliers)
        => new() { ColorSpace = RawOutputColorSpace.CameraRgb, WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = multipliers };

    private static (float R, float G, float B) DevelopMosaic(RawWhiteBalanceMultipliers? asShot, RawDevelopmentOptions options)
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 5000, 5000, 5000);
        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(asShot: asShot), options, Configuration.Default, Token);
        return RawTestMosaic.At(image, 1, 1);
    }

    private static void DevelopPlanes(RawWhiteBalanceMultipliers? asShot, RawDevelopmentOptions options)
    {
        using RawRgbPlanes planes = RawRgbPlanes.Allocate(Configuration.Default.MemoryAllocator, 4, 4);
        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(planes, RawTestMosaic.Parameters(asShot: asShot), options, Configuration.Default, Token);
    }
}
