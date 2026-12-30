// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Compression.Zlib;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Compression;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Compressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <content>
/// Files whose strips share most of their data, so that the strips hold many times the bytes of the file.
/// </content>
public partial class TiffDecoderMalformedInputTests
{
    private const int StripLimitPadding = 1_000_000;

    // The byte counts all differ, so each strip must be read. Together they are 50 times the length of the file, and
    // nearly all of the bytes hold no pixels.
    [Theory]
    [InlineData(TiffCompression.Deflate, false, false)]
    [InlineData(TiffCompression.Deflate, true, false)]
    [InlineData(TiffCompression.OldDeflate, false, false)]
    [InlineData(TiffCompression.Jpeg, false, false)]
    [InlineData(TiffCompression.Jpeg, true, false)]
    [InlineData(TiffCompression.Ccitt1D, false, false)]
    [InlineData(TiffCompression.Ccitt1D, false, true)]
    [InlineData(TiffCompression.CcittGroup3Fax, false, false)]
    [InlineData(TiffCompression.CcittGroup3Fax, false, true)]
    [InlineData(TiffCompression.CcittGroup4Fax, false, false)]
    [InlineData(TiffCompression.CcittGroup4Fax, false, true)]
    public void Decode_StripsHoldManyTimesTheFile_ThrowsBeforeReadingThemAll(TiffCompression compression, bool planar, bool lowerOrderBitsFirst)
    {
        const int stripsPerPlane = 50;
        TiffPage page = OverlappingStrips(compression, planar, lowerOrderBitsFirst, stripsPerPlane, StripLimitPadding);
        using CountingStream stream = new(BuildTiff(page));

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Image.Load<L8>(Configuration.Default, stream, new TiffDecoder()));

        long limit = (16 * stream.Length) + (4 * 1024 * 1024);
        Assert.StartsWith($"The TIFF strips hold more than {limit} bytes ", ex.Message);

        // Each strip of deflate data is read a second time to measure it.
        Assert.InRange(stream.BytesRead, 0, 2 * (limit + (2 * stream.Length)));
    }

    // Each EOL is an empty row, so the rows are full after the first bytes of a strip.
    [Fact]
    public void Decode_Group3StripsOfEndOfLinesHoldManyTimesTheFile_LoadsWithoutReadingThemAll()
    {
        const int stripCount = 50;
        byte[] data = Enumerable.Repeat(new byte[] { 0x00, 0x10, 0x01 }, StripLimitPadding / 3).SelectMany(b => b).ToArray();
        TiffPage page = TiffPage.Create(4, stripCount, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, 1, new[] { data });
        page.Compression = TiffCompression.CcittGroup3Fax;
        page.RepeatStrip(stripCount);
        for (int i = 0; i < stripCount; i++)
        {
            page.StripByteCounts[i] -= (uint)(i * 3);
        }

        using CountingStream stream = new(BuildTiff(page));
        using Image<L8> image = Image.Load<L8>(Configuration.Default, stream, new TiffDecoder());

        Assert.All(FramePixels(image.Frames.RootFrame), p => Assert.Equal(255, p));
        Assert.InRange(stream.BytesRead, 0, 2 * stream.Length);
    }

    // Each byte count reaches the end of the file, as some writers store it. The decoder stops when the rows are full.
    [Theory]
    [InlineData(TiffCompression.PackBits, 8)]
    [InlineData(TiffCompression.Lzw, 8)]
    [InlineData(TiffCompression.Deflate, 8)]
    [InlineData(TiffCompression.Jpeg, 8)]
    [InlineData(TiffCompression.Ccitt1D, 1)]
    [InlineData(TiffCompression.CcittGroup3Fax, 1)]
    [InlineData(TiffCompression.CcittGroup4Fax, 1)]
    public void Decode_ByteCountsReachTheEndOfTheFile_LoadsWithoutReadingItAgain(TiffCompression compression, int bitsPerPixel)
    {
        const int width = 400;

        // The last strip has fewer rows.
        const int height = 60;
        const int rowsPerStrip = 8;
        TiffPage[] pages = Enumerable.Range(0, 100).Select(i => NoisePage(compression, bitsPerPixel, width, height, rowsPerStrip, i)).ToArray();
        using Image<L8> expected = Decode<L8>(BuildTiff(pages));
        foreach (TiffPage page in pages)
        {
            // Each strip is cut at the end of the file.
            page.StripByteCounts.AsSpan().Fill(int.MaxValue);
        }

        using CountingStream stream = new(BuildTiff(pages));
        using Image<L8> image = Image.Load<L8>(Configuration.Default, stream, new TiffDecoder());

        Assert.Equal(pages.Length, image.Frames.Count);
        for (int i = 0; i < pages.Length; i++)
        {
            Assert.Equal(FramePixels(expected.Frames[i]), FramePixels(image.Frames[i]));
        }

        // The stream reads 8 KB at a time.
        Assert.InRange(stream.BytesRead, stream.Length / 2, (4 * stream.Length) + (pages.Length * pages[0].StripOffsets.Length * 3 * 8192L));
    }

    // The bytes after the data of the last strip would give the rows that the strip does not have.
    [Theory]
    [InlineData(TiffCompression.PackBits, 8)]
    [InlineData(TiffCompression.Lzw, 8)]
    [InlineData(TiffCompression.Deflate, 8)]
    [InlineData(TiffCompression.Jpeg, 8)]
    [InlineData(TiffCompression.Ccitt1D, 1)]
    [InlineData(TiffCompression.CcittGroup3Fax, 1)]
    [InlineData(TiffCompression.CcittGroup4Fax, 1)]
    public void Decode_LastStripWithFewerRowsAndALargeByteCount_Loads(TiffCompression compression, int bitsPerPixel)
    {
        TiffPage page = NoisePage(compression, bitsPerPixel, 400, 60, 8, 1);
        using Image<L8> expected = Decode<L8>(BuildTiff(page));

        // A PackBits literal of 128 bytes, cut after 100.
        page.Data = page.Data.Concat(Enumerable.Repeat((byte)127, 100)).ToArray();
        page.StripByteCounts[^1] += 100;

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.Equal(Pixels(expected), Pixels(image));
    }

    // Each page decodes the strip again. Together the strips have more than 16 times the bytes of the file, and all of
    // them give pixels.
    [Theory]
    [InlineData(TiffCompression.PackBits, 8)]
    [InlineData(TiffCompression.Lzw, 8)]
    [InlineData(TiffCompression.Deflate, 8)]
    [InlineData(TiffCompression.Jpeg, 8)]
    [InlineData(TiffCompression.Ccitt1D, 1)]
    [InlineData(TiffCompression.CcittGroup3Fax, 1)]
    [InlineData(TiffCompression.CcittGroup4Fax, 1)]
    public void Decode_PagesShareAStripOfNoise_Loads(TiffCompression compression, int bitsPerPixel)
    {
        const int size = 400;
        TiffPage[] pages = Enumerable.Range(0, 60).Select(_ => NoisePage(compression, bitsPerPixel, size, size, size, 1)).ToArray();
        ShareDataOfFirstPage(pages);
        byte[] tiff = BuildTiff(pages);

        using Image<L8> image = Decode<L8>(tiff);

        Assert.Equal(pages.Length, image.Frames.Count);
        Assert.Equal(FramePixels(image.Frames[0]), FramePixels(image.Frames[pages.Length - 1]));
        Assert.True(FramePixels(image.Frames[0]).Distinct().Count() > 1);
    }

    // Two small strips take turns, so each is decoded again, headers and all.
    [Fact]
    public void Decode_SmallJpegStripsTakeTurns_Loads()
    {
        const int stripCount = 12_000;
        TiffPage page = JpegStripsPage(16, 16 * stripCount, 1, false, 16, null, JpegStrip(16, 16, false), JpegStrip(16, 16, false));
        page.StripOffsets = Enumerable.Range(0, stripCount).Select(i => page.StripOffsets[i % 2]).ToArray();
        page.StripByteCounts = Enumerable.Range(0, stripCount).Select(i => page.StripByteCounts[i % 2]).ToArray();
        byte[] tiff = BuildTiff(page);
        Assert.InRange((16 * tiff.Length) + (4 * 1024 * 1024), 1, page.StripByteCounts.Sum(c => (long)c));

        using Image<L8> image = Decode<L8>(tiff);

        Assert.Equal(image[0, 0], image[0, image.Height - 16]);
    }

    // The decoder skips a comment without reading it, and the metadata of a strip too.
    [Theory]
    [InlineData(JpegConstants.Markers.COM, "")]
    [InlineData(JpegConstants.Markers.APP1, "Exif\0\0")]
    [InlineData(JpegConstants.Markers.APP2, "ICC_PROFILE\0\u0001\u0010")]
    [InlineData(JpegConstants.Markers.APP13, "Photoshop 3.0\0")]
    public void Decode_PagesShareAJpegStripWithLongMetadata_Loads(byte marker, string identifier)
    {
        byte[] jpeg = JpegStrip(8, 8, false);
        byte[] metadata = new byte[] { 0xFF, marker, 0xFF, 0xFF }.Concat(identifier.Select(c => (byte)c)).Concat(new byte[0xFFFD - identifier.Length]).ToArray();
        byte[] strip = jpeg.Take(2).Concat(Enumerable.Repeat(metadata, 16).SelectMany(b => b)).Concat(jpeg.Skip(2)).ToArray();
        TiffPage[] pages = Enumerable.Range(0, 100).Select(_ => JpegStripsPage(8, 8, 1, false, 8, null, strip)).ToArray();
        ShareDataOfFirstPage(pages);

        using Image<L8> image = Decode<L8>(BuildTiff(pages));

        Assert.Equal(pages.Length, image.Frames.Count);
    }

    // The data ends long before the byte counts do, and the bytes after it are not read.
    [Theory]
    [InlineData(TiffCompression.PackBits, false)]
    [InlineData(TiffCompression.Lzw, false)]
    [InlineData(TiffCompression.Jpeg, false)]
    [InlineData(TiffCompression.Jpeg, true)]
    [InlineData(TiffCompression.CcittGroup4Fax, false)]
    public void Decode_ByteCountsReachPastTheData_LoadsWithoutReadingTheRest(TiffCompression compression, bool planar)
    {
        TiffPage page = OverlappingStrips(compression, planar, false, 50, StripLimitPadding, true);
        using CountingStream stream = new(BuildTiff(page));

        using Image<L8> image = Image.Load<L8>(Configuration.Default, stream, new TiffDecoder());

        Assert.Equal(50, image.Height);

        // Each of the 50 strips of a plane takes 1 or 2 reads of 8 KB.
        Assert.InRange(stream.BytesRead, 1, page.StripOffsets.Length * 3 * 8192L);
    }

    [Fact]
    public void Decode_StripsOfAllPagesHoldManyTimesTheFile_ThrowsInvalidImageContentException()
    {
        // The strips of one page hold about 3 times the file.
        TiffPage[] pages = Enumerable.Range(0, 10).Select(_ => OverlappingStrips(TiffCompression.Deflate, false, false, 30, StripLimitPadding / 10)).ToArray();

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(pages)));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
    }

    [Fact]
    public void Decode_LongStripSharedByManyPages_ThrowsInvalidImageContentException()
    {
        // Each page decodes the strip again.
        TiffPage[] pages = Enumerable.Range(0, 50).Select(_ => OverlappingStrips(TiffCompression.Deflate, false, false, 1, StripLimitPadding)).ToArray();
        ShareDataOfFirstPage(pages);

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(pages)));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
    }

    // The strip is as long as its rows, so the uncompressed page reads it too, as samples. The other pages read the tables
    // in it each time.
    [Fact]
    public void Decode_LongStripSharedByPagesOfTwoCompressions_ThrowsInvalidImageContentException()
    {
        const int size = 1000;
        byte[] strip = JpegStripWithUnusedTables(size, size, (size * size) - 1000);
        strip = strip.Concat(new byte[(size * size) - strip.Length]).ToArray();
        TiffPage[] pages = Enumerable.Range(0, 50).Select(_ => JpegStripsPage(size, size, 1, false, size, null, strip)).ToArray();
        ShareDataOfFirstPage(pages);
        pages[2].Compression = TiffCompression.None;

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(pages)));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
    }

    // The strip is longer than the allocation limit, and its first 3 MB are empty blocks.
    [Fact]
    public void Decode_LongDeflateStripWithALowAllocationLimit_Loads()
    {
        TiffPage[] pages = Enumerable.Range(0, 5).Select(_ =>
        {
            TiffPage page = TiffPage.Create(8, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 1, new[] { PaddedDeflateStrip(3 * StripLimitPadding) });
            page.Compression = TiffCompression.Deflate;
            return page;
        }).ToArray();
        ShareDataOfFirstPage(pages);
        byte[] tiff = BuildTiff(pages);
        Assert.InRange(tiff.Length, 3 * StripLimitPadding, 4 * StripLimitPadding);

        using Image<L8> image = Decode<L8>(tiff, CreateConfiguration(allocationLimitMegabytes: 1));

        Assert.Equal(FramePixels(image.Frames[0]), FramePixels(image.Frames[4]));
        Assert.NotEqual(new byte[8], FramePixels(image.Frames[4]));
    }

    // Each page reads the no-operation bytes again.
    [Fact]
    public void Decode_NoOperationBytesSharedByManyPages_ThrowsInvalidImageContentException()
    {
        TiffPage[] pages = Enumerable.Range(0, 50).Select(_ =>
        {
            TiffPage page = TiffPage.Create(8, 1, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 1, new[] { PaddedPackBitsStrip(StripLimitPadding) });
            page.Compression = TiffCompression.PackBits;
            return page;
        }).ToArray();
        ShareDataOfFirstPage(pages);

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(pages)));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
    }

    // The data of each strip gives its samples, and two byte counts take turns so that each strip is decoded again.
    [Fact]
    public void Decode_LosslessJpegStripsShareTheirData_Loads()
    {
        const int width = 35;
        const int height = 27;
        const int stripCount = 3000;
        byte[] jpeg = LosslessJpeg("rgb8-psv1");
        using Image<Rgb24> expected = Decode<Rgb24>(BuildTiff(JpegStripsPage(width, height, 3, false, height, null, jpeg)));
        TiffPage page = JpegStripsPage(width, height * stripCount, 3, false, height, null, jpeg.Append((byte)0).ToArray());
        page.RepeatStrip(stripCount);
        for (int i = 1; i < stripCount; i += 2)
        {
            page.StripByteCounts[i]--;
        }

        byte[] tiff = BuildTiff(page);
        Assert.InRange((16 * tiff.Length) + (4 * 1024 * 1024), 1, page.StripByteCounts.Sum(c => (long)c));

        using Image<Rgb24> image = Decode<Rgb24>(tiff);

        Assert.Equal(Pixels(expected), Pixels(image).Skip((stripCount - 1) * width * height));
    }

    // The strips of the pages have the same offsets, or all have offsets of their own. The first pages hold more bytes that give no pixels than the file.
    [Fact]
    public void Decode_PagesWithManyStrips_KeepsNothingPerStrip()
    {
        const int pageCount = 10;
        const int stripCount = 10_000;
        long equalOffsets = CountAllocatedBytes(0);
        long manyOffsets = CountAllocatedBytes(stripCount);

        Assert.InRange(manyOffsets - equalOffsets, long.MinValue, pageCount * stripCount * 4);

        static long CountAllocatedBytes(int offsetStep)
        {
            TiffPage[] padded = Enumerable.Range(0, 3).Select(_ =>
            {
                TiffPage page = TiffPage.Create(4, stripCount, new ushort[] { 1 }, TiffPhotometricInterpretation.BlackIsZero, false, stripCount, new[] { new byte[3 * StripLimitPadding] });
                page.Compression = TiffCompression.Ccitt1D;
                return page;
            }).ToArray();
            ShareDataOfFirstPage(padded);
            TiffPage[] shared = Enumerable.Range(0, pageCount).Select(i =>
            {
                TiffPage page = TiffPage.Create(4, stripCount, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 1, new[] { new byte[(pageCount + 1) * stripCount] });
                page.RepeatStrip(stripCount);
                for (int strip = 0; strip < stripCount; strip++)
                {
                    page.StripOffsets[strip] = (uint)((i * offsetStep) + strip);
                    page.StripByteCounts[strip] = 4;
                }

                return page;
            }).ToArray();
            ShareDataOfFirstPage(shared);
            byte[] tiff = BuildTiff(padded.Concat(shared).ToArray());

            // The default allocator rents from the shared array pool, so what other tests do with it would change the count.
            Configuration configuration = Configuration.Default.Clone();
            configuration.MemoryAllocator = new SimpleGcMemoryAllocator();
            long before = GC.GetAllocatedBytesForCurrentThread();
            using Image<L8> image = Decode<L8>(tiff, configuration);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    // Two strips take turns. They are short enough to be decoded each time, but nearly all of their bytes do nothing.
    [Fact]
    public void Decode_ShortStripsWithPaddingTakeTurns_ThrowsInvalidImageContentException()
    {
        const int stripCount = 100_000;
        byte[] data = PaddedPackBitsStrip(240);
        TiffPage page = TiffPage.Create(8, stripCount, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 1, new[] { data });
        page.Compression = TiffCompression.PackBits;
        page.RepeatStrip(stripCount);
        for (int i = 1; i < stripCount; i += 2)
        {
            page.StripByteCounts[i]++;
        }

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
    }

    // The strips that take turns or repeat in each page are decoded again, and hold hundreds of times the file.
    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public void Decode_BlankStripSharedByEverySecondEntry_Loads(int pageCount, bool planar)
    {
        const int width = 512;
        const int rowsPerStrip = 32;
        const int stripsPerPlane = 1000;
        ushort[] bitsPerSample = planar ? new ushort[] { 8, 8, 8 } : new ushort[] { 8 };
        TiffPhotometricInterpretation photometric = planar ? TiffPhotometricInterpretation.Rgb : TiffPhotometricInterpretation.BlackIsZero;
        byte[] blank = Enumerable.Repeat((byte)255, width * rowsPerStrip).ToArray();
        byte[] gray = Enumerable.Repeat((byte)99, width * rowsPerStrip).ToArray();
        TiffPage[] pages = new TiffPage[pageCount];
        for (int i = 0; i < pageCount; i++)
        {
            TiffPage page = TiffPage.Create(width, rowsPerStrip * stripsPerPlane / pageCount, bitsPerSample, photometric, planar, rowsPerStrip, new[] { blank, gray });
            page.RepeatStrip(stripsPerPlane / pageCount * bitsPerSample.Length);
            for (int strip = 0; strip < page.StripOffsets.Length; strip++)
            {
                page.StripOffsets[strip] = (strip % (stripsPerPlane / pageCount)) % 2 == 0 ? 0 : (uint)blank.Length;
            }

            pages[i] = page;
        }

        ShareDataOfFirstPage(pages);
        byte[] tiff = BuildTiff(pages);
        Assert.InRange(tiff.Length, 1, 100_000 * pageCount);

        using Image<L8> image = Decode<L8>(tiff);

        Assert.Equal(pageCount, image.Frames.Count);
        Assert.Equal(255, image.Frames[pageCount - 1][width - 1, 0].PackedValue);
        Assert.Equal(99, image.Frames[pageCount - 1][width - 1, image.Height - 1].PackedValue);
    }

    // Some writers store the size of the rows as the byte count of a compressed strip. The strips of this fax page
    // then hold about 45 times the file.
    [Fact]
    public void Decode_ByteCountsAreTheSizeOfTheRows_Loads()
    {
        const int width = 2480;
        const int height = 3508;
        const int rowsPerStrip = 32;
        const int bytesPerRow = width / 8;

        // Two runs of 128 zeros and one of 54 fill a row.
        byte[] strip = Enumerable.Repeat(new byte[] { 0x81, 0, 0x81, 0, 0xCB, 0 }, rowsPerStrip).SelectMany(b => b).ToArray();
        TiffPage page = TiffPage.Create(width, height, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, rowsPerStrip, Enumerable.Repeat(strip, (height + rowsPerStrip - 1) / rowsPerStrip).ToArray());
        page.Compression = TiffCompression.PackBits;
        page.StripByteCounts.AsSpan().Fill(bytesPerRow * rowsPerStrip);

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.All(Pixels(image), p => Assert.Equal(255, p.PackedValue));
    }

    // The byte count of each page is the size of its rows. Together they are more than 16 times the length of the file and 4 MiB.
    [Theory]
    [InlineData(TiffCompression.CcittGroup4Fax)]
    [InlineData(TiffCompression.PackBits)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.Deflate)]
    public void Decode_PagesWithByteCountsOfTheSizeOfTheRows_Loads(TiffCompression compression)
    {
        const int width = 1728;
        const int height = 550;
        const int pageCount = 100;
        const int bytesPerPage = width / 8 * height;
        byte[] rows = Enumerable.Repeat((byte)0xFF, bytesPerPage).ToArray();
        rows.AsSpan(bytesPerPage - (width / 8), 8).Clear();
        byte[] strip = compression switch
        {
            // White rows of one bit each, then a row of 64 black pixels, and the code for the end of the data.
            TiffCompression.CcittGroup4Fax => Enumerable.Repeat((byte)0xFF, (height - 6) / 8)
                .Concat(ToBytes(new string('1', height - 1 - ((height - 6) / 8 * 8)) + "001" + "00110101" + "0000001111" + "0000110111" + "1" + "000000000001000000000001"))
                .ToArray(),

            // Runs of 108 bytes, two to a row. The first run of the last row is split.
            TiffCompression.PackBits => Enumerable.Repeat(new byte[] { 0x95, 0xFF }, (2 * height) - 2).SelectMany(b => b)
                .Concat(new byte[] { 0xF9, 0, 0x9D, 0xFF, 0x95, 0xFF })
                .ToArray(),
            _ => CompressStrip(compression, rows),
        };

        // White runs are 0 bits.
        TiffPhotometricInterpretation photometric = compression == TiffCompression.CcittGroup4Fax ? TiffPhotometricInterpretation.WhiteIsZero : TiffPhotometricInterpretation.BlackIsZero;
        TiffPage[] pages = Enumerable.Range(0, pageCount).Select(_ =>
        {
            TiffPage page = TiffPage.Create(width, height, new ushort[] { 1 }, photometric, false, height, new[] { strip });
            page.Compression = compression;
            page.StripByteCounts[0] = bytesPerPage;
            return page;
        }).ToArray();

        // A strip is cut at the end of the file, so the last page is followed by the bytes that its byte count claims.
        pages[pageCount - 1].Data = strip.Concat(new byte[bytesPerPage]).ToArray();
        byte[] tiff = BuildTiff(pages);
        Assert.InRange((16 * tiff.Length) + (4 * 1024 * 1024), 1, pageCount * bytesPerPage);

        using Image<L8> image = Decode<L8>(tiff);

        Assert.Equal(pageCount, image.Frames.Count);
        foreach (ImageFrame<L8> page in new[] { image.Frames[0], image.Frames[pageCount - 1] })
        {
            Assert.Equal(255, page[0, 0].PackedValue);
            Assert.Equal(255, page[width - 1, height - 2].PackedValue);
            Assert.Equal(0, page[0, height - 1].PackedValue);
            Assert.Equal(0, page[63, height - 1].PackedValue);
            Assert.Equal(255, page[64, height - 1].PackedValue);
            Assert.Equal(255, page[width - 1, height - 1].PackedValue);
        }
    }

    // Two strips take turns, and neither is longer than its rows. Nearly all their bytes define tables or hold scans
    // without samples, which take much longer to read than the rows take to convert.
    [Theory]
    [InlineData(TiffCompression.Deflate)]
    [InlineData(TiffCompression.Jpeg)]
    public void Decode_StripsNoLongerThanTheirRowsWithDataThatHoldsNoSamples_ThrowsInvalidImageContentException(TiffCompression compression)
    {
        const int width = 1000;
        const int rowsPerStrip = 20;
        const int stripCount = 1000;
        const int padding = (width * rowsPerStrip) - 2000;
        byte[] data = compression == TiffCompression.Deflate ? DeflateStripOfTables(padding) : JpegStripWithUnusedTables(width, rowsPerStrip, padding).Concat(new byte[1]).ToArray();

        Assert.InRange(data.Length, padding - 100, width * rowsPerStrip);
        TiffPage page = TiffPage.Create(width, rowsPerStrip * stripCount, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, rowsPerStrip, new[] { data });
        page.Compression = compression;
        page.RepeatStrip(stripCount);
        for (int i = 1; i < stripCount; i += 2)
        {
            page.StripByteCounts[i]--;
        }

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
    }

    // Only the rows are read from an uncompressed strip.
    [Fact]
    public void Decode_UncompressedByteCountsReachTheEndOfTheFile_Loads()
    {
        const int stripCount = 100;
        byte[] data = new byte[StripLimitPadding];
        data.AsSpan().Fill(77);
        TiffPage page = TiffPage.Create(100, stripCount, new ushort[] { 8 }, TiffPhotometricInterpretation.BlackIsZero, false, 1, new[] { data });
        page.RepeatStrip(stripCount);
        for (int i = 0; i < stripCount; i++)
        {
            page.StripOffsets[i] += (uint)(i * 100);
        }

        using Image<L8> image = Decode<L8>(BuildTiff(page));

        Assert.All(Pixels(image), p => Assert.Equal(77, p.PackedValue));
    }

    [Fact]
    public void Identify_StripsHoldManyTimesTheFile_ReadsNoStrip()
    {
        using CountingStream stream = new(BuildTiff(OverlappingStrips(TiffCompression.Deflate, false, false, 50, StripLimitPadding)));

        IImageInfo info = new TiffDecoder().Identify(Configuration.Default, stream, TestContext.Current.CancellationToken);

        Assert.Equal(50, info.Height);
        Assert.InRange(stream.BytesRead, 1, 100_000);
    }

    private static byte[] FramePixels(ImageFrame<L8> frame)
    {
        byte[] pixels = new byte[frame.Width * frame.Height];
        frame.CopyPixelDataTo(pixels);
        return pixels;
    }

    /// <summary>
    /// Creates a page of noise.
    /// </summary>
    private static TiffPage NoisePage(TiffCompression compression, int bitsPerPixel, int width, int height, int rowsPerStrip, int seed)
    {
        int bytesPerRow = width * bitsPerPixel / 8;
        byte[] rows = new byte[bytesPerRow * height];
        new Random(seed).NextBytes(rows);
        byte[][] strips = rows.Chunk(rowsPerStrip * bytesPerRow)
            .Select(strip => CompressStrip(compression, strip, width, bitsPerPixel))
            .ToArray();

        // The library writes CCITT data with 0 for black.
        TiffPage page = TiffPage.Create(width, height, new[] { (ushort)bitsPerPixel }, TiffPhotometricInterpretation.BlackIsZero, false, (uint)rowsPerStrip, strips);
        page.Compression = compression;
        return page;
    }

    private static byte[] Group3StripWithEmptyRuns(int length)
    {
        const string endOfLine = "000000000001";
        string runs = string.Concat(Enumerable.Repeat("00110101" + "0000110111", 4));

        // The EOL ends in the middle of a byte. The strips end at different bytes, all of them in the EOLs after the runs.
        byte[] repeated = ToBytes(runs.Substring(4) + runs.Substring(0, 4));
        byte[] end = ToBytes(runs.Substring(4) + string.Concat(Enumerable.Repeat(endOfLine, 700)));
        return ToBytes(endOfLine + runs.Substring(0, 4)).Concat(Enumerable.Repeat(repeated, length / repeated.Length).SelectMany(b => b)).Concat(end).ToArray();
    }

    private static byte[] CompressStrip(TiffCompression compression, byte[] rows, int width, int bitsPerPixel)
    {
        int height = rows.Length * 8 / (width * bitsPerPixel);
        using MemoryStream strip = new();
        switch (compression)
        {
            case TiffCompression.Jpeg:
                using (Image<L8> image = Image.LoadPixelData<L8>(rows, width, height))
                {
                    image.SaveAsJpeg(strip, new JpegEncoder { ColorType = JpegColorType.Luminance, Quality = 100 });
                }

                break;
            case TiffCompression.Lzw:
            case TiffCompression.Deflate:
                return CompressStrip(compression, rows);
            default:
                // The CCITT compressors take one byte per pixel.
                byte[] samples = bitsPerPixel == 8 ? rows : Enumerable.Range(0, rows.Length * 8).Select(i => (byte)((rows[i / 8] >> (7 - (i % 8)) & 1) * 255)).ToArray();
                using (TiffBaseCompressor compressor = TiffCompressorFactory.Create(compression, strip, Configuration.Default.MemoryAllocator, width, bitsPerPixel, DeflateCompressionLevel.DefaultCompression, TiffPredictor.None))
                {
                    compressor.Initialize(height);
                    compressor.CompressStrip(samples, height);
                }

                break;
        }

        return strip.ToArray();
    }

    /// <summary>
    /// Creates a strip of 8 samples after pairs of blocks that hold code tables and no data.
    /// </summary>
    private static byte[] DeflateStripOfTables(int padding)
    {
        byte[] twoBlocks = { 0x04, 0xC0, 0x81, 0x08, 0x00, 0x00, 0x00, 0x00, 0x20, 0x7F, 0xEB, 0x47, 0x00, 0x1C, 0x88, 0x00, 0x00, 0x00, 0x00, 0x00, 0xF2, 0xB7, 0x7E };
        return new byte[] { 0x78, 0x01 }
            .Concat(Enumerable.Repeat(twoBlocks, padding / twoBlocks.Length).SelectMany(b => b))
            .Concat(PaddedDeflateStrip(0).Skip(2))
            .ToArray();
    }

    private static byte[] JpegStripWithUnusedTables(int width, int height, int padding)
    {
        byte[] jpeg = JpegStrip(width, height, false);
        byte[] unusedTable = { 0xFF, 0xC4, 0, 20, 3, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        return jpeg.Take(2).Concat(Enumerable.Repeat(unusedTable, (padding - jpeg.Length) / unusedTable.Length).SelectMany(b => b)).Concat(jpeg.Skip(2)).ToArray();
    }

    private static byte[] ToBytes(string bits)
        => Enumerable.Range(0, (bits.Length + 7) / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, Math.Min(8, bits.Length - (i * 8))).PadRight(8, '0'), 2)).ToArray();

    private static byte[] CompressStrip(TiffCompression compression, byte[] rows)
    {
        using MemoryStream strip = new();
        if (compression == TiffCompression.Lzw)
        {
            using TiffLzwEncoder encoder = new(Configuration.Default.MemoryAllocator);
            encoder.Encode(rows, strip);
        }
        else
        {
            using ZlibDeflateStream deflate = new(Configuration.Default.MemoryAllocator, strip, DeflateCompressionLevel.Level6);
            deflate.Write(rows, 0, rows.Length);
        }

        return strip.ToArray();
    }

    /// <summary>
    /// Creates a page of strips of one row that start at the same byte and end at different ones.
    /// </summary>
    private static TiffPage OverlappingStrips(TiffCompression compression, bool planar, bool lowerOrderBitsFirst, int stripsPerPlane, int padding, bool dataEndsEarly = false)
    {
        bool fax = compression is TiffCompression.Ccitt1D or TiffCompression.CcittGroup3Fax or TiffCompression.CcittGroup4Fax;
        byte[] data = compression switch
        {
            TiffCompression.PackBits => new byte[] { 3, 1, 2, 3, 4 }.Concat(new byte[padding]).ToArray(),
            TiffCompression.Deflate or TiffCompression.OldDeflate => PaddedDeflateStrip(padding),

            // Clear, 1, 2, 3, 4 and end of information, in 9 bits each.
            TiffCompression.Lzw => new byte[] { 0x80, 0x00, 0x40, 0x40, 0x60, 0x48, 0x08 }.Concat(new byte[padding]).ToArray(),
            TiffCompression.Jpeg when dataEndsEarly => JpegStrip(4, 1, false).Concat(new byte[padding]).ToArray(),
            TiffCompression.Jpeg => JpegStripWithUnusedTables(4, 1, padding).Concat(new byte[1000]).ToArray(),

            // An EOL, then runs of no white and no black pixels, then EOLs.
            TiffCompression.CcittGroup3Fax => Group3StripWithEmptyRuns(padding),

            // The first bit is a white row in T.6.
            TiffCompression.CcittGroup4Fax when dataEndsEarly => new byte[] { 0x80 }.Concat(new byte[padding]).ToArray(),

            // Horizontal codes with runs of no white and no black pixels, then codes for white rows.
            TiffCompression.CcittGroup4Fax => Enumerable.Repeat(ToBytes(string.Concat(Enumerable.Repeat("001" + "00110101" + "0000110111", 8))), padding / 21).SelectMany(b => b).Concat(Enumerable.Repeat((byte)0xFF, 1000)).ToArray(),
            _ => new byte[padding],
        };
        if (lowerOrderBitsFirst)
        {
            byte[] reversed = Enumerable.Range(0, 256).Select(b => Convert.ToByte(string.Concat(Convert.ToString(b, 2).PadLeft(8, '0').Reverse()), 2)).ToArray();
            data = data.Select(b => reversed[b]).ToArray();
        }

        ushort[] bitsPerSample = planar ? new ushort[] { 8, 8, 8 } : new ushort[] { fax ? (ushort)1 : (ushort)8 };
        TiffPhotometricInterpretation photometric = planar ? TiffPhotometricInterpretation.Rgb : TiffPhotometricInterpretation.BlackIsZero;
        TiffPage page = TiffPage.Create(4, stripsPerPlane, bitsPerSample, photometric, planar, 1, new[] { data });
        page.Compression = compression;
        page.RepeatStrip(stripsPerPlane * bitsPerSample.Length);
        for (int i = 0; i < page.StripByteCounts.Length; i++)
        {
            page.StripByteCounts[i] -= (uint)(i * 3);
        }

        if (lowerOrderBitsFirst)
        {
            page.ExtraEntries.Add((ExifTagValue.FillOrder, ExifDataType.Short, new uint[] { 2 }));
        }

        return page;
    }

    /// <summary>
    /// Points the strips of every page at the data of the first, and removes the equal data of the other pages.
    /// </summary>
    private static void ShareDataOfFirstPage(TiffPage[] pages)
    {
        foreach (TiffPage page in pages.Skip(1))
        {
            page.Data = Array.Empty<byte>();
            for (int i = 0; i < page.StripOffsets.Length; i++)
            {
                // The empty data of the page follows the data of the first, and offsets are relative to it.
                page.StripOffsets[i] = unchecked(page.StripOffsets[i] - (uint)pages[0].Data.Length);
            }
        }
    }
}
