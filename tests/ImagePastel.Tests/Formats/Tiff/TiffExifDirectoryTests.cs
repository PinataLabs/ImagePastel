// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

[Trait("Format", "Tiff")]
public class TiffExifDirectoryTests
{
    private const ushort ExifPointer = (ushort)ExifTagValue.SubIFDOffset;
    private const ushort GpsPointer = (ushort)ExifTagValue.GPSIFDOffset;

    [Fact]
    public void Encode_JpegWithExif_WritesExifTagsToTheExifDirectory()
    {
        using Image<Rgba32> source = Image.Load<Rgba32>(TestFile.Create(TestImages.Jpeg.Baseline.Exif).Bytes);
        byte[] makerNote = source.Metadata.ExifProfile.GetValue(ExifTag.MakerNote).Value;

        Page page = ReadPages(EncodeTiff(source)).Single();

        ushort[] exifTags = { (ushort)ExifTagValue.ExposureTime, (ushort)ExifTagValue.DateTimeOriginal, (ushort)ExifTagValue.MakerNote };
        Assert.Contains((ushort)ExifTagValue.Make, page.Main.Keys);
        Assert.Empty(page.Main.Keys.Intersect(exifTags));
        Assert.Empty(exifTags.Except(page.Exif.Keys));
        Assert.DoesNotContain((ushort)ExifTagValue.Make, page.Exif.Keys);
        Assert.Equal(makerNote, page.Exif[(ushort)ExifTagValue.MakerNote]);
        Assert.Null(page.Gps);
    }

    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.Lzw)]
    public void Encode_Multiframe_WritesTheDirectoriesOfEachPage(TiffCompression compression)
    {
        // Rows of 15 bytes and an odd number of them, so that uncompressed image data ends at an odd offset.
        using var source = new Image<Rgb24>(5, 3, Color.Red);
        source.Frames.CreateFrame(Color.Lime);
        source.Frames.CreateFrame(Color.Blue);
        source.Frames.CreateFrame(Color.White);
        source.Frames[0].Metadata.ExifProfile = CreateProfile("page 1", withExif: true, withGps: true);
        source.Frames[1].Metadata.ExifProfile = CreateProfile("page 2", withExif: false, withGps: false);
        source.Frames[2].Metadata.ExifProfile = CreateProfile("page 3", withExif: false, withGps: true);
        source.Frames[3].Metadata.ExifProfile = CreateProfile("page 4", withExif: true, withGps: false);

        byte[] tiff = EncodeTiff(source, compression);

        List<Page> pages = ReadPages(tiff);
        Assert.Equal(new[] { true, false, false, true }, pages.Select(p => p.Exif is not null));
        Assert.Equal(new[] { true, false, true, false }, pages.Select(p => p.Gps is not null));

        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);
        ImageComparer.Exact.VerifySimilarity(source, image);
        for (int i = 0; i < source.Frames.Count; i++)
        {
            ExifProfile actual = image.Frames[i].Metadata.ExifProfile;
            IReadOnlyList<IExifValue> expected = source.Frames[i].Metadata.ExifProfile.Values;
            foreach (IExifValue value in expected)
            {
                Assert.Equal(value.GetValue(), actual.Values.Single(v => v.Tag == value.Tag).GetValue());
            }

            // A tag of another page would be an extra one.
            Assert.Equal(
                expected.Select(v => v.Tag).Where(IsExifOrGps).OrderBy(t => (ushort)t),
                actual.Values.Select(v => v.Tag).Where(IsExifOrGps).OrderBy(t => (ushort)t));
        }
    }

    [Theory]
    [InlineData(ExifParts.None, false, false)]
    [InlineData(ExifParts.IfdTags, false, false)]
    [InlineData(ExifParts.ExifTags, true, false)]
    [InlineData(ExifParts.GpsTags, false, true)]
    [InlineData(ExifParts.All, true, true)]
    public void Encode_ExifParts_WritesOnlyTheirDirectories(ExifParts parts, bool hasExif, bool hasGps)
    {
        using var source = new Image<Rgb24>(5, 3);
        source.Metadata.ExifProfile = CreateProfile("image", withExif: true, withGps: true);
        source.Metadata.ExifProfile.Parts = parts;

        Page page = ReadPages(EncodeTiff(source)).Single();

        Assert.Equal(hasExif, page.Exif is not null);
        Assert.Equal(hasGps, page.Gps is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Encode_DirectoryPointersInTheProfile_AreNotCopied(bool withTags)
    {
        List<IExifValue> values = CreateProfile("image", withTags, withTags).Values.ToList();
        values.Add(new ExifLong(ExifTagValue.SubIFDOffset) { Value = 0xFFFFFF });
        values.Add(new ExifLong(ExifTagValue.GPSIFDOffset) { Value = 0xFFFFFF });
        using var source = new Image<Rgb24>(5, 3);
        source.Metadata.ExifProfile = new ExifProfile(values, Array.Empty<ExifTag>());

        Page page = ReadPages(EncodeTiff(source)).Single();

        Assert.Equal(withTags, page.Exif is not null);
        Assert.Equal(withTags, page.Gps is not null);
    }

    // Tags of Exif 2.21 and later that ExifTagValue does not have, and a private tag.
    [Theory]
    [InlineData(0x001F, GpsPointer)]
    [InlineData(0x9287, ExifPointer)]
    [InlineData(0xA410, ExifPointer)]
    [InlineData(0xA436, ExifPointer)]
    [InlineData(0xA43C, ExifPointer)]
    [InlineData(0xA460, ExifPointer)]
    [InlineData(0xA462, ExifPointer)]
    [InlineData(0xA500, ExifPointer)]
    [InlineData(0xC6F3, 0)]
    public void Encode_TagWithoutAPart_GoesToTheDirectoryOfTheStandard(ushort tag, ushort expectedPointer)
    {
        var value = new ExifRational((ExifTagValue)tag) { Value = new Rational(22, 10) };
        using var source = new Image<Rgb24>(5, 3);
        source.Metadata.ExifProfile = new ExifProfile(new List<IExifValue> { value }, Array.Empty<ExifTag>());

        byte[] tiff = EncodeTiff(source);

        Page page = ReadPages(tiff).Single();
        Assert.Equal(expectedPointer == 0, page.Main.ContainsKey(tag));
        Assert.Equal(expectedPointer == ExifPointer, page.Exif?.ContainsKey(tag) ?? false);
        Assert.Equal(expectedPointer == GpsPointer, page.Gps?.ContainsKey(tag) ?? false);
        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);
        Assert.Equal(value.Value, image.Frames.RootFrame.Metadata.ExifProfile.Values.Single(v => (ushort)v.Tag == tag).GetValue());
    }

    private static bool IsExifOrGps(ExifTag tag) => ExifTags.GetPart(tag) is ExifParts.ExifTags or ExifParts.GpsTags;

    private static ExifProfile CreateProfile(string text, bool withExif, bool withGps)
    {
        // The tags are not in ascending order, and some values have an odd length.
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.Copyright, text + " copyright");
        profile.SetValue(ExifTag.ImageDescription, text);
        if (withExif)
        {
            profile.SetValue(ExifTag.LensModel, text + " lens");
            profile.SetValue(ExifTag.MakerNote, new byte[] { 1, 2, 3, 4, 5, 6, 7 });
            profile.SetValue(ExifTag.ISOSpeedRatings, new ushort[] { 100 });
            profile.SetValue(ExifTag.ExposureTime, new Rational(1, 250));
        }

        if (withGps)
        {
            profile.SetValue(ExifTag.GPSDateStamp, "2026:01:02");
            profile.SetValue(ExifTag.GPSLatitude, new[] { new Rational(51, 1), new Rational(28, 1), new Rational((uint)text.Length, 7) });
            profile.SetValue(ExifTag.GPSLatitudeRef, "N");
        }

        return profile;
    }

    private static byte[] EncodeTiff(Image image, TiffCompression compression = TiffCompression.None)
    {
        using var stream = new MemoryStream();
        image.Save(stream, new TiffEncoder { Compression = compression });
        return stream.ToArray();
    }

    private static List<Page> ReadPages(byte[] tiff)
    {
        var pages = new List<Page>();
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(4));
        while (offset != 0)
        {
            SortedDictionary<ushort, byte[]> main = ReadDirectory(tiff, offset, out offset);
            pages.Add(new Page(main, ReadSubDirectory(tiff, main, ExifPointer), ReadSubDirectory(tiff, main, GpsPointer)));
        }

        return pages;
    }

    private static SortedDictionary<ushort, byte[]> ReadSubDirectory(byte[] tiff, SortedDictionary<ushort, byte[]> main, ushort pointer)
    {
        if (!main.TryGetValue(pointer, out byte[] offsetBytes))
        {
            return null;
        }

        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(offsetBytes);
        Assert.True(offset % 2 == 0, "TIFF 6.0 requires a directory to begin on a word boundary.");
        SortedDictionary<ushort, byte[]> directory = ReadDirectory(tiff, offset, out uint nextOffset);
        Assert.NotEmpty(directory);
        Assert.Equal(0U, nextOffset);
        return directory;
    }

    private static SortedDictionary<ushort, byte[]> ReadDirectory(byte[] tiff, uint offset, out uint nextOffset)
    {
        var values = new SortedDictionary<ushort, byte[]>();
        int position = (int)offset;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(position));
        position += 2;
        int previousTag = -1;
        for (int i = 0; i < count; i++, position += 12)
        {
            ReadOnlySpan<byte> entry = tiff.AsSpan(position, 12);
            ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            Assert.True(tag > previousTag, "The tags of a directory are in ascending order.");
            previousTag = tag;

            var dataType = (ExifDataType)BinaryPrimitives.ReadUInt16LittleEndian(entry.Slice(2));
            int length = (int)(BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(4)) * ExifDataTypes.GetSize(dataType));
            int valueOffset = length <= 4 ? position + 8 : (int)BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(8));
            values.Add(tag, tiff.AsSpan(valueOffset, length).ToArray());
        }

        nextOffset = BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(position));
        return values;
    }

    private sealed record Page(SortedDictionary<ushort, byte[]> Main, SortedDictionary<ushort, byte[]> Exif, SortedDictionary<ushort, byte[]> Gps);
}
