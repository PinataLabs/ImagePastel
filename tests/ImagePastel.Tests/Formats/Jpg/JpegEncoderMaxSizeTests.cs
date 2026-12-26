// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for images at the largest side that a JPEG frame header can hold (#518).
/// </summary>
[Trait("Format", "Jpg")]
public class JpegEncoderMaxSizeTests
{
    [Theory]
    [InlineData(65535, 1, JpegColorType.Luminance)]
    [InlineData(1, 65535, JpegColorType.Luminance)]
    [InlineData(65535, 1, JpegColorType.YCbCrRatio444)]
    [InlineData(1, 65535, JpegColorType.YCbCrRatio444)]
    [InlineData(65535, 17, JpegColorType.YCbCrRatio420)]
    [InlineData(17, 65535, JpegColorType.YCbCrRatio420)]
    [InlineData(65535, 1, JpegColorType.Rgb)]
    [InlineData(1, 65535, JpegColorType.Rgb)]
    public void Encode_SideOf65535_LoadsWithTheSamePixels(int width, int height, JpegColorType colorType)
    {
        using var image = new Image<Rgb24>(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                image[x, y] = Gradient(x, y);
            }
        }

        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder { ColorType = colorType, Quality = 100 });
        stream.Position = 0;
        using var decoded = Image.Load<Rgb24>(stream);

        Assert.Equal(new Size(width, height), decoded.Size());
        int maxDifference = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int expected = Gradient(x, y).R;
                Rgb24 actual = decoded[x, y];
                maxDifference = Math.Max(maxDifference, Math.Abs(actual.R - expected));
                maxDifference = Math.Max(maxDifference, Math.Abs(actual.G - expected));
                maxDifference = Math.Max(maxDifference, Math.Abs(actual.B - expected));
            }
        }

        Assert.InRange(maxDifference, 0, 3);
    }

    [Theory]
    [InlineData(65536, 1)]
    [InlineData(1, 65536)]
    public void Encode_SideOf65536_ThrowsImageFormatException(int width, int height)
    {
        using var image = new Image<L8>(width, height);
        using var stream = new MemoryStream();

        Assert.Throws<ImageFormatException>(() => image.SaveAsJpeg(stream));
        Assert.Equal(0, stream.Length);
    }

    // Changes over the whole side, so that a block at the wrong place is seen.
    private static Rgb24 Gradient(int x, int y)
    {
        byte value = (byte)((x + y) >> 8);
        return new Rgb24(value, value, value);
    }
}
