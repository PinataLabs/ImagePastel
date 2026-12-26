// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Compressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes hand-built bilevel TIFF files with FillOrder 2, where the bits of each byte of a strip are reversed.
/// The fax compressions have their own tests.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderFillOrderTests
{
    private const int Width = 61;

    private const int Height = 20;

    private const int BytesPerRow = (Width + 7) / 8;

    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.PackBits)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.Deflate)]
    [InlineData(TiffCompression.OldDeflate)]
    public void Decode_FillOrder2_GivesTheBitsOfTheRows(TiffCompression compression)
    {
        byte[] rows = CreateRows();
        foreach (int rowsPerStrip in new[] { Height, 8, 1 })
        {
            foreach (bool bigEndian in new[] { false, true })
            {
                byte[] tiff = CreateTiff(rows, rowsPerStrip, compression, TiffFillOrder.LeastSignificantBitFirst, bigEndian);

                using var image = Image.Load<L8>(tiff);

                Assert.Equal(new Size(Width, Height), Image.Identify(tiff).Size());
                for (int y = 0; y < Height; y++)
                {
                    for (int x = 0; x < Width; x++)
                    {
                        int bit = (rows[(y * BytesPerRow) + (x / 8)] >> (7 - (x % 8))) & 1;
                        Assert.Equal(bit * 255, image[x, y].PackedValue);
                    }
                }
            }
        }
    }

    // The strips are A, B, A, B, where each pair has one place in the file.
    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.PackBits)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.Deflate)]
    public void Decode_FillOrder2WithStripsThatShareData_GivesTheSamePixelsForBoth(TiffCompression compression)
    {
        const int rowsPerStrip = Height / 4;
        byte[] rows = CreateRows();
        rows.AsSpan(0, rows.Length / 2).CopyTo(rows.AsSpan(rows.Length / 2));
        byte[] tiff = CreateTiff(rows, rowsPerStrip, compression, TiffFillOrder.LeastSignificantBitFirst);
        using Image<L8> expected = Image.Load<L8>(CreateTiff(rows, rowsPerStrip, compression, TiffFillOrder.MostSignificantBitFirst));

        // The builder writes the strips one after the other from byte 8.
        uint length = (uint)Encode(rows.AsSpan(0, rows.Length / 4).ToArray(), compression).Length;
        uint second = 8 + length;
        uint third = second + (uint)Encode(rows.AsSpan(rows.Length / 4, rows.Length / 4).ToArray(), compression).Length;
        byte[] offsets = new uint[] { 8, second, third, third + length }.SelectMany(BitConverter.GetBytes).ToArray();
        int position = tiff.AsSpan().IndexOf(offsets);
        BitConverter.GetBytes(8u).CopyTo(tiff, position + 8);
        BitConverter.GetBytes(second).CopyTo(tiff, position + 12);
        tiff.AsSpan((int)third, (int)(third - 8)).Fill(0xFF);

        using Image<L8> actual = Image.Load<L8>(tiff);

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Fact]
    public void Decode_FillOrder2WithAnUncompressedStripOfSeveralBands_ReversesEveryBand()
    {
        // The strip has 16.4 MiB, and is read in bands of up to 16 MiB.
        const int bytesPerRow = 8192;
        const int height = 2100;
        byte[] rows = new byte[bytesPerRow * height];
        for (int y = 0; y < height; y++)
        {
            rows[(y * bytesPerRow) + (y % bytesPerRow)] = 0x40;
        }

        byte[] tiff = CreateTiff(rows, height, TiffCompression.None, TiffFillOrder.LeastSignificantBitFirst, width: bytesPerRow * 8);

        using Image<L8> image = Image.Load<L8>(tiff);

        for (int y = 0; y < height; y++)
        {
            Assert.Equal((y * 8) + 1, image.Frames.RootFrame.PixelBuffer.DangerousGetRowSpan(y).IndexOf(new L8(255)));
        }
    }

    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.PackBits)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.Deflate)]
    public void Decode_DamagedStripWithFillOrder2_GivesTheResultOfFillOrder1(TiffCompression compression)
    {
        byte[] strip = Encode(CreateRows(), compression);
        var random = new Random(503);
        for (int i = 0; i < 200; i++)
        {
            byte[] damaged = strip.AsSpan(0, random.Next(strip.Length + 1)).ToArray();
            if (damaged.Length > 0 && i % 2 == 0)
            {
                damaged[random.Next(damaged.Length)] ^= (byte)(1 << random.Next(8));
            }

            string expected = Describe(CreateTiff(new[] { damaged }, Height, compression, TiffFillOrder.MostSignificantBitFirst, false, Width, Height));
            string actual = Describe(CreateTiff(new[] { ReverseBits(damaged) }, Height, compression, TiffFillOrder.LeastSignificantBitFirst, false, Width, Height));

            Assert.Equal(expected, actual);
        }

        static string Describe(byte[] tiff)
        {
            try
            {
                using Image<L8> image = Image.Load<L8>(tiff);
                var pixels = new byte[Width * Height];
                image.CopyPixelDataTo(pixels);
                return Convert.ToHexString(pixels);
            }
            catch (InvalidImageContentException ex)
            {
                return ex.GetType().Name;
            }
        }
    }

    private static byte[] CreateRows()
    {
        byte[] rows = new byte[BytesPerRow * Height];
        new Random(503).NextBytes(rows);

        // PackBits and LZW code a run of equal bytes differently from random ones.
        rows.AsSpan(BytesPerRow * 9, BytesPerRow * 3).Fill(0xE8);
        return rows;
    }

    private static byte[] CreateTiff(byte[] rows, int rowsPerStrip, TiffCompression compression, TiffFillOrder fillOrder, bool bigEndian = false, int width = Width)
    {
        int bytesPerRow = (width + 7) / 8;
        byte[][] strips = rows.Chunk(rowsPerStrip * bytesPerRow)
            .Select(strip => Encode(strip, compression))
            .Select(strip => fillOrder == TiffFillOrder.LeastSignificantBitFirst ? ReverseBits(strip) : strip)
            .ToArray();
        return CreateTiff(strips, rowsPerStrip, compression, fillOrder, bigEndian, width, rows.Length / bytesPerRow);
    }

    private static byte[] CreateTiff(byte[][] strips, int rowsPerStrip, TiffCompression compression, TiffFillOrder fillOrder, bool bigEndian, int width, int height)
        => new TiffTestFileBuilder(bigEndian)
            .AddPage(strips)
            .AddLong(ExifTagValue.ImageWidth, (uint)width)
            .AddLong(ExifTagValue.ImageLength, (uint)height)
            .AddShort(ExifTagValue.BitsPerSample, 1)
            .AddShort(ExifTagValue.Compression, (ushort)compression)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.BlackIsZero)
            .AddShort(ExifTagValue.FillOrder, (ushort)fillOrder)
            .AddShort(ExifTagValue.SamplesPerPixel, 1)
            .AddLong(ExifTagValue.RowsPerStrip, (uint)rowsPerStrip)
            .Build();

    private static byte[] Encode(byte[] rows, TiffCompression compression)
    {
        using var stream = new MemoryStream();
        switch (compression)
        {
            case TiffCompression.PackBits:
                var packed = new byte[(rows.Length * 2) + 2];
                return packed.AsSpan(0, PackBitsWriter.PackBits(rows, packed)).ToArray();
            case TiffCompression.Lzw:
                using (var encoder = new TiffLzwEncoder(Configuration.Default.MemoryAllocator))
                {
                    encoder.Encode(rows, stream);
                }

                return stream.ToArray();
            case TiffCompression.Deflate:
            case TiffCompression.OldDeflate:
                using (var zlib = new ZLibStream(stream, CompressionLevel.Fastest, leaveOpen: true))
                {
                    zlib.Write(rows);
                }

                return stream.ToArray();
            default:
                return rows;
        }
    }

    private static byte[] ReverseBits(byte[] data)
        => data.Select(b => (byte)Enumerable.Range(0, 8).Where(bit => (b & (1 << bit)) != 0).Sum(bit => 0x80 >> bit)).ToArray();
}
