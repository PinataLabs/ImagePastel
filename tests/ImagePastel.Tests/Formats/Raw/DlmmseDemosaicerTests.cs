// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Raw;

// The theory data are strings because the types are internal and the test methods are public.
[Trait("Format", "Cr2")]
public class DlmmseDemosaicerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const float Tolerance = 1e-5F;

    private static readonly RawDevelopmentOptions CameraRgb = new()
    {
        ColorSpace = RawOutputColorSpace.CameraRgb,
        WhiteBalance = RawWhiteBalance.Custom,
        CustomWhiteBalance = new RawWhiteBalanceMultipliers(1, 1, 1),
        HighlightMode = RawHighlightMode.Preserve,
        DemosaicQuality = RawDemosaicQuality.Quality,
    };

    public static TheoryData<string> Phases => new() { "Rggb", "Bggr", "Grbg", "Gbrg" };

    [Fact]
    public void Options_DefaultToQuality()
        => Assert.Equal(RawDemosaicQuality.Quality, new RawDevelopmentOptions().DemosaicQuality);

    [Theory]
    [MemberData(nameof(Phases))]
    public void Demosaic_FlatColour_StaysFlatAtEveryPixel(string patternName)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        using RawMosaic mosaic = RawTestMosaic.Flat(13, 9, pattern, 2000, 4000, 6000);

        using Image<RgbaVector> image = Develop(mosaic);

        ForEachPixel(image, (x, y, r, g, b) =>
        {
            Assert.Equal(0.2F, r, Tolerance);
            Assert.Equal(0.4F, g, Tolerance);
            Assert.Equal(0.6F, b, Tolerance);
        });
    }

    // A neutral step edge that is constant along the other axis is rebuilt exactly: the estimate along the edge
    // has no noise, so the fusion gives it all the weight.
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
        ushort Level(int position) => (ushort)(position < 11 ? 2000 : 8000);
        using RawMosaic mosaic = RawTestMosaic.Create(24, 22, pattern, (y, x) => Level(horizontalEdge ? y : x));

        using Image<RgbaVector> image = Develop(mosaic);

        ForEachPixel(image, (x, y, r, g, b) =>
        {
            float expected = Level(horizontalEdge ? y : x) / (float)RawTestMosaic.White;
            Assert.Equal(expected, r, Tolerance);
            Assert.Equal(expected, g, Tolerance);
            Assert.Equal(expected, b, Tolerance);
        });
    }

    // All four phases on one synthetic image: smooth ramps with a different slope in each channel. The
    // Laplacian estimate and the Gaussian low-pass are exact on a ramp, so away from the edges the image is
    // rebuilt to within rounding.
    [Theory]
    [MemberData(nameof(Phases))]
    public void Demosaic_ChannelRamps_AreRebuiltAwayFromTheEdges(string patternName)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        const int Margin = 10;
        using RawMosaic mosaic = RawTestMosaic.Create(40, 36, pattern, (y, x) => Count(pattern.ColorAt(y, x), y, x));

        using Image<RgbaVector> image = Develop(mosaic);

        ForEachPixel(image, (x, y, r, g, b) =>
        {
            if (x < Margin || y < Margin || x >= image.Width - Margin || y >= image.Height - Margin)
            {
                return;
            }

            Assert.Equal(Count(CfaColor.Red, y, x) / (float)RawTestMosaic.White, r, 1e-4F);
            Assert.Equal(Count(CfaColor.Green, y, x) / (float)RawTestMosaic.White, g, 1e-4F);
            Assert.Equal(Count(CfaColor.Blue, y, x) / (float)RawTestMosaic.White, b, 1e-4F);
        });

        static ushort Count(CfaColor color, int y, int x)
            => color switch
            {
                CfaColor.Red => (ushort)(1000 + (40 * x) + (10 * y)),
                CfaColor.Green => (ushort)(3000 + (15 * x) + (30 * y)),
                _ => (ushort)(6000 - (20 * x) + (25 * y)),
            };
    }

    // Reflecting a mosaic turns Rggb into another phase. Both runs see the same image, so the result must
    // be the reflection of the other, which fails if any phase or edge case differs.
    [Theory]
    [InlineData("Rggb", "Grbg", true, false)]
    [InlineData("Rggb", "Gbrg", false, true)]
    [InlineData("Rggb", "Bggr", true, true)]
    [InlineData("Bggr", "Gbrg", true, false)]
    [InlineData("Grbg", "Bggr", false, true)]
    public void Demosaic_ReflectedMosaic_GivesTheReflectedImage(string patternName, string reflectedName, bool flipX, bool flipY)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        var reflected = Enum.Parse<CfaPattern>(reflectedName);
        const int Width = 26;
        const int Height = 20;
        using RawMosaic original = RawTestMosaic.Create(Width, Height, pattern, Texture);
        using RawMosaic mirror = RawTestMosaic.Create(
            Width,
            Height,
            reflected,
            (y, x) => Texture(flipY ? Height - 1 - y : y, flipX ? Width - 1 - x : x));

        using Image<RgbaVector> a = Develop(original);
        using Image<RgbaVector> b = Develop(mirror);

        ForEachPixel(a, (x, y, r, g, bl) =>
        {
            (float rr, float gg, float bb) = RawTestMosaic.At(b, flipX ? Width - 1 - x : x, flipY ? Height - 1 - y : y);
            Assert.Equal(r, rr, 1e-4F);
            Assert.Equal(g, gg, 1e-4F);
            Assert.Equal(bl, bb, 1e-4F);
        });
    }

    [Theory]
    [MemberData(nameof(Phases))]
    public void Demosaic_NeverReadsMaskedPhotosites(string patternName)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        using RawMosaic bare = RawTestMosaic.Create(19, 17, pattern, Texture);
        using RawMosaic masked = RawTestMosaic.Create(19, 17, pattern, Texture, margin: 6, masked: ushort.MaxValue);

        using Image<RgbaVector> expected = Develop(bare);
        using Image<RgbaVector> actual = Develop(masked);

        ForEachPixel(expected, (x, y, r, g, b) => Assert.Equal(expected[x, y], actual[x, y]));
    }

    [Theory]
    [MemberData(nameof(Phases))]
    public void Demosaic_EverySmallSize_KeepsFlatColourAndStaysFinite(string patternName)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        for (int height = 2; height <= 12; height++)
        {
            for (int width = 2; width <= 12; width++)
            {
                using RawMosaic mosaic = RawTestMosaic.Flat(width, height, pattern, 2000, 4000, 6000);
                using Image<RgbaVector> image = Develop(mosaic);
                ForEachPixel(image, (x, y, r, g, b) =>
                {
                    Assert.Equal(0.2F, r, Tolerance);
                    Assert.Equal(0.4F, g, Tolerance);
                    Assert.Equal(0.6F, b, Tolerance);
                });
            }
        }
    }

    [Theory]
    [MemberData(nameof(Phases))]
    public void Demosaic_TexturedSmallSizes_StayFinite(string patternName)
    {
        var pattern = Enum.Parse<CfaPattern>(patternName);
        for (int size = 2; size <= 9; size++)
        {
            using RawMosaic mosaic = RawTestMosaic.Create(size, size + 1, pattern, Texture);
            using Image<RgbaVector> image = Develop(mosaic);
            ForEachPixel(image, (x, y, r, g, b) => Assert.True(float.IsFinite(r) && float.IsFinite(g) && float.IsFinite(b), $"({x},{y}) is not finite."));
        }
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(8, 1)]
    [InlineData(1, 1)]
    public void Demosaic_PlanesThinnerThanTwoPixels_ThrowArgumentException(int width, int height)
    {
        foreach (IRawDemosaicer demosaicer in new IRawDemosaicer[] { HamiltonAdamsDemosaicer.Instance, DlmmseDemosaicer.Instance })
        {
            using RawRgbPlanes planes = RawRgbPlanes.Allocate(Configuration.Default.MemoryAllocator, width, height);
            Assert.Throws<ArgumentException>(() => demosaicer.Demosaic(planes, CfaPattern.Rggb, Configuration.Default.MemoryAllocator, Token));
        }
    }

    [Theory]
    [InlineData(-1, 1, 0)]
    [InlineData(1, 1, 0)]
    [InlineData(-5, 1, 0)]
    [InlineData(-1, 5, 1)]
    [InlineData(-3, 5, 3)]
    [InlineData(5, 5, 3)]
    [InlineData(9, 5, 1)]
    [InlineData(-100001, 4, 1)]
    [InlineData(2, 2, 0)]
    [InlineData(-1, 2, 1)]
    public void Mirror_ReflectsAboutTheEdgePixels(int index, int length, int expected)
        => Assert.Equal(expected, RawEdge.Mirror(index, length));

    [Fact]
    public void Demosaic_ScratchOverTheAllocationLimit_ThrowsInvalidMemoryOperationException()
    {
        using RawRgbPlanes planes = RawRgbPlanes.Allocate(Configuration.Default.MemoryAllocator, 1024, 1024);
        MemoryAllocator small = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });

        Assert.Throws<InvalidMemoryOperationException>(() => DlmmseDemosaicer.Instance.Demosaic(planes, CfaPattern.Rggb, small, Token));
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

    // A deterministic texture with all three colours varying at several scales.
    private static ushort Texture(int y, int x)
        => (ushort)(5000 + (2500 * Math.Sin((x * 0.7) + (y * 0.3))) + (1500 * Math.Cos((x * 0.2) - (y * 1.1))) + (((x * 31) + (y * 17) + (x * y)) % 400));

    private static Image<RgbaVector> Develop(RawMosaic mosaic)
        => RawDeveloper.Develop<RgbaVector>(mosaic, RawTestMosaic.Parameters(), CameraRgb, Configuration.Default, Token);

    private static void ForEachPixel(Image<RgbaVector> image, Action<int, int, float, float, float> check)
    {
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                (float r, float g, float b) = RawTestMosaic.At(image, x, y);
                check(x, y, r, g, b);
            }
        }
    }
}
