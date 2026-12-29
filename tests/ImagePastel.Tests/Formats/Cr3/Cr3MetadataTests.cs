// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

[Trait("Format", "Cr3")]
public class Cr3MetadataTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllIds => Cr3Corpus.Ids();

    // A new property makes this fail until it gets a value here, and then until the copies carry it.
    [Fact]
    public void CopyFromAndDeepClone_CarryEveryProperty()
    {
        var original = new Cr3Metadata
        {
            RawKind = Cr3RawKind.CRaw,
            SensorSize = new Size(1, 2),
            ActiveArea = new Rectangle(3, 4, 5, 6),
            CfaPattern = CfaPattern.Gbrg,
            BitsPerSample = 14,
            AsShotWhiteBalance = new Vector3(2, 1, 3),
            WhiteBalanceSource = Cr3WhiteBalanceSource.AsShot,
            BlackLevels = new Vector4(7, 8, 9, 10),
        };
        var copy = new Cr3Metadata();
        copy.CopyFrom(original);
        var clone = (Cr3Metadata)original.DeepClone();

        var fresh = new Cr3Metadata();
        Assert.All(typeof(Cr3Metadata).GetProperties(), property =>
        {
            object value = property.GetValue(original);
            Assert.NotEqual(property.GetValue(fresh), value);
            Assert.Equal(value, property.GetValue(copy));
            Assert.Equal(value, property.GetValue(clone));
        });
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public async Task Identify_Sample_MatchesExiftool(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        Cr3Expected expected = Cr3Corpus.LoadExpected(sample);
        Cr3Values values = expected.Values;

        using FileStream stream = File.OpenRead(path);
        IImageInfo info = new Cr3Decoder().Identify(Configuration.CreateDefaultInstance(), stream, CancellationToken);

        Cr3Metadata cr3 = info.Metadata.GetCr3Metadata();
        Cr3SensorInfo sensor = values.SensorInfo;
        Assert.Equal(sample.Variant.Kind == Cr3Kind.CRaw ? Cr3RawKind.CRaw : Cr3RawKind.Raw, cr3.RawKind);
        Assert.Equal(new Size(sensor.Width, sensor.Height), cr3.SensorSize);
        Assert.Equal(Rectangle.FromLTRB(sensor.Left, sensor.Top, sensor.Right + 1, sensor.Bottom + 1), cr3.ActiveArea);

        // Every sample's full raw image is RGGB and its active area starts on an even row and column.
        Assert.Equal(CfaPattern.Rggb, cr3.CfaPattern);
        Assert.Equal(14, cr3.BitsPerSample);
        Assert.Equal(Cr3WhiteBalanceSource.AsShot, cr3.WhiteBalanceSource);
        float green = (values.AsShotRggb[1] + values.AsShotRggb[2]) / 2f;
        Assert.Equal(new Vector3(values.AsShotRggb[0] / green, 1, values.AsShotRggb[3] / green), cr3.AsShotWhiteBalance);
        Assert.Equal(new Vector4(values.BlackLevels[0], values.BlackLevels[1], values.BlackLevels[2], values.BlackLevels[3]), cr3.BlackLevels);

        ExifProfile exif = info.Metadata.ExifProfile;
        Assert.Equal(values.Make, exif.GetValue(ExifTag.Make).Value);
        Assert.Equal(values.Model, exif.GetValue(ExifTag.Model).Value);
        Assert.Equal(values.Orientation, exif.GetValue(ExifTag.Orientation).Value);
        Assert.Equal(values.DateTimeOriginal, exif.GetValue(ExifTag.DateTimeOriginal).Value);
        Assert.Equal(values.ExposureTime, ToDouble(exif.GetValue(ExifTag.ExposureTime).Value), 1e-6);
        Assert.Equal(values.FNumber, ToDouble(exif.GetValue(ExifTag.FNumber).Value), 1e-6);
        Assert.Equal(values.Iso, exif.GetValue(ExifTag.ISOSpeedRatings).Value[0]);
        Assert.Equal(values.FocalLength, ToDouble(exif.GetValue(ExifTag.FocalLength).Value), 1e-6);
        Assert.NotNull(exif.GetValue(ExifTag.GPSVersionID));
        Assert.Null(exif.GetValue(ExifTag.Compression));

        var written = new ExifProfile(exif.ToByteArray());
        Assert.Equal(values.Orientation, written.GetValue(ExifTag.Orientation).Value);
        Assert.Equal(values.DateTimeOriginal, written.GetValue(ExifTag.DateTimeOriginal).Value);
        Assert.NotNull(written.GetValue(ExifTag.GPSVersionID));

        byte[] xmp = info.Metadata.XmpProfile.Data;
        Assert.Equal(expected.Boxes.Xmp.Length, xmp.Length);
        Assert.Equal(expected.Boxes.Xmp.Sha256, Convert.ToHexStringLower(SHA256.HashData(xmp)));
    }

    // Cr3Metadata has no white level until it is settled which of the two development uses.
    [Theory]
    [MemberData(nameof(AllIds))]
    public async Task ColorData_Sample_HasTheWhiteLevelsExiftoolReports(string id)
    {
        Cr3Sample sample = Cr3Corpus.Get(id);
        string path = await Cr3Corpus.GetFileAsync(sample, CancellationToken);
        Cr3Values values = Cr3Corpus.LoadExpected(sample).Values;

        using FileStream stream = File.OpenRead(path);
        Cr3Container container = Cr3Container.Read(stream, CancellationToken);
        CanonColorData color = CanonColorData.Read(
            Cr3TimedMetadata.ReadColorMakerNote(stream, container.TimedMetadata.Value, CancellationToken));

        Assert.Equal(values.NormalWhiteLevel, color.NormalWhiteLevel);
        Assert.Equal(values.SpecularWhiteLevel, color.SpecularWhiteLevel);
    }

    [Fact]
    public async Task Identify_IgnoreMetadata_DropsExifAndXmpButFillsCr3Metadata()
    {
        string path = await Cr3Corpus.GetFileAsync(Cr3Corpus.Get("eos-r6-craw"), CancellationToken);

        using FileStream stream = File.OpenRead(path);
        IImageInfo info = new Cr3Decoder { IgnoreMetadata = true }.Identify(Configuration.CreateDefaultInstance(), stream, CancellationToken);

        Assert.Null(info.Metadata.ExifProfile);
        Assert.Null(info.Metadata.XmpProfile);
        Assert.Equal(Cr3WhiteBalanceSource.AsShot, info.Metadata.GetCr3Metadata().WhiteBalanceSource);
        Assert.NotEqual(default, info.Metadata.GetCr3Metadata().SensorSize);
    }

    [Theory]
    [InlineData(16, 71, 329, 796)]
    [InlineData(19, 71, 329, 796)]
    [InlineData(32, 85, 343, 810)]
    [InlineData(33, 85, 343, 810)]
    [InlineData(34, 105, 363, 640)]
    [InlineData(48, 105, 363, 640)]
    [InlineData(64, 105, 383, 660)]
    [InlineData(67, 105, 383, 660)]
    public void Identify_ColorDataVersion_ReadsItsIndexes(int version, int asShot, int black, int white)
    {
        ushort[] values = Cr3TestFile.ColorData(version, asShot, black, white);
        Cr3TestFile file = WithColorData(Cr3TestFile.Create(), values);

        Cr3Metadata cr3 = Identify(file).Metadata.GetCr3Metadata();
        CanonColorData color = CanonColorData.Read(CanonMakerNote.ReadTiffBlock(Cr3TestFile.ColorDataBlock(values)));

        Assert.Equal(new Vector3(2, 1, 1.5F), cr3.AsShotWhiteBalance);
        Assert.Equal(new Vector4(501, 502, 503, 504), cr3.BlackLevels);
        Assert.Equal(12000, color.NormalWhiteLevel);
        Assert.Equal(13000, color.SpecularWhiteLevel);
    }

    [Theory]
    [InlineData(1, 1000)]
    [InlineData(31, 1000)]
    [InlineData(68, 1000)]
    [InlineData(-1, 1000)]
    [InlineData(34, 700)]
    public void Identify_UnknownOrShortColorData_FallsBack(int version, int count)
    {
        ushort[] values = Cr3TestFile.ColorData(version, count: count);
        if (version == 34)
        {
            values = values.Take(100).ToArray();
        }

        Cr3Metadata cr3 = Identify(WithColorData(Cr3TestFile.Create(), values)).Metadata.GetCr3Metadata();

        Assert.Equal(Cr3WhiteBalanceSource.Fallback, cr3.WhiteBalanceSource);
        Assert.Equal(Vector3.One, cr3.AsShotWhiteBalance);
        Assert.Null(cr3.BlackLevels);
    }

    [Fact]
    public void Identify_NoColorDataRecord_FallsBack()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.SetTimedSample(Cr3TestFile.Record(1, new byte[12]));

        Assert.Equal(Cr3WhiteBalanceSource.Fallback, Identify(file).Metadata.GetCr3Metadata().WhiteBalanceSource);
    }

    [Fact]
    public void Identify_UnknownRecordType_IsSkippedByItsLength()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.SetTimedSample(
            Cr3TestFile.Record(14, new byte[328]),
            Cr3TestFile.Record(8, Cr3TestFile.Block(0x927C, Cr3TestFile.ColorDataBlock(Cr3TestFile.ColorData(34)))));

        Assert.Equal(Cr3WhiteBalanceSource.AsShot, Identify(file).Metadata.GetCr3Metadata().WhiteBalanceSource);
    }

    [Fact]
    public void Identify_ActiveAreaOnAnOddColumn_NamesPatternAndBlackLevelsFromIt()
    {
        Cr3Metadata cr3 = Identify(Cr3TestFile.Create(activeLeft: 5)).Metadata.GetCr3Metadata();

        Assert.Equal(CfaPattern.Grbg, cr3.CfaPattern);
        Assert.Equal(new Vector4(502, 501, 504, 503), cr3.BlackLevels);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(11u)]
    [InlineData(uint.MaxValue)]
    public void Identify_CtmdRecordLengthThatDoesNotFit_Throws(uint length)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        BinaryPrimitives.WriteUInt32LittleEndian(file.TimedSample.Fields, length);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(7u)]
    [InlineData(uint.MaxValue)]
    public void Identify_CtmdBlockLengthThatDoesNotFit_Throws(uint length)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        BinaryPrimitives.WriteUInt32LittleEndian(file.TimedSample.Fields.AsSpan(12), length);

        AssertInvalid(file);
    }

    [Theory]
    [InlineData(4, uint.MaxValue)]
    [InlineData(14, uint.MaxValue)]
    [InlineData(18, uint.MaxValue)]
    public void Identify_BrokenOffsetInCtmdTiff_Throws(int position, uint value)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        BinaryPrimitives.WriteUInt32LittleEndian(file.TimedSample.Fields.AsSpan(20 + position), value);

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_BytesAfterTheLastRecord_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.SetTimedSample(Cr3TestFile.Record(1, new byte[12]), new byte[5]);

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_TwoColorDataMakerNotes_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        byte[] record = Cr3TestFile.Record(8, Cr3TestFile.Block(0x927C, Cr3TestFile.ColorDataBlock(Cr3TestFile.ColorData(34))));
        file.SetTimedSample(record, record);

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_TooManyRecords_Throws()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.SetTimedSample(Enumerable.Repeat(Cr3TestFile.Record(1), 257).ToArray());

        AssertInvalid(file);
    }

    [Theory]
    [InlineData("CMT1")]
    [InlineData("CMT2")]
    [InlineData("CMT3")]
    [InlineData("CMT4")]
    public void Identify_BrokenOffsetInCmtBox_Throws(string box)
    {
        foreach ((int position, uint value) in new[] { (4, uint.MaxValue), (18, uint.MaxValue), (14, uint.MaxValue), (8, 0xFFFFu) })
        {
            Cr3TestFile file = Cr3TestFile.Create();
            byte[] tiff = Cr3TestFile.MakerNoteBlock(Cr3TestFile.SensorWidth, Cr3TestFile.SensorHeight);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(position), value);
            file.Canon.Child(box).Fields = tiff;

            AssertInvalid(file);
        }
    }

    [Theory]
    [InlineData("CMT1", 1000u)]
    [InlineData("CMT1", 8u)]
    [InlineData("CMT2", 8u)]
    [InlineData("CMT3", 8u)]
    public void Identify_ExifPointerOutsideOrInALoop_Throws(string box, uint target)
    {
        Cr3TestFile file = Cr3TestFile.Create();
        byte[] tiff = Cr3TestFile.MakerNoteBlock(Cr3TestFile.SensorWidth, Cr3TestFile.SensorHeight);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(10), 0x8769);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(18), target);
        file.Canon.Child(box).Fields = tiff;

        AssertInvalid(file);
    }

    [Fact]
    public void Identify_AnyByteOfTheMetadataChanged_ThrowsOnlyContentExceptions()
    {
        byte[] original = Cr3TestFile.Create().ToArray();
        int start = 8 + Cr3TestFile.Create().Top[0].Fields.Length;
        int end = start + 8 + Cr3TestFile.Create().TimedSample.Fields.Length;
        foreach (byte value in new byte[] { 0, 0xFF })
        {
            for (int i = start; i < end; i++)
            {
                byte[] bytes = (byte[])original.Clone();
                bytes[i] = value;

                Exception ex = Record.Exception(() => Identify(bytes));

                Assert.True(ex is null or InvalidImageContentException or InvalidMemoryOperationException, $"Byte {i} = {value}: {ex}");
            }
        }
    }

    [Fact]
    public void Identify_TagInTwoCmtBlocks_KeepsTheFirst()
    {
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("CMT1").Fields = Cr3TestFile.InlineBlock((0x0112, 3, 1, 6));
        file.Canon.Child("CMT2").Fields = Cr3TestFile.InlineBlock((0x0112, 3, 1, 3));

        ExifProfile exif = Identify(file).Metadata.ExifProfile;

        Assert.Equal((ushort)6, Assert.Single(exif.Values, v => v.Tag == ExifTag.Orientation).GetValue());
    }

    // As CR2 does: the MakerNote's bytes stay, and the Interoperability pointer is not written out again.
    [Theory]
    [InlineData("CMT1")]
    [InlineData("CMT2")]
    public void Identify_PointerTagsInACmtBlock_AreNotWrittenOut(string box)
    {
        uint directory = Cr3TestFile.EmptyDirectoryOffset(3);
        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child(box).Fields = Cr3TestFile.InlineBlock((0x014A, 4, 1, directory), (0x927C, 7, 4, 0x04030201), (0xA005, 4, 1, directory));

        ExifProfile exif = Identify(file).Metadata.ExifProfile;
        var written = new ExifProfile(exif.ToByteArray());

        Assert.Null(exif.GetValue(ExifTag.SubIFDs));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, written.GetValue(ExifTag.MakerNote).Value);
        Assert.DoesNotContain(written.Values, v => (ushort)v.Tag is 0x014A or 0xA005);
    }

    private static Cr3TestFile WithColorData(Cr3TestFile file, ushort[] values)
    {
        file.SetTimedSample(Cr3TestFile.Record(8, Cr3TestFile.Block(0x927C, Cr3TestFile.ColorDataBlock(values))));
        return file;
    }

    private static IImageInfo Identify(Cr3TestFile file) => Identify(file.ToArray());

    private static IImageInfo Identify(byte[] bytes)
        => new Cr3Decoder().Identify(Configuration.CreateDefaultInstance(), new MemoryStream(bytes), CancellationToken);

    private static void AssertInvalid(Cr3TestFile file) => Assert.Throws<InvalidImageContentException>(() => Identify(file));

    private static double ToDouble(Rational value) => value.Numerator / (double)value.Denominator;
}
