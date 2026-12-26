// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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
/// Decodes hand-built YCbCr TIFF files without the YCbCrSubsampling entry. TIFF 6.0 gives it the default 2,2, but data
/// that is not subsampled loads too, as it always did.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderSubsamplingTests
{
    public static TheoryData<TiffCompression, bool, int> Layouts
    {
        get
        {
            var data = new TheoryData<TiffCompression, bool, int>();
            foreach (TiffCompression compression in new[] { TiffCompression.None, TiffCompression.PackBits, TiffCompression.Lzw, TiffCompression.Deflate })
            {
                foreach (bool planar in new[] { false, true })
                {
                    data.Add(compression, planar, 1);
                    data.Add(compression, planar, 2);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Decode_WithoutSubsamplingEntry_GivesThePixelsOfTheFileWithTheEntry(TiffCompression compression, bool planar, int subsampling)
    {
        // The last strip of the second and third image is shorter than the others, and has an odd number of rows in the third.
        foreach ((int width, int height, int rowsPerStrip) in new[] { (16, 16, 16), (16, 14, 4), (15, 13, 6) })
        {
            var layout = new Layout(width, height, rowsPerStrip, compression, planar, subsampling);
            byte[] tiff = CreateTiff(layout, hasEntry: false);
            using Image<Rgb24> expected = CreateExpected(layout);
            using Image<Rgb24> withEntry = Image.Load<Rgb24>(CreateTiff(layout, hasEntry: true));
            using Image<Rgb24> actual = Image.Load<Rgb24>(tiff);

            ImageComparer.Exact.VerifySimilarity(expected, withEntry);
            ImageComparer.Exact.VerifySimilarity(expected, actual);
            Assert.Equal(actual.Size(), Image.Identify(tiff).Size());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Decode_WithoutSubsamplingEntryAndWithPredictor_GivesThePixelsOfTheFileWithTheEntry(int subsampling)
    {
        var layout = new Layout(16, 16, 16, TiffCompression.Lzw, false, subsampling) { Predictor = TiffPredictor.Horizontal };

        using Image<Rgb24> expected = CreateExpected(layout);
        using Image<Rgb24> actual = Image.Load<Rgb24>(CreateTiff(layout, hasEntry: false));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.PackBits)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.Deflate)]
    public void Decode_StripWithBytesAfterItsRows_IgnoresThem(TiffCompression compression)
    {
        foreach (int subsampling in new[] { 1, 2 })
        {
            var layout = new Layout(16, 16, 16, compression, false, subsampling) { Padding = 3 };

            using Image<Rgb24> expected = CreateExpected(layout);
            using Image<Rgb24> actual = Image.Load<Rgb24>(CreateTiff(layout, hasEntry: false));

            ImageComparer.Exact.VerifySimilarity(expected, actual);
        }
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Decode_DamagedStripsWithoutSubsamplingEntry_LoadsOrThrowsInvalidImageContentException(TiffCompression compression, bool planar, int subsampling)
    {
        byte[] tiff = CreateTiff(new Layout(16, 16, 8, compression, planar, subsampling), hasEntry: false);
        var random = new Random(510);
        for (int i = 0; i < 200; i++)
        {
            // The strips start at byte 8.
            byte[] damaged = (byte[])tiff.Clone();
            random.NextBytes(damaged.AsSpan(8 + random.Next(60), random.Next(1, 12)));
            try
            {
                Image.Load<Rgb24>(damaged).Dispose();
            }
            catch (InvalidImageContentException)
            {
            }
        }
    }

    // Both pages share a strip that holds rows, but far more bytes that give none. Finding the subsampling reads the strip
    // too, so those bytes count towards the limit even when the data after them is broken.
    [Fact]
    public void Decode_PagesThatShareAStripWithBytesThatGiveNoRows_ThrowsInvalidImageContentException()
    {
        const int pages = 400;
        var strip = new List<byte>();
        for (int i = 0; i < 6; i++)
        {
            strip.Add(0);
            strip.Add(128);
        }

        // Empty stored blocks after the bytes of a subsampled image, and then a block type that does not exist.
        byte[] stored = { 0, 12, 0, 0xF3, 0xFF };
        byte[] data = new byte[] { 0x78, 0x01 }.Concat(stored).Concat(strip)
            .Concat(Enumerable.Repeat(new byte[] { 0, 0, 0, 0xFF, 0xFF }, 40_000).SelectMany(b => b))
            .Append((byte)7).ToArray();
        byte[] tiff = CreateSharedPages(data, pages);

        Exception exception = Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgb24>(tiff));

        Assert.Contains("give no pixels", exception.Message);
    }

    private static byte[] CreateSharedPages(byte[] strip, int pages)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(new byte[] { 0x49, 0x49, 42, 0 });
        int bitsOffset = 8 + strip.Length;
        int directory = bitsOffset + 6;
        writer.Write(directory);
        writer.Write(strip);
        writer.Write(new byte[] { 8, 0, 8, 0, 8, 0 });
        for (int i = 0; i < pages; i++)
        {
            (ushort Tag, ushort Type, int Count, int Value)[] entries =
            {
                (256, 3, 1, 4), (257, 3, 1, 2), (258, 3, 3, bitsOffset), (259, 3, 1, 8), (262, 3, 1, 6), (273, 4, 1, 8), (277, 3, 1, 3), (279, 4, 1, strip.Length),
            };
            directory += 2 + (entries.Length * 12) + 4;
            writer.Write((ushort)entries.Length);
            foreach ((ushort tag, ushort type, int count, int value) in entries)
            {
                writer.Write(tag);
                writer.Write(type);
                writer.Write(count);
                writer.Write(value);
            }

            writer.Write(i == pages - 1 ? 0 : directory);
        }

        return stream.ToArray();
    }

    // Each 2x2 block has one color, so that both layouts give the same pixels.
    private static byte[] ColorAt(int x, int y)
    {
        int block = (x / 2) + ((y / 2) * 3);
        return new[] { (byte)(60 + ((block * 7) % 100)), (byte)(100 + ((block * 5) % 60)), (byte)(100 + ((block * 11) % 60)) };
    }

    private static Image<Rgb24> CreateExpected(Layout layout)
    {
        var image = new Image<Rgb24>(layout.Width, layout.Height);
        for (int y = 0; y < layout.Height; y++)
        {
            for (int x = 0; x < layout.Width; x++)
            {
                byte[] color = ColorAt(x, y);
                double cb = color[1] - 128;
                double cr = color[2] - 128;
                image[x, y] = new Rgb24(ToByte(color[0] + (1.402 * cr)), ToByte(color[0] - (0.114 * 1.772 / 0.587 * cb) - (0.299 * 1.402 / 0.587 * cr)), ToByte(color[0] + (1.772 * cb)));
            }
        }

        return image;

        static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);
    }

    private static byte[] CreateTiff(Layout layout, bool hasEntry)
    {
        var strips = new List<byte[]>();
        for (int plane = 0; plane < (layout.Planar ? 3 : 1); plane++)
        {
            for (int top = 0; top < layout.Height; top += layout.RowsPerStrip)
            {
                byte[] rows = CreateRows(layout, plane, top, Math.Min(layout.RowsPerStrip, layout.Height - top));
                strips.Add(Encode(rows.Concat(new byte[layout.Padding]).ToArray(), layout.Compression));
            }
        }

        TiffTestFileBuilder builder = new TiffTestFileBuilder()
            .AddPage(strips.ToArray())
            .AddLong(ExifTagValue.ImageWidth, (uint)layout.Width)
            .AddLong(ExifTagValue.ImageLength, (uint)layout.Height)
            .AddShort(ExifTagValue.BitsPerSample, 8, 8, 8)
            .AddShort(ExifTagValue.Compression, (ushort)layout.Compression)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.YCbCr)
            .AddShort(ExifTagValue.SamplesPerPixel, 3)
            .AddLong(ExifTagValue.RowsPerStrip, (uint)layout.RowsPerStrip)
            .AddShort(ExifTagValue.PlanarConfiguration, (ushort)(layout.Planar ? TiffPlanarConfiguration.Planar : TiffPlanarConfiguration.Chunky))
            .AddShort(ExifTagValue.Predictor, (ushort)layout.Predictor);

        return (hasEntry ? builder.AddShort(ExifTagValue.YCbCrSubsampling, (ushort)layout.Subsampling, (ushort)layout.Subsampling) : builder).Build();
    }

    private static byte[] CreateRows(Layout layout, int plane, int top, int height)
    {
        int step = layout.Subsampling;
        var rows = new List<byte>();
        for (int y = top; y < top + height; y += layout.Planar && plane == 0 ? 1 : step)
        {
            for (int x = 0; x < layout.Width; x += layout.Planar && plane == 0 ? 1 : step)
            {
                byte[] color = ColorAt(x, y);
                rows.AddRange(layout.Planar ? new[] { color[plane] } : Enumerable.Repeat(color[0], step * step).Concat(color.Skip(1)));
            }

            // The rows of a subsampled luma plane hold whole blocks.
            if (layout.Planar && plane == 0 && layout.Width % step != 0)
            {
                rows.Add(0);
            }
        }

        if (layout.Planar && plane == 0 && height % step != 0)
        {
            rows.AddRange(new byte[(layout.Width + step - 1) / step * step]);
        }

        byte[] bytes = rows.ToArray();
        if (layout.Predictor == TiffPredictor.Horizontal)
        {
            // Pillow and ImageMagick take the bytes of a row of blocks as one row for each line of the blocks.
            int bytesPerRow = (layout.Width + step - 1) / step * ((step * step) + 2) / step;
            for (int i = bytes.Length - 1; i >= 3; i--)
            {
                bytes[i] -= i % bytesPerRow >= 3 ? bytes[i - 3] : (byte)0;
            }
        }

        return bytes;
    }

    private static byte[] Encode(byte[] data, TiffCompression compression)
    {
        using var stream = new MemoryStream();
        switch (compression)
        {
            case TiffCompression.PackBits:
                var packed = new byte[(data.Length * 2) + 2];
                return packed.AsSpan(0, PackBitsWriter.PackBits(data, packed)).ToArray();
            case TiffCompression.Lzw:
                using (var encoder = new TiffLzwEncoder(Configuration.Default.MemoryAllocator))
                {
                    encoder.Encode(data, stream);
                }

                return stream.ToArray();
            case TiffCompression.Deflate:
                using (var zlib = new ZLibStream(stream, CompressionLevel.Fastest, leaveOpen: true))
                {
                    zlib.Write(data);
                }

                return stream.ToArray();
            default:
                return data;
        }
    }

    private sealed record Layout(int Width, int Height, int RowsPerStrip, TiffCompression Compression, bool Planar, int Subsampling)
    {
        public TiffPredictor Predictor { get; init; } = TiffPredictor.None;

        // The number of bytes after the rows of each strip.
        public int Padding { get; init; }
    }
}
