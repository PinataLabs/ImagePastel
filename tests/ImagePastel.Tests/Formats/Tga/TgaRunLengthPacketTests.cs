// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tga;

[Trait("Format", "Tga")]
public class TgaRunLengthPacketTests
{
    private const int HeaderSize = 18;

    // These colors do not change with 16 bits per pixel.
    private static readonly Rgba32 Black = new(0, 0, 0);

    private static readonly Rgba32 White = new(255, 255, 255);

    public static readonly TheoryData<TgaBitsPerPixel, int> DepthsAndWidths = new MatrixTheoryData<TgaBitsPerPixel, int>(
        [TgaBitsPerPixel.Pixel8, TgaBitsPerPixel.Pixel16, TgaBitsPerPixel.Pixel24, TgaBitsPerPixel.Pixel32],
        [1, 20, 128, 129, 200]);

    [Theory]
    [InlineData(TestImages.Tga.Bit15, TgaCompression.None)]
    [InlineData(TestImages.Tga.Bit15, TgaCompression.RunLength)]
    [InlineData(TestImages.Tga.Bit15Rle, TgaCompression.None)]
    [InlineData(TestImages.Tga.Bit15Rle, TgaCompression.RunLength)]
    public void Encode_ImageFrom15BitFile_KeepsPixels(string file, TgaCompression compression)
    {
        using Image<Rgba32> expected = Image.Load<Rgba32>(TestFile.Create(file).Bytes);
        using MemoryStream stream = new();
        expected.SaveAsTga(stream, new TgaEncoder { Compression = compression });

        using Image<Rgba32> actual = Image.Load<Rgba32>(stream.ToArray());
        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    // The image types are run-length encoded true color and gray. Both are read as indices here.
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public void Decode_RunLengthIndicesWithAnotherImageType_GivesColorsOfEntries(byte imageType)
    {
        byte[] data = [0, 1, imageType, 0, 0, 2, 0, 24, 0, 0, 0, 0, 3, 0, 1, 0, 8, 0x20, 1, 2, 3, 4, 5, 6, 0x81, 1, 0x00, 0];

        using Image<Rgb24> image = Image.Load<Rgb24>(data);

        Assert.Equal(new Rgb24(6, 5, 4), image[0, 0]);
        Assert.Equal(new Rgb24(6, 5, 4), image[1, 0]);
        Assert.Equal(new Rgb24(3, 2, 1), image[2, 0]);
    }

    [Theory]
    [MemberData(nameof(DepthsAndWidths))]
    public void Encode_RowsOfOneColor_PacketsEndInTheirRow(TgaBitsPerPixel bitsPerPixel, int width)
    {
        using Image<Rgba32> image = new(width, 3, White);

        AssertPacketsEndInTheirRow(Encode(image, bitsPerPixel), bitsPerPixel, width, 3);
        AssertRoundTrip(image, bitsPerPixel);
    }

    [Theory]
    [MemberData(nameof(DepthsAndWidths))]
    public void Encode_RowStartsWithLastColorOfRowBefore_PacketsEndInTheirRow(TgaBitsPerPixel bitsPerPixel, int width)
    {
        // The color changes in the middle of each row, and not between the rows.
        using Image<Rgba32> image = new(width, 4);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                image[x, y] = (x < width / 2) == (y % 2 == 0) ? Black : White;
            }
        }

        AssertPacketsEndInTheirRow(Encode(image, bitsPerPixel), bitsPerPixel, width, 4);
        AssertRoundTrip(image, bitsPerPixel);
    }

    // Versions up to 3.1.0 wrote such packets.
    [Theory]
    [InlineData(TgaBitsPerPixel.Pixel8)]
    [InlineData(TgaBitsPerPixel.Pixel16)]
    [InlineData(TgaBitsPerPixel.Pixel24)]
    [InlineData(TgaBitsPerPixel.Pixel32)]
    public void Decode_PacketCrossesRows_GivesPixels(TgaBitsPerPixel bitsPerPixel)
    {
        int bytesPerPixel = (int)bitsPerPixel / 8;
        byte[] black = new byte[bytesPerPixel];
        black[^1] = bitsPerPixel is TgaBitsPerPixel.Pixel32 ? byte.MaxValue : bitsPerPixel is TgaBitsPerPixel.Pixel16 ? (byte)0x80 : (byte)0;
        byte[] white = new byte[bytesPerPixel];
        white.AsSpan().Fill(byte.MaxValue);
        byte alphaBits = bitsPerPixel is TgaBitsPerPixel.Pixel32 ? (byte)8 : bitsPerPixel is TgaBitsPerPixel.Pixel16 ? (byte)1 : (byte)0;
        byte imageType = bitsPerPixel is TgaBitsPerPixel.Pixel8 ? (byte)11 : (byte)10;

        // 4 black pixels and 5 white pixels in 3 rows of 3 pixels.
        byte[] data =
        [
            0, 0, imageType, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0, 3, 0, (byte)bitsPerPixel, (byte)(0x20 | alphaBits),
            0x80 | 3, .. black,
            0x80 | 4, .. white
        ];

        using Image<Rgba32> image = Image.Load<Rgba32>(data);

        for (int i = 0; i < 9; i++)
        {
            Assert.Equal(i < 4 ? Black : White, image[i % 3, i / 3]);
        }
    }

    private static byte[] Encode(Image<Rgba32> image, TgaBitsPerPixel bitsPerPixel)
    {
        using MemoryStream stream = new();
        image.SaveAsTga(stream, new TgaEncoder { BitsPerPixel = bitsPerPixel, Compression = TgaCompression.RunLength });
        return stream.ToArray();
    }

    private static void AssertPacketsEndInTheirRow(byte[] data, TgaBitsPerPixel bitsPerPixel, int width, int height)
    {
        int position = HeaderSize;
        for (int y = 0; y < height; y++)
        {
            int rowPixels = 0;
            while (rowPixels < width)
            {
                byte packetHeader = data[position];
                int pixelCount = (packetHeader & 127) + 1;
                rowPixels += pixelCount;
                position += 1 + ((packetHeader > 127 ? 1 : pixelCount) * (int)bitsPerPixel / 8);
            }

            Assert.Equal(width, rowPixels);
        }

        Assert.Equal(data.Length, position);
    }

    private static void AssertRoundTrip(Image<Rgba32> image, TgaBitsPerPixel bitsPerPixel)
    {
        using Image<Rgba32> decoded = Image.Load<Rgba32>(Encode(image, bitsPerPixel));

        Assert.Equal(image.Size(), decoded.Size());
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                Assert.Equal(image[x, y], decoded[x, y]);
            }
        }
    }
}
