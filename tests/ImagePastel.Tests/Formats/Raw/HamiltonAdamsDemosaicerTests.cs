// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

// The theory data are strings because the types are internal and the test methods are public.
[Trait("Format", "Cr2")]
public class HamiltonAdamsDemosaicerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const float Tolerance = 1e-5F;

    private static readonly RawDevelopmentOptions CameraRgb = new()
    {
        ColorSpace = RawOutputColorSpace.CameraRgb,
        WhiteBalance = RawWhiteBalance.Custom,
        CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1),
        HighlightMode = RawHighlightMode.Preserve,
        DemosaicQuality = RawDemosaicQuality.Fast,
    };

    // A 2x2 mosaic is all edge: every neighbour a filter asks for beyond it is a reflection. With R 0.2, the
    // two greens 0.5 and 0.3 and B 0.6, the reflected readings give these planes by hand from the patent's equations.
    // Bggr and Gbrg are Rggb and Grbg with the colours swapped, and Grbg is Rggb flipped left to right.
    [Theory]
    [InlineData("Rggb", "0.2 0.5 0.3 0.6", "0.2 0.3 0.1 0.2", "0.4 0.5 0.3 0.4", "0.6 0.7 0.5 0.6")]
    [InlineData("Bggr", "0.2 0.5 0.3 0.6", "0.6 0.7 0.5 0.6", "0.4 0.5 0.3 0.4", "0.2 0.3 0.1 0.2")]
    [InlineData("Grbg", "0.5 0.2 0.6 0.3", "0.3 0.2 0.2 0.1", "0.5 0.4 0.4 0.3", "0.7 0.6 0.6 0.5")]
    [InlineData("Gbrg", "0.5 0.2 0.6 0.3", "0.7 0.6 0.6 0.5", "0.5 0.4 0.4 0.3", "0.3 0.2 0.2 0.1")]
    public void Demosaic_TwoByTwoMosaic_MirrorsEveryNeighbourInsideTheActiveArea(string patternName, string sites, string red, string green, string blue)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        float[] counts = Parse(sites);
        using RawMosaic mosaic = RawTestMosaic.Create(2, 2, pattern, (y, x) => (ushort)Math.Round(counts[(y * 2) + x] * RawTestMosaic.White));

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), CameraRgb, Configuration.Default, Token);

        AssertPlane(image, 0, Parse(red));
        AssertPlane(image, 1, Parse(green));
        AssertPlane(image, 2, Parse(blue));
    }

    [Theory]
    [InlineData("Rggb", 2)]
    [InlineData("Bggr", 3)]
    [InlineData("Grbg", 4)]
    [InlineData("Gbrg", 5)]
    public void Demosaic_NeverReadsMaskedPhotosites(string patternName, int margin)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        ushort Sample(int y, int x) => (ushort)(1000 + (((y * 7) + (x * 13) + (y * x)) % 5000));

        using RawMosaic bare = RawTestMosaic.Create(9, 7, pattern, Sample);
        using RawMosaic masked = RawTestMosaic.Create(9, 7, pattern, Sample, margin: margin, masked: ushort.MaxValue);

        using Image<RgbaVector> expected = RawDeveloper.Develop<RgbaVector>(bare, RawTestMosaic.Parameters(), CameraRgb, Configuration.Default, Token);
        using Image<RgbaVector> actual = RawDeveloper.Develop<RgbaVector>(masked, RawTestMosaic.Parameters(), CameraRgb, Configuration.Default, Token);

        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                Assert.Equal(expected[x, y], actual[x, y]);
            }
        }
    }

    // A neutral step edge that is constant along the other axis is the case the direction test exists for: it
    // is rebuilt exactly, where bilinear interpolation would blur the step.
    [Theory]
    [InlineData("Rggb", false)]
    [InlineData("Bggr", false)]
    [InlineData("Grbg", false)]
    [InlineData("Gbrg", false)]
    [InlineData("Rggb", true)]
    [InlineData("Bggr", true)]
    [InlineData("Grbg", true)]
    [InlineData("Gbrg", true)]
    public void Demosaic_NeutralStepEdge_IsRebuiltExactly(string patternName, bool horizontalEdge)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        ushort Level(int position) => (ushort)(position < 5 ? 2000 : 8000);
        using RawMosaic mosaic = RawTestMosaic.Create(11, 10, pattern, (y, x) => Level(horizontalEdge ? y : x));

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), CameraRgb, Configuration.Default, Token);

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                float expected = Level(horizontalEdge ? y : x) / (float)RawTestMosaic.White;
                (float r, float g, float b) = RawTestMosaic.At(image, x, y);
                Assert.Equal(expected, r, Tolerance);
                Assert.Equal(expected, g, Tolerance);
                Assert.Equal(expected, b, Tolerance);
            }
        }
    }

    [Theory]
    [InlineData("Rggb")]
    [InlineData("Bggr")]
    [InlineData("Grbg")]
    [InlineData("Gbrg")]
    public void Demosaic_FlatColour_StaysFlatAtEveryPixel(string patternName)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        using RawMosaic mosaic = RawTestMosaic.Flat(7, 5, pattern, 2000, 4000, 6000);

        using Image<RgbaVector> image = RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), CameraRgb, Configuration.Default, Token);

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                (float r, float g, float b) = RawTestMosaic.At(image, x, y);
                Assert.Equal(0.2F, r, Tolerance);
                Assert.Equal(0.4F, g, Tolerance);
                Assert.Equal(0.6F, b, Tolerance);
            }
        }
    }

    [Fact]
    public void Demosaic_CancelledToken_ThrowsOperationCanceledException()
    {
        using RawMosaic mosaic = RawTestMosaic.Flat(64, 64, CfaPattern.Rggb, 2000, 4000, 6000);
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), CameraRgb, Configuration.Default, source.Token));
    }

    private static float[] Parse(string values) => Array.ConvertAll(values.Split(' '), v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture));

    private static void AssertPlane(Image<RgbaVector> image, int channel, float[] expected)
    {
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                (float r, float g, float b) = RawTestMosaic.At(image, x, y);
                float actual = channel == 0 ? r : channel == 1 ? g : b;
                Assert.True(Math.Abs(expected[(y * 2) + x] - actual) <= 1e-5F, $"Channel {channel} at ({x},{y}): expected {expected[(y * 2) + x]}, got {actual}.");
            }
        }
    }
}
