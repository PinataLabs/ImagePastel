// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Compressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Corrupt or inconsistent files throw <see cref="InvalidImageContentException"/>, while well-formed files that use
/// a feature the decoder does not implement throw <see cref="NotSupportedException"/> (#430).
/// </summary>
public partial class TiffDecoderMalformedInputTests
{
    public enum Corruption
    {
        ExtraSampleValueUndefined,
        ExtraSamplesFewerThanExtraComponents,
        SamplesPerPixelZero,
        GrayWithFourSamples,
        BitsPerSampleCountNotSamplesPerPixel,
        FloatingPointPredictorOnIntegers,
        PredictorUndefined,
        T4OptionsUndefinedBit,
        T6OptionsUndefinedBit,
        FillOrderUndefined,
        SampleFormatUndefined,
        BitsPerSamplePastEndOfFile,
        SampleFormatPastEndOfFileOn32BitSamples,
    }

    public enum Unsupported
    {
        ExtraSampleUnspecified,
        GrayWithAlpha,
        InkSetNotCmyk,
        CompressionUnknown,
        FloatingPointPredictorOnFloats,
    }

    [Theory]
    [InlineData(Corruption.ExtraSampleValueUndefined)]
    [InlineData(Corruption.ExtraSamplesFewerThanExtraComponents)]
    [InlineData(Corruption.SamplesPerPixelZero)]
    [InlineData(Corruption.GrayWithFourSamples)]
    [InlineData(Corruption.BitsPerSampleCountNotSamplesPerPixel)]
    [InlineData(Corruption.FloatingPointPredictorOnIntegers)]
    [InlineData(Corruption.PredictorUndefined)]
    [InlineData(Corruption.T4OptionsUndefinedBit)]
    [InlineData(Corruption.T6OptionsUndefinedBit)]
    [InlineData(Corruption.FillOrderUndefined)]
    [InlineData(Corruption.SampleFormatUndefined)]
    [InlineData(Corruption.BitsPerSamplePastEndOfFile)]
    [InlineData(Corruption.SampleFormatPastEndOfFileOn32BitSamples)]
    public void Decode_InconsistentLayout_ThrowsInvalidImageContentException(Corruption corruption)
    {
        byte[] tiff = BuildCorrupt(corruption);

        Assert.Throws<InvalidImageContentException>(() => Decode<Rgba32>(tiff).Dispose());
    }

    [Theory]
    [InlineData(Corruption.SamplesPerPixelZero)]
    [InlineData(Corruption.GrayWithFourSamples)]
    [InlineData(Corruption.BitsPerSamplePastEndOfFile)]
    public void Identify_InconsistentLayout_ThrowsInvalidImageContentException(Corruption corruption)
    {
        byte[] tiff = BuildCorrupt(corruption);

        Assert.Throws<InvalidImageContentException>(() => new TiffDecoder().Identify(Configuration.Default, new MemoryStream(tiff), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(Unsupported.ExtraSampleUnspecified)]
    [InlineData(Unsupported.GrayWithAlpha)]
    [InlineData(Unsupported.InkSetNotCmyk)]
    [InlineData(Unsupported.CompressionUnknown)]
    [InlineData(Unsupported.FloatingPointPredictorOnFloats)]
    public void Decode_WellFormedButUnsupported_ThrowsNotSupportedException(Unsupported feature)
    {
        TiffPage page = feature switch
        {
            Unsupported.ExtraSampleUnspecified => Rgba(new uint[] { 0 }),
            Unsupported.GrayWithAlpha => WithExtraSamples(TiffPage.Create(1, 1, new ushort[] { 8, 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[2] }), 2),
            Unsupported.InkSetNotCmyk => WithEntry(TiffPage.Create(1, 1, new ushort[] { 8, 8, 8, 8 }, TiffPhotometricInterpretation.Separated, false, null, new[] { new byte[4] }), ExifTagValue.InkSet, ExifDataType.Short, 2),
            Unsupported.CompressionUnknown => Gray((TiffCompression)50001),
            _ => FloatGrayWithFloatingPointPredictor(),
        };

        Assert.Throws<NotSupportedException>(() => Decode<Rgba32>(BuildTiff(page)).Dispose());
    }

    // The table holds 4096 codes. A stream that adds codes without a clear code once wrote past the table and
    // threw IndexOutOfRangeException.
    [Fact]
    public void Decode_LzwTableOverflow_ThrowsInvalidImageContentException()
    {
        TiffPage page = TiffPage.Create(4096, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { LzwStreamWithoutClearCodes(4000) });
        page.Compression = TiffCompression.Lzw;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    // Only Channel0 was checked, so 8, 7, 8 bit YCbCr was read as 24 bits per pixel from a strip buffer sized for 23.
    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.Jpeg)]
    public void Decode_YCbCrWithUnequalBits_ThrowsNotSupportedException(TiffCompression compression)
    {
        TiffPage page = TiffPage.Create(8, 8, new ushort[] { 8, 7, 8 }, TiffPhotometricInterpretation.YCbCr, false, null, new[] { new byte[184] });
        page.Compression = compression;

        Assert.Throws<NotSupportedException>(() => Decode<Rgb24>(BuildTiff(page)).Dispose());
    }

    // A JPEG strip that uses a JPEG feature the JPEG decoder lacks is unsupported, not corrupt.
    [Fact]
    public void Decode_ArithmeticCodedJpegStrip_ThrowsNotSupportedException()
    {
        byte[] strip = GrayJpeg();
        int sof = strip.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 });
        strip[sof + 1] = 0xC9;
        TiffPage page = TiffPage.Create(8, 8, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { strip });
        page.Compression = TiffCompression.Jpeg;

        Assert.Throws<NotSupportedException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    // T6Options bit 1 allows uncompressed mode, which the decoder does not implement. Without it an extension
    // code is corrupt data, as Decode_T6CodeOutsideTheRow_ThrowsInvalidImageContentException shows.
    [Fact]
    public void Decode_T6ExtensionCodeWhereUncompressedModeIsAllowed_ThrowsNotSupportedException()
    {
        TiffPage page = TiffPage.Create(8, 1, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, null, new[] { new byte[] { 0x02 } });
        page.Compression = TiffCompression.CcittGroup4Fax;
        page.ExtraEntries.Add((ExifTagValue.T6Options, ExifDataType.Long, new uint[] { 2 }));

        Assert.Throws<NotSupportedException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    // Every codec decodes a strip cut by the end of the file up to where its data runs out, and leaves the rest 0.
    // Before, PackBits and CCITT threw where LZW, Deflate and uncompressed strips decoded.
    [Fact]
    public void Decode_PackBitsStripCutByEndOfFile_DecodesWhatTheFileHolds()
    {
        // A literal of 10, 20, then a literal of four samples with only one of them in the file.
        TiffPage page = TiffPage.Create(4, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[] { 0x01, 10, 20, 0x03, 30 } });
        page.Compression = TiffCompression.PackBits;
        page.StripByteCounts = new[] { 8u };

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(new byte[] { 10, 20, 0, 0 }, new[] { image[0, 0].PackedValue, image[1, 0].PackedValue, image[2, 0].PackedValue, image[3, 0].PackedValue });
    }

    [Fact]
    public void Decode_CcittStripCutByEndOfFile_DecodesWhatTheFileHolds()
    {
        // Two Modified Huffman rows of 8 black pixels (white 0, black 8, padded to a byte), which are 1 bits. The third row is missing.
        TiffPage page = TiffPage.Create(8, 3, new ushort[] { 1 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[] { 0x35, 0x14, 0x35, 0x14 } });
        page.Compression = TiffCompression.Ccitt1D;
        page.StripByteCounts = new[] { 68u };

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        byte[] pixels = Pixels(image).Select(p => p.PackedValue).ToArray();
        Assert.All(pixels.Take(16), p => Assert.Equal(255, p));
        Assert.All(pixels.Skip(16), p => Assert.Equal(0, p));
    }

    // The strips of an image share one buffer. Rows that a strip does not hold must be 0, not the rows of the strip before.
    [Theory]
    [InlineData(TiffCompression.None, false)]
    [InlineData(TiffCompression.None, true)]
    [InlineData(TiffCompression.PackBits, false)]
    [InlineData(TiffCompression.PackBits, true)]
    [InlineData(TiffCompression.Lzw, false)]
    [InlineData(TiffCompression.Lzw, true)]
    [InlineData(TiffCompression.Deflate, false)]
    [InlineData(TiffCompression.Deflate, true)]
    public void Decode_StripWithTooFewRows_DecodesMissingRowsAsZero(TiffCompression compression, bool cutByEndOfFile)
    {
        // The first strip holds two rows of 200, and the second strip only one row of 100.
        byte[][] strips = { CompressRun(compression, 200, 16), CompressRun(compression, 100, 8) };
        TiffPage page = TiffPage.Create(8, 4, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 2, strips);
        page.Compression = compression;
        if (cutByEndOfFile)
        {
            page.StripByteCounts[1] += 100;
        }

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(new byte[] { 200, 200, 100, 0 }, FirstColumn(image));
    }

    // Every second pair of strips is a strip that holds one row of two. Its rows are decoded once and copied, for the entry
    // after it and, with many bytes after its data, for the later entries too.
    [Theory]
    [InlineData(TiffCompression.None, false, false)]
    [InlineData(TiffCompression.PackBits, false, false)]
    [InlineData(TiffCompression.PackBits, true, false)]
    [InlineData(TiffCompression.Lzw, false, false)]
    [InlineData(TiffCompression.Lzw, true, false)]
    [InlineData(TiffCompression.Lzw, true, true)]
    [InlineData(TiffCompression.Deflate, false, false)]
    [InlineData(TiffCompression.Deflate, true, false)]
    [InlineData(TiffCompression.Deflate, true, true)]
    public void Decode_StripWithTooFewRowsInManyEntries_DecodesMissingRowsAsZero(TiffCompression compression, bool padded, bool predictor)
    {
        // 0x80 does nothing in PackBits, and the data of the others marks its end.
        byte[] shortStrip = CompressRun(compression, 100, 8).Concat(Enumerable.Repeat((byte)0x80, padded ? 1000 : 0)).ToArray();
        byte[] fullStrip = CompressRun(compression, 200, 16);
        TiffPage page = TiffPage.Create(8, 16, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 2, new[] { fullStrip, shortStrip });
        page.Compression = compression;
        page.StripOffsets = Enumerable.Range(0, 8).Select(i => page.StripOffsets[(i / 2) % 2]).ToArray();
        page.StripByteCounts = Enumerable.Range(0, 8).Select(i => page.StripByteCounts[(i / 2) % 2]).ToArray();
        if (predictor)
        {
            page.ExtraEntries.Add((ExifTagValue.Predictor, ExifDataType.Short, new uint[] { 2 }));
        }

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        byte[] expected = { 200, 200, 200, 200, 100, 0, 100, 0 };
        Assert.Equal(expected.Concat(expected), FirstColumn(image));
    }

    [Fact]
    public void Decode_UncompressedYCbCrStripWithTooFewRows_DoesNotRepeatTheStripBefore()
    {
        // YCbCr strips are read whole, not in bands. The first strip is white, and the second holds one white row of two.
        byte[] row = Enumerable.Repeat(new byte[] { 255, 128, 128 }, 2).SelectMany(p => p).ToArray();
        TiffPage page = TiffPage.Create(2, 4, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.YCbCr, false, 2, new[] { row.Concat(row).ToArray(), row });
        page.ExtraEntries.Add((ExifTagValue.YCbCrSubsampling, ExifDataType.Short, new uint[] { 1, 1 }));

        // The same image with a second strip that stores zeros for the missing row.
        TiffPage complete = TiffPage.Create(2, 4, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.YCbCr, false, 2, new[] { row.Concat(row).ToArray(), row.Concat(new byte[6]).ToArray() });
        complete.ExtraEntries.Add((ExifTagValue.YCbCrSubsampling, ExifDataType.Short, new uint[] { 1, 1 }));

        using Image<Rgb24> image = Decode<Rgb24>(BuildTiff(page));
        using Image<Rgb24> expected = Decode<Rgb24>(BuildTiff(complete));

        Assert.NotEqual(image[0, 0], image[0, 3]);
        Assert.Equal(Pixels(expected), Pixels(image));
    }

    [Fact]
    public void Decode_DeflateStripWithTooFewRows_LeavesNothingAfterItsLastRow()
    {
        // Values with many short matches. The inflater wrote about 25 bytes past the last row of this data.
        const int width = 72;
        var random = new Random(1);
        byte[] rows = Enumerable.Range(0, width * 3).Select(_ => (byte)(1 + random.Next(4))).ToArray();
        using var stream = new MemoryStream();
        using (var deflate = new System.IO.Compression.ZLibStream(stream, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(rows, 0, rows.Length);
        }

        TiffPage page = TiffPage.Create(width, 8, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 8, new[] { stream.ToArray() });
        page.Compression = TiffCompression.Deflate;

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(rows.Concat(new byte[width * 5]), Pixels(image).Select(p => p.PackedValue));
    }

    [Fact]
    public void Decode_Group4StripCutByEndOfFile_DecodesMissingRowsAsZero()
    {
        // The first strip holds two rows of 8 black pixels, which are 1 bits. The second holds one row of 4 white and 4 black.
        TiffPage page = TiffPage.Create(8, 4, new ushort[] { 1 }, TiffPhotometricInterpretation.BlackIsZero, false, 2, new[] { new byte[] { 0x26, 0xA2, 0xE0, 0x02, 0x00, 0x20 }, new byte[] { 0x36, 0xC0 } });
        page.Compression = TiffCompression.CcittGroup4Fax;
        page.StripByteCounts[1] += 100;

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(new byte[] { 255, 255, 0, 0 }, FirstColumn(image));
        Assert.Equal(255, image[7, 2].PackedValue);
        Assert.Equal(0, image[7, 3].PackedValue);
    }

    [Fact]
    public void Decode_JpegStripWithTooFewRows_DecodesMissingRowsAsZero()
    {
        TiffPage page = TiffPage.Create(8, 32, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 16, new[] { EncodeJpeg(200, 16), EncodeJpeg(100, 8) });
        page.Compression = TiffCompression.Jpeg;

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        byte[] column = FirstColumn(image);
        Assert.All(column.Take(16), p => Assert.InRange(p, 198, 202));
        Assert.All(column.Skip(16).Take(8), p => Assert.InRange(p, 98, 102));
        Assert.All(column.Skip(24), p => Assert.Equal(0, p));
    }

    private static byte[] FirstColumn(Image<L8> image) => Enumerable.Range(0, image.Height).Select(y => image[0, y].PackedValue).ToArray();

    private static byte[] EncodeJpeg(byte value, int height)
    {
        using var image = new Image<L8>(8, height, new L8(value));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    private static byte[] CompressRun(TiffCompression compression, byte value, int length)
    {
        byte[] run = Enumerable.Repeat(value, length).ToArray();
        switch (compression)
        {
            case TiffCompression.PackBits:
                return new[] { (byte)(257 - length), value };

            case TiffCompression.Lzw:
                // A clear code, a 9-bit code for each byte, and the code for the end.
                string bits = string.Concat(new[] { 256 }.Concat(run.Select(b => (int)b)).Append(257).Select(c => Convert.ToString(c, 2).PadLeft(9, '0')));
                bits = bits.PadRight((bits.Length + 7) / 8 * 8, '0');
                return Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();

            case TiffCompression.Deflate:
                using (var stream = new MemoryStream())
                {
                    using (var deflate = new System.IO.Compression.ZLibStream(stream, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                    {
                        deflate.Write(run, 0, run.Length);
                    }

                    return stream.ToArray();
                }

            default:
                return run;
        }
    }

    // The JPEG decoder reports a component count it does not handle as unsupported. In a TIFF strip the count
    // must match the samples per pixel, so a strip that disagrees is corrupt.
    [Fact]
    public void Decode_JpegStripComponentCountNotSamplesPerPixel_ThrowsInvalidImageContentException()
    {
        byte[] strip = GrayJpeg();
        int sof = strip.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 });
        strip[sof + 9] = 126;
        TiffPage page = TiffPage.Create(8, 8, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { strip });
        page.Compression = TiffCompression.Jpeg;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    // A file cut short at its last entry value. YCbCrCoefficients and SampleFormat have a default that the
    // decoder uses, and here it is the value the file held.
    [Theory]
    [InlineData(TestImages.Tiff.FlowerYCbCr888Contiguous, 24)]
    [InlineData(TestImages.Tiff.FlowerRgb242424ContiguousLittleEndian, 6)]
    public void Decode_EntryValueCutByEndOfFile_DecodesAsTheCompleteFile(string path, int cut)
    {
        byte[] complete = TestFile.Create(path).Bytes;

        using Image<Rgba64> expected = Decode<Rgba64>(complete);
        using Image<Rgba64> actual = Decode<Rgba64>(complete.AsSpan(0, complete.Length - cut).ToArray());

        Assert.Equal(Pixels(expected), Pixels(actual));
    }

    [Fact]
    public void Decode_UnusedColorMapPastEndOfFile_DecodesAsWithoutIt()
    {
        TiffPage page = TiffPage.Create(1, 1, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[] { 10, 20, 30 } });
        page.ExtraEntries.Add((ExifTagValue.ColorMap, ExifDataType.Short, new uint[768]));
        byte[] tiff = BuildTiff(page);
        MoveValuePastEndOfFile(tiff, ExifTagValue.ColorMap);

        using Image<Rgb24> image = Decode<Rgb24>(tiff);

        Assert.Equal(new Rgb24(10, 20, 30), image[0, 0]);
    }

    // The ExtraSamples entry names more extra samples than the file has. The surplus describes nothing.
    [Fact]
    public void Decode_GrayWithExtraSamplesButNoExtraSample_DecodesTheGraySamples()
    {
        TiffPage page = WithExtraSamples(TiffPage.Create(2, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[] { 10, 200 } }), 2);

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(new byte[] { 10, 200 }, Pixels(image).Select(p => p.PackedValue).ToArray());
    }

    // One BitsPerSample value applies to every sample.
    [Fact]
    public void Decode_RgbWithOneBitsPerSampleValue_DecodesEachSampleWithIt()
    {
        TiffPage page = WithEntry(TiffPage.Create(1, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[] { 10, 20, 30 } }), ExifTagValue.SamplesPerPixel, ExifDataType.Short, 3);

        using Image<Rgb24> image = Decode<Rgb24>(BuildTiff(page));

        Assert.Equal(new Rgb24(10, 20, 30), image[0, 0]);
    }

    private static byte[] BuildCorrupt(Corruption corruption)
    {
        TiffPage page = corruption switch
        {
            Corruption.ExtraSampleValueUndefined => Rgba(new uint[] { 65535 }),
            Corruption.ExtraSamplesFewerThanExtraComponents => WithExtraSamples(TiffPage.Create(1, 1, new ushort[] { 8, 8, 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[5] }), 2),
            Corruption.SampleFormatPastEndOfFileOn32BitSamples => FloatRgb(),
            Corruption.SamplesPerPixelZero => WithEntry(Gray(TiffCompression.None), ExifTagValue.SamplesPerPixel, ExifDataType.Short, 0),
            Corruption.GrayWithFourSamples => TiffPage.Create(1, 1, new ushort[] { 8, 8, 8, 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[4] }),
            Corruption.BitsPerSampleCountNotSamplesPerPixel => WithEntry(TiffPage.Create(1, 1, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[3] }), ExifTagValue.SamplesPerPixel, ExifDataType.Short, 4),
            Corruption.FloatingPointPredictorOnIntegers => GrayWithPredictor((TiffPredictor)3),
            Corruption.PredictorUndefined => GrayWithPredictor((TiffPredictor)5),
            Corruption.T4OptionsUndefinedBit => WithEntry(Fax(TiffCompression.CcittGroup3Fax, 0x98, 0x00), ExifTagValue.T4Options, ExifDataType.Long, 8),
            Corruption.T6OptionsUndefinedBit => WithEntry(Fax(TiffCompression.CcittGroup4Fax, 0x80), ExifTagValue.T6Options, ExifDataType.Long, 1),
            Corruption.FillOrderUndefined => WithEntry(Gray(TiffCompression.None), ExifTagValue.FillOrder, ExifDataType.Short, 3),
            Corruption.SampleFormatUndefined => WithEntry(Gray(TiffCompression.None), ExifTagValue.SampleFormat, ExifDataType.Short, 7),
            _ => TiffPage.Create(1, 1, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[3] }),
        };

        byte[] tiff = BuildTiff(page);
        if (corruption == Corruption.BitsPerSamplePastEndOfFile)
        {
            // Three SHORTs do not fit in the entry, so it holds an offset. Without the entry the decoder would
            // read 1 bit per sample.
            MoveValuePastEndOfFile(tiff, ExifTagValue.BitsPerSample);
        }
        else if (corruption == Corruption.SampleFormatPastEndOfFileOn32BitSamples)
        {
            // Without the entry the decoder would read the float samples as unsigned integers.
            MoveValuePastEndOfFile(tiff, ExifTagValue.SampleFormat);
        }

        return tiff;
    }

    private static void MoveValuePastEndOfFile(byte[] tiff, ExifTagValue tag)
        => BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(FindEntry(tiff, tag) + 8), (uint)tiff.Length);

    private static byte[] GrayJpeg()
    {
        using MemoryStream jpeg = new();
        using (Image<L8> source = new(8, 8))
        {
            source.SaveAsJpeg(jpeg);
        }

        return jpeg.ToArray();
    }

    // Three SampleFormat values do not fit in the entry, so it holds an offset.
    private static TiffPage FloatRgb()
    {
        TiffPage page = TiffPage.Create(1, 1, new ushort[] { 32, 32, 32 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[12] });
        uint float32 = (uint)TiffSampleFormat.Float;
        page.ExtraEntries.Add((ExifTagValue.SampleFormat, ExifDataType.Short, new[] { float32, float32, float32 }));
        return page;
    }

    private static TiffPage Gray(TiffCompression compression, ushort bits = 8)
    {
        TiffPage page = TiffPage.Create(8, 1, new[] { bits }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[8] });
        page.Compression = compression;
        return page;
    }

    // A valid strip, so only the corrupt entry makes the file invalid.
    private static TiffPage GrayWithPredictor(TiffPredictor predictor)
    {
        using MemoryStream lzw = new();
        using (TiffLzwEncoder encoder = new(Configuration.Default.MemoryAllocator))
        {
            encoder.Encode(new byte[8], lzw);
        }

        TiffPage page = TiffPage.Create(8, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { lzw.ToArray() });
        page.Compression = TiffCompression.Lzw;
        page.Predictor = predictor;
        return page;
    }

    // One row of 8 white pixels: T4 1D code 10011, or the T6 code V0.
    private static TiffPage Fax(TiffCompression compression, params byte[] strip)
    {
        TiffPage page = TiffPage.Create(8, 1, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, null, new[] { strip });
        page.Compression = compression;
        return page;
    }

    private static TiffPage FloatGrayWithFloatingPointPredictor()
    {
        TiffPage page = TiffPage.Create(1, 1, new ushort[] { 32 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[4] });
        page.Compression = TiffCompression.Lzw;
        page.Predictor = TiffPredictor.FloatingPoint;
        page.ExtraEntries.Add((ExifTagValue.SampleFormat, ExifDataType.Short, new uint[] { (uint)TiffSampleFormat.Float }));
        return page;
    }

    private static TiffPage Rgba(uint[] extraSamples)
        => WithExtraSamples(TiffPage.Create(1, 1, new ushort[] { 8, 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[4] }), extraSamples);

    private static TiffPage WithExtraSamples(TiffPage page, params uint[] extraSamples)
    {
        page.ExtraEntries.Add((ExifTagValue.ExtraSamples, ExifDataType.Short, extraSamples));
        return page;
    }

    private static TiffPage WithEntry(TiffPage page, ExifTagValue tag, ExifDataType type, uint value)
    {
        page.ExtraEntries.Add((tag, type, new[] { value }));
        return page;
    }

    // Code 0 after a clear code, then code 0 again and again: each adds a code to the table. The width grows
    // one code early, as TIFF LZW does, and stays at 12 bits.
    private static byte[] LzwStreamWithoutClearCodes(int codes)
    {
        List<byte> bytes = new();
        int buffer = 0;
        int bufferedBits = 0;
        int width = 9;
        int tableLength = 258;

        void Write(int code)
        {
            buffer = (buffer << width) | code;
            bufferedBits += width;
            while (bufferedBits >= 8)
            {
                bytes.Add((byte)(buffer >> (bufferedBits - 8)));
                bufferedBits -= 8;
            }

            buffer &= (1 << bufferedBits) - 1;
        }

        Write(256);
        Write(0);
        for (int i = 0; i < codes; i++)
        {
            Write(0);
            tableLength++;
            if (tableLength > (1 << width) - 2 && width < 12)
            {
                width++;
            }
        }

        if (bufferedBits > 0)
        {
            bytes.Add((byte)(buffer << (8 - bufferedBits)));
        }

        return bytes.ToArray();
    }
}
