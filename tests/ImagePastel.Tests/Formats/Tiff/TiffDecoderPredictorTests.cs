// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Compressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;
using static PinataLabs.ImagePastel.Formats.Tiff.Constants.TiffPhotometricInterpretation;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes hand-built TIFF files with a horizontal predictor. Each file must give the pixels of the same samples
/// stored without a predictor.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderPredictorTests
{
    private const int Height = 5;

    private const int RowsPerStrip = 2;

    public static TheoryData<TiffPhotometricInterpretation, int, int, ushort> Layouts => new()
    {
        { BlackIsZero, 1, 8, 0 },
        { BlackIsZero, 1, 16, 0 },
        { BlackIsZero, 1, 32, 0 },
        { WhiteIsZero, 1, 8, 0 },
        { WhiteIsZero, 1, 16, 0 },
        { WhiteIsZero, 1, 32, 0 },
        { PaletteColor, 1, 8, 0 },
        { PaletteColor, 1, 16, 0 },
        { Rgb, 3, 8, 0 },
        { Rgb, 3, 16, 0 },
        { Rgb, 3, 32, 0 },
        { Rgb, 4, 8, 1 },
        { Rgb, 4, 8, 2 },
        { Rgb, 4, 16, 1 },
        { Rgb, 4, 16, 2 },
        { Rgb, 4, 32, 1 },
        { Rgb, 4, 32, 2 },
        { Separated, 4, 8, 0 },
        { Separated, 4, 16, 0 },
        { YCbCr, 3, 8, 0 },
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Decode_HorizontalPredictor_GivesThePixelsOfTheFileWithoutPredictor(TiffPhotometricInterpretation photometric, int samples, int bits, ushort extraSample)
    {
        foreach (bool planar in new[] { false, true })
        {
            foreach (bool bigEndian in new[] { false, true })
            {
                var layout = new Layout(photometric, samples, bits) { Planar = planar, BigEndian = bigEndian, ExtraSample = extraSample };
                VerifyPredictor(layout);
                VerifyPredictor(layout with { Compression = TiffCompression.Deflate, RowsPerStrip = Height });
            }
        }
    }

    // The predictor works on the bits of the floating point samples, as in the files of Pillow and ImageMagick.
    [Theory]
    [InlineData(BlackIsZero, 1)]
    [InlineData(WhiteIsZero, 1)]
    [InlineData(Rgb, 3)]
    [InlineData(Rgb, 4)]
    public void Decode_HorizontalPredictorOnFloatSamples_GivesThePixelsOfTheFileWithoutPredictor(TiffPhotometricInterpretation photometric, int samples)
    {
        VerifyPredictor(new Layout(photometric, samples, 32) { Float = true });
        VerifyPredictor(new Layout(photometric, samples, 32) { Float = true, BigEndian = true });
    }

    // Pillow and ImageMagick take the bytes of a row of blocks as one row for each line of the blocks, and differ
    // each byte from the third byte before it. The widths are those where such a row is a whole number of three bytes.
    [Theory]
    [InlineData(2, 2, 7)]
    [InlineData(2, 2, 8)]
    [InlineData(2, 1, 11)]
    [InlineData(4, 1, 7)]
    [InlineData(4, 2, 11)]
    [InlineData(4, 4, 7)]
    public void Decode_HorizontalPredictorOnSubsampledYCbCr_GivesThePixelsOfTheFileWithoutPredictor(int horizontal, int vertical, int width)
        => VerifyPredictor(new Layout(YCbCr, 3, 8) { Width = width, Horizontal = horizontal, Vertical = vertical, RowsPerStrip = Height });

    [Theory]
    [InlineData(BlackIsZero, 1, 1)]
    [InlineData(BlackIsZero, 1, 2)]
    [InlineData(BlackIsZero, 1, 4)]
    [InlineData(BlackIsZero, 1, 12)]
    [InlineData(BlackIsZero, 1, 24)]
    [InlineData(WhiteIsZero, 1, 1)]
    [InlineData(WhiteIsZero, 1, 4)]
    [InlineData(WhiteIsZero, 1, 24)]
    [InlineData(PaletteColor, 1, 1)]
    [InlineData(PaletteColor, 1, 4)]
    [InlineData(PaletteColor, 1, 12)]
    [InlineData(Rgb, 3, 4)]
    [InlineData(Rgb, 3, 10)]
    [InlineData(Rgb, 4, 12)]
    [InlineData(Rgb, 3, 24)]
    [InlineData(Rgb, 3, 4, true)]
    [InlineData(Rgb, 4, 12, true)]
    [InlineData(Rgb, 3, 24, true)]
    public void Decode_HorizontalPredictorOnOtherBitDepth_ThrowsNotSupportedException(TiffPhotometricInterpretation photometric, int samples, int bits, bool planar = false)
    {
        var layout = new Layout(photometric, samples, bits) { Planar = planar };

        Load(CreateTiff(layout, TiffPredictor.None)).Dispose();
        Assert.Throws<NotSupportedException>(() => Load(CreateTiff(layout, TiffPredictor.Horizontal)));

        // A row of one pixel has no differences.
        VerifyPredictor(layout with { Width = 1 });
    }

    [Theory]
    [InlineData(2, 1, 8, false)] // Four blocks of 4 bytes, which is not a whole number of three bytes.
    [InlineData(4, 2, 8, false)]
    [InlineData(2, 2, 8, true)]
    public void Decode_HorizontalPredictorOnSubsampledYCbCrWithoutKnownLayout_ThrowsNotSupportedException(int horizontal, int vertical, int width, bool planar)
    {
        var layout = new Layout(YCbCr, 3, 8) { Width = width, Horizontal = horizontal, Vertical = vertical, Planar = planar };

        Load(CreateTiff(layout, TiffPredictor.None)).Dispose();
        Assert.Throws<NotSupportedException>(() => Load(CreateTiff(layout, TiffPredictor.Horizontal)));
    }

    private static void VerifyPredictor(Layout layout)
    {
        using Image<Rgba64> expected = Load(CreateTiff(layout, TiffPredictor.None));
        using Image<Rgba64> actual = Load(CreateTiff(layout, TiffPredictor.Horizontal));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    private static Image<Rgba64> Load(byte[] tiff) => Image.Load<Rgba64>(tiff);

    internal static byte[] CreateTiff(Layout layout, TiffPredictor predictor)
    {
        var random = new Random(505);
        int strips = (Height + layout.RowsPerStrip - 1) / layout.RowsPerStrip;
        byte[][] data = Enumerable.Range(0, (layout.Planar ? layout.Samples : 1) * strips)
            .Select(i => CreateStrip(layout, i / strips, Math.Min(layout.RowsPerStrip, Height - ((i % strips) * layout.RowsPerStrip)), predictor, random))
            .ToArray();

        TiffTestFileBuilder builder = new TiffTestFileBuilder(layout.BigEndian)
            .AddPage(data)
            .AddLong(ExifTagValue.ImageWidth, (uint)layout.Width)
            .AddLong(ExifTagValue.ImageLength, Height)
            .AddShort(ExifTagValue.BitsPerSample, Enumerable.Repeat((ushort)layout.Bits, layout.Samples).ToArray())
            .AddShort(ExifTagValue.Compression, (ushort)layout.Compression)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)layout.Photometric)
            .AddShort(ExifTagValue.SamplesPerPixel, (ushort)layout.Samples)
            .AddLong(ExifTagValue.RowsPerStrip, (uint)layout.RowsPerStrip)
            .AddShort(ExifTagValue.PlanarConfiguration, (ushort)(layout.Planar ? TiffPlanarConfiguration.Planar : TiffPlanarConfiguration.Chunky))
            .AddShort(ExifTagValue.Predictor, (ushort)predictor);

        if (layout.Photometric == Rgb && layout.Samples == 4)
        {
            builder.AddShort(ExifTagValue.ExtraSamples, layout.ExtraSample);
        }

        if (layout.Photometric == YCbCr)
        {
            builder.AddShort(ExifTagValue.YCbCrSubsampling, (ushort)layout.Horizontal, (ushort)layout.Vertical);
        }

        if (layout.Photometric == PaletteColor)
        {
            builder.AddShort(ExifTagValue.ColorMap, Enumerable.Range(0, 3 << layout.Bits).Select(i => (ushort)(i * 40503)).ToArray());
        }

        if (layout.Float)
        {
            builder.AddShort(ExifTagValue.SampleFormat, Enumerable.Repeat((ushort)TiffSampleFormat.Float, layout.Samples).ToArray());
        }

        return builder.Build();
    }

    private static byte[] CreateStrip(Layout layout, int plane, int rows, TiffPredictor predictor, Random random)
    {
        int samplesPerRow = layout.Width * (layout.Planar ? 1 : layout.Samples);
        int offset = layout.Planar ? 1 : layout.Samples;
        if (layout.Horizontal > 1)
        {
            int blocksPerRow = (layout.Width + layout.Horizontal - 1) / layout.Horizontal;
            int blockRows = (rows + layout.Vertical - 1) / layout.Vertical;
            if (!layout.Planar)
            {
                // One row of samples for each line of the blocks. Where the bytes do not divide so, the predictor is not used.
                int blockRowBytes = blocksPerRow * ((layout.Horizontal * layout.Vertical) + 2);
                bool divides = blockRowBytes % layout.Vertical == 0;
                samplesPerRow = divides ? blockRowBytes / layout.Vertical : blockRowBytes;
                rows = divides ? blockRows * layout.Vertical : blockRows;
            }
            else if (plane > 0)
            {
                samplesPerRow = blocksPerRow;
                rows = blockRows;
            }
        }

        var bytes = new List<byte>();
        for (int y = 0; y < rows; y++)
        {
            uint[] row = Enumerable.Range(0, samplesPerRow)
                .Select(_ => layout.Float ? BitConverter.SingleToUInt32Bits(random.NextSingle()) : (uint)random.NextInt64(1L << layout.Bits))
                .ToArray();
            for (int x = samplesPerRow - 1; predictor == TiffPredictor.Horizontal && x >= offset; x--)
            {
                row[x] -= row[x - offset];
            }

            bytes.AddRange(Pack(row, layout));
        }

        return Compress(bytes.ToArray(), layout.Compression);
    }

    private static byte[] Pack(uint[] row, Layout layout)
    {
        if (layout.Bits % 8 == 0)
        {
            return row.SelectMany(v =>
            {
                IEnumerable<byte> bytes = BitConverter.GetBytes(v).Take(layout.Bits / 8);
                return layout.BigEndian ? bytes.Reverse() : bytes;
            }).ToArray();
        }

        string bits = string.Concat(row.Select(v => Convert.ToString(v & ((1L << layout.Bits) - 1), 2).PadLeft(layout.Bits, '0')));
        bits = bits.PadRight((bits.Length + 7) / 8 * 8, '0');
        return bits.Chunk(8).Select(b => Convert.ToByte(new string(b), 2)).ToArray();
    }

    private static byte[] Compress(byte[] data, TiffCompression compression)
    {
        using var stream = new MemoryStream();
        if (compression == TiffCompression.Lzw)
        {
            using var encoder = new TiffLzwEncoder(Configuration.Default.MemoryAllocator);
            encoder.Encode(data, stream);
        }
        else
        {
            using var zlib = new ZLibStream(stream, CompressionLevel.Fastest, leaveOpen: true);
            zlib.Write(data);
        }

        return stream.ToArray();
    }

    internal sealed record Layout(TiffPhotometricInterpretation Photometric, int Samples, int Bits)
    {
        public int Width { get; init; } = 7;

        public int RowsPerStrip { get; init; } = TiffDecoderPredictorTests.RowsPerStrip;

        public TiffCompression Compression { get; init; } = TiffCompression.Lzw;

        public bool Planar { get; init; }

        public bool BigEndian { get; init; }

        public bool Float { get; init; }

        public ushort ExtraSample { get; init; } = (ushort)TiffExtraSampleType.UnassociatedAlphaData;

        public int Horizontal { get; init; } = 1;

        public int Vertical { get; init; } = 1;
    }
}
