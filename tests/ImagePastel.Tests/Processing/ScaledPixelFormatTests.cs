// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Processors.Normalization;
using PinataLabs.ImagePastel.Processing.Processors.Transforms;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Processing;

/// <summary>
/// Processors must give the same result for formats whose <see cref="IPixel.ToVector4"/> does not return values from
/// 0 to 1, such as the signed formats, as for other formats.
/// </summary>
[Trait("Category", "Processors")]
public class ScaledPixelFormatTests
{
    private const int Size = 40;

    private static readonly Dictionary<string, Action<IImageProcessingContext>> Operations = new()
    {
        ["GaussianBlur"] = x => x.GaussianBlur(3),
        ["BoxBlur"] = x => x.BoxBlur(3),
        ["GaussianSharpen"] = x => x.GaussianSharpen(3),
        ["ResizeDown"] = x => x.Resize(25, 25),
        ["ResizeUp"] = x => x.Resize(70, 70, KnownResamplers.Lanczos3),
        ["ResizeCompand"] = x => x.Resize(25, 25, true),
        ["ResizeWithoutPremultiply"] = x => x.Resize(new ResizeOptions { Size = new Size(25, 25), PremultiplyAlpha = false }),
        ["DetectEdgesSobel"] = x => x.DetectEdges(KnownEdgeDetectorKernels.Sobel),
        ["DetectEdgesLaplacian"] = x => x.DetectEdges(KnownEdgeDetectorKernels.Laplacian3x3),
        ["DetectEdgesKirsch"] = x => x.DetectEdges(KnownEdgeDetectorKernels.Kirsch),
        ["OilPaint"] = x => x.OilPaint(10, 7),
        ["HistogramGlobal"] = x => x.HistogramEqualization(Histogram(HistogramEqualizationMethod.Global)),
        ["HistogramTile"] = x => x.HistogramEqualization(Histogram(HistogramEqualizationMethod.AdaptiveTileInterpolation)),
        ["HistogramSlidingWindow"] = x => x.HistogramEqualization(Histogram(HistogramEqualizationMethod.AdaptiveSlidingWindow)),
        ["Rotate"] = x => x.Rotate(20),
        ["RotateNearestNeighbor"] = x => x.Rotate(20, KnownResamplers.NearestNeighbor),
        ["Skew"] = x => x.Skew(20, 0),
        ["ProjectiveTransform"] = x => x.Transform(new ProjectiveTransformBuilder().AppendTaper(TaperSide.Left, TaperCorner.Both, 0.5F)),
        ["Pad"] = x => x.Pad(50, 50),
        ["PadNearestNeighbor"] = x => x.Resize(new ResizeOptions { Size = new Size(50, 30), Mode = ResizeMode.Pad, Sampler = KnownResamplers.NearestNeighbor }),
    };

    public static TheoryData<string> OperationNames => new(Operations.Keys.ToArray());

    [Theory]
    [MemberData(nameof(OperationNames))]
    public void FormatsWithAnotherVectorRange_GiveTheSameResult(string operation)
    {
        // Edge detection stores grayscale pixels, and then multiplies them by weights whose absolute values add up to 30
        // at most. For an 8-bit format with 254 steps, half a step becomes 0.06.
        const float tolerance8Bit = 0.06F;

        // The conversion to the reference format can round a pixel to the next luminance level. That changes its result by
        // the part of the 400 pixels in a tile that have that level, which is a few pixels.
        float tolerance = operation.StartsWith("Histogram", StringComparison.Ordinal) ? 0.03F : 0.01F;

        Verify<Byte4, Rgba64>(operation, tolerance8Bit);
        Verify<NormalizedByte4, Rgba64>(operation, tolerance8Bit);
        Verify<NormalizedByte2, Rgba64>(operation, tolerance8Bit);
        Verify<Short4, Rgba64>(operation, tolerance);
        Verify<Short2, Rgba64>(operation, tolerance);
        Verify<NormalizedShort4, Rgba64>(operation, tolerance);
        Verify<NormalizedShort2, Rgba64>(operation, tolerance);

        // Float formats keep the values above 1 between two passes.
        Verify<HalfVector4, RgbaVector>(operation, tolerance);
        Verify<HalfVector2, RgbaVector>(operation, tolerance);
        Verify<HalfSingle, RgbaVector>(operation, tolerance);
    }

    [Fact]
    public void EntropyCrop_FormatsWithAnotherVectorRange_CropToTheShape()
    {
        VerifyCrops<Rgba64>();
        VerifyCrops<Byte4>();
        VerifyCrops<NormalizedByte4>();
        VerifyCrops<Short4>();
        VerifyCrops<NormalizedShort4>();
        VerifyCrops<HalfVector4>();
    }

    private static HistogramEqualizationOptions Histogram(HistogramEqualizationMethod method)
        => new() { Method = method, NumberOfTiles = 2, LuminanceLevels = 256 };

    private static void VerifyCrops<TPixel>()
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = CreateImage(true).CloneAs<TPixel>();

        image.Mutate(x => x.EntropyCrop(0.3F));

        // The shape is 20 pixels wide and high. The edges are up to one pixel outside it.
        Assert.True(image.Width is >= 20 and <= 22 && image.Height is >= 20 and <= 22, $"{typeof(TPixel).Name}: {image.Size()}");
    }

    private static void Verify<TPixel, TReference>(string operation, float tolerance)
        where TPixel : unmanaged, IPixel<TPixel>
        where TReference : unmanaged, IPixel<TReference>
    {
        foreach (bool transparentBackground in new[] { false, true })
        {
            using Image<Rgba64> source = CreateImage(transparentBackground);
            using Image<TPixel> actual = source.CloneAs<TPixel>();
            using Image<TReference> expected = actual.CloneAs<TReference>();

            expected.Mutate(Operations[operation]);
            actual.Mutate(Operations[operation]);

            string name = $"{typeof(TPixel).Name}, transparent background {transparentBackground}";
            Assert.True(expected.Size() == actual.Size(), $"{name}: {actual.Size()} instead of {expected.Size()}");
            for (int y = 0; y < expected.Height; y++)
            {
                for (int x = 0; x < expected.Width; x++)
                {
                    // The conversion drops the channels that the format does not have.
                    TPixel converted = default;
                    converted.FromScaledVector4(expected[x, y].ToScaledVector4());
                    Vector4 expectedPixel = ClampAndPremultiply(converted.ToScaledVector4());
                    Vector4 actualPixel = ClampAndPremultiply(actual[x, y].ToScaledVector4());
                    Vector4 difference = Vector4.Abs(expectedPixel - actualPixel);

                    // A comparison with NaN is false.
                    Assert.True(
                        difference.X <= tolerance && difference.Y <= tolerance && difference.Z <= tolerance && difference.W <= tolerance,
                        $"{name}: {actualPixel} instead of {expectedPixel} at {x},{y}");
                }
            }
        }
    }

    // The color of a pixel that is almost transparent is not reliable, so it counts by its alpha.
    private static Vector4 ClampAndPremultiply(Vector4 pixel)
    {
        pixel = Vector4.Clamp(pixel, Vector4.Zero, Vector4.One);
        return new Vector4(pixel.X * pixel.W, pixel.Y * pixel.W, pixel.Z * pixel.W, pixel.W);
    }

    private static Image<Rgba64> CreateImage(bool transparentBackground)
    {
        var image = new Image<Rgba64>(Size, Size);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                bool inShape = x is >= 10 and < 30 && y is >= 10 and < 30;
                Vector4 color = !transparentBackground
                    ? new Vector4(x / (Size - 1F), y / (Size - 1F), ((x / 5) + (y / 5)) % 2 == 0 ? 0.2F : 0.8F, 1)
                    : inShape ? new Vector4(0.9F, 0.3F, 0.1F, 1) : Vector4.Zero;

                Rgba64 pixel = default;
                pixel.FromScaledVector4(color);
                image[x, y] = pixel;
            }
        }

        return image;
    }
}
