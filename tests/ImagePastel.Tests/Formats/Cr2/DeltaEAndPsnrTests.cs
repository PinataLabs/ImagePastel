// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class DeltaEAndPsnrTests
{
    // Sharma, Wu and Dalal (2005), table 1: L1 a1 b1, L2 a2 b2, expected CIEDE2000.
    public static TheoryData<double, double, double, double, double, double, double> SharmaPairs => new()
    {
        { 50.0000, 2.6772, -79.7751, 50.0000, 0.0000, -82.7485, 2.0425 },
        { 50.0000, 3.1571, -77.2803, 50.0000, 0.0000, -82.7485, 2.8615 },
        { 50.0000, 2.8361, -74.0200, 50.0000, 0.0000, -82.7485, 3.4412 },
        { 50.0000, -1.3802, -84.2814, 50.0000, 0.0000, -82.7485, 1.0000 },
        { 50.0000, -1.1848, -84.8006, 50.0000, 0.0000, -82.7485, 1.0000 },
        { 50.0000, -0.9009, -85.5211, 50.0000, 0.0000, -82.7485, 1.0000 },
        { 50.0000, 0.0000, 0.0000, 50.0000, -1.0000, 2.0000, 2.3669 },
        { 50.0000, -1.0000, 2.0000, 50.0000, 0.0000, 0.0000, 2.3669 },
        { 50.0000, 2.4900, -0.0010, 50.0000, -2.4900, 0.0009, 7.1792 },
        { 50.0000, 2.4900, -0.0010, 50.0000, -2.4900, 0.0010, 7.1792 },
        { 50.0000, 2.4900, -0.0010, 50.0000, -2.4900, 0.0011, 7.2195 },
        { 50.0000, 2.4900, -0.0010, 50.0000, -2.4900, 0.0012, 7.2195 },
        { 50.0000, -0.0010, 2.4900, 50.0000, 0.0009, -2.4900, 4.8045 },
        { 50.0000, -0.0010, 2.4900, 50.0000, 0.0010, -2.4900, 4.8045 },
        { 50.0000, -0.0010, 2.4900, 50.0000, 0.0011, -2.4900, 4.7461 },
        { 50.0000, 2.5000, 0.0000, 50.0000, 0.0000, -2.5000, 4.3065 },
        { 50.0000, 2.5000, 0.0000, 73.0000, 25.0000, -18.0000, 27.1492 },
        { 50.0000, 2.5000, 0.0000, 61.0000, -5.0000, 29.0000, 22.8977 },
        { 50.0000, 2.5000, 0.0000, 56.0000, -27.0000, -3.0000, 31.9030 },
        { 50.0000, 2.5000, 0.0000, 58.0000, 24.0000, 15.0000, 19.4535 },
        { 50.0000, 2.5000, 0.0000, 50.0000, 3.1736, 0.5854, 1.0000 },
        { 50.0000, 2.5000, 0.0000, 50.0000, 3.2972, 0.0000, 1.0000 },
        { 50.0000, 2.5000, 0.0000, 50.0000, 1.8634, 0.5757, 1.0000 },
        { 50.0000, 2.5000, 0.0000, 50.0000, 3.2592, 0.3350, 1.0000 },
        { 60.2574, -34.0099, 36.2677, 60.4626, -34.1751, 39.4387, 1.2644 },
        { 63.0109, -31.0961, -5.8663, 62.8187, -29.7946, -4.0864, 1.2630 },
        { 61.2901, 3.7196, -5.3901, 61.4292, 2.2480, -4.9620, 1.8731 },
        { 35.0831, -44.1164, 3.7933, 35.0232, -40.0716, 1.5901, 1.8645 },
        { 22.7233, 20.0904, -46.6940, 23.0331, 14.9730, -42.5619, 2.0373 },
        { 36.4612, 47.8580, 18.3852, 36.2715, 50.5065, 21.2231, 1.4146 },
        { 90.8027, -2.0831, 1.4410, 91.1528, -1.6435, 0.0447, 1.4441 },
        { 90.9257, -0.5406, -0.9208, 88.6381, -0.8985, -0.7239, 1.5381 },
        { 6.7747, -0.2908, -2.4247, 5.8714, -0.0985, -2.2286, 0.6377 },
        { 2.0776, 0.0795, -1.1350, 0.9033, -0.0636, -0.5514, 0.9082 },
    };

    [Theory]
    [MemberData(nameof(SharmaPairs))]
    public void DeltaE2000_MatchesTheSharmaTestData(double l1, double a1, double b1, double l2, double a2, double b2, double expected)
    {
        Assert.Equal(expected, DeltaE2000.Between(l1, a1, b1, l2, a2, b2), 4);
        Assert.Equal(expected, DeltaE2000.Between(l2, a2, b2, l1, a1, b1), 4);
    }

    [Fact]
    public void Compare_IdenticalImagesScoreZero()
    {
        RgbRaster image = Noise(32, 24, seed: 1);
        DeltaEResult result = DeltaEResult.Compare(image, image);
        Assert.Equal(0, result.Mean);
        Assert.Equal(0, result.P95);
        Assert.True(result.IsWithin());
    }

    [Fact]
    public void Compare_ABrightnessShiftIsMeasuredAndCanFailTheLimits()
    {
        RgbRaster image = Noise(32, 24, seed: 2);
        var darker = new RgbRaster(32, 24, Array.ConvertAll(image.Samples, s => (ushort)(s * 0.5)));
        DeltaEResult result = DeltaEResult.Compare(image, darker);
        Assert.True(result.Mean > DeltaEResult.DefaultMaxMean, result.ToString());
        Assert.False(result.IsWithin());
        Assert.True(result.IsWithin(maxMean: 100, maxP95: 100));
    }

    [Fact]
    public void Compare_RejectsDifferentSizes()
        => Assert.Throws<ArgumentException>(() => DeltaEResult.Compare(Noise(32, 24, 1), Noise(24, 24, 1)));

    [Fact]
    public void Compare_HasTheKnownDifferenceBetweenWhiteAndBlack()
    {
        var white = new RgbRaster(8, 8, Array.ConvertAll(new ushort[8 * 8 * 3], _ => ushort.MaxValue));
        var black = new RgbRaster(8, 8, new ushort[8 * 8 * 3]);
        Assert.Equal(100, DeltaEResult.Compare(white, black).Mean, 2);
    }

    [Fact]
    public void BoxDownscale_AveragesBlocksAndDropsTheRemainder()
    {
        var raster = new RgbRaster(5, 4, new ushort[5 * 4 * 3]);
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 5; x++)
            {
                raster[y, x, RgbChannel.Red] = (ushort)((y < 2 ? 0 : 100) + (x % 2 == 0 ? 0 : 10));
            }
        }

        RgbRaster small = raster.BoxDownscale(2);
        Assert.Equal((2, 2), (small.Width, small.Height));
        Assert.Equal(5, small[0, 0, RgbChannel.Red]);
        Assert.Equal(105, small[1, 1, RgbChannel.Red]);
    }

    [Fact]
    public void Psnr_IsInfiniteForIdenticalImagesAndMatchesTheDefinitionOtherwise()
    {
        RgbRaster image = Noise(16, 16, seed: 3);
        Assert.Equal(double.PositiveInfinity, PsnrResult.Compare(image, image).Overall);

        var offset = new RgbRaster(16, 16, (ushort[])image.Samples.Clone());
        for (int i = 0; i < offset.Samples.Length; i += 3)
        {
            offset.Samples[i] = (ushort)Math.Min(ushort.MaxValue, offset.Samples[i] + 257);
        }

        // Some samples may clip, so use the exact error rather than assuming 257 everywhere.
        double sum = 0;
        for (int i = 0; i < offset.Samples.Length; i++)
        {
            double d = offset.Samples[i] - image.Samples[i];
            sum += d * d;
        }

        PsnrResult result = PsnrResult.Compare(image, offset);
        Assert.Equal(10 * Math.Log10(65535.0 * 65535.0 / (sum / offset.Samples.Length)), result.Overall, 6);
        Assert.Equal(double.PositiveInfinity, result.Green);
        Assert.Equal(double.PositiveInfinity, result.Blue);
        Assert.True(result.Red < 50 && result.Red > 40, result.Red.ToString());
    }

    private static RgbRaster Noise(int width, int height, int seed)
    {
        var random = new Random(seed);
        var samples = new ushort[width * height * 3];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (ushort)random.Next(0, 65536);
        }

        return new RgbRaster(width, height, samples);
    }
}
