// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes hand-built TIFF files with unusual layouts, very large strips and malformed data.
/// </summary>
[Trait("Format", "Tiff")]
[ValidateDisposedMemoryAllocations]
public partial class TiffDecoderMalformedInputTests
{
    [Theory]
    [InlineData(false, 4000, null)]
    [InlineData(false, 4000, 100000u)]
    [InlineData(false, 12000, 100000u)]
    [InlineData(false, 12000, uint.MaxValue)]
    [InlineData(true, 4, null)]
    [InlineData(true, 4, 2u)]
    [InlineData(true, 12000, null)]
    [InlineData(true, 12000, 1u)]
    [InlineData(true, 12000, 2u)]
    [InlineData(true, 12000, 100000u)]
    [InlineData(true, 12000, uint.MaxValue)]
    public void Decode_RowsPerStripMissingOrAboveHeight_DecodesAllRows(bool planar, int width, uint? rowsPerStrip)
    {
        const int height = 2;
        int rowsInStrip = (int)Math.Min(rowsPerStrip ?? uint.MaxValue, height);
        int stripsPerPlane = height / rowsInStrip;

        List<byte[]> strips = new();
        if (planar)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                for (int strip = 0; strip < stripsPerPlane; strip++)
                {
                    byte[] data = new byte[width * rowsInStrip];
                    for (int y = 0; y < rowsInStrip; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            data[(y * width) + x] = Sample(x, (strip * rowsInStrip) + y, channel);
                        }
                    }

                    strips.Add(data);
                }
            }
        }
        else
        {
            for (int strip = 0; strip < stripsPerPlane; strip++)
            {
                byte[] data = new byte[width * rowsInStrip * 3];
                for (int y = 0; y < rowsInStrip; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        for (int channel = 0; channel < 3; channel++)
                        {
                            data[(((y * width) + x) * 3) + channel] = Sample(x, (strip * rowsInStrip) + y, channel);
                        }
                    }
                }

                strips.Add(data);
            }
        }

        TiffPage page = TiffPage.Create(width, height, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, planar, rowsPerStrip, strips);

        using Image<Rgb24> image = Decode<Rgb24>(BuildTiff(page));

        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.Equal(new Rgb24(Sample(x, y, 0), Sample(x, y, 1), Sample(x, y, 2)), image[x, y]);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_RowsPerStripZero_ThrowsInvalidImageContentException(bool planar)
    {
        byte[][] strips = planar ? new[] { new byte[4], new byte[4], new byte[4] } : new[] { new byte[12] };
        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, planar, 0, strips);

        Assert.Throws<InvalidImageContentException>(() => Decode<Rgb24>(BuildTiff(page)).Dispose());
    }

    [Theory]
    [InlineData(TiffPredictor.Horizontal, false)]
    [InlineData(TiffPredictor.Horizontal, true)]
    [InlineData(TiffPredictor.FloatingPoint, false)]
    public void Decode_PredictorWithoutLzwOrDeflate_IgnoresPredictor(TiffPredictor predictor, bool packBits)
    {
        // The samples would decode as 10, 21, 33, 46 if the horizontal predictor were applied.
        byte[] samples = { 10, 11, 12, 13 };
        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { packBits ? new byte[] { 3, 10, 11, 12, 13 } : samples });
        page.Compression = packBits ? TiffCompression.PackBits : TiffCompression.None;
        page.Predictor = predictor;

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(samples[0], image[0, 0].PackedValue);
        Assert.Equal(samples[1], image[1, 0].PackedValue);
        Assert.Equal(samples[2], image[0, 1].PackedValue);
        Assert.Equal(samples[3], image[1, 1].PackedValue);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Decode_PlanarWithFewerStripOffsetsThanPlanes_ThrowsInvalidImageContentException(int stripCount)
    {
        byte[][] strips = Enumerable.Range(0, stripCount).Select(_ => new byte[4]).ToArray();
        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, true, null, strips);

        Assert.Throws<InvalidImageContentException>(() => Decode<Rgb24>(BuildTiff(page)).Dispose());
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(2, 0)]
    [InlineData(0, 0)]
    public void Decode_ZeroWidthOrHeight_ThrowsInvalidImageContentException(int width, int height)
    {
        TiffPage page = TiffPage.Create(width, height, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[4] });

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(2, 0)]
    public void Identify_ZeroWidthOrHeight_ThrowsInvalidImageContentException(int width, int height)
    {
        TiffPage page = TiffPage.Create(width, height, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[4] });
        using MemoryStream stream = new(BuildTiff(page), false);

        Assert.Throws<InvalidImageContentException>(() => Image.Identify(stream));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_FewerStripByteCountsThanStripOffsets_ThrowsInvalidImageContentException(bool planar)
    {
        byte[][] strips = planar
            ? Enumerable.Range(0, 6).Select(_ => new byte[2]).ToArray()
            : new[] { new byte[6], new byte[6] };
        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, planar, 1, strips);
        page.StripByteCounts = page.StripByteCounts.Take(page.StripByteCounts.Length - 1).ToArray();

        Assert.Throws<InvalidImageContentException>(() => Decode<Rgb24>(BuildTiff(page)).Dispose());
    }

    [Fact]
    public void Decode_UncompressedStripLargerThan2GB_DecodesInBands()
    {
        // 16384 x 8193 pixels with 4 x 32-bit samples is one strip of 2_147_745_792 bytes (more than 2^31),
        // while the decoded L8 image needs only 134 MB. Only the first 256 pixels are stored; they are white.
        const int width = 16384;
        const int height = 8193;
        byte[] data = new byte[256 * 16];
        data.AsSpan().Fill(0xFF);
        TiffPage page = TiffPage.Create(width, height, new ushort[] { 32, 32, 32, 32 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { data });

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        Assert.Equal(255, image[0, 0].PackedValue);
        Assert.Equal(255, image[255, 0].PackedValue);
        Assert.Equal(0, image[256, 0].PackedValue);
        Assert.Equal(0, image[0, 1].PackedValue);
        Assert.Equal(0, image[width - 1, height - 1].PackedValue);
    }

    [Fact]
    public void Decode_PlanarUncompressedPlaneLargerThanBufferLimit_DecodesInBands()
    {
        // Each 4096 x 5000 plane of 32-bit samples needs 81.92 MB, more than the 64 MB buffer limit,
        // while the decoded L8 image needs only 20.48 MB. The first 1024 pixels of each plane are white.
        const int width = 4096;
        const int height = 5000;
        byte[][] strips = Enumerable.Range(0, 4).Select(_ => Enumerable.Repeat((byte)0xFF, 1024 * 4).ToArray()).ToArray();
        TiffPage page = TiffPage.Create(width, height, new ushort[] { 32, 32, 32, 32 }, TiffPhotometricInterpretation.Rgb, true, null, strips);

        Configuration configuration = CreateConfiguration(allocationLimitMegabytes: 64);

        using Image<L8> image = Decode<L8>(BuildTiff(page), configuration);

        Assert.Equal(255, image[0, 0].PackedValue);
        Assert.Equal(255, image[1023, 0].PackedValue);
        Assert.Equal(0, image[1024, 0].PackedValue);
        Assert.Equal(0, image[width - 1, height - 1].PackedValue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_UncompressedStripAboveBufferLimit_DecodesEveryBand(bool planar)
    {
        // With a 1 MB buffer limit, the 1024 x 700 strip of 3 x 16-bit grey samples (4.3 MB chunky,
        // 1.43 MB per plane) is read in several bands, while the decoded L8 image needs 0.72 MB.
        const int width = 1024;
        const int height = 700;
        TiffPage page = TiffPage.Create(width, height, new ushort[] { 16, 16, 16 }, TiffPhotometricInterpretation.Rgb, planar, null, CreateGrey16Strips(width, height, planar));

        using Image<L8> image = Decode<L8>(BuildTiff(page), CreateConfiguration(allocationLimitMegabytes: 1));

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.Equal(Sample(x, y, 0), image[x, y].PackedValue);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_UncompressedStripTruncated_DecodesMissingRowsAsZero(bool planar)
    {
        // StripByteCounts claims whole strips, but the file ends 300 rows into the last strip. The missing
        // rows must decode as if they were zero, the same as a complete file that stores zeros there,
        // and must not repeat data from an earlier band.
        const int width = 1024;
        const int height = 700;
        const int storedRows = 300;
        byte[][] strips = CreateGrey16Strips(width, height, planar);
        int bytesPerRow = strips[^1].Length / height;
        strips[^1].AsSpan(storedRows * bytesPerRow).Clear();
        TiffPage complete = TiffPage.Create(width, height, new ushort[] { 16, 16, 16 }, TiffPhotometricInterpretation.Rgb, planar, null, strips);

        strips[^1] = strips[^1].AsSpan(0, storedRows * bytesPerRow).ToArray();
        TiffPage truncated = TiffPage.Create(width, height, new ushort[] { 16, 16, 16 }, TiffPhotometricInterpretation.Rgb, planar, null, strips);
        truncated.StripByteCounts = complete.StripByteCounts;

        using Image<L8> expected = Decode<L8>(BuildTiff(complete));
        using Image<L8> image = Decode<L8>(BuildTiff(truncated), CreateConfiguration(allocationLimitMegabytes: 1));

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.Equal(expected[x, y], image[x, y]);
            }
        }
    }

    [Fact]
    public void Decode_BigTiffStripOffsetPastEndOfFile_DecodesEveryBandAsZero()
    {
        // The strip starts past the end of the file, so all of its data is missing. Adding a later band's
        // position to the strip offset must not wrap around to the start of the file and decode those bytes.
        const int width = 1024;
        const int height = 700;
        byte[] tiff = BuildBigTiffWithStripOffset(width, height, ulong.MaxValue);

        using Image<L8> image = Decode<L8>(tiff, CreateConfiguration(allocationLimitMegabytes: 1));

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.Equal(0, image[x, y].PackedValue);
            }
        }
    }

    [Fact]
    public void Decode_CompressedStripLargerThan2GB_ThrowsWithStripSizeInMessage()
    {
        // A Deflate strip cannot be decoded in bands, so its 2_147_745_792 byte buffer is reported.
        TiffPage page = TiffPage.Create(16384, 8193, new ushort[] { 32, 32, 32, 32 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[16] });
        page.Compression = TiffCompression.Deflate;

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());

        Assert.Contains("16384x8193", ex.Message, StringComparison.Ordinal);
        Assert.Contains("2147745792", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(TiffCompression.Deflate)]
    [InlineData(TiffCompression.PackBits)]
    [InlineData(TiffCompression.Lzw)]
    public void Decode_CompressedStripByteCountAboveIntMaxValue_ThrowsInvalidImageContentException(TiffCompression compression)
    {
        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[16] });
        page.Compression = compression;
        page.StripByteCounts = new[] { 0x90000000u };

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    [Theory]
    [InlineData(TiffPhotometricInterpretation.BlackIsZero)]
    [InlineData(TiffPhotometricInterpretation.Rgb)]
    public void Decode_JpegStripHoldingAnotherFormat_ThrowsInvalidImageContentException(TiffPhotometricInterpretation photometric)
    {
        // Without JPEGTables each strip is a whole JPEG stream. A strip that holds a TIFF is not decoded by format detection,
        // which would also decode a strip that points at its own file again and again.
        ushort[] bitsPerSample = photometric == TiffPhotometricInterpretation.Rgb ? new ushort[] { 8, 8, 8 } : new ushort[] { 8 };
        byte[] nestedTiff = BuildTiff(TiffPage.Create(2, 2, bitsPerSample, photometric, false, null, new[] { new byte[4 * bitsPerSample.Length] }));
        TiffPage page = TiffPage.Create(2, 2, bitsPerSample, photometric, false, null, new[] { nestedTiff });
        page.Compression = TiffCompression.Jpeg;

        Assert.Throws<InvalidImageContentException>(() => Decode<Rgba32>(BuildTiff(page)).Dispose());
    }

    [Fact]
    public void Decode_FrameAboveAllocationLimit_ThrowsWithRealDimensions()
    {
        TiffPage page = TiffPage.Create(20000, 15000, new ushort[] { 16, 16, 16, 16 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[4096] });

        Configuration configuration = CreateConfiguration(allocationLimitMegabytes: 100);

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page), configuration).Dispose());

        Assert.Contains("20000x15000", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_DirectoriesStoredInReverseFileOrder_DecodesAllFrames()
    {
        TiffPage first = TiffPage.Create(2, 2, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 2, new[] { new byte[] { 10, 11, 12, 13 } });
        TiffPage second = TiffPage.Create(2, 2, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 2, new[] { new byte[] { 20, 21, 22, 23 } });

        using Image<L8> image = Decode<L8>(BuildTiff(new[] { first, second }, reverseIfdOrder: true));

        Assert.Equal(2, image.Frames.Count);
        Assert.Equal(10, image.Frames[0][0, 0].PackedValue);
        Assert.Equal(13, image.Frames[0][1, 1].PackedValue);
        Assert.Equal(20, image.Frames[1][0, 0].PackedValue);
        Assert.Equal(23, image.Frames[1][1, 1].PackedValue);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void Decode_DirectoryChainRevisitsDirectory_ThrowsInvalidImageContentException(int pageCount, bool reverseIfdOrder)
    {
        TiffPage[] pages = Enumerable.Range(0, pageCount)
            .Select(_ => TiffPage.Create(2, 2, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 2, new[] { new byte[4] }))
            .ToArray();

        byte[] tiff = BuildTiff(pages, reverseIfdOrder, loopToFirstIfd: true);

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(tiff).Dispose());
        Assert.Contains("circular", ex.Message, StringComparison.Ordinal);
    }

    // The reader checks the length of the data for each entry it tries to read, so the stream counts those
    // checks and stops a reader that tries every entry the count declares.
    [Theory]
    [InlineData(1UL)]
    [InlineData(5_000_000_000UL)]
    public async Task Decode_BigTiffEntryCountBeyondEndOfFile_ThrowsPromptly(ulong entryCount)
    {
        // A BigTIFF header whose first directory, at offset 16, declares entryCount entries of 20 bytes
        // each, and then ends: the file holds the count and none of the entries (GHSA-wmxv-xphr-5c9g).
        byte[] tiff = new byte[24];
        tiff[0] = (byte)'I';
        tiff[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), TiffConstants.BigTiffHeaderMagicNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(4), TiffConstants.BigTiffBytesize);
        BinaryPrimitives.WriteUInt64LittleEndian(tiff.AsSpan(8), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(tiff.AsSpan(16), entryCount);

        var reader = new EntryReader(new LengthCheckLimitStream(tiff, 100), ByteOrder.LittleEndian, Configuration.Default.MemoryAllocator);
        reader.ReadTags(isBigTiff: true, ifdOffset: 16);
        Assert.Empty(reader.Values);

        await HangGuard.WaitAsync(Task.Run(() => Assert.Throws<InvalidImageContentException>(() => Decode<L8>(tiff).Dispose()), TestContext.Current.CancellationToken));
    }

    // Four GPS directories that each start 12 bytes after the one before hold about 262,000 entries in
    // all. Before #444 the reader compared each value it added with every value before it, which took
    // tens of seconds. This test does not detect that. ExifReaderTests.ReadBigValue_AddsToTheValuesWithoutReadingThem
    // does, for ReadBigValue and the Add method it calls only.
    [Fact]
    public void Identify_OverlappingSubDirectories_IdentifiesTheImage()
    {
        byte[] block = OverlappingDirectories.Build(8, 4, ushort.MaxValue);
        byte[] tiff = new TiffTestFileBuilder()
            .AddPage(block)
            .AddLong(ExifTagValue.ImageWidth, (uint)block.Length)
            .AddLong(ExifTagValue.ImageLength, 1)
            .AddShort(ExifTagValue.BitsPerSample, 8)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.BlackIsZero)
            .AddLong(ExifTagValue.GPSIFDOffset, 8)
            .Build();

        IImageInfo info = Image.Identify(new MemoryStream(tiff, false));

        Assert.Equal(block.Length, info.Width);
    }

    [Fact]
    public void Decode_ExifPointerToItsOwnDirectory_ReadsTheDirectoryOnce()
    {
        byte[] tiff = new TiffTestFileBuilder()
            .AddPage(new byte[] { 1, 2, 3, 4 })
            .AddLong(ExifTagValue.ImageWidth, 2)
            .AddLong(ExifTagValue.ImageLength, 2)
            .AddShort(ExifTagValue.BitsPerSample, 8)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.BlackIsZero)
            .AddEntry(ExifTagValue.Software, ExifDataType.Ascii, 2, new byte[] { (byte)'x', 0 })
            .AddLong(ExifTagValue.SubIFDOffset, 0)
            .Build();
        PatchEntryValue(tiff, ExifTagValue.SubIFDOffset, BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(4)));

        using Image<L8> image = Decode<L8>(tiff);

        Assert.Single(image.Frames.RootFrame.Metadata.ExifProfile.Values, v => v.Tag == ExifTag.Software);
    }

    [Fact]
    public void Decode_LzwDataLongerThanStrip_IgnoresExcessData()
    {
        // Encode 64x64 black pixels as one LZW strip, then shrink ImageLength and RowsPerStrip to 3,
        // so the 4096 bytes of LZW data are decoded into a strip buffer of 192 bytes.
        using MemoryStream encoded = new();
        using (Image<L8> source = new(64, 64))
        {
            source.Save(encoded, new TiffEncoder { Compression = TiffCompression.Lzw, BitsPerPixel = TiffBitsPerPixel.Bit8 });
        }

        byte[] tiff = encoded.ToArray();
        Assert.Equal(1u, ReadEntryCount(tiff, ExifTagValue.StripOffsets));
        PatchEntryValue(tiff, ExifTagValue.ImageLength, 3);
        PatchEntryValue(tiff, ExifTagValue.RowsPerStrip, 3);

        using Image<L8> image = Decode<L8>(tiff);

        Assert.Equal(64, image.Width);
        Assert.Equal(3, image.Height);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                Assert.Equal(0, image[x, y].PackedValue);
            }
        }
    }

    [Fact]
    public void Decode_CcittStripPastEndOfFile_DecodesTheBytesInTheFile()
    {
        // Two Modified Huffman rows of 8 white pixels (code 10011, padded to a byte). The strip byte count runs
        // 64 bytes past the end of the file, which must not be read from whatever the buffer pool held (#430).
        TiffPage page = TiffPage.Create(8, 2, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, null, new[] { new byte[] { 0x98, 0x98 } });
        page.Compression = TiffCompression.Ccitt1D;
        page.StripByteCounts = new[] { 66u };

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.All(Pixels(image), p => Assert.Equal(255, p.PackedValue));
    }

    [Fact]
    public void Decode_PlanarPackBitsPlaneShorterThanStrip_DecodesMissingSamplesAsZero()
    {
        // Each 2x2 plane holds one PackBits literal of 2 samples, so 2 samples of each plane are missing. Pooled
        // arrays filled with 0xAB are returned first, so samples read from an uncleared buffer show (#430).
        byte[] plane = { 0x01, 10, 20 };
        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, true, null, new[] { plane, plane, plane });
        page.Compression = TiffCompression.PackBits;
        byte[] tiff = BuildTiff(page);
        DirtySharedArrayPool(16, 0xAB);

        using Image<Rgb24> image = Decode<Rgb24>(tiff);

        Assert.Equal(new Rgb24(10, 10, 10), image[0, 0]);
        Assert.Equal(new Rgb24(20, 20, 20), image[1, 0]);
        Assert.Equal(default, image[0, 1]);
        Assert.Equal(default, image[1, 1]);
    }

    [Fact]
    public void DecodeAndIdentify_NoImageFileDirectory_ThrowInvalidImageContentException()
    {
        byte[] tiff = { 0x49, 0x49, 42, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(tiff).Dispose());
        Assert.Throws<InvalidImageContentException>(() => new TiffDecoder().Identify(Configuration.Default, new MemoryStream(tiff), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DecodeAndIdentify_IccProfileStoredAsShort_KeepsTheBytes()
    {
        TiffPage page = TiffPage.Create(2, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[] { 1, 2 } });
        page.ExtraEntries.Add((ExifTagValue.IccProfile, ExifDataType.Short, new uint[] { 7 }));
        byte[] tiff = BuildTiff(page);

        using Image<L8> image = Decode<L8>(tiff);
        IImageInfo info = new TiffDecoder().Identify(Configuration.Default, new MemoryStream(tiff), TestContext.Current.CancellationToken);

        // The number fits in a byte. Profiles are kept without validation.
        Assert.Equal(new byte[] { 7 }, image.Metadata.IccProfile.ToByteArray());
        Assert.Equal(new byte[] { 7 }, image.Frames.RootFrame.Metadata.ExifProfile.GetValue(ExifTag.IccProfile).Value);
        Assert.Equal(new byte[] { 7 }, info.Metadata.IccProfile.ToByteArray());
    }

    [Theory]
    [InlineData(new byte[] { 0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF })]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x00 })]
    public void Decode_InvalidDeflateStrip_ThrowsInvalidImageContentException(byte[] strip)
    {
        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { strip });
        page.Compression = TiffCompression.Deflate;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    [Fact]
    public void Decode_JpegStripWiderThanImage_ThrowsInvalidImageContentException()
    {
        using MemoryStream jpeg = new();
        using (Image<L8> source = new(4, 2))
        {
            source.SaveAsJpeg(jpeg);
        }

        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { jpeg.ToArray() });
        page.Compression = TiffCompression.Jpeg;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    [Fact]
    public void Decode_PackBitsLiteralLongerThanStrip_IgnoresExcessData()
    {
        TiffPage page = TiffPage.Create(2, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[] { 0x03, 10, 20, 30, 40 } });
        page.Compression = TiffCompression.PackBits;

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(10, image[0, 0].PackedValue);
        Assert.Equal(20, image[1, 0].PackedValue);
    }

    [Fact]
    public void Decode_PackBitsRunWithoutItsByte_ThrowsInvalidImageContentException()
    {
        TiffPage page = TiffPage.Create(2, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[] { 0xFF } });
        page.Compression = TiffCompression.PackBits;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    [Theory]
    [InlineData(new byte[] { 0x60 })] // Vertical R1 at the end of the row: a1 is past the row.
    [InlineData(new byte[] { 0x02 })] // A 2D extension code.
    public void Decode_T6CodeOutsideTheRow_ThrowsInvalidImageContentException(byte[] strip)
    {
        TiffPage page = TiffPage.Create(8, 1, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, null, new[] { strip });
        page.Compression = TiffCompression.CcittGroup4Fax;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    [Fact]
    public void Decode_ModifiedHuffmanRunLongerThanTheRow_ThrowsInvalidImageContentException()
    {
        // A white run of 64 (makeup code 11011, terminating code 00110101) in a row of 8 pixels.
        TiffPage page = TiffPage.Create(8, 1, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, null, new[] { new byte[] { 0xD9, 0xA8 } });
        page.Compression = TiffCompression.Ccitt1D;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 1)]
    public void Decode_YCbCrSubsamplingNotOneTwoOrFour_ThrowsInvalidImageContentException(ushort horizontal, ushort vertical)
    {
        TiffPage page = TiffPage.Create(2, 2, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.YCbCr, false, null, new[] { new byte[12] });
        page.ExtraEntries.Add((ExifTagValue.YCbCrSubsampling, ExifDataType.Short, new uint[] { horizontal, vertical }));

        Assert.Throws<InvalidImageContentException>(() => Decode<Rgb24>(BuildTiff(page)).Dispose());
    }

    [Fact]
    public void Decode_SubsampledYCbCrSmallerThanOneBlock_DecodesTheBlock()
    {
        // A 1x1 image with 2x2 subsampling stores one whole block: 4 luma samples, then Cb and Cr.
        TiffPage page = TiffPage.Create(1, 1, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.YCbCr, false, null, new[] { new byte[] { 200, 0, 0, 0, 128, 128 } });
        page.ExtraEntries.Add((ExifTagValue.YCbCrSubsampling, ExifDataType.Short, new uint[] { 2, 2 }));

        using Image<Rgb24> image = Decode<Rgb24>(BuildTiff(page));

        Assert.Equal(new Rgb24(200, 200, 200), image[0, 0]);
    }

    [Fact]
    public void Decode_PlanarConfigurationNotOneOrTwo_ThrowsInvalidImageContentException()
    {
        TiffPage page = TiffPage.Create(2, 1, new ushort[] { 8, 8, 8 }, TiffPhotometricInterpretation.Rgb, false, null, new[] { new byte[6] });
        page.ExtraEntries.Add((ExifTagValue.PlanarConfiguration, ExifDataType.Short, new uint[] { 3 }));

        Assert.Throws<InvalidImageContentException>(() => Decode<Rgb24>(BuildTiff(page)).Dispose());
    }

    [Fact]
    public void Decode_PlanarWithOneSample_DecodesAsChunky()
    {
        // TIFF 6.0: with one sample per pixel, PlanarConfiguration is irrelevant.
        TiffPage page = TiffPage.Create(2, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, true, null, new[] { new byte[] { 10, 20 } });

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(10, image[0, 0].PackedValue);
        Assert.Equal(20, image[1, 0].PackedValue);
    }

    [Fact]
    public void DecodeAndIdentify_ZeroBitsPerSample_ThrowInvalidImageContentException()
    {
        TiffPage page = TiffPage.Create(2, 1, new ushort[] { 0 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[2] });
        byte[] tiff = BuildTiff(page);

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(tiff).Dispose());
        Assert.Throws<InvalidImageContentException>(() => new TiffDecoder().Identify(Configuration.Default, new MemoryStream(tiff), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Decode_CompressionZero_ThrowsInvalidImageContentException()
    {
        TiffPage page = TiffPage.Create(2, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[2] });
        page.Compression = TiffCompression.Invalid;

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)).Dispose());
    }

    [Fact]
    public void Decode_StripOffsetsWithoutValue_ThrowsInvalidImageContentException()
    {
        // A LONG8 entry with a count of 0 in a classic TIFF is read as 4 / 8 = 0 values.
        TiffPage page = TiffPage.Create(2, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, null, new[] { new byte[2] });
        byte[] tiff = BuildTiff(page);
        int entry = FindEntry(tiff, ExifTagValue.StripOffsets);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(entry + 2), (ushort)ExifDataType.Long8);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(entry + 4), 0);

        Assert.Throws<InvalidImageContentException>(() => Decode<L8>(tiff).Dispose());
    }

    [Fact]
    public void Decode_BigTiffCompressedStripOffsetPastEndOfFile_DecodesAsZero()
    {
        byte[] tiff = BuildBigTiffWithStripOffset(2, 2, ulong.MaxValue, TiffCompression.PackBits);

        using Image<L8> image = Decode<L8>(tiff);

        Assert.All(Pixels(image), p => Assert.Equal(0, p.PackedValue));
    }

    private static IEnumerable<TPixel> Pixels<TPixel>(Image<TPixel> image)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                yield return image[x, y];
            }
        }
    }

    private static void DirtySharedArrayPool(int length, byte value)
    {
        byte[][] arrays = new byte[8][];
        for (int i = 0; i < arrays.Length; i++)
        {
            arrays[i] = ArrayPool<byte>.Shared.Rent(length);
            arrays[i].AsSpan().Fill(value);
        }

        foreach (byte[] array in arrays)
        {
            ArrayPool<byte>.Shared.Return(array);
        }
    }

    private static byte Sample(int x, int y, int channel) => (byte)((x * 7) + (y * 101) + (channel * 53));

    /// <summary>
    /// Creates the strips of a grey image stored as 3 x 16-bit RGB samples, one strip for the image
    /// (chunky) or one strip per plane (planar). Each sample is <c>Sample(x, y, 0) * 257</c>.
    /// </summary>
    private static byte[][] CreateGrey16Strips(int width, int height, bool planar)
    {
        int planes = planar ? 3 : 1;
        int samplesPerPixel = planar ? 1 : 3;
        byte[][] strips = new byte[planes][];
        for (int plane = 0; plane < planes; plane++)
        {
            byte[] data = new byte[width * height * samplesPerPixel * 2];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    for (int sample = 0; sample < samplesPerPixel; sample++)
                    {
                        int index = ((((y * width) + x) * samplesPerPixel) + sample) * 2;
                        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(index), (ushort)(Sample(x, y, 0) * 257));
                    }
                }
            }

            strips[plane] = data;
        }

        return strips;
    }

    private static Image<TPixel> Decode<TPixel>(byte[] tiff, Configuration configuration = null)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using MemoryStream stream = new(tiff, false);
        return Image.Load<TPixel>(configuration ?? Configuration.Default, stream, new TiffDecoder());
    }

    private static Configuration CreateConfiguration(int allocationLimitMegabytes)
    {
        Configuration configuration = Configuration.Default.Clone();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = allocationLimitMegabytes });
        return configuration;
    }

    private static byte[] BuildTiff(TiffPage page) => BuildTiff(new[] { page });

    /// <summary>
    /// Writes a little-endian TIFF. The IFDs follow the header in page order, or in reverse page order
    /// when <paramref name="reverseIfdOrder"/> is set. The strip data of each page follows, so the
    /// last strip ends the file.
    /// </summary>
    private static byte[] BuildTiff(IReadOnlyList<TiffPage> pages, bool reverseIfdOrder = false, bool loopToFirstIfd = false)
    {
        List<byte> bytes = new() { 0x49, 0x49, 42, 0, 0, 0, 0, 0 };

        // Entry and value sizes do not depend on the data offsets, so the data can be placed first.
        uint[] dataOffsets = new uint[pages.Count];
        uint dataOffset = (uint)bytes.Count;
        foreach (TiffPage page in pages)
        {
            foreach ((ExifTagValue _, ExifDataType type, uint[] entryValues) in page.GetEntries(0))
            {
                int size = entryValues.Length * ValueSize(type);
                dataOffset += 12 + (uint)(size > 4 ? size : 0);
            }

            dataOffset += 2 + 4;
        }

        for (int i = 0; i < pages.Count; i++)
        {
            dataOffsets[i] = dataOffset;
            dataOffset += (uint)pages[i].Data.Length;
        }

        uint[] ifdOffsets = new uint[pages.Count];
        int[] nextIfdPositions = new int[pages.Count];
        IEnumerable<int> order = Enumerable.Range(0, pages.Count);
        foreach (int i in reverseIfdOrder ? order.Reverse() : order)
        {
            ifdOffsets[i] = (uint)bytes.Count;
            List<(ExifTagValue Tag, ExifDataType Type, uint[] Values)> entries = pages[i].GetEntries(dataOffsets[i]);

            int valuesOffset = bytes.Count + 2 + (entries.Count * 12) + 4;
            List<byte> values = new();
            AddUInt16(bytes, (ushort)entries.Count);
            foreach ((ExifTagValue tag, ExifDataType type, uint[] entryValues) in entries)
            {
                AddUInt16(bytes, (ushort)tag);
                AddUInt16(bytes, (ushort)type);
                AddUInt32(bytes, (uint)entryValues.Length);

                List<byte> target = entryValues.Length * ValueSize(type) <= 4 ? bytes : values;
                if (target == values)
                {
                    AddUInt32(bytes, (uint)(valuesOffset + values.Count));
                }

                int start = target.Count;
                foreach (uint value in entryValues)
                {
                    if (type == ExifDataType.Short)
                    {
                        AddUInt16(target, (ushort)value);
                    }
                    else if (type == ExifDataType.Undefined)
                    {
                        target.Add((byte)value);
                    }
                    else
                    {
                        AddUInt32(target, value);
                    }
                }

                while (target == bytes && target.Count - start < 4)
                {
                    target.Add(0);
                }
            }

            nextIfdPositions[i] = bytes.Count;
            AddUInt32(bytes, 0);
            bytes.AddRange(values);
        }

        foreach (TiffPage page in pages)
        {
            bytes.AddRange(page.Data);
        }

        byte[] tiff = bytes.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), ifdOffsets[0]);
        for (int i = 0; i < pages.Count; i++)
        {
            uint next = i + 1 < pages.Count ? ifdOffsets[i + 1] : loopToFirstIfd ? ifdOffsets[0] : 0;
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(nextIfdPositions[i]), next);
        }

        return tiff;
    }

    private static int ValueSize(ExifDataType type) => type switch
    {
        ExifDataType.Undefined => 1,
        ExifDataType.Short => 2,
        _ => 4,
    };

    /// <summary>
    /// Writes a little-endian BigTIFF with one uncompressed strip of 3 x 16-bit RGB samples at the given offset.
    /// The file is padded with 0xFF bytes to more than the strip size, so a wrapped offset lands inside it.
    /// </summary>
    private static byte[] BuildBigTiffWithStripOffset(int width, int height, ulong stripOffset, TiffCompression compression = TiffCompression.None)
    {
        ulong stripByteCount = (ulong)width * (ulong)height * 6;
        (ExifTagValue Tag, ExifDataType Type, ulong Count, ulong Value)[] entries =
        {
            (ExifTagValue.ImageWidth, ExifDataType.Long, 1, (ulong)width),
            (ExifTagValue.ImageLength, ExifDataType.Long, 1, (ulong)height),
            (ExifTagValue.BitsPerSample, ExifDataType.Short, 3, 16 | (16UL << 16) | (16UL << 32)),
            (ExifTagValue.Compression, ExifDataType.Short, 1, (ulong)compression),
            (ExifTagValue.PhotometricInterpretation, ExifDataType.Short, 1, (ulong)TiffPhotometricInterpretation.Rgb),
            (ExifTagValue.StripOffsets, ExifDataType.Long8, 1, stripOffset),
            (ExifTagValue.SamplesPerPixel, ExifDataType.Short, 1, 3),
            (ExifTagValue.RowsPerStrip, ExifDataType.Long, 1, (ulong)height),
            (ExifTagValue.StripByteCounts, ExifDataType.Long8, 1, stripByteCount),
        };

        // Header: byte order, version 43, offset size 8, reserved, first IFD offset.
        List<byte> bytes = new() { 0x49, 0x49, 43, 0, 8, 0, 0, 0 };
        AddUInt64(bytes, 16);
        AddUInt64(bytes, (ulong)entries.Length);
        foreach ((ExifTagValue tag, ExifDataType type, ulong count, ulong value) in entries)
        {
            AddUInt16(bytes, (ushort)tag);
            AddUInt16(bytes, (ushort)type);
            AddUInt64(bytes, count);
            AddUInt64(bytes, value);
        }

        AddUInt64(bytes, 0);
        bytes.AddRange(Enumerable.Repeat((byte)0xFF, (int)stripByteCount));
        return bytes.ToArray();
    }

    private static void AddUInt64(List<byte> bytes, ulong value)
    {
        AddUInt32(bytes, (uint)value);
        AddUInt32(bytes, (uint)(value >> 32));
    }

    private static void AddUInt16(List<byte> bytes, ushort value)
    {
        bytes.Add((byte)value);
        bytes.Add((byte)(value >> 8));
    }

    private static void AddUInt32(List<byte> bytes, uint value)
    {
        AddUInt16(bytes, (ushort)value);
        AddUInt16(bytes, (ushort)(value >> 16));
    }

    private static int FindEntry(byte[] tiff, ExifTagValue tag)
    {
        int ifdOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(4));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(ifdOffset));
        for (int i = 0; i < count; i++)
        {
            int entry = ifdOffset + 2 + (i * 12);
            if (BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(entry)) == (ushort)tag)
            {
                return entry;
            }
        }

        throw new InvalidOperationException($"Tag {tag} not found.");
    }

    private static uint ReadEntryCount(byte[] tiff, ExifTagValue tag)
        => BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(FindEntry(tiff, tag) + 4));

    private static void PatchEntryValue(byte[] tiff, ExifTagValue tag, uint value)
    {
        int entry = FindEntry(tiff, tag);
        if (BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(entry + 2)) == (ushort)ExifDataType.Short)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(entry + 8), (ushort)value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(entry + 8), value);
        }
    }

    private sealed class TiffPage
    {
        public int Width { get; private set; }

        public int Height { get; private set; }

        public ushort[] BitsPerSample { get; private set; }

        public TiffPhotometricInterpretation Photometric { get; private set; }

        public TiffCompression Compression { get; set; } = TiffCompression.None;

        public TiffPredictor? Predictor { get; set; }

        public bool Planar { get; private set; }

        public uint? RowsPerStrip { get; private set; }

        public byte[] Data { get; set; }

        public uint[] StripOffsets { get; set; }

        public uint[] StripByteCounts { get; set; }

        /// <summary>
        /// Gets entries added to the directory. Each replaces an entry of the same tag.
        /// </summary>
        public List<(ExifTagValue Tag, ExifDataType Type, uint[] Values)> ExtraEntries { get; } = new();

        public static TiffPage Create(int width, int height, ushort[] bitsPerSample, TiffPhotometricInterpretation photometric, bool planar, uint? rowsPerStrip, IReadOnlyList<byte[]> strips)
        {
            uint[] offsets = new uint[strips.Count];
            uint[] counts = new uint[strips.Count];
            uint position = 0;
            for (int i = 0; i < strips.Count; i++)
            {
                offsets[i] = position;
                counts[i] = (uint)strips[i].Length;
                position += counts[i];
            }

            return new TiffPage
            {
                Width = width,
                Height = height,
                BitsPerSample = bitsPerSample,
                Photometric = photometric,
                Planar = planar,
                RowsPerStrip = rowsPerStrip,
                Data = strips.SelectMany(s => s).ToArray(),
                StripOffsets = offsets,
                StripByteCounts = counts,
            };
        }

        /// <summary>
        /// Points every strip entry at the first strip.
        /// </summary>
        public void RepeatStrip(int count)
        {
            this.StripOffsets = Enumerable.Repeat(this.StripOffsets[0], count).ToArray();
            this.StripByteCounts = Enumerable.Repeat(this.StripByteCounts[0], count).ToArray();
        }

        public List<(ExifTagValue Tag, ExifDataType Type, uint[] Values)> GetEntries(uint dataOffset)
        {
            List<(ExifTagValue Tag, ExifDataType Type, uint[] Values)> entries = new()
            {
                (ExifTagValue.ImageWidth, ExifDataType.Long, new[] { (uint)this.Width }),
                (ExifTagValue.ImageLength, ExifDataType.Long, new[] { (uint)this.Height }),
                (ExifTagValue.BitsPerSample, ExifDataType.Short, this.BitsPerSample.Select(b => (uint)b).ToArray()),
                (ExifTagValue.Compression, ExifDataType.Short, new[] { (uint)this.Compression }),
                (ExifTagValue.PhotometricInterpretation, ExifDataType.Short, new[] { (uint)this.Photometric }),
                (ExifTagValue.StripOffsets, ExifDataType.Long, this.StripOffsets.Select(o => o + dataOffset).ToArray()),
                (ExifTagValue.SamplesPerPixel, ExifDataType.Short, new[] { (uint)this.BitsPerSample.Length }),
                (ExifTagValue.StripByteCounts, ExifDataType.Long, this.StripByteCounts),
            };

            if (this.RowsPerStrip.HasValue)
            {
                entries.Add((ExifTagValue.RowsPerStrip, ExifDataType.Long, new[] { this.RowsPerStrip.Value }));
            }

            if (this.Predictor.HasValue)
            {
                entries.Add((ExifTagValue.Predictor, ExifDataType.Short, new[] { (uint)this.Predictor.Value }));
            }

            if (this.Planar)
            {
                entries.Add((ExifTagValue.PlanarConfiguration, ExifDataType.Short, new[] { (uint)TiffPlanarConfiguration.Planar }));
            }

            foreach ((ExifTagValue Tag, ExifDataType Type, uint[] Values) extra in this.ExtraEntries)
            {
                entries.RemoveAll(e => e.Tag == extra.Tag);
                entries.Add(extra);
            }

            entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));
            return entries;
        }
    }

    /// <summary>
    /// Fails the test once its length has been read more than <paramref name="maxChecks"/> times.
    /// </summary>
    private sealed class LengthCheckLimitStream(byte[] buffer, int maxChecks) : MemoryStream(buffer, false)
    {
        private int checks;

        public override long Length
        {
            get
            {
                Assert.True(++this.checks <= maxChecks, $"The reader checked the length of the data over {maxChecks} times.");
                return base.Length;
            }
        }
    }
}
