// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Gif;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Processors.Quantization;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Quantization;

public class PixelSamplingStrategyTests
{
    public static readonly TheoryData<int, int, int, int> DefaultPixelSamplingStrategy_Data = new TheoryData<int, int, int, int>()
        {
            { 100, 100, 1, 10000 },
            { 100, 100, 1, 5000 },
            { 100, 100, 10, 50000 },
            { 99, 100, 11, 30000 },
            { 97, 99, 11, 80000 },
            { 99, 100, 11, 20000 },
            { 99, 501, 20, 100000 },
            { 97, 500, 20, 10000 },
            { 103, 501, 20, 1000 },
        };

    [Fact]
    public void ExtensivePixelSamplingStrategy_EnumeratesAll()
    {
        using Image<L8> image = CreateTestImage(100, 100, 100);
        var strategy = new ExtensivePixelSamplingStrategy();

        foreach (Buffer2DRegion<L8> region in strategy.EnumeratePixelRegions(image))
        {
            PaintWhite(region);
        }

        using Image<L8> expected = CreateTestImage(100, 100, 100, true);

        ImageComparer.Exact.VerifySimilarity(expected, image);
    }

    [Theory]
    [WithBlankImages(nameof(DefaultPixelSamplingStrategy_Data), 1, 1, PixelTypes.L8)]
    public void DefaultPixelSamplingStrategy_IsFair(TestImageProvider<L8> dummyProvider, int width, int height, int noOfFrames, int maximumNumberOfPixels)
    {
        using Image<L8> image = CreateTestImage(width, height, noOfFrames);

        var strategy = new DefaultPixelSamplingStrategy(maximumNumberOfPixels, 0.1);

        long visitedPixels = 0;
        foreach (Buffer2DRegion<L8> region in strategy.EnumeratePixelRegions(image))
        {
            PaintWhite(region);
            visitedPixels += region.Width * region.Height;
        }

        image.DebugSaveMultiFrame(
            dummyProvider,
            $"W{width}_H{height}_noOfFrames_{noOfFrames}_maximumNumberOfPixels_{maximumNumberOfPixels}",
            appendPixelTypeToFileName: false);

        int maximumPixels = image.Width * image.Height * image.Frames.Count / 10;
        maximumPixels = Math.Max(maximumPixels, (int)strategy.MaximumPixels);

        // allow some inaccuracy:
        double visitRatio = visitedPixels / (double)maximumPixels;
        Assert.True(visitRatio <= 1.1, $"{visitedPixels}>{maximumPixels}");
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(-double.Epsilon)]
    [InlineData(1.01)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NaN)]
    public void DefaultPixelSamplingStrategy_RatioOutOfRange_Throws(double minimumScanRatio)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new DefaultPixelSamplingStrategy(1000, minimumScanRatio));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void DefaultPixelSamplingStrategy_RatioAtTheLimits_IsAccepted(double minimumScanRatio)
        => Assert.Equal(minimumScanRatio, new DefaultPixelSamplingStrategy(1000, minimumScanRatio).MinimumScanRatio);

    [Theory]
    [InlineData(100, 1000, 1, 1000, 0, 10)]
    [InlineData(100, 1000, 1, 4999, 0, 49)]
    [InlineData(100, 1000, 1, 1000, 1e-7, 10)]
    [InlineData(100, 1000, 1, 1, 0, 1)]
    [InlineData(100, 1, 1, 99, 0, 1)]
    [InlineData(1, 100000, 1, 300, 0, 300)]
    [InlineData(10, 100, 100, 500, 0, 50)]
    [InlineData(10, 100, 100, 1000, 0, 100)]
    [InlineData(100, 1000, 1, 1000, 0.00001, 10)]
    [InlineData(100, 1000, 1, 4999, 0.0011, 49)]
    [InlineData(10, 100, 100, 1000, 0.00001, 100)]
    [InlineData(10, 633, 1, 2090, 1 / 3D, 231)]
    public void DefaultPixelSamplingStrategy_RatioTooSmall_SpreadsTheRowsOfRatioZero(int width, int height, int noOfFrames, int maximumPixels, double minimumScanRatio, int expectedRows)
    {
        using Image<L8> image = CreateTestImage(width, height, noOfFrames);
        var strategy = new DefaultPixelSamplingStrategy(maximumPixels, minimumScanRatio);

        List<int> rows = GetVisitedRows(image, strategy);

        Assert.Equal(expectedRows, rows.Count);

        // No part of the image or its frames is left out.
        int totalRows = height * noOfFrames;
        int largestGap = rows.Append(totalRows).Zip(rows.Prepend(-1), (next, previous) => next - previous).Max();
        Assert.InRange(largestGap, 1, 2 * totalRows / expectedRows);

        // The rows are not all at the same height, also if the distance between them is a multiple of the height of a frame.
        if (noOfFrames > 1)
        {
            Assert.InRange(rows.Select(row => row % height).Distinct().Count(), 40, height);
        }
    }

    [Fact]
    public void DefaultPixelSamplingStrategy_AnyRatio_ScansAtLeastTheRowsOfRatioZero()
    {
        foreach ((int height, int noOfFrames) in new[] { (1, 1), (50, 7), (633, 1), (1000, 3) })
        {
            using Image<L8> image = CreateTestImage(10, height, noOfFrames);
            foreach (int maximumPixels in new[] { 1, 10, 95, 300, 2090, 5000, 9999 })
            {
                int rowsOfZero = Count(maximumPixels, 0);
                foreach (double ratio in new[] { double.Epsilon, 1e-6, 1.1e-6, 1e-5, 0.0004, 0.0033, 0.01, 0.05, 0.1, 0.25, 1 / 3D, 0.5, 0.67, 0.999, 1 })
                {
                    int rows = Count(maximumPixels, ratio);
                    Assert.True(rows >= rowsOfZero, $"{height} rows, {noOfFrames} frames, maximum {maximumPixels}, ratio {ratio}: {rows} < {rowsOfZero}");
                }
            }

            int Count(int maximumPixels, double ratio)
                => new DefaultPixelSamplingStrategy(maximumPixels, ratio).EnumeratePixelRegions(image).Sum(region => region.Height);
        }
    }

    [Theory]
    [InlineData(1000, 1, 50000, 0, 1, 2)]
    [InlineData(1000, 1, 10000, 0, 1, 10)]
    [InlineData(1000, 1, 1000, 0.25, 1, 4)]
    [InlineData(100, 10, 1000, 0.01, 1, 100)]
    [InlineData(1000, 3, 100000, 0, 33, 100)]
    public void DefaultPixelSamplingStrategy_VisitsTheFirstRowsOfEachGroup(int height, int noOfFrames, int maximumPixels, double minimumScanRatio, int visited, int groupSize)
    {
        using Image<L8> image = CreateTestImage(100, height, noOfFrames);
        var strategy = new DefaultPixelSamplingStrategy(maximumPixels, minimumScanRatio);

        Assert.Equal(Enumerable.Range(0, height * noOfFrames).Where(row => row % groupSize < visited), GetVisitedRows(image, strategy));
    }

    [Theory]
    [InlineData(typeof(OctreeQuantizer), 0)]
    [InlineData(typeof(WuQuantizer), 0)]
    [InlineData(typeof(OctreeQuantizer), 0.00001)]
    [InlineData(typeof(WuQuantizer), 0.00001)]
    public void DefaultPixelSamplingStrategy_SmallRatio_GivesAUsablePalette(Type quantizerType, double minimumScanRatio)
    {
        Rgba32 red = Color.Red;
        Rgba32 blue = Color.Blue;
        using var image = new Image<Rgba32>(100, 1000, red);
        using var second = new Image<Rgba32>(100, 1000, blue);
        image.Frames.AddFrame(second.Frames.RootFrame);

        var encoder = new GifEncoder
        {
            ColorTableMode = GifColorTableMode.Global,
            Quantizer = (IQuantizer)Activator.CreateInstance(quantizerType),
            GlobalPixelSamplingStrategy = new DefaultPixelSamplingStrategy(1000, minimumScanRatio),
        };

        using var stream = new MemoryStream();
        image.SaveAsGif(stream, encoder);
        stream.Position = 0;
        using Image<Rgba32> actual = Image.Load<Rgba32>(stream);

        Assert.Equal(red, actual.Frames[0][50, 500]);
        Assert.Equal(blue, actual.Frames[1][50, 500]);
    }

    private static List<int> GetVisitedRows(Image<L8> image, IPixelSamplingStrategy strategy)
    {
        foreach (Buffer2DRegion<L8> region in strategy.EnumeratePixelRegions(image))
        {
            PaintWhite(region);
        }

        return Enumerable.Range(0, image.Height * image.Frames.Count)
            .Where(row => image.Frames[row / image.Height][0, row % image.Height].PackedValue == 255)
            .ToList();
    }

    private static void PaintWhite(Buffer2DRegion<L8> region)
    {
        var white = new L8(255);
        for (int y = 0; y < region.Height; y++)
        {
            region.DangerousGetRowSpan(y).Fill(white);
        }
    }

    private static Image<L8> CreateTestImage(int width, int height, int noOfFrames, bool paintWhite = false)
    {
        L8 bg = paintWhite ? new L8(255) : default;
        var image = new Image<L8>(width, height, bg);

        for (int i = 1; i < noOfFrames; i++)
        {
            ImageFrame<L8> f = image.Frames.CreateFrame();
            if (paintWhite)
            {
                f.PixelBuffer.MemoryGroup.Fill(bg);
            }
        }

        return image;
    }
}
