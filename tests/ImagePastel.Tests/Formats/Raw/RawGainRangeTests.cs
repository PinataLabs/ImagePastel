// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

[Trait("Format", "Cr2")]
public class RawGainRangeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Each multiplier is a positive finite number, but the ratio of the highest to the lowest is above 100. For the
    // last four it is not finite.
    public static TheoryData<float, float, float> MultipliersTooFarApart => new()
    {
        { 1, 1, 100.0001F },
        { 1, 1, 101 },
        { 101, 1, 1 },
        { 100, 101, 1 },
        { 1e-30F, 1, 1 },
        { 1e-30F, 1, 1e30F },
        { 1e-45F, 1, 1 },
        { 1, 1e-45F, 1 },
        { float.MaxValue, 1, 0.5F },
    };

    [Theory]
    [MemberData(nameof(MultipliersTooFarApart))]
    public void Develop_CustomMultipliersTooFarApart_ThrowsArgumentException(float r, float g, float b)
    {
        var multipliers = new RawWhiteBalanceMultipliers(r, g, b);

        Assert.Throws<ArgumentException>(() => DevelopMosaic(null, Custom(multipliers)));
        Assert.Throws<ArgumentException>(() => DevelopPlanes(null, Custom(multipliers)));
    }

    [Theory]
    [MemberData(nameof(MultipliersTooFarApart))]
    public void Develop_AsShotMultipliersTooFarApart_ThrowsInvalidImageContentException(float r, float g, float b)
    {
        var multipliers = new RawWhiteBalanceMultipliers(r, g, b);

        Assert.Throws<InvalidImageContentException>(() => DevelopMosaic(multipliers, AsShot()));
        Assert.Throws<InvalidImageContentException>(() => DevelopPlanes(multipliers, AsShot()));
    }

    // The file is at fault whatever the exposure, because its multipliers fail at 0 EV too.
    [Theory]
    [InlineData(-16)]
    [InlineData(16)]
    public void Develop_AsShotMultipliersTooFarApart_BlamesTheFileAtAnyExposure(float ev)
    {
        RawDevelopmentOptions options = AsShot();
        options.ExposureEv = ev;

        Assert.Throws<InvalidImageContentException>(() => DevelopMosaic(new RawWhiteBalanceMultipliers(1e-45F, 1, 1), options));
    }

    [Fact]
    public void Develop_HighestExposureWithMultipliersTooFarApart_BlamesTheMultipliers()
    {
        var multipliers = new RawWhiteBalanceMultipliers(1, 1, 1e35F);
        RawDevelopmentOptions asShot = AsShot();
        asShot.ExposureEv = RawDevelopmentOptions.MaxExposureEv;
        RawDevelopmentOptions custom = Custom(multipliers);
        custom.ExposureEv = RawDevelopmentOptions.MaxExposureEv;

        Assert.Throws<InvalidImageContentException>(() => DevelopMosaic(multipliers, asShot));
        Assert.Contains("white balance multipliers", Assert.Throws<ArgumentException>(() => DevelopMosaic(null, custom)).Message);
    }

    [Theory]
    [InlineData(101)]
    [InlineData(1e30F)]
    public void Develop_MatrixWhoseDaylightMultipliersAreTooFarApart_ThrowsArgumentException(float ratio)
    {
        RawColorMatrix matrix = MatrixWithDaylightRatio(ratio);
        RawDevelopmentOptions daylight = AsShot();
        daylight.WhiteBalance = RawWhiteBalance.Daylight;

        foreach (RawDevelopmentOptions options in new[] { daylight, AsShot() })
        {
            Assert.Equal("parameters", Assert.Throws<ArgumentException>(() => DevelopMosaic(null, options, matrix)).ParamName);
            Assert.Equal("parameters", Assert.Throws<ArgumentException>(() => DevelopPlanes(null, options, matrix)).ParamName);
        }
    }

    [Fact]
    public void Develop_MatrixWhoseDaylightMultipliersAreWithinTheLimit_Develops()
    {
        (float r, float g, float b) = DevelopMosaic(null, AsShot(), MatrixWithDaylightRatio(99));

        AssertWithinOneStep(0.5F, r);
        AssertWithinOneStep(0.5F, g);
        Assert.Equal(1, b);
    }

    // The multipliers are rounded to float, so the ratio of the last two is just above 100.
    [Theory]
    [InlineData(1, 1, 100)]
    [InlineData(0.029F, 0.029F, 2.9F)]
    [InlineData(2.9F, 0.029F, 0.029F)]
    public void Develop_RatioOfExactlyTheLimit_IsAllowed(float r, float g, float b)
    {
        var multipliers = new RawWhiteBalanceMultipliers(r, g, b);

        DevelopMosaic(null, Custom(multipliers));
        DevelopMosaic(multipliers, AsShot());
        DevelopPlanes(null, Custom(multipliers));
        DevelopPlanes(multipliers, AsShot());
    }

    [Theory]
    [InlineData(1, 1, 100)]
    [InlineData(1, 100, 1)]
    [InlineData(100, 1, 1)]
    [InlineData(1, 100, 100)]
    [InlineData(100, 1, 100)]
    [InlineData(100, 100, 1)]
    public void Develop_FlatMosaicAtTheLimit_LowestChannelIsWithinOne16BitStep(float r, float g, float b)
    {
        foreach (RawDemosaicQuality quality in new[] { RawDemosaicQuality.Quality, RawDemosaicQuality.Fast })
        {
            foreach (ushort level in new ushort[] { 100, 1234, 5000, 9999 })
            {
                RawDevelopmentOptions options = Custom(new RawWhiteBalanceMultipliers(r, g, b));
                options.Demosaic = quality;
                using RawMosaic mosaic = RawTestMosaic.Flat(64, 64, CfaPattern.Rggb, level, level, level);
                using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), options, Configuration.Default, Token);

                float expected = level / (float)RawTestMosaic.White;
                for (int y = 0; y < image.Height; y++)
                {
                    for (int x = 0; x < image.Width; x++)
                    {
                        (float red, float green, float blue) = RawTestMosaic.At(image, x, y);
                        AssertWithinOneStep(r == 1 ? expected : 1, red);
                        AssertWithinOneStep(g == 1 ? expected : 1, green);
                        AssertWithinOneStep(b == 1 ? expected : 1, blue);
                    }
                }
            }
        }
    }

    // The gains go from 2^-16 to 100 * 2^16.
    [Theory]
    [InlineData(-RawDevelopmentOptions.MaxExposureEv, 0.5F / 65536, 1F / 65536)]
    [InlineData(RawDevelopmentOptions.MaxExposureEv, 1, 1)]
    public void Develop_RatioAndExposureAtTheirLimits_Develops(float ev, float expected, float expectedHighest)
    {
        RawDevelopmentOptions options = Custom(new RawWhiteBalanceMultipliers(1, 1, 100));
        options.ExposureEv = ev;

        (float r, float g, float b) = DevelopMosaic(null, options);

        Assert.Equal(expected, r, expected * 1e-4F);
        Assert.Equal(expected, g, expected * 1e-4F);
        Assert.Equal(expectedHighest, b);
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

    private static RawDevelopmentOptions AsShot() => new() { OutputColorSpace = RawOutputColorSpace.CameraRgb };

    private static RawDevelopmentOptions Custom(RawWhiteBalanceMultipliers multipliers)
        => new() { OutputColorSpace = RawOutputColorSpace.CameraRgb, WhiteBalance = RawWhiteBalance.Custom, CustomWhiteBalance = new Vector3(multipliers.Red, multipliers.Green, multipliers.Blue) };

    private static void AssertWithinOneStep(float expected, float actual)
        => Assert.True(Math.Abs(expected - actual) * 65535 <= 1, $"{actual} is not within 1/65535 of {expected}.");

    // Blue reads the given number of times less than green in D65 light.
    private static RawColorMatrix MatrixWithDaylightRatio(float ratio)
    {
        double[] white = RawColorMath.WhiteXyz(0.3127, 0.3290);
        return new RawColorMatrix((float)white[0], 0, 0, 0, (float)white[1], 0, 0, 0, (float)(white[2] * ratio));
    }

    private static (float R, float G, float B) DevelopMosaic(RawWhiteBalanceMultipliers? asShot, RawDevelopmentOptions options, RawColorMatrix? matrix = null)
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(4, 4, CfaPattern.Rggb, 5000, 5000, 5000);
        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(matrix, asShot), options, Configuration.Default, Token);
        return RawTestMosaic.At(image, 1, 1);
    }

    private static void DevelopPlanes(RawWhiteBalanceMultipliers? asShot, RawDevelopmentOptions options, RawColorMatrix? matrix = null)
    {
        using RawRgbPlanes planes = RawRgbPlanes.Allocate(Configuration.Default.MemoryAllocator, 4, 4);
        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(planes, RawTestMosaic.Parameters(matrix, asShot), options, Configuration.Default, Token);
    }
}
