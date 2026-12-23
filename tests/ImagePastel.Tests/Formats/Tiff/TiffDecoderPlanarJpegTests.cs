// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes JPEG compressed TIFF files whose strips hold one sample per pixel: the planes of a planar image, and the
/// indices of a palette image.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderPlanarJpegTests
{
    private const TiffPhotometricInterpretation Rgb = TiffPhotometricInterpretation.Rgb;

    private const TiffPhotometricInterpretation YCbCr = TiffPhotometricInterpretation.YCbCr;

    public static TheoryData<TiffPhotometricInterpretation, int, int, int, int, bool> PlanarImages
    {
        get
        {
            var data = new TheoryData<TiffPhotometricInterpretation, int, int, int, int, bool>();
            foreach ((TiffPhotometricInterpretation photometric, int planes) in new[] { (Rgb, 3), (Rgb, 4), (YCbCr, 3) })
            {
                foreach ((int width, int height, int rowsPerStrip) in new[] { (64, 64, 64), (64, 64, 16), (17, 13, 13), (17, 29, 8), (33, 20, 7), (1, 9, 4) })
                {
                    data.Add(photometric, planes, width, height, rowsPerStrip, false);
                    data.Add(photometric, planes, width, height, rowsPerStrip, true);
                }
            }

            return data;
        }
    }

    // The same samples, stored planar without compression, give the expected pixels.
    [Theory]
    [MemberData(nameof(PlanarImages))]
    public void Decode_PlanarJpeg_MatchesTheUncompressedPlanes(TiffPhotometricInterpretation photometric, int planes, int width, int height, int rowsPerStrip, bool jpegTables)
    {
        byte[][] jpegs = EncodeStrips(planes, width, height, rowsPerStrip);
        byte[][] samples = jpegs.Select(DecodeGray).ToArray();
        byte[] tables = jpegTables ? JpegSegments.GetTables(jpegs[0]) : null;
        byte[][] strips = jpegTables ? jpegs.Select(JpegSegments.RemoveTables).ToArray() : jpegs;
        Layout layout = new(photometric, planes, width, height, rowsPerStrip);

        byte[] tiff = Build(layout with { JpegTables = tables }, strips);
        using Image<Rgba32> expected = Image.Load<Rgba32>(Build(layout with { Compression = TiffCompression.None }, samples));
        using Image<Rgba32> actual = Image.Load<Rgba32>(tiff);

        ImageComparer.Exact.VerifySimilarity(expected, actual);
        if (photometric == Rgb && planes == 3)
        {
            AssertCloseToSource(actual);
        }

        IImageInfo info = Image.Identify(tiff);
        Assert.Equal(new Size(width, height), info.Size());
        Assert.Equal(8 * planes, info.PixelType.BitsPerPixel);
    }

    [Fact]
    public void Decode_PlanarJpeg_LastStripPaddedToRowsPerStrip_IgnoresThePadding()
    {
        byte[][] jpegs = EncodeStrips(3, 17, 32, 16);
        Layout layout = new(Rgb, 3, 17, 27, 16);

        using Image<Rgb24> image = Image.Load<Rgb24>(Build(layout, jpegs));

        AssertCloseToSource(image);
    }

    [Fact]
    public void Decode_PlanarRgbJpeg_WithYCbCrSubsamplingEntry_IgnoresTheEntry()
    {
        Layout layout = new(Rgb, 3, 17, 13, 13) { Subsampling = new ushort[] { 2, 2 } };

        using Image<Rgb24> image = Image.Load<Rgb24>(Build(layout, EncodeStrips(3, 17, 13, 13)));

        AssertCloseToSource(image);
    }

    // ITU T.81 A.2.2: the sampling factors do not matter to a scan with one component.
    [Fact]
    public void Decode_PlanarJpeg_SamplingFactorsOfTheOnlyComponent_AreIgnored()
    {
        byte[][] jpegs = EncodeStrips(3, 40, 24, 24);
        foreach (byte[] jpeg in jpegs)
        {
            jpeg[JpegSegments.FindFrame(jpeg) + 11] = 0x22;
        }

        using Image<Rgb24> image = Image.Load<Rgb24>(Build(new Layout(Rgb, 3, 40, 24, 24), jpegs));

        AssertCloseToSource(image);
    }

    // The planes differ, because the point transform of a file drops the low bits of its samples.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_PlanarLosslessJpeg_MatchesSource(bool jpegTables)
    {
        byte[][] jpegs = new[] { "gray8-psv1", "gray8-psv1-pt2", "gray8-psv4-pt3" }
            .Select(name => TestFile.Create($"Jpg/lossless/{name}.jpg").Bytes)
            .ToArray();
        (int width, int height) = JpegSegments.GetSize(jpegs[0]);
        byte[] source = TestFile.Create("Jpg/lossless/gray8.pgm").Bytes[^(width * height)..];

        byte[] tables = jpegTables ? new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 } : null;
        using Image<Rgb24> image = Image.Load<Rgb24>(Build(new Layout(Rgb, 3, width, height, height) { JpegTables = tables }, jpegs));

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte sample = source[(y * width) + x];
                Assert.Equal(new Rgb24(sample, (byte)(sample & ~3), (byte)(sample & ~7)), image[x, y]);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_PaletteWithJpegStrips_ReadsOneIndexPerPixel(bool jpegTables)
    {
        byte[] jpeg = TestFile.Create("Jpg/lossless/gray8-psv1.jpg").Bytes;
        (int width, int height) = JpegSegments.GetSize(jpeg);
        byte[] source = TestFile.Create("Jpg/lossless/gray8.pgm").Bytes[^(width * height)..];
        Layout layout = new(TiffPhotometricInterpretation.PaletteColor, 1, width, height, height);

        byte[] tables = jpegTables ? new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 } : null;
        using Image<Rgb24> expected = Image.Load<Rgb24>(Build(layout with { Compression = TiffCompression.None }, source));
        using Image<Rgb24> actual = Image.Load<Rgb24>(Build(layout with { JpegTables = tables }, jpeg));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(2, 1, true)]
    [InlineData(2, 2, false)]
    [InlineData(2, 2, true)]
    public void Decode_PlanarYCbCrWithSubsampling_ThrowsNotSupportedException(int horizontal, int vertical, bool jpegTables)
    {
        byte[] luma = EncodeStrips(1, 16, 16, 16)[0];
        byte[] chroma = EncodeStrips(1, 16 / horizontal, 16 / vertical, 16)[0];
        Layout layout = new(YCbCr, 3, 16, 16, 16)
        {
            Subsampling = new[] { (ushort)horizontal, (ushort)vertical },
            JpegTables = jpegTables ? JpegSegments.GetTables(luma) : null,
        };
        byte[] tiff = Build(layout, luma, chroma, chroma);

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgba32>(tiff));
        Assert.Equal(new Size(16, 16), Image.Identify(tiff).Size());
    }

    // TIFF 6.0: YCbCrSubsampling defaults to 2,2.
    [Theory]
    [InlineData(16, 16, 16, false)]
    [InlineData(16, 16, 16, true)]
    [InlineData(17, 13, 13, false)]
    [InlineData(16, 21, 8, false)]
    [InlineData(1, 16, 16, false)]
    public void Decode_PlanarYCbCrWithoutSubsamplingEntry_HalfSizeChroma_ThrowsNotSupportedException(int width, int height, int rowsPerStrip, bool jpegTables)
    {
        byte[][] luma = EncodeStrips(1, width, height, rowsPerStrip);
        byte[][] chroma = EncodeStrips(1, (width + 1) / 2, (height + 1) / 2, (rowsPerStrip + 1) / 2);
        Layout layout = new(YCbCr, 3, width, height, rowsPerStrip) { Subsampling = null, JpegTables = jpegTables ? JpegSegments.GetTables(luma[0]) : null };

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgba32>(Build(layout, luma.Concat(chroma).Concat(chroma).ToArray())));
    }

    [Fact]
    public void Decode_PlanarYCbCrWithoutSubsamplingEntry_FullSizeChroma_Decodes()
    {
        byte[][] strips = EncodeStrips(3, 17, 13, 13);
        Layout layout = new(YCbCr, 3, 17, 13, 13);

        using Image<Rgba32> expected = Image.Load<Rgba32>(Build(layout, strips));
        using Image<Rgba32> actual = Image.Load<Rgba32>(Build(layout with { Subsampling = null }, strips));

        ImageComparer.Exact.VerifySimilarity(expected, actual);
    }

    [Theory]
    [InlineData(YCbCr, true, 16, 16, 8, 8)]
    [InlineData(YCbCr, false, 16, 16, 4, 16)]
    [InlineData(Rgb, false, 16, 16, 8, 8)]
    [InlineData(Rgb, false, 16, 16, 16, 8)]
    [InlineData(Rgb, false, 1, 16, 1, 8)]
    public void Decode_PlaneSmallerThanTheImage_ThrowsInvalidImageContentException(TiffPhotometricInterpretation photometric, bool subsamplingEntry, int width, int height, int planeWidth, int planeHeight)
    {
        byte[] first = EncodeStrips(1, width, height, height)[0];
        byte[] other = EncodeStrips(1, planeWidth, planeHeight, planeHeight)[0];
        Layout layout = new(photometric, 3, width, height, height) { Subsampling = subsamplingEntry ? new ushort[] { 1, 1 } : null };

        Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgba32>(Build(layout, first, other, other)));
    }

    [Theory]
    [InlineData(16, 8, false)]
    [InlineData(16, 8, true)]
    [InlineData(12, 8, false)]
    [InlineData(4, 8, false)]
    [InlineData(8, 12, false)]
    [InlineData(8, 12, true)]
    public void Decode_PlanarNotEightBit_ThrowsNotSupportedException(int bitsPerSample, byte precision, bool jpegTables)
    {
        byte[][] jpegs = EncodeStrips(3, 16, 16, 16);
        byte[] tables = jpegTables ? JpegSegments.GetTables(jpegs[0]) : null;
        foreach (byte[] jpeg in jpegs)
        {
            jpeg[JpegSegments.FindFrame(jpeg) + 4] = precision;
        }

        Layout layout = new(Rgb, 3, 16, 16, 16) { BitsPerSample = (ushort)bitsPerSample, JpegTables = tables };

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgba32>(Build(layout, jpegs)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_PlaneWithThreeComponents_ThrowsInvalidImageContentException(bool fillByteBeforeFrame)
    {
        using var stream = new MemoryStream();
        using (var source = new Image<Rgb24>(16, 16, new Rgb24(200, 100, 50)))
        {
            source.SaveAsJpeg(stream);
        }

        List<byte> jpeg = stream.ToArray().ToList();
        if (fillByteBeforeFrame)
        {
            jpeg.Insert(JpegSegments.FindFrame(stream.ToArray()), 0xFF);
        }

        byte[] strip = jpeg.ToArray();

        Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgba32>(Build(new Layout(Rgb, 3, 16, 16, 16), strip, strip, strip)));
    }

    [Fact]
    public void Decode_ChunkyFourSampleJpeg_ThrowsNotSupportedException()
    {
        // A frame header with four components, which the decoder of a strip would turn into three samples per pixel.
        byte[] jpeg = TestFile.Create(TestImages.Jpeg.Baseline.Cmyk).Bytes;
        (int width, int height) = JpegSegments.GetSize(jpeg);
        Layout layout = new(Rgb, 4, width, height, height) { Planar = false };

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgba32>(Build(layout, jpeg)));
    }

    [Fact]
    public void Decode_ChunkyFourSampleImageWithAnotherComponentCount_ThrowsInvalidImageContentException()
    {
        Layout layout = new(Rgb, 4, 16, 16, 16) { Planar = false };

        Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgba32>(Build(layout, EncodeStrips(1, 16, 16, 16))));
    }

    [Fact]
    public void Decode_PlanarCmykJpeg_ThrowsNotSupportedException()
        => Assert.Throws<NotSupportedException>(
            () => Image.Load<Rgba32>(Build(new Layout(TiffPhotometricInterpretation.Separated, 4, 16, 16, 16), EncodeStrips(4, 16, 16, 16))));

    private static byte Source(int plane, int x, int y) => plane switch
    {
        0 => (byte)(x * 3),
        1 => (byte)(y * 3),
        2 => (byte)(255 - x - y),
        _ => (byte)(100 + x + y),
    };

    private static void AssertCloseToSource(Image<Rgba32> image)
    {
        using Image<Rgb24> rgb = image.CloneAs<Rgb24>();
        AssertCloseToSource(rgb);
    }

    private static void AssertCloseToSource(Image<Rgb24> image)
    {
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                Rgb24 pixel = image[x, y];
                Assert.InRange(pixel.R - Source(0, x, y), -3, 3);
                Assert.InRange(pixel.G - Source(1, x, y), -3, 3);
                Assert.InRange(pixel.B - Source(2, x, y), -3, 3);
            }
        }
    }

    /// <summary>
    /// Encodes each strip of each plane as a gray JPEG: all strips of the first plane, then those of the next.
    /// </summary>
    private static byte[][] EncodeStrips(int planes, int width, int height, int rowsPerStrip)
    {
        var strips = new List<byte[]>();
        for (int plane = 0; plane < planes; plane++)
        {
            for (int top = 0; top < height; top += rowsPerStrip)
            {
                using var image = new Image<L8>(width, Math.Min(rowsPerStrip, height - top));
                for (int y = 0; y < image.Height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        image[x, y] = new L8(Source(plane, x, top + y));
                    }
                }

                using var stream = new MemoryStream();
                image.SaveAsJpeg(stream, new JpegEncoder { ColorType = JpegColorType.Luminance, Quality = 98 });
                strips.Add(stream.ToArray());
            }
        }

        return strips.ToArray();
    }

    private static byte[] DecodeGray(byte[] jpeg)
    {
        using Image<L8> image = Image.Load<L8>(jpeg);
        byte[] samples = new byte[image.Width * image.Height];
        image.CopyPixelDataTo(samples);
        return samples;
    }

    private static byte[] Build(Layout layout, params byte[][] strips)
    {
        TiffTestFileBuilder builder = new TiffTestFileBuilder()
            .AddPage(strips)
            .AddLong(ExifTagValue.ImageWidth, (uint)layout.Width)
            .AddLong(ExifTagValue.ImageLength, (uint)layout.Height)
            .AddShort(ExifTagValue.BitsPerSample, Enumerable.Repeat(layout.BitsPerSample, layout.Samples).ToArray())
            .AddShort(ExifTagValue.Compression, (ushort)layout.Compression)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)layout.Photometric)
            .AddShort(ExifTagValue.SamplesPerPixel, (ushort)layout.Samples)
            .AddLong(ExifTagValue.RowsPerStrip, (uint)layout.RowsPerStrip)
            .AddShort(ExifTagValue.PlanarConfiguration, (ushort)(layout.Planar ? TiffPlanarConfiguration.Planar : TiffPlanarConfiguration.Chunky));

        if (layout.Photometric == Rgb && layout.Samples == 4)
        {
            builder.AddShort(ExifTagValue.ExtraSamples, (ushort)TiffExtraSampleType.UnassociatedAlphaData);
        }

        if (layout.Subsampling is not null)
        {
            builder.AddShort(ExifTagValue.YCbCrSubsampling, layout.Subsampling);
        }

        if (layout.Photometric == TiffPhotometricInterpretation.PaletteColor)
        {
            builder.AddShort(ExifTagValue.ColorMap, Enumerable.Range(0, 3 * 256).Select(i => (ushort)((i * 7919) & 0xFFFF)).ToArray());
        }

        if (layout.JpegTables is not null)
        {
            builder.AddEntry(ExifTagValue.JPEGTables, ExifDataType.Undefined, (uint)layout.JpegTables.Length, layout.JpegTables);
        }

        return builder.Build();
    }

    private sealed record Layout(TiffPhotometricInterpretation Photometric, int Samples, int Width, int Height, int RowsPerStrip)
    {
        public bool Planar { get; init; } = true;

        public ushort BitsPerSample { get; init; } = 8;

        public TiffCompression Compression { get; init; } = TiffCompression.Jpeg;

        public ushort[] Subsampling { get; init; } = Photometric == YCbCr ? new ushort[] { 1, 1 } : null;

        public byte[] JpegTables { get; init; }
    }
}
