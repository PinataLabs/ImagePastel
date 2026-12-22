// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Numerics;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for the precision of 12-bit frames (#472).
/// </summary>
[Trait("Format", "Jpg")]
public partial class JpegDecoderTests
{
    private const int TwelveBitWidth = 131;
    private const int TwelveBitHeight = 45;

    [Theory]
    [InlineData(SubsampledScans.OneScan)]
    [InlineData(SubsampledScans.ScanPerComponent)]
    [InlineData(SubsampledScans.Progressive)]
    public void Decode_12BitGrayscale_KeepsThePrecisionThatThePixelFormatHolds(SubsampledScans scans)
    {
        // Flat blocks with a quantization step of 8 hold the samples 2048 + DC, which are one 12-bit level apart.
        byte[] data = BuildSubsampledJpeg(SubsampledColour.YCbCr, "11", TwelveBitWidth, TwelveBitHeight, scans, precision: 12, acCount: 0, quantization: 8);

        AssertGraySamples<Rgb48>(data, 65535);
        AssertGraySamples<Rgba64>(data, 65535);
        AssertGraySamples<L16>(data, 65535);
        AssertGraySamples<La32>(data, 65535);
        AssertGraySamples<RgbaVector>(data, 4095);
        AssertGraySamples<HalfVector4>(data, 4095);

        AssertGraySamples<Rgb24>(data, 255);
        AssertGraySamples<Rgba32>(data, 255);
        AssertGraySamples<L8>(data, 255);
    }

    [Theory]
    [InlineData(SubsampledColour.Rgb, 8)]
    [InlineData(SubsampledColour.Rgb, 128)]
    [InlineData(SubsampledColour.YCbCr, 8)]
    [InlineData(SubsampledColour.YCbCr, 128)]
    [InlineData(SubsampledColour.Cmyk, 8)]
    [InlineData(SubsampledColour.Cmyk, 128)]
    [InlineData(SubsampledColour.Ycck, 8)]
    [InlineData(SubsampledColour.Ycck, 128)]
    public void Decode_12BitColour_KeepsThePrecisionThatThePixelFormatHolds(SubsampledColour colour, int quantization)
    {
        string sampling = colour is SubsampledColour.Cmyk or SubsampledColour.Ycck ? "11 11 11 11" : "11 11 11";
        byte[] data = BuildSubsampledJpeg(colour, sampling, TwelveBitWidth, TwelveBitHeight, precision: 12, acCount: 0, quantization: quantization);

        using Image<Rgb48> wide = Image.Load<Rgb48>(data);
        using Image<Rgb24> narrow = Image.Load<Rgb24>(data);
        for (int y = 0; y < TwelveBitHeight; y++)
        {
            for (int x = 0; x < TwelveBitWidth; x++)
            {
                double[] stored = Enumerable.Range(0, 4).Select(c => (double)TwelveBitSample(c, x, y, quantization)).ToArray();
                (double r, double g, double b) = ExpectedRgb(colour, stored);

                // The converter works in single precision, so an exact half can round either way.
                Rgb48 actual = wide[x, y];
                Assert.InRange(actual.R - (r * 65535), -0.51, 0.51);
                Assert.InRange(actual.G - (g * 65535), -0.51, 0.51);
                Assert.InRange(actual.B - (b * 65535), -0.51, 0.51);

                Rgb24 actual24 = narrow[x, y];
                Assert.InRange(actual24.R - (r * 255), -0.51, 0.51);
                Assert.InRange(actual24.G - (g * 255), -0.51, 0.51);
                Assert.InRange(actual24.B - (b * 255), -0.51, 0.51);
            }
        }
    }

    [Fact]
    public void Decode_12BitFrame_ClampsColoursOutsideTheRange()
    {
        byte[] data = BuildSubsampledJpeg(SubsampledColour.YCbCr, "11 11 11", TwelveBitWidth, TwelveBitHeight, precision: 12, acCount: 0, quantization: 128);

        // HalfVector4 can hold values outside its nominal range, so it shows a missing clamp.
        using Image<HalfVector4> image = Image.Load<HalfVector4>(data);
        Vector4 min = Vector4.One;
        Vector4 max = Vector4.Zero;
        for (int y = 0; y < TwelveBitHeight; y++)
        {
            for (int x = 0; x < TwelveBitWidth; x++)
            {
                min = Vector4.Min(min, image[x, y].ToScaledVector4());
                max = Vector4.Max(max, image[x, y].ToScaledVector4());
            }
        }

        Assert.Equal(new Vector4(0, 0, 0, 1), min);
        Assert.Equal((1F, 1F), (max.X, max.Z));
        Assert.InRange(max.Y, 0F, 1F);
    }

    private static void AssertGraySamples<TPixel>(byte[] data, int levels)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = Image.Load<TPixel>(data);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                // The converter works in single precision, so an exact half can round either way.
                double expected = TwelveBitSample(0, x, y, quantization: 8) / 4095D * levels;
                Vector4 actual = image[x, y].ToScaledVector4();
                Assert.True(Math.Abs((actual.X * (double)levels) - expected) < 0.51, $"{typeof(TPixel).Name} at ({x}, {y}): expected {expected}, got {actual.X * (double)levels}.");
                Assert.Equal(1F, actual.W);
            }
        }
    }

    private static int TwelveBitSample(int component, int x, int y, int quantization)
        => Math.Clamp(2048 + (BlockDc(component, x / 8, y / 8) * quantization / 8), 0, 4095);

    /// <summary>
    /// Converts 12-bit samples to RGB from 0 to 1. The Y'CbCr transform (ITU-T T.871) gives whole samples.
    /// </summary>
    private static (double R, double G, double B) ExpectedRgb(SubsampledColour colour, double[] s)
    {
        const double max = 4095;
        double r = s[0];
        double g = s[1];
        double b = s[2];
        if (colour is SubsampledColour.YCbCr or SubsampledColour.Ycck)
        {
            double cb = s[1] - 2048;
            double cr = s[2] - 2048;
            r = Math.Clamp(Math.Round(s[0] + (1.402 * cr)), 0, max);
            g = Math.Clamp(Math.Round(s[0] - (0.114 * 1.772 / 0.587 * cb) - (0.299 * 1.402 / 0.587 * cr)), 0, max);
            b = Math.Clamp(Math.Round(s[0] + (1.772 * cb)), 0, max);
        }

        switch (colour)
        {
            case SubsampledColour.Cmyk:
                return (r * s[3] / (max * max), g * s[3] / (max * max), b * s[3] / (max * max));
            case SubsampledColour.Ycck:
                return ((max - r) * s[3] / (max * max), (max - g) * s[3] / (max * max), (max - b) * s[3] / (max * max));
            default:
                return (r / max, g / max, b / max);
        }
    }
}
