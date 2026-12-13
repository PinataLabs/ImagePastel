// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

[Trait("Format", "Cr2")]
public class RawWhiteLevelTests
{
    private const int Max = 4095;

    private const int Size = 32;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static CfaBlackLevel Black100 => new(100, 100, 100, 100);

    [Fact]
    public void Detect_ClippedHighlightBelowTheTop_IsTheSaturationOfTheLowestChannel()
    {
        // Red clips at 3500, green at 3800, blue at 3600: the lowest is where all channels can be clipped together.
        using RawMosaic mosaic = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 3500, 3800, 3600, Black100, Max);

        Assert.Equal(3500, Detect(mosaic));
    }

    [Theory]
    [InlineData("Rggb")]
    [InlineData("Bggr")]
    [InlineData("Grbg")]
    [InlineData("Gbrg")]
    public void Detect_ClippedPhotositesAmongScene_FindsTheSpikeAtEveryPhase(string patternName)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);

        // A ramp of distinct scene values, with the brightest quarter of the columns clipped at 3700.
        using RawMosaic mosaic = RawTestMosaic.Create(
            Size,
            Size,
            pattern,
            (y, x) => x >= Size - 8 ? (ushort)3700 : (ushort)(200 + (((y * Size) + x) * 3)),
            black: Black100,
            white: Max);

        Assert.Equal(3700, Detect(mosaic));
    }

    [Fact]
    public void Detect_NoSpike_IsTheBitDepthLimit()
    {
        using RawMosaic mosaic = RawTestMosaic.Create(Size, Size, CfaPattern.Rggb, (y, x) => (ushort)(200 + (((y * Size) + x) * 3)), black: Black100, white: Max);

        Assert.Equal(Max, Detect(mosaic));
    }

    [Fact]
    public void Detect_SmoothFallingTail_IsNotASpike()
    {
        // Ten photosites at each of the top values: enough photosites, but the values below hold as many.
        using RawMosaic mosaic = RawTestMosaic.Create(
            Size,
            Size,
            CfaPattern.Rggb,
            (y, x) => (ushort)(3980 + ((((y / 2) * (Size / 2)) + (x / 2)) % 20)),
            black: Black100,
            white: Max);

        Assert.Equal(Max, Detect(mosaic));
    }

    [Fact]
    public void Detect_FewIsolatedPhotositesAtTheTop_IsNotASpike()
    {
        using RawMosaic mosaic = RawTestMosaic.Create(Size, Size, CfaPattern.Rggb, (y, x) => y == 0 && x < 8 ? (ushort)3900 : (ushort)1000, black: Black100, white: Max);

        Assert.Equal(Max, Detect(mosaic));
    }

    [Fact]
    public void Detect_DarkFrame_IsNotASaturation()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 105, 105, 105, Black100, Max);

        Assert.Equal(Max, Detect(mosaic));
    }

    [Fact]
    public void Detect_DarkFrameWithNoHeadroomAboveBlack_IsNotASaturation()
    {
        // The black level is 4000 of 4095, so the whole top quarter above it holds 24 values: 4072 and up.
        var black = new CfaBlackLevel(4000, 4000, 4000, 4000);
        using RawMosaic dark = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 4005, 4005, 4005, black, Max);
        using RawMosaic noHeadroom = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 4095, 4095, 4095, new CfaBlackLevel(4095, 4095, 4095, 4095), Max);

        Assert.Equal(Max, Detect(dark));
        Assert.Equal(Max, Detect(noHeadroom));
    }

    [Fact]
    public void Detect_SpikeBelowTheTopQuarter_IsRejected()
    {
        // The top quarter above black 100 starts at 3096.
        using RawMosaic belowTheQuarter = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 3000, 3000, 3000, Black100, Max);
        using RawMosaic atTheQuarter = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 3097, 3097, 3097, Black100, Max);

        Assert.Equal(Max, Detect(belowTheQuarter));
        Assert.Equal(3097, Detect(atTheQuarter));
    }

    [Fact]
    public void Detect_SpikeNotWellAboveAHighBlackLevel_IsRejected()
    {
        // With black 3000 the top quarter starts at 3822, so a spike at 3800 is within 800 counts of black.
        var black = new CfaBlackLevel(3000, 3000, 3000, 3000);
        using RawMosaic mosaic = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 3800, 3800, 3800, black, Max);

        Assert.Equal(Max, Detect(mosaic));
    }

    [Fact]
    public void Detect_MaskedBorderAtTheTop_IsIgnored()
    {
        // The border holds the same value in every photosite, as a sensor's masked area can.
        using RawMosaic mosaic = RawTestMosaic.Create(Size, Size, CfaPattern.Rggb, (y, x) => (ushort)(200 + (((y * Size) + x) * 3)), margin: 4, masked: 3500, black: Black100, white: Max);

        Assert.Equal(Max, Detect(mosaic));
    }

    [Fact]
    public void Detect_ChannelsThatDoNotClip_AreLeftOutOfTheMinimum()
    {
        // Red does not clip and holds a ramp; only green and blue do.
        using RawMosaic mosaic = RawTestMosaic.Create(
            Size,
            Size,
            CfaPattern.Rggb,
            (y, x) => CfaPattern.Rggb.ColorAt(y, x) switch
            {
                CfaColor.Red => (ushort)(200 + (((y * Size) + x) * 3)),
                CfaColor.Green => 3900,
                _ => 3800,
            },
            black: Black100,
            white: Max);

        Assert.Equal(3800, Detect(mosaic));
    }

    [Theory]
    [InlineData(float.NegativeInfinity)]
    [InlineData(float.MinValue)]
    [InlineData(-1e10f)]
    [InlineData(-3e9f)]
    public void Detect_BlackLevelFarBelowZero_FindsTheSpike(float blackLevel)
    {
        // The top quarter above such a black level starts below zero, so every value can be a saturation.
        var black = new CfaBlackLevel(blackLevel, blackLevel, blackLevel, blackLevel);
        using RawMosaic mosaic = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 3500, 3800, 3600, black, Max);

        Assert.Equal(3500, Detect(mosaic));
    }

    [Fact]
    public void Detect_CancelledToken_ThrowsOperationCanceledException()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(Size, Size, CfaPattern.Rggb, 3500, 3500, 3500, Black100, Max);
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(() => RawWhiteLevel.Detect(mosaic.Samples, mosaic.ActiveArea, mosaic.BlackLevel, Max, Configuration.Default.MemoryAllocator, source.Token));
    }

    private static int Detect(RawMosaic mosaic)
        => RawWhiteLevel.Detect(mosaic.Samples, mosaic.ActiveArea, mosaic.BlackLevel, Max, Configuration.Default.MemoryAllocator, Token);
}
