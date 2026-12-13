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
        ExtraSamplesMoreThanSamplesAllow,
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
    [InlineData(Corruption.ExtraSamplesMoreThanSamplesAllow)]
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
        using MemoryStream jpeg = new();
        using (Image<L8> source = new(8, 8))
        {
            source.SaveAsJpeg(jpeg);
        }

        byte[] strip = jpeg.ToArray();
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
        // Two Modified Huffman rows of 8 white pixels (code 10011, padded to a byte). The third row is missing.
        // The bit reader stops before a row that starts in the last byte, so only the first and last rows are checked.
        TiffPage page = TiffPage.Create(8, 3, new ushort[] { 1 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[] { 0x98, 0x98 } });
        page.Compression = TiffCompression.Ccitt1D;
        page.StripByteCounts = new[] { 66u };

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        byte[] pixels = Pixels(image).Select(p => p.PackedValue).ToArray();
        Assert.All(pixels.Take(8), p => Assert.Equal(255, p));
        Assert.All(pixels.Skip(16), p => Assert.Equal(0, p));
    }

    private static byte[] BuildCorrupt(Corruption corruption)
    {
        TiffPage page = corruption switch
        {
            Corruption.ExtraSampleValueUndefined => Rgba(new uint[] { 65535 }),
            Corruption.ExtraSamplesMoreThanSamplesAllow => Rgba(new uint[] { 2, 2 }),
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
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(FindEntry(tiff, ExifTagValue.BitsPerSample) + 8), (uint)tiff.Length);
        }

        return tiff;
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
