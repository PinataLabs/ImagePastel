// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// Files whose W + N - NW leaves the 32-bit range, which selects the context of a sample. For some trees it is clamped,
/// for others it wraps. djxl gives the samples that these tests expect.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlClampedGradientFileTests
{
    private static string InputDirectory => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, "Jxl", "Generated", "clamped_gradient");

    // Lossless files of cjxl, from 32-bit float samples of which some are 2.0 or more.
    [Theory]
    [InlineData("float_wrong_pixels", 9, 9)]
    [InlineData("float_refused", 16, 8)]
    public void Decode_FloatSamples_GivesTheSource(string name, int width, int height)
    {
        ReadOnlySpan<byte> source = File.ReadAllBytes(Path.Combine(InputDirectory, name + ".pfm"));
        ReadOnlySpan<byte> header = Encoding.ASCII.GetBytes($"Pf\n{width} {height}\n-1.0\n");
        Assert.True(source.StartsWith(header));
        ReadOnlySpan<float> samples = MemoryMarshal.Cast<byte, float>(source.Slice(header.Length));

        using Image<RgbaVector> image = Load<RgbaVector>(name);

        Assert.Equal((width, height), (image.Width, image.Height));
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // The rows of a PFM file go from the bottom up, and the pixel type holds 0 to 1.
                float expected = Math.Clamp(samples[((height - 1 - y) * width) + x], 0, 1);
                Assert.Equal(new RgbaVector(expected, expected, expected), image[x, y]);
            }
        }
    }

    // A black image with a disc of 8.0, as the sun in a photo of high dynamic range.
    [Fact]
    public void Decode_FloatDisc_GivesTheSource()
    {
        using Image<RgbaVector> image = Load<RgbaVector>("float_disc");

        Assert.Equal((400, 300), (image.Width, image.Height));
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                float expected = ((x - 200) * (x - 200)) + ((y - 150) * (y - 150)) < 2500 ? 1 : 0;
                Assert.Equal(new RgbaVector(expected, expected, expected), image[x, y]);
            }
        }
    }

    // The trees are those of make_clamped_gradient.py.
    [Theory]
    [InlineData("gradient_only")]
    [InlineData("split_8190")]
    [InlineData("split_minus_8193")]
    [InlineData("other_group_differs")]
    [InlineData("split_8191")]
    [InlineData("split_minus_8194")]
    [InlineData("leaf_west")]
    [InlineData("leaf_offset")]
    [InlineData("split_row")]
    [InlineData("channels_differ")]
    [InlineData("channels_differ_shared")]
    public void Decode_HandBuiltTree_GivesTheSource(string name)
    {
        using Image<Rgb24> expected = Image.Load<Rgb24>(Path.Combine(InputDirectory, name + ".ppm"));

        using Image<Rgb24> image = Load<Rgb24>(name);

        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                Assert.Equal(expected[x, y], image[x, y]);
            }
        }
    }

    private static Image<TPixel> Load<TPixel>(string name)
        where TPixel : unmanaged, IPixel<TPixel>
        => Image.Load<TPixel>(Path.Combine(InputDirectory, name + ".jxl"));
}
