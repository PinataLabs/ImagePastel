// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Each test breaks one field of the 350D sample: a 3516x2328 sensor in two slices of 1758, with the
/// active area from (52, 19) to (3507, 2322).
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2BrokenFileTests
{
    private const string SampleId = "eos-350d";

    // SensorInfo indices (ExifTool, "Canon SensorInfo Tags").
    private const int SensorWidth = 1;
    private const int SensorHeight = 2;
    private const int LeftBorder = 5;
    private const int TopBorder = 6;
    private const int RightBorder = 7;
    private const int BottomBorder = 8;
    private const int BlackMaskLeftBorder = 9;

    // Offsets in a JPEG frame header, from its marker (ITU T.81 B.2.2).
    private const int FrameMarkerCode = 1;
    private const int FramePrecision = 4;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Decode_UnbrokenSample_Decodes()
    {
        using Image<L16> image = Decode(Cr2FileEditor.Load(SampleId));

        Assert.Equal(3516, image.Width);
    }

    [Fact]
    public void Decode_RawStripLongerThanTheFile_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.RawStripLengthField, (uint)(file.Bytes.Length - file.RawStripOffset + 1));

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_RawStripOffsetPastTheFile_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.RawStripLengthField - 12, uint.MaxValue);

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_RawStripOfNoBytes_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.RawStripLengthField, 0);

        AssertInvalidContent(file);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4096)]
    [InlineData(3_000_000)]
    public void Decode_FileCutShort_Throws(int missingBytes)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.Truncate(file.Bytes.Length - missingBytes);

        AssertInvalidContent(file);
    }

    // The strip is inside the file and ends at the end of the file, but its lossless JPEG is cut short:
    // the decoder runs out of data. Without the check the missing rows would be zero.
    [Theory]
    [InlineData(2)]
    [InlineData(64)]
    [InlineData(4096)]
    [InlineData(3_000_000)]
    public void Decode_RawStripShorterThanItsJpegAtTheEndOfTheFile_Throws(int missingBytes)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        int length = file.RawStripLength - missingBytes;
        file.SetUInt32(file.RawStripLengthField, (uint)length);
        file.Truncate(file.RawStripOffset + length);

        AssertInvalidContent(file);
    }

    // The strip is shorter than its lossless JPEG and other bytes follow it, so the decoder does not run
    // out of data: it reads past the strip.
    [Theory]
    [InlineData(64)]
    [InlineData(3_000_000)]
    public void Decode_RawStripShorterThanItsJpegInsideTheFile_Throws(int missingBytes)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.RawStripLengthField, (uint)(file.RawStripLength - missingBytes));

        AssertInvalidContent(file);
    }

    [Theory]
    [InlineData(1, 1758, 1757)]
    [InlineData(1, 1758, 1760)]
    [InlineData(2, 1758, 1758)]
    [InlineData(0, 1758, 1758)]
    [InlineData(1, 3516, 0)]
    [InlineData(1, 0, 3516)]
    public void Decode_SlicesDoNotTileTheSensor_Throws(ushort leadingCount, ushort leadingWidth, ushort lastWidth)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.Slices, leadingCount).SetUInt16(file.Slices + 2, leadingWidth).SetUInt16(file.Slices + 4, lastWidth);

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_SlicesInAnotherSplit_StillDecodes()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.Slices, 2).SetUInt16(file.Slices + 2, 1000).SetUInt16(file.Slices + 4, 1516);

        using Image<L16> image = Decode(file);

        Assert.Equal(3516, image.Width);
    }

    // The frame holds 1758 x 2 x 2328 samples, which is the 3516x2328 sensor. Slices of the new sensor
    // width keep the slice check out of the way.
    [Theory]
    [InlineData(3518, 2328)]
    [InlineData(3516, 2329)]
    [InlineData(3516, 2326)]
    public void Decode_FrameDoesNotHoldTheSensor_Throws(ushort sensorWidth, ushort sensorHeight)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetSensorInfo(file, SensorWidth, sensorWidth);
        SetSensorInfo(file, SensorHeight, sensorHeight);
        file.SetUInt16(file.Slices + 4, (ushort)(sensorWidth - 1758));

        AssertInvalidContent(file);
    }

    [Theory]
    [InlineData(RightBorder, 3516)]
    [InlineData(BottomBorder, 2328)]
    [InlineData(LeftBorder, 3507)]
    [InlineData(TopBorder, 2322)]
    [InlineData(LeftBorder, 3600)]
    [InlineData(SensorWidth, 0)]
    [InlineData(SensorHeight, 0)]
    [InlineData(BlackMaskLeftBorder, 4000)]
    public void Decode_SensorInfoBordersOutsideTheSensorOrActiveAreaUnderTwoByTwo_Throws(int index, ushort value)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetSensorInfo(file, index, value);

        AssertInvalidContent(file);
        AssertIdentifyThrowsInvalidContent(file);
    }

    [Fact]
    public void Decode_NoSensorInfo_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        int makerNoteEntry = FindSensorInfoEntry(file);
        file.SetUInt16(makerNoteEntry, 0x00E1);

        AssertInvalidContent(file);
        AssertIdentifyThrowsInvalidContent(file);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(0x0101)]
    public void Decode_CfaPatternIsNotBayer_Throws(ushort pattern)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.CfaPattern, pattern);

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_NoCfaPattern_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.EntryOffset(file.RawDirectory, 0xC5E0), 0xC5E1);

        AssertInvalidContent(file);
    }

    // ITU T.81 B.2.2: a lossless frame has a precision of 2 to 16 bits.
    [Theory]
    [InlineData(1)]
    [InlineData(17)]
    public void Decode_PrecisionOutsideTwoToSixteen_Throws(byte precision)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetByte(file.FrameHeader + FramePrecision, precision);

        AssertInvalidContent(file);
    }

    // The 2^28 cap is checked from SensorInfo, before the raw strip is read: 20000 x 20000 is 4 x 10^8.
    [Fact]
    public void Decode_SensorOverTwoToThe28Photosites_ThrowsInvalidMemoryOperation()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetSensorInfo(file, SensorWidth, 20000);
        SetSensorInfo(file, SensorHeight, 20000);

        Assert.All(RawImageDecoders(), decoder =>
            Assert.Throws<InvalidMemoryOperationException>(() => decoder.Decode(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken)));
    }

    [Fact]
    public void Identify_SensorOverTwoToThe28Photosites_StillIdentifies()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetSensorInfo(file, SensorWidth, 20000);
        SetSensorInfo(file, SensorHeight, 20000);

        IImageInfo info = Mosaic().Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

        Assert.Equal(20000, info.Width);
        Assert.Equal(20000, info.Height);
    }

    // A broken ExifIFD pointer leaves UCS-2 tags in the first directory with no value, and loses the MakerNote.
    [Theory]
    [InlineData(0u)]
    [InlineData(3u)]
    [InlineData(8u)]
    public void Identify_ExifPointerBroken_Throws(uint exifOffset)
    {
        Cr2FileEditor file = Cr2FileEditor.Load("eos-50d-mraw");
        file.SetUInt32(file.EntryOffset(file.DirectoryOffset(0), 0x8769) + 8, exifOffset);

        AssertIdentifyThrowsInvalidContent(file);
    }

    // The frame markers the lossless decoder refuses with NotSupportedException: differential (SOF5 to SOF7)
    // and arithmetic (SOF9 to SOF15) coding. A marker that is no frame header at all is invalid as well.
    [Theory]
    [InlineData(0xC5)]
    [InlineData(0xC7)]
    [InlineData(0xC9)]
    [InlineData(0xCB)]
    [InlineData(0xCF)]
    [InlineData(0xC0)]
    [InlineData(0xC2)]
    public void Decode_RawStripIsNotHuffmanCodedLosslessJpeg_Throws(byte frameMarker)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetByte(file.FrameHeader + FrameMarkerCode, frameMarker);

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_RawStripIsNotAJpeg_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.RawStripOffset, 0);

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_NoRawDirectory_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.NextDirectoryField(file.DirectoryOffset(2)), 0);

        AssertInvalidContent(file);
        AssertIdentifyThrowsInvalidContent(file);
    }

    [Fact]
    public void Decode_DirectoriesFormALoop_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.NextDirectoryField(file.DirectoryOffset(1)), (uint)file.DirectoryOffset(0));

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_PlainTiffFile_Throws()
    {
        byte[] tiff = TestFile.Create(TestImages.Tiff.RgbUncompressed).Bytes;

        Assert.All(RawImageDecoders(), decoder =>
            Assert.Throws<InvalidImageContentException>(() => decoder.Decode(Configuration.Default, new MemoryStream(tiff), CancellationToken)));
    }

    [Fact]
    public void Decode_CancelledToken_ThrowsOperationCanceled()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.All(RawImageDecoders(), decoder =>
            Assert.ThrowsAny<OperationCanceledException>(() => decoder.Decode(Configuration.Default, new MemoryStream(file.Bytes), cancellation.Token)));
    }

    // Every length in the header and the directories, then steps through the rest of the file.
    [Fact]
    public void Decode_FileCutAtAnyLength_ThrowsOnlyInvalidContent()
    {
        byte[] bytes = Cr2FileEditor.Load(SampleId).Bytes;
        var lengths = new List<int>();
        for (int length = 0; length < 512; length++)
        {
            lengths.Add(length);
        }

        for (int length = 512; length < bytes.Length; length += bytes.Length / 24)
        {
            lengths.Add(length);
        }

        Assert.All(RawImageDecoders(), decoder => Assert.All(lengths, length =>
            Assert.Throws<InvalidImageContentException>(() => decoder.Decode(Configuration.Default, new MemoryStream(bytes, 0, length), CancellationToken))));
    }

    // One byte changed at a time in the directories and the MakerNote directory, the bytes this slice
    // parses. Most changes leave the file valid, so it may decode.
    [Fact]
    public void Decode_ByteChangedInADirectory_DecodesOrThrowsOnlyTheAllowedExceptions()
    {
        Cr2FileEditor original = Cr2FileEditor.Load(SampleId);
        int exifDirectory = (int)original.ReadUInt32(original.EntryOffset(original.DirectoryOffset(0), 0x8769) + 8);
        int makerNote = (int)original.ReadUInt32(original.EntryOffset(exifDirectory, 0x927C) + 8);
        int[] directories = { original.DirectoryOffset(0), exifDirectory, makerNote, original.RawDirectory };

        var random = new Random(407);
        for (int i = 0; i < 64; i++)
        {
            int directory = directories[i % directories.Length];
            int offset = directory + random.Next(original.NextDirectoryField(directory) + 4 - directory);
            byte[] bytes = (byte[])original.Bytes.Clone();
            bytes[offset] = (byte)random.Next(256);

            foreach (Cr2Decoder decoder in RawImageDecoders())
            {
                Exception exception = Record.Exception(() => decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken).Dispose());

                Assert.True(
                    exception is null or InvalidImageContentException or InvalidMemoryOperationException,
                    $"Byte {offset} set to {bytes[offset]} threw {exception} for {decoder.Target}");
            }
        }
    }

    // Each extra entry points at the whole file. Without a budget on the values the reader materialises, 10
    // entries allocated about 104 MB and 200 about 2 GB before the 64 MiB Exif cap threw. The budget stops
    // the reading before the first value, so the allocation is the same whatever the entry count.
    [Theory]
    [InlineData(10)]
    [InlineData(200)]
    public void Decode_ManyEntriesEachPointingAtTheWholeFile_ThrowsWithBoundedMemory(int entries)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId).AddWholeFileEntries(entries);
        byte[] bytes = file.Bytes;
        Assert.True((long)entries * bytes.Length > 64L << 20);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidImageContentException>(() => Mosaic().Decode<L16>(Configuration.Default, new MemoryStream(bytes), CancellationToken));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 16L << 20, $"{entries} entries allocated {allocated} bytes.");
    }

    // The reader's budget counts the bytes read. The writer turns each byte of an ASCII value that is not valid
    // UTF-8 into three, so 30 MiB of 0xFF is under the budget and still more than 64 MiB written.
    [Fact]
    public void Decode_AsciiValueThatWritesToOver64MiB_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId).AddImageDescription(30 << 20, 0xFF);

        AssertInvalidContent(file);
    }

    // The preview's own Exif is not read: it is discarded for the container's, and a reader without a budget
    // would allocate once for every entry that points at the whole block.
    [Fact]
    public void Decode_PreviewWithEntriesPointingAtAHugeExif_DecodesWithBoundedMemory()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.ReplacePreview(BuildPreviewWithExif(file, 1_000_000, 2000));
        byte[] bytes = file.Bytes;

        long before = GC.GetAllocatedBytesForCurrentThread();
        Exception exception = Record.Exception(() =>
            new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview }.Decode<Rgb24>(Configuration.Default, new MemoryStream(bytes), CancellationToken).Dispose());
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(exception is null or InvalidImageContentException, $"Threw {exception}");
        Assert.True(allocated < 64L << 20, $"Allocated {allocated} bytes.");
    }

    [Fact]
    public void Decode_EntriesPointingAtTheWholeFileWithinTheBudget_StillDecodes()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId).AddWholeFileEntries(2);

        using Image<L16> image = Decode(file);

        Assert.Equal(3516, image.Width);
    }

    // Four GPS directories that each start 12 bytes after the one before hold about 262,000 entries in
    // all. Before #444 the reader compared each value it added with every value before it, so Identify
    // took about 30 s. This test does not detect that. ExifReaderTests.ReadBigValue_AddsToTheValuesWithoutReadingThem
    // does, for ReadBigValue and the Add method it calls only.
    [Fact]
    public void Identify_OverlappingSubDirectories_IdentifiesTheImage()
    {
        byte[] bytes = Cr2FileEditor.Load(SampleId).AddOverlappingDirectories(4, ushort.MaxValue).Bytes;

        IImageInfo info = Mosaic().Identify(Configuration.Default, new MemoryStream(bytes), TestContext.Current.CancellationToken);

        Assert.Equal(3516, info.Width);
    }

    // A thousand overlapping directories declare about 65 million entries, each stored in the entry. Before
    // the budget charged them, Identify took about 70 s and allocated about 25 GB before it threw. The
    // budget charges every entry, so the reading stops after about half a million entries and about 200 MB.
    // The allocation bound detects a regression.
    [Fact]
    public async Task Identify_ThousandOverlappingSubDirectories_ThrowsWithBoundedMemory()
    {
        byte[] bytes = Cr2FileEditor.Load(SampleId).AddOverlappingDirectories(1000, ushort.MaxValue).Bytes;

        long allocated = await HangGuard.WaitAsync(Task.Run(
            () =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.Throws<InvalidImageContentException>(() => Mosaic().Identify(Configuration.Default, new MemoryStream(bytes), TestContext.Current.CancellationToken));
                return GC.GetAllocatedBytesForCurrentThread() - before;
            },
            TestContext.Current.CancellationToken));

        Assert.True(allocated < 512L << 20, $"Allocated {allocated} bytes.");
    }

    [Fact]
    public void Decode_SensorInfoOffsetPastTheFile_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.EntryOffset(file.MakerNote, 0x00E0) + 8, (uint)file.Bytes.Length - 4);

        AssertInvalidContent(file);
        AssertIdentifyThrowsInvalidContent(file);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void Decode_ColorDataOffsetPastTheFile_Throws(int distanceFromTheEnd)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.ColorDataEntry + 8, (uint)(file.Bytes.Length + distanceFromTheEnd));

        AssertInvalidContent(file);
        AssertIdentifyThrowsInvalidContent(file);
    }

    // The 350D's 582 values end 1164 bytes after their offset. A count that reaches past the end of the file
    // is an offset error, whether or not the reader would use the values.
    [Fact]
    public void Decode_ColorDataCountReachingPastTheFile_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.ColorDataEntry + 4, uint.MaxValue);

        AssertInvalidContent(file);
        AssertIdentifyThrowsInvalidContent(file);
    }

    [Theory]
    [InlineData(1 << 20, true)]
    [InlineData((1 << 20) + 1, false)]
    public void Decode_MakerNoteOverOneMiB_Throws(int length, bool decodes)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        int exifDirectory = (int)file.ReadUInt32(file.EntryOffset(file.DirectoryOffset(0), 0x8769) + 8);
        file.SetUInt32(file.EntryOffset(exifDirectory, 0x927C) + 4, (uint)length);

        if (decodes)
        {
            Decode(file).Dispose();
        }
        else
        {
            AssertInvalidContent(file);
            AssertIdentifyThrowsInvalidContent(file);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Decode_EmbeddedPreviewOutsideTheFile_ThrowsOnlyForThePreviewTarget(int variant)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        if (variant == 0)
        {
            file.SetUInt32(file.PreviewLengthField, (uint)file.Bytes.Length);
        }
        else
        {
            file.SetUInt32(file.PreviewOffsetField, uint.MaxValue);
        }

        Assert.Throws<InvalidImageContentException>(() => DecodePreview(file).Dispose());
        Assert.Throws<InvalidImageContentException>(() => new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview }.Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken));
        Decode(file).Dispose();
    }

    [Fact]
    public void Decode_NoEmbeddedPreview_ThrowsOnlyForThePreviewTarget()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.PreviewLengthField, 0);

        Assert.Throws<InvalidImageContentException>(() => DecodePreview(file).Dispose());
        Decode(file).Dispose();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(64)]
    public void Decode_EmbeddedPreviewIsNotAJpeg_Throws(int corruptedOffset)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.PreviewOffset + corruptedOffset, 0x1234);

        Assert.Throws<InvalidImageContentException>(() => DecodePreview(file).Dispose());
    }

    [Fact]
    public void Decode_EmbeddedPreviewCutBeforeItsFrameHeader_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.PreviewLengthField, 100);

        Assert.Throws<InvalidImageContentException>(() => DecodePreview(file).Dispose());
    }

    // The regions are the MakerNote directory, its ColorData and SensorInfo values, the start of the preview
    // JPEG (its tables and frame header) and the first directory.
    [Fact]
    public void Decode_ByteChangedInTheMakerNoteOrThePreview_DecodesOrThrowsOnlyTheAllowedExceptions()
    {
        Cr2FileEditor original = Cr2FileEditor.Load(SampleId);
        int makerNote = original.MakerNote;
        int makerNoteLength = original.NextDirectoryField(makerNote) + 4 - makerNote;
        (int Start, int Length)[] regions =
        {
            (makerNote, makerNoteLength),
            (original.ColorData, 200),
            (original.SensorInfo, 26),
            (original.PreviewOffset, 700),
            (original.DirectoryOffset(0), original.NextDirectoryField(original.DirectoryOffset(0)) + 4 - original.DirectoryOffset(0)),
        };

        var random = new Random(408);
        for (int i = 0; i < 400; i++)
        {
            (int start, int length) = regions[i % regions.Length];
            int offset = start + random.Next(length);
            byte[] bytes = (byte[])original.Bytes.Clone();
            bytes[offset] = (byte)random.Next(256);

            foreach (Cr2DecodeTarget target in Enum.GetValues<Cr2DecodeTarget>())
            {
                Exception exception = Record.Exception(() =>
                {
                    var decoder = new Cr2Decoder { Target = target, Development = FastDevelopment() };
                    decoder.Identify(Configuration.Default, new MemoryStream(bytes), CancellationToken);

                    // The regions hold none of the raw samples. A developed image takes far longer than a preview
                    // and reads nothing from the preview, so fewer mutations are developed.
                    bool develop = target == Cr2DecodeTarget.Developed && i < 100 && start != original.PreviewOffset;
                    if (target == Cr2DecodeTarget.EmbeddedPreview || develop)
                    {
                        decoder.Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken).Dispose();
                    }
                });

                Assert.True(
                    exception is null or InvalidImageContentException or InvalidMemoryOperationException or OperationCanceledException,
                    $"Byte {offset} set to {bytes[offset]} threw {exception} for {target}");
            }
        }
    }

    // The 350D's as-shot levels are red, green, green and blue from value 25 of its ColorData. Only
    // development uses them, so only the developed target rejects them.
    [Fact]
    public void Decode_AsShotWhiteBalanceTooFarApart_ThrowsOnlyForTheDevelopedTarget()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.ColorData + (25 * sizeof(ushort)), ushort.MaxValue);
        file.SetUInt16(file.ColorData + (28 * sizeof(ushort)), 1);

        Assert.Throws<InvalidImageContentException>(() => new Cr2Decoder().Decode(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken));
        Decode(file).Dispose();
    }

    [Theory]
    [InlineData(RawDemosaicQuality.Quality)]
    [InlineData(RawDemosaicQuality.Fast)]
    public void Decode_ActiveAreaOfTwoByTwo_Develops(RawDemosaicQuality demosaic)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetSensorInfo(file, RightBorder, 53);
        SetSensorInfo(file, BottomBorder, 20);
        var decoder = new Cr2Decoder { Development = new RawDevelopmentOptions { Demosaic = demosaic } };

        using Image image = decoder.Decode(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

        Assert.Equal(new Size(2, 2), image.Size());
    }

    private static Image<Rgb24> DecodePreview(Cr2FileEditor file)
        => new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview }.Decode<Rgb24>(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

    // The sample's preview JPEG without its APP1 segments, behind new APP1 segments that hold one Exif block:
    // a TIFF header, a directory of entries that each point at the whole block, and padding to the block's size.
    private static byte[] BuildPreviewWithExif(Cr2FileEditor file, int blockLength, int entries)
    {
        byte[] original = file.Bytes.AsSpan(file.PreviewOffset, file.PreviewLength).ToArray();
        byte[] block = new byte[blockLength];
        block[0] = (byte)'I';
        block[1] = (byte)'I';
        block[2] = 0x2A;
        block[4] = 8;
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), (ushort)entries);
        for (int i = 0; i < entries; i++)
        {
            Span<byte> entry = block.AsSpan(10 + (i * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, 0x02BC);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), (uint)blockLength);
        }

        using var result = new MemoryStream();
        result.Write(original, 0, 2);
        byte[] exifHeader = { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 };
        const int segmentPayload = 65000;
        for (int start = 0; start < block.Length; start += segmentPayload)
        {
            int count = Math.Min(segmentPayload, block.Length - start);
            int length = 2 + exifHeader.Length + count;
            result.Write(new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)length }, 0, 4);
            result.Write(exifHeader, 0, exifHeader.Length);
            result.Write(block, start, count);
        }

        int position = 2;
        while (original[position] == 0xFF && original[position + 1] != 0xDA)
        {
            int length = (original[position + 2] << 8) | original[position + 3];
            if (original[position + 1] != 0xE1)
            {
                result.Write(original, position, length + 2);
            }

            position += length + 2;
        }

        result.Write(original, position, original.Length - position);
        return result.ToArray();
    }

    private static Cr2Decoder Mosaic() => new() { Target = Cr2DecodeTarget.RawMosaic };

    // Fast demosaicing: these tests are about what a broken file raises, and many of them still decode.
    private static RawDevelopmentOptions FastDevelopment() => new() { Demosaic = RawDemosaicQuality.Fast };

    // The two targets that read the raw strip.
    private static Cr2Decoder[] RawImageDecoders()
        => new[] { Mosaic(), new Cr2Decoder { Development = FastDevelopment() } };

    private static Image<L16> Decode(Cr2FileEditor file)
        => Mosaic().Decode<L16>(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

    private static void AssertInvalidContent(Cr2FileEditor file)
        => Assert.All(RawImageDecoders(), decoder =>
            Assert.Throws<InvalidImageContentException>(() => decoder.Decode(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken).Dispose()));

    private static void AssertIdentifyThrowsInvalidContent(Cr2FileEditor file)
        => Assert.All(RawImageDecoders(), decoder =>
            Assert.Throws<InvalidImageContentException>(() => decoder.Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken)));

    private static void SetSensorInfo(Cr2FileEditor file, int index, ushort value)
        => file.SetUInt16(file.SensorInfo + (index * 2), value);

    private static int FindSensorInfoEntry(Cr2FileEditor file)
    {
        int exifDirectory = (int)file.ReadUInt32(file.EntryOffset(file.DirectoryOffset(0), 0x8769) + 8);
        int makerNote = (int)file.ReadUInt32(file.EntryOffset(exifDirectory, 0x927C) + 8);
        return file.EntryOffset(makerNote, 0x00E0);
    }
}
