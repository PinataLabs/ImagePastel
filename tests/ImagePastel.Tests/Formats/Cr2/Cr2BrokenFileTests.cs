// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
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

        Assert.Throws<InvalidMemoryOperationException>(() => Decode(file).Dispose());
    }

    [Fact]
    public void Identify_SensorOverTwoToThe28Photosites_StillIdentifies()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetSensorInfo(file, SensorWidth, 20000);
        SetSensorInfo(file, SensorHeight, 20000);

        IImageInfo info = new Cr2Decoder().Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

        Assert.Equal(3456, info.Width);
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

        Assert.Throws<InvalidImageContentException>(() => new Cr2Decoder().Decode<L16>(Configuration.Default, new MemoryStream(tiff), CancellationToken));
    }

    [Fact]
    public void Decode_CancelledToken_ThrowsOperationCanceled()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => new Cr2Decoder().Decode<L16>(Configuration.Default, new MemoryStream(file.Bytes), cancellation.Token));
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

        Assert.All(lengths, length =>
            Assert.Throws<InvalidImageContentException>(() => new Cr2Decoder().Decode<L16>(Configuration.Default, new MemoryStream(bytes, 0, length), CancellationToken)));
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

            Exception exception = Record.Exception(() => new Cr2Decoder().Decode<L16>(Configuration.Default, new MemoryStream(bytes), CancellationToken).Dispose());

            Assert.True(
                exception is null or InvalidImageContentException or InvalidMemoryOperationException,
                $"Byte {offset} set to {bytes[offset]} threw {exception}");
        }
    }

    private static Image<L16> Decode(Cr2FileEditor file)
        => new Cr2Decoder().Decode<L16>(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

    private static void AssertInvalidContent(Cr2FileEditor file)
        => Assert.Throws<InvalidImageContentException>(() => Decode(file).Dispose());

    private static void AssertIdentifyThrowsInvalidContent(Cr2FileEditor file)
        => Assert.Throws<InvalidImageContentException>(() => new Cr2Decoder().Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken));

    private static void SetSensorInfo(Cr2FileEditor file, int index, ushort value)
        => file.SetUInt16(file.SensorInfo + (index * 2), value);

    private static int FindSensorInfoEntry(Cr2FileEditor file)
    {
        int exifDirectory = (int)file.ReadUInt32(file.EntryOffset(file.DirectoryOffset(0), 0x8769) + 8);
        int makerNote = (int)file.ReadUInt32(file.EntryOffset(exifDirectory, 0x927C) + 8);
        return file.EntryOffset(makerNote, 0x00E0);
    }
}
