// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Each test breaks one field of the 40D sRAW sample: a 1944x1296 image of 972 groups of four samples a
/// line, in three slices of 976 samples and one of 960, with the active area from (4, 3) to (1939, 1290).
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2SRawBrokenFileTests
{
    private const string SampleId = "eos-40d-sraw2";

    // SensorInfo indices (ExifTool, "Canon SensorInfo Tags").
    private const int SensorWidth = 1;
    private const int SensorHeight = 2;

    // Offsets in a JPEG frame header, from its marker (ITU T.81 B.2.2): each component has an identifier, its
    // sampling factors and its table.
    private const int FramePrecision = 4;
    private const int FrameLines = 5;
    private const int FirstSampling = 11;
    private const int ComponentLength = 3;

    // The index of the four levels in the 40D's ColorData (build/cr2-sraw.md).
    private const int SRawLevels = 0x4E;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Decode_UnbrokenSample_GivesTheActiveArea()
    {
        using Image<Rgb48> image = Develop(Cr2FileEditor.Load(SampleId));

        Assert.Equal(new Size(1936, 1288), image.Size());
    }

    // 0x21 is 2x1 and 0x22 is 2x2. An mRAW group has six samples, which the slices of 976 do not hold whole.
    [Theory]
    [InlineData(0, 0x11)]
    [InlineData(0, 0x12)]
    [InlineData(0, 0x41)]
    [InlineData(0, 0x24)]
    [InlineData(0, 0x00)]
    [InlineData(1, 0x21)]
    [InlineData(2, 0x12)]
    [InlineData(2, 0x00)]
    public void SamplingThatIsNoSRawOrMRaw_Throws(int component, byte sampling)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetByte(file.FrameHeader + FirstSampling + (component * ComponentLength), sampling);

        AssertInvalidContent(file);
        Assert.Throws<InvalidImageContentException>(() => new Cr2Decoder().Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken));
    }

    [Fact]
    public void Decode_SRawStripNamedMRaw_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetByte(file.FrameHeader + FirstSampling, 0x22);

        AssertInvalidContent(file);
    }

    // The row holds 3888 samples. A slice must hold whole groups of four.
    [Theory]
    [InlineData(3, 976, 964)]
    [InlineData(3, 976, 956)]
    [InlineData(3, 975, 963)]
    [InlineData(2, 978, 1932)]
    [InlineData(4, 976, 960)]
    [InlineData(3, 1296, 0)]
    [InlineData(1, 0, 3888)]
    public void Decode_SlicesDoNotTileTheGroups_Throws(ushort leadingCount, ushort leadingWidth, ushort lastWidth)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.Slices, leadingCount).SetUInt16(file.Slices + 2, leadingWidth).SetUInt16(file.Slices + 4, lastWidth);

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_SlicesInAnotherSplit_StillDecodes()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.Slices, 1).SetUInt16(file.Slices + 2, 1888).SetUInt16(file.Slices + 4, 2000);

        using Image<Rgb48> image = Develop(file);

        Assert.Equal(1936, image.Width);
    }

    // ExifTool's RawImageSegmentation names a width for the leading slices even when there are none.
    [Fact]
    public void Decode_OneSlice_IgnoresTheWidthOfTheLeadingSlices()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.Slices, 0).SetUInt16(file.Slices + 2, 975).SetUInt16(file.Slices + 4, 3888);

        using Image<Rgb48> image = Develop(file);

        Assert.Equal(new Size(1936, 1288), image.Size());
    }

    // The last slice follows the sensor's width, to keep the slice check out of the way.
    [Theory]
    [InlineData(1946, 1296)]
    [InlineData(1942, 1296)]
    [InlineData(1943, 1296)]
    [InlineData(1944, 1297)]
    [InlineData(1944, 1295)]
    public void Decode_FrameDoesNotHoldTheSensor_Throws(ushort sensorWidth, ushort sensorHeight)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetSensorInfo(file, SensorWidth, sensorWidth);
        SetSensorInfo(file, SensorHeight, sensorHeight);
        file.SetUInt16(file.Slices + 4, (ushort)((sensorWidth * 2) - (3 * 976)));

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_SensorOverTwoToThe28Pixels_ThrowsInvalidMemoryOperation()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetSensorInfo(file, SensorWidth, 20000);
        SetSensorInfo(file, SensorHeight, 20000);

        Assert.Throws<InvalidMemoryOperationException>(() => Develop(file));

        IImageInfo info = new Cr2Decoder().Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);
        Assert.Equal(new Size(1936, 1288), new Size(info.Width, info.Height));
    }

    // The slices still tile the sensor's width, to keep the slice check out of the way.
    [Theory]
    [InlineData(1296, 1942)]
    [InlineData(1296, 1945)]
    [InlineData(1295, 1944)]
    [InlineData(972, 2591)]
    [InlineData(1943, 1296)]
    public void Decode_FrameOfAnotherShapeWithOtherGroups_Throws(ushort frameWidth, ushort frameHeight)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetFrameSize(file, frameWidth, frameHeight);

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_FrameOfAnotherShapeWithAsManyGroups_StillDecodes()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        SetFrameSize(file, 1296, 1944);

        using Image<Rgb48> image = Develop(file);

        Assert.Equal(new Size(1936, 1288), image.Size());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(17)]
    public void Decode_PrecisionOutsideTwoToSixteen_Throws(byte precision)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetByte(file.FrameHeader + FramePrecision, precision);

        AssertInvalidContent(file);
    }

    [Fact]
    public void Decode_FileCutAtAnyLength_ThrowsOnlyInvalidContent()
    {
        byte[] bytes = Cr2FileEditor.Load(SampleId).Bytes;

        for (int length = bytes.Length / 12; length < bytes.Length; length += bytes.Length / 12)
        {
            Assert.Throws<InvalidImageContentException>(() => new Cr2Decoder().Decode(Configuration.Default, new MemoryStream(bytes, 0, length), CancellationToken));
        }
    }

    [Fact]
    public void Decode_CancelledToken_ThrowsOperationCanceled()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => new Cr2Decoder().Decode(Configuration.Default, new MemoryStream(file.Bytes), cancellation.Token));
    }

    // The frame header, the Huffman tables and the scan header lie in the first 128 bytes of the strip, and
    // the directories hold the sizes. Most changes leave the file valid, so it may decode.
    [Fact]
    public void Decode_ByteChangedInTheStripsHeadersOrADirectory_DecodesOrThrowsOnlyTheAllowedExceptions()
    {
        Cr2FileEditor original = Cr2FileEditor.Load(SampleId);
        int exifDirectory = (int)original.ReadUInt32(original.EntryOffset(original.DirectoryOffset(0), 0x8769) + 8);
        (int Start, int Length)[] regions =
        {
            (original.RawStripOffset, 128),
            (original.RawDirectory, original.NextDirectoryField(original.RawDirectory) + 4 - original.RawDirectory),
            (original.MakerNote, original.NextDirectoryField(original.MakerNote) + 4 - original.MakerNote),
            (exifDirectory, original.NextDirectoryField(exifDirectory) + 4 - exifDirectory),
            (original.SensorInfo, 34),
            (original.ColorData + (SRawLevels * sizeof(ushort)), 8),
        };

        var random = new Random(413);
        for (int i = 0; i < 96; i++)
        {
            (int start, int length) = regions[i % regions.Length];
            int offset = start + random.Next(length);
            byte[] bytes = (byte[])original.Bytes.Clone();
            bytes[offset] = (byte)random.Next(256);

            Exception exception = Record.Exception(() => new Cr2Decoder().Decode(Configuration.Default, new MemoryStream(bytes), CancellationToken).Dispose());

            // A change in the MakerNote's directory can hide the ColorData, and then the layout is not known.
            bool isInMakerNote = i % regions.Length == 2;
            Assert.True(
                exception is null or InvalidImageContentException or InvalidMemoryOperationException || (isInMakerNote && exception is NotSupportedException),
                $"Byte {offset} set to {bytes[offset]} threw {exception}");
        }
    }

    // A known layout says where the four levels lie, so a file without them is damaged.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Decode_ColorDataWithAZeroSRawLevel_Throws(int level)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.ColorData + ((SRawLevels + level) * sizeof(ushort)), 0);

        AssertInvalidContent(file);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(SRawLevels + 3)]
    public void Decode_ColorDataCutBeforeTheEndOfTheSRawLevels_Throws(uint count)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.ColorDataEntry + 4, count);

        AssertInvalidContent(file);
    }

    // 2 is the EOS-1D Mark III and 4 the EOS-1Ds Mark III (ExifTool, Canon tags, ColorDataVersion).
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(14)]
    [InlineData(0xFFFF)]
    public void ColorDataOfAnUnknownVersion_DevelopedNamesThePreviewWhichStillDecodes(ushort version)
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.ColorData, version);

        AssertOnlyDevelopedIsNotSupported(file);
    }

    [Fact]
    public void EmptyColorData_DevelopedNamesThePreviewWhichStillDecodes()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.ColorDataEntry + 4, 0);

        AssertOnlyDevelopedIsNotSupported(file);
    }

    [Fact]
    public void NoColorData_DevelopedNamesThePreviewWhichStillDecodes()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt16(file.ColorDataEntry, 0x4002);

        AssertOnlyDevelopedIsNotSupported(file);
    }

    [Fact]
    public void Decode_ColorDataOffsetPastTheFile_Throws()
    {
        Cr2FileEditor file = Cr2FileEditor.Load(SampleId);
        file.SetUInt32(file.ColorDataEntry + 8, (uint)file.Bytes.Length - 2);

        AssertInvalidContent(file);
    }

    private static Image<Rgb48> Develop(Cr2FileEditor file)
        => new Cr2Decoder().Decode<Rgb48>(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);

    private static void AssertInvalidContent(Cr2FileEditor file)
        => Assert.Throws<InvalidImageContentException>(() => Develop(file).Dispose());

    private static void AssertOnlyDevelopedIsNotSupported(Cr2FileEditor file)
    {
        NotSupportedException exception = Assert.Throws<NotSupportedException>(() => Develop(file).Dispose());
        Assert.Contains("Cr2DecodeTarget.EmbeddedPreview", exception.Message);

        IImageInfo info = new Cr2Decoder().Identify(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);
        Assert.Equal(new Size(1936, 1288), new Size(info.Width, info.Height));

        using Image preview = new Cr2Decoder { Target = Cr2DecodeTarget.EmbeddedPreview }.Decode(Configuration.Default, new MemoryStream(file.Bytes), CancellationToken);
        Assert.Equal(new Size(1936, 1288), preview.Size());
    }

    // JPEG stores its numbers with the high byte first: the lines, then the samples per line.
    private static void SetFrameSize(Cr2FileEditor file, ushort width, ushort height)
        => file.SetByte(file.FrameHeader + FrameLines, (byte)(height >> 8)).SetByte(file.FrameHeader + FrameLines + 1, (byte)height)
            .SetByte(file.FrameHeader + FrameLines + 2, (byte)(width >> 8)).SetByte(file.FrameHeader + FrameLines + 3, (byte)width);

    private static void SetSensorInfo(Cr2FileEditor file, int index, ushort value)
        => file.SetUInt16(file.SensorInfo + (index * 2), value);
}
