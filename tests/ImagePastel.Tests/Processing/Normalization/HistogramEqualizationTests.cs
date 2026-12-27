// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Security.Cryptography;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Processors.Normalization;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Processing.Normalization;

// ReSharper disable InconsistentNaming
[Trait("Category", "Processors")]
public class HistogramEqualizationTests
{
    private static readonly ImageComparer ValidatorComparer = ImageComparer.TolerantPercentage(0.0456F);

    [Theory]
    [InlineData(256)]
    [InlineData(65536)]
    public void GlobalHistogramEqualization_WithDifferentLuminanceLevels(int luminanceLevels)
    {
        // Arrange
        byte[] pixels =
        {
            52,  55,  61,  59,  70,  61,  76,  61,
            62,  59,  55, 104,  94,  85,  59,  71,
            63,  65,  66, 113, 144, 104,  63,  72,
            64,  70,  70, 126, 154, 109,  71,  69,
            67,  73,  68, 106, 122,  88,  68,  68,
            68,  79,  60,  79,  77,  66,  58,  75,
            69,  85,  64,  58,  55,  61,  65,  83,
            70,  87,  69,  68,  65,  73,  78,  90
        };

        using (var image = new Image<Rgba32>(8, 8))
        {
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    byte luminance = pixels[(y * 8) + x];
                    image[x, y] = new Rgba32(luminance, luminance, luminance);
                }
            }

            byte[] expected =
            {
                0,    12,   53,   32,  146,   53,  174,   53,
                57,   32,   12,  227,  219,  202,   32,  154,
                65,   85,   93,  239,  251,  227,   65,  158,
                73,  146,  146,  247,  255,  235,  154,  130,
                97,  166,  117,  231,  243,  210,  117,  117,
                117, 190,   36,  190,  178,   93,   20,  170,
                130, 202,   73,   20,   12,   53,   85,  194,
                146, 206,  130,  117,   85,  166,  182,  215
            };

            // Act
            image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions
            {
                LuminanceLevels = luminanceLevels,
                Method = HistogramEqualizationMethod.Global
            }));

            // Assert
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    Rgba32 actual = image[x, y];
                    Assert.Equal(expected[(y * 8) + x], actual.R);
                    Assert.Equal(expected[(y * 8) + x], actual.G);
                    Assert.Equal(expected[(y * 8) + x], actual.B);
                }
            }
        }
    }

    [Theory]
    [WithFile(TestImages.Jpeg.Baseline.HistogramEqImage, PixelTypes.Rgba32)]
    public void GlobalHistogramEqualization_CompareToReferenceOutput<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage())
        {
            var options = new HistogramEqualizationOptions
            {
                Method = HistogramEqualizationMethod.Global,
                LuminanceLevels = 256,
            };
            image.Mutate(x => x.HistogramEqualization(options));
            image.DebugSave(provider);
            image.CompareToReferenceOutput(ValidatorComparer, provider, extension: "png");
        }
    }

    [Theory]
    [WithFile(TestImages.Jpeg.Baseline.LowContrast, PixelTypes.Rgba32)]
    public void Adaptive_SlidingWindow_15Tiles_WithClipping<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage())
        {
            var options = new HistogramEqualizationOptions
            {
                Method = HistogramEqualizationMethod.AdaptiveSlidingWindow,
                LuminanceLevels = 256,
                ClipHistogram = true,
                NumberOfTiles = 15
            };
            image.Mutate(x => x.HistogramEqualization(options));
            image.DebugSave(provider);
            image.CompareToReferenceOutput(ValidatorComparer, provider);
        }
    }

    [Theory]
    [WithFile(TestImages.Jpeg.Baseline.LowContrast, PixelTypes.Rgba32)]
    public void Adaptive_TileInterpolation_10Tiles_WithClipping<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage())
        {
            var options = new HistogramEqualizationOptions
            {
                Method = HistogramEqualizationMethod.AdaptiveTileInterpolation,
                LuminanceLevels = 256,
                ClipHistogram = true,
                NumberOfTiles = 10
            };
            image.Mutate(x => x.HistogramEqualization(options));
            image.DebugSave(provider);
            image.CompareToReferenceOutput(ValidatorComparer, provider);
        }
    }

    /// <summary>
    /// This is regression test for a bug with the calculation of the y-start positions,
    /// where it could happen that one too much start position was calculated in some cases.
    /// See: https://github.com/SixLabors/ImageSharp/pull/984
    /// </summary>
    /// <typeparam name="TPixel">The pixel type of the image.</typeparam>
    /// <param name="provider">The test image provider.</param>
    [Theory]
    [WithTestPatternImages(110, 110, PixelTypes.Rgb24)]
    [WithTestPatternImages(170, 170, PixelTypes.Rgb24)]
    public void Issue984<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage())
        {
            var options = new HistogramEqualizationOptions()
            {
                Method = HistogramEqualizationMethod.AdaptiveTileInterpolation,
                LuminanceLevels = 256,
                ClipHistogram = true,
                ClipLimit = 5,
                NumberOfTiles = 10
            };
            image.Mutate(x => x.HistogramEqualization(options));
            image.DebugSave(provider);
            image.CompareToReferenceOutput(ValidatorComparer, provider);
        }
    }

    [Theory]
    [WithTestPatternImages(5120, 9234, PixelTypes.L16)]
    public unsafe void Issue1640<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        if (!TestEnvironment.Is64BitProcess)
        {
            return;
        }

        // https://github.com/SixLabors/ImageSharp/discussions/1640
        // Test using isolated memory to ensure clean buffers for reference
        provider.Configuration = Configuration.CreateDefaultInstance();
        var options = new HistogramEqualizationOptions
        {
            Method = HistogramEqualizationMethod.AdaptiveTileInterpolation,
            LuminanceLevels = 4096,
            ClipHistogram = false,
            ClipLimit = 350,
            NumberOfTiles = 8
        };

        using Image<TPixel> image = provider.GetImage();
        using Image<TPixel> referenceResult = image.Clone(ctx =>
        {
            ctx.HistogramEqualization(options);
            ctx.Resize(image.Width / 4, image.Height / 4, KnownResamplers.Bicubic);
        });

        using Image<TPixel> processed = image.Clone(ctx =>
        {
            ctx.HistogramEqualization(options);
            ctx.Resize(image.Width / 4, image.Height / 4, KnownResamplers.Bicubic);
        });

        ValidatorComparer.VerifySimilarity(referenceResult, processed);
    }

    // A pixel format that holds values outside [0, 1] gives a luminance outside the histogram, which was
    // used as an index without a check: +Infinity ended the process (GHSA-j3p4-wp97-rph4).
    [Theory]
    [InlineData(HistogramEqualizationMethod.Global, float.PositiveInfinity)]
    [InlineData(HistogramEqualizationMethod.Global, float.NegativeInfinity)]
    [InlineData(HistogramEqualizationMethod.Global, float.NaN)]
    [InlineData(HistogramEqualizationMethod.Global, 2F)]
    [InlineData(HistogramEqualizationMethod.Global, -1F)]
    [InlineData(HistogramEqualizationMethod.AdaptiveTileInterpolation, float.PositiveInfinity)]
    [InlineData(HistogramEqualizationMethod.AdaptiveTileInterpolation, float.NegativeInfinity)]
    [InlineData(HistogramEqualizationMethod.AdaptiveTileInterpolation, float.NaN)]
    [InlineData(HistogramEqualizationMethod.AdaptiveTileInterpolation, 2F)]
    [InlineData(HistogramEqualizationMethod.AdaptiveTileInterpolation, -1F)]
    [InlineData(HistogramEqualizationMethod.AdaptiveSlidingWindow, float.PositiveInfinity)]
    [InlineData(HistogramEqualizationMethod.AdaptiveSlidingWindow, float.NegativeInfinity)]
    [InlineData(HistogramEqualizationMethod.AdaptiveSlidingWindow, float.NaN)]
    [InlineData(HistogramEqualizationMethod.AdaptiveSlidingWindow, 2F)]
    [InlineData(HistogramEqualizationMethod.AdaptiveSlidingWindow, -1F)]
    public void HistogramEqualization_PixelOutsideUnitRange_GivesLuminanceInUnitRange(HistogramEqualizationMethod method, float value)
    {
        using var image = new Image<HalfVector4>(16, 16);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                float v = (x + y) % 2 == 0 ? value : 0.5F;
                image[x, y] = new HalfVector4(v, v, v, 1F);
            }
        }

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = method }));

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                float luminance = image[x, y].ToScaledVector4().X;
                Assert.InRange(luminance, 0F, 1F);
            }
        }
    }

    // The luminance table of an area with one color has a range of 0.
    [Theory]
    [InlineData(HistogramEqualizationMethod.Global)]
    [InlineData(HistogramEqualizationMethod.AdaptiveTileInterpolation)]
    [InlineData(HistogramEqualizationMethod.AdaptiveSlidingWindow)]
    public void HistogramEqualization_OneColor_GivesBlack(HistogramEqualizationMethod method)
    {
        using var image = new Image<RgbaVector>(16, 16, new RgbaVector(0.5F, 0.5F, 0.5F));

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = method, NumberOfTiles = 2 }));

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                Assert.Equal(new RgbaVector(0, 0, 0), image[x, y]);
            }
        }
    }

    [Fact]
    public void HistogramEqualization_Rectangle_UsesTheFullRange()
    {
        using var image = new Image<L8>(100, 100);
        FillAlternating(image);

        var processor = HistogramEqualizationProcessor.FromOptions(new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.Global });
        image.Mutate(x => x.ApplyProcessor(processor, new Rectangle(20, 20, 10, 10)));

        Assert.Equal(new L8(0), image[20, 20]);
        Assert.Equal(new L8(255), image[21, 20]);
        Assert.Equal(new L8(150), image[19, 20]);
    }

    // With 8 tiles, a tile is 5 pixels wide. The window then has 4 rows of 5 pixels.
    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void HistogramEqualization_SlidingWindow_UsesTheFullRange(int tiles)
    {
        using var image = new Image<L8>(40, 40);
        FillAlternating(image);

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.AdaptiveSlidingWindow, NumberOfTiles = tiles }));

        Assert.Equal(new L8(0), image[20, 20]);
        Assert.Equal(new L8(255), image[21, 20]);
    }

    [Theory]
    [InlineData(1, 40)]
    [InlineData(6, 40)]
    [InlineData(10, 40)]
    [InlineData(15, 40)]
    [InlineData(40, 1)]
    [InlineData(40, 3)]
    [InlineData(100, 11)]
    [InlineData(1000, 50)]
    public void HistogramEqualization_SlidingWindow_SmallImage_UsesTheFullRange(int width, int height)
    {
        using var image = new Image<L8>(width, height);
        FillAlternating(image);

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.AdaptiveSlidingWindow, NumberOfTiles = 8 }));

        AssertAlternatingFullRange(image);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 40)]
    [InlineData(6, 40)]
    [InlineData(10, 40)]
    [InlineData(15, 40)]
    [InlineData(40, 1)]
    [InlineData(40, 3)]
    [InlineData(100, 11)]
    [InlineData(1000, 50)]
    public void HistogramEqualization_SlidingWindow_SmallImage_DoesNotThrow(int width, int height)
    {
        using var image = new Image<L8>(width, height);
        FillAlternating(image);

        foreach (int tiles in new[] { 2, 8, 100 })
        {
            foreach (bool clipHistogram in new[] { false, true })
            {
                using Image<L8> result = image.Clone(x => x.HistogramEqualization(new HistogramEqualizationOptions
                {
                    Method = HistogramEqualizationMethod.AdaptiveSlidingWindow,
                    NumberOfTiles = tiles,
                    ClipHistogram = clipHistogram
                }));
            }
        }
    }

    // The hashes for widths 16 and 17, and for 1000x124 with clipping, are of the output before #555. The others are of the
    // output with a mirrored right edge (#558), which differs from the output before #555 only in the columns near that edge.
    [Theory]
    [InlineData(16, 40, false, "CF15C4D1A18A6F19976E06D992FF018F57C52A897CB1B761BE5FD1AACA481CF7")]
    [InlineData(16, 40, true, "CF15C4D1A18A6F19976E06D992FF018F57C52A897CB1B761BE5FD1AACA481CF7")]
    [InlineData(17, 40, false, "A87A559ADC76ADD975624F2741E1E622079D6CF7085E5325FD2AF273E4130736")]
    [InlineData(17, 40, true, "A87A559ADC76ADD975624F2741E1E622079D6CF7085E5325FD2AF273E4130736")]
    [InlineData(40, 40, false, "4545C8C74AE13A9093881FFB68F30E68A749C2933090C4DBE84DD3ACD1C80DA1")]
    [InlineData(40, 40, true, "0A443B5E5A2F824764BBA4A84D64970E4BF2505CEE43AF4F7B1C6063C2C5E697")]
    [InlineData(100, 12, false, "4813C2DE10BBD215DC22F443D86E5BD7A08CE44C8B351EA3222100A6A7CC971F")]
    [InlineData(100, 12, true, "028E7BE4ADB8D4CB947A0C8DA2E84C9A90122E40DC101B18DD5E0CEBDF4C649F")]
    [InlineData(1000, 124, false, "581111EAD2641A511557FEACCBDEFEF55F40ED4CF43278D8EA7DDFD58B2339E6")]
    [InlineData(1000, 124, true, "014F3904BF674F46E0D2BC267CB79F5D4527A2C256699C9B03E0EE45E0887926")]
    public void HistogramEqualization_SlidingWindow_LargeEnoughImage_GivesPinnedPixels(int width, int height, bool clipHistogram, string expectedHash)
        => Assert.Equal(expectedHash, GetPatternHash(HistogramEqualizationMethod.AdaptiveSlidingWindow, width, height, clipHistogram));

    // A tile has a minimum size, and the last tile of a row or column can have fewer pixels than the others.
    [Theory]
    [InlineData(1, 40, 8)]
    [InlineData(40, 1, 8)]
    [InlineData(3, 3, 8)]
    [InlineData(8, 8, 8)]
    [InlineData(200, 8, 8)]
    [InlineData(90, 90, 100)]
    [InlineData(100, 400, 100)]
    [InlineData(9, 9, 8)]
    [InlineData(17, 17, 8)]
    [InlineData(401, 401, 8)]
    [InlineData(16, 16, 8)]
    [InlineData(400, 400, 8)]
    public void HistogramEqualization_TileInterpolation_UsesTheFullRange(int width, int height, int tiles)
    {
        using var image = new Image<L8>(width, height);
        FillAlternating(image);

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.AdaptiveTileInterpolation, NumberOfTiles = tiles }));

        AssertAlternatingFullRange(image);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(8, 8)]
    [InlineData(200, 8)]
    public void HistogramEqualization_TileInterpolation_SmallImage_GivesNoNaN(int width, int height)
    {
        using var source = new Image<L8>(width, height);
        FillAlternating(source);
        using Image<RgbaVector> image = source.CloneAs<RgbaVector>();

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.AdaptiveTileInterpolation, NumberOfTiles = 8 }));

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                Assert.InRange(image[x, y].R, 0F, 1F);
            }
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(8, 8)]
    [InlineData(200, 8)]
    public void HistogramEqualization_TileInterpolation_SmallImage_DoesNotThrowForShort4(int width, int height)
    {
        using var source = new Image<L8>(width, height);
        FillAlternating(source);
        using Image<Short4> image = source.CloneAs<Short4>();

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.AdaptiveTileInterpolation, NumberOfTiles = 8 }));
    }

    // The last tile of a row and a column is 1 pixel wide. Its pixels all have one color, which would become 0.
    [Theory]
    [InlineData(9, 8)]
    [InlineData(57, 8)]
    [InlineData(1024, 100)]
    public void HistogramEqualization_TileInterpolation_NarrowLastTile_KeepsBrightBorder(int size, int tiles)
    {
        using var image = new Image<L8>(size, size);
        FillAlternating(image);
        for (int i = 0; i < size; i++)
        {
            image[size - 1, i] = new L8(200);
            image[i, size - 1] = new L8(200);
        }

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.AdaptiveTileInterpolation, NumberOfTiles = tiles }));

        for (int i = 0; i < size; i++)
        {
            Assert.Equal(new L8(255), image[size - 1, i]);
            Assert.Equal(new L8(255), image[i, size - 1]);
        }
    }

    // The hashes are of the output before the tile layout changed (#557). The sides are multiples of the tile size.
    [Theory]
    [InlineData(16, 16, false, "94277FDBBE07C7828DD2A49F9084D8EBE62D3257F57EFCCD3DFE55EA0A95DEA8")]
    [InlineData(16, 16, true, "94277FDBBE07C7828DD2A49F9084D8EBE62D3257F57EFCCD3DFE55EA0A95DEA8")]
    [InlineData(400, 400, false, "394B31CEC14DC65F1CDAD9D56AB741A882C2B5115508BE94FFD779F3B0465352")]
    [InlineData(400, 400, true, "E77DA340EF7C7BF3E3A9DE98BDDB6A44E75585840EC225806E17393AD1860BC8")]
    public void HistogramEqualization_TileInterpolation_FullTiles_KeepsPixels(int width, int height, bool clipHistogram, string expectedHash)
        => Assert.Equal(expectedHash, GetPatternHash(HistogramEqualizationMethod.AdaptiveTileInterpolation, width, height, clipHistogram));

    public static readonly TheoryData<HistogramEqualizationMethod, Rectangle> MethodsAndRectangles = CreateMethodsAndRectangles();

    [Theory]
    [MemberData(nameof(MethodsAndRectangles))]
    public void HistogramEqualization_Rectangle_EqualsCropEqualizeAndPaste(HistogramEqualizationMethod method, Rectangle rectangle)
    {
        var options = new HistogramEqualizationOptions { Method = method, NumberOfTiles = 4 };
        using Image<L8> source = CreatePattern(60, 50);
        using Image<L8> secondFrame = CreatePattern(60, 50);
        secondFrame.Mutate(x => x.Rotate(RotateMode.Rotate180));
        source.Frames.AddFrame(secondFrame.Frames.RootFrame);

        var interest = Rectangle.Intersect(rectangle, source.Bounds());
        using Image<L8> equalizedCrop = source.Clone(x => x.Crop(interest).HistogramEqualization(options));
        using Image<L8> actual = source.Clone(x => x.ApplyProcessor(HistogramEqualizationProcessor.FromOptions(options), rectangle));

        for (int i = 0; i < source.Frames.Count; i++)
        {
            for (int y = 0; y < source.Height; y++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    L8 expected = interest.Contains(x, y)
                        ? equalizedCrop.Frames[i][x - interest.X, y - interest.Y]
                        : source.Frames[i][x, y];
                    Assert.Equal(expected, actual.Frames[i][x, y]);
                }
            }
        }
    }

    [Theory]
    [InlineData(HistogramEqualizationMethod.Global)]
    [InlineData(HistogramEqualizationMethod.AdaptiveTileInterpolation)]
    [InlineData(HistogramEqualizationMethod.AdaptiveSlidingWindow)]
    public void HistogramEqualization_RectangleOutsideImage_Throws(HistogramEqualizationMethod method)
    {
        using var image = new Image<L8>(10, 10);
        var processor = HistogramEqualizationProcessor.FromOptions(new HistogramEqualizationOptions { Method = method });

        Assert.Throws<ArgumentOutOfRangeException>(() => image.Mutate(x => x.ApplyProcessor(processor, new Rectangle(20, 20, 5, 5))));
    }

    // The window of column 39 is 8 columns wide. Columns 40, 41 and 42 are mirrored to 39, 38 and 37, so that
    // 4 of the 8 columns are black, 2 are gray and 2 are lighter. The gray becomes 2 / (8 - 4).
    [Fact]
    public void HistogramEqualization_SlidingWindow_MirrorsTheRightEdge()
    {
        using var image = new Image<L8>(40, 40, new L8(200));
        for (int y = 0; y < image.Height; y++)
        {
            image[37, y] = new L8(0);
            image[38, y] = new L8(0);
            image[39, y] = new L8(100);
        }

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.AdaptiveSlidingWindow, NumberOfTiles = 5 }));

        for (int y = 0; y < image.Height; y++)
        {
            Assert.Equal(new L8(128), image[39, y]);
        }
    }

    [Fact]
    public void HistogramEqualization_SlidingWindow_TreatsRowsAndColumnsAlike()
    {
        var options = new HistogramEqualizationOptions { Method = HistogramEqualizationMethod.AdaptiveSlidingWindow, NumberOfTiles = 8 };
        using Image<L8> source = CreatePattern(64, 64);

        using Image<L8> expected = source.Clone(x => x.HistogramEqualization(options));
        using Image<L8> actual = source.Clone(x => x
            .RotateFlip(RotateMode.Rotate90, FlipMode.Horizontal)
            .HistogramEqualization(options)
            .RotateFlip(RotateMode.Rotate90, FlipMode.Horizontal));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    private static TheoryData<HistogramEqualizationMethod, Rectangle> CreateMethodsAndRectangles()
    {
        var data = new TheoryData<HistogramEqualizationMethod, Rectangle>();
        foreach (HistogramEqualizationMethod method in new[] { HistogramEqualizationMethod.Global, HistogramEqualizationMethod.AdaptiveTileInterpolation, HistogramEqualizationMethod.AdaptiveSlidingWindow })
        {
            data.Add(method, new Rectangle(20, 10, 24, 32));
            data.Add(method, new Rectangle(13, 7, 31, 23));
            data.Add(method, new Rectangle(0, 9, 60, 17));
            data.Add(method, new Rectangle(59, 3, 1, 41));
            data.Add(method, new Rectangle(-5, -7, 30, 25));
            data.Add(method, new Rectangle(37, 29, 40, 40));
        }

        return data;
    }

    private static void FillAlternating(Image<L8> image)
    {
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                image[x, y] = new L8((x + y) % 2 == 0 ? (byte)100 : (byte)150);
            }
        }
    }

    private static Image<L8> CreatePattern(int width, int height)
    {
        var image = new Image<L8>(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                image[x, y] = new L8((byte)((x * 37) + (y * 91) + (x * y)));
            }
        }

        return image;
    }

    private static string GetPatternHash(HistogramEqualizationMethod method, int width, int height, bool clipHistogram)
    {
        using Image<L8> image = CreatePattern(width, height);

        image.Mutate(x => x.HistogramEqualization(new HistogramEqualizationOptions
        {
            Method = method,
            NumberOfTiles = 8,
            ClipHistogram = clipHistogram,
            ClipLimit = 2
        }));

        byte[] pixels = new byte[width * height];
        image.CopyPixelDataTo(pixels);
        return Convert.ToHexString(SHA256.HashData(pixels));
    }

    private static void AssertAlternatingFullRange(Image<L8> image)
    {
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                Assert.Equal(new L8((x + y) % 2 == 0 ? (byte)0 : (byte)255), image[x, y]);
            }
        }
    }
}
