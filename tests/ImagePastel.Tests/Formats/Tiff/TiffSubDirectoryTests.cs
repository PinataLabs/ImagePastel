// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Reads the Exif and GPS directories of hand-built TIFF and BigTIFF files, and of the Exif of other formats (#642, #659, #678).
/// </summary>
[Trait("Format", "Tiff")]
public class TiffSubDirectoryTests
{
    private const ExifTagValue ExifPointer = ExifTagValue.SubIFDOffset;
    private const ExifTagValue GpsPointer = ExifTagValue.GPSIFDOffset;
    private const ushort UndefinedType = 99;

    // The image has 2x2 pixels in one strip, which starts here.
    private const int StripOffset = 16;
    private const int DirectoriesOffset = StripOffset + 4;

    private static readonly byte[] Pixels = { 10, 80, 160, 250 };

    private static readonly Entry[] ExifEntries =
    {
        Entry.Rational(ExifTagValue.ExposureTime, 1, 250),
        Entry.Numbers(ExifTagValue.ExposureProgram, ExifDataType.Short, 2),
        Entry.Numbers(ExifTagValue.ISOSpeedRatings, ExifDataType.Short, 100, 200, 300, 400, 500),
        Entry.Ascii(ExifTagValue.DateTimeOriginal, "2026:12:30 10:11:12"),
        Entry.Numbers(ExifTagValue.MakerNote, ExifDataType.Undefined, 1, 2, 3, 4, 5, 6, 7),
    };

    private static readonly Entry[] GpsEntries =
    {
        Entry.Ascii(ExifTagValue.GPSLatitudeRef, "S"),
        Entry.Rational(ExifTagValue.GPSLatitude, 37, 1, 48, 1, 5025, 100),
        Entry.Numbers(ExifTagValue.GPSAltitudeRef, ExifDataType.Byte, 1),
        Entry.Ascii(ExifTagValue.GPSDateStamp, "2026:12:30"),
    };

    public static TheoryData<ExifDataType, bool> PointerTypes()
    {
        TheoryData<ExifDataType, bool> data = new();
        foreach (ExifDataType type in new[] { ExifDataType.Long, ExifDataType.Ifd, ExifDataType.Long8, ExifDataType.Ifd8 })
        {
            data.Add(type, false);
            data.Add(type, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PointerTypes))]
    public void Load_ExifAndGpsDirectories_GivesTheValuesOfAClassicTiff(ExifDataType pointerType, bool bigEndian)
    {
        byte[] bigTiff = BuildTwoPages(true, bigEndian, pointerType);
        byte[] classicTiff = BuildTwoPages(false, bigEndian, ExifDataType.Long);

        using Image<L8> actual = Image.Load<L8>(bigTiff);
        using Image<L8> expected = Image.Load<L8>(classicTiff);

        Assert.Equal(2, actual.Frames.Count);
        for (int i = 0; i < 2; i++)
        {
            ExifProfile profile = actual.Frames[i].Metadata.ExifProfile;
            Assert.Equal((ushort)2, profile.GetValue(ExifTag.ExposureProgram).Value);
            Assert.Equal("S", profile.GetValue(ExifTag.GPSLatitudeRef).Value);
            Assert.Equal($"page {i + 1}", profile.GetValue(ExifTag.LensModel).Value);
            Assert.Equal(Describe(expected.Frames[i].Metadata.ExifProfile), Describe(profile));
        }

        AssertPixels(bigTiff);
    }

    [Fact]
    public void Load_IgnoreMetadata_HasNoExif()
    {
        using var stream = new MemoryStream(BuildTwoPages(true, false, ExifDataType.Ifd8));

        using Image image = Image.Load(stream, new TiffDecoder { IgnoreMetadata = true });

        Assert.Null(image.Frames.RootFrame.Metadata.ExifProfile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_ExifAndGpsDirectories_KeepsTheValues(bool asJpeg)
    {
        using Image image = Image.Load(BuildTwoPages(true, false, ExifDataType.Ifd8));
        using MemoryStream stream = new();

        image.Save(stream, asJpeg ? new JpegEncoder() : new TiffEncoder());

        using Image saved = Image.Load(stream.ToArray());
        ExifProfile profile = asJpeg ? saved.Metadata.ExifProfile : saved.Frames.RootFrame.Metadata.ExifProfile;
        Assert.Equal(new Rational(1, 250), profile.GetValue(ExifTag.ExposureTime).Value);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, profile.GetValue(ExifTag.MakerNote).Value);
        Assert.Equal(new[] { new Rational(37, 1), new Rational(48, 1), new Rational(5025, 100, false) }, profile.GetValue(ExifTag.GPSLatitude).Value);
        Assert.Equal("2026:12:30", profile.GetValue(ExifTag.GPSDateStamp).Value);
    }

    // BigTIFF exists for files over 4 GiB, so the directory can lie where a LONG does not reach.
    [Theory]
    [InlineData(ExifDataType.Long8)]
    [InlineData(ExifDataType.Ifd8)]
    public void Load_DirectoryPast4GiB_IsRead(ExifDataType pointerType)
    {
        const long directoryOffset = (1L << 32) + 20;
        byte[] start = BuildPage(true, Entry.Numbers(ExifPointer, pointerType, directoryOffset));
        var directory = new FileWriter(true, false, directoryOffset);
        directory.WriteDirectory(new[] { ExifEntries[1] }, 0);
        using var stream = new SparseStream(start, directoryOffset, directory.ToArray());

        using Image image = Image.Load(stream, new TiffDecoder());

        Assert.Equal((ushort)2, image.Frames.RootFrame.Metadata.ExifProfile.GetValue(ExifTag.ExposureProgram).Value);
    }

    [Theory]
    [InlineData(ExifDataType.Long8, 1UL << 20)]
    [InlineData(ExifDataType.Long8, (1UL << 32) + DirectoriesOffset)]
    [InlineData(ExifDataType.Long8, long.MaxValue)]
    [InlineData(ExifDataType.Long8, 1UL << 63)]
    [InlineData(ExifDataType.Long8, (1UL << 63) + DirectoriesOffset)]
    [InlineData(ExifDataType.Ifd8, ulong.MaxValue)]
    [InlineData(ExifDataType.SignedLong8, ulong.MaxValue)]
    [InlineData(ExifDataType.Ifd, uint.MaxValue)]
    [InlineData(ExifDataType.Long, 0)]
    public void Load_PointerToNoDirectory_LoadsTheImage(ExifDataType type, ulong offset)
        => AssertPixels(BuildPage(true, Entry.Numbers(ExifPointer, type, offset), Entry.Numbers(GpsPointer, type, offset)));

    [Fact]
    public void Load_PointerNearTheEndOfTheFile_LoadsTheImage()
    {
        int length = BuildPage(true, Entry.Numbers(ExifPointer, ExifDataType.Ifd8, 0)).Length;
        for (int distance = 0; distance <= 8; distance++)
        {
            AssertPixels(BuildPage(true, Entry.Numbers(ExifPointer, ExifDataType.Ifd8, (ulong)(length - distance))));
        }
    }

    [Fact]
    public async Task Load_DirectoriesThatPointToThemselvesAndEachOther_ReadsEachOnce()
    {
        var writer = new FileWriter(true, false);
        writer.WriteStrip();
        ulong exif = writer.Position;
        const int size = 8 + (20 * 3) + 8;
        ulong gps = exif + size;
        writer.WriteDirectory(new[] { ExifEntries[1], Entry.Numbers(ExifPointer, ExifDataType.Ifd8, exif), Entry.Numbers(GpsPointer, ExifDataType.Ifd8, gps) }, 0);
        Assert.Equal(gps, writer.Position);
        ulong main = gps + size;
        writer.WriteDirectory(new[] { GpsEntries[0], Entry.Numbers(ExifPointer, ExifDataType.Ifd8, exif), Entry.Numbers(GpsPointer, ExifDataType.Ifd8, main) }, 0);
        writer.WritePage(0, Entry.Numbers(ExifPointer, ExifDataType.Ifd8, exif), Entry.Numbers(GpsPointer, ExifDataType.Ifd8, gps));
        byte[] tiff = writer.ToArray();

        using Image image = await HangGuard.WaitAsync(Task.Run(() => Image.Load(tiff), TestContext.Current.CancellationToken));

        IReadOnlyList<IExifValue> values = image.Frames.RootFrame.Metadata.ExifProfile.Values;
        Assert.Single(values, v => v.Tag == ExifTag.ExposureProgram);
        Assert.Single(values, v => v.Tag == ExifTag.GPSLatitudeRef);
        Assert.Single(values, v => v.Tag == ExifTag.ImageWidth);
    }

    // A thousand directories of 60,000 entries that each start one entry after the one before.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Load_OverlappingDirectories_ThrowsWithBoundedMemory(bool decode)
    {
        byte[] tiff = BuildOverlappingDirectories(1000, 60_000);

        long allocated = await HangGuard.WaitAsync(Task.Run(
            () =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.Throws<InvalidImageContentException>(() =>
                {
                    if (decode)
                    {
                        Image.Load(tiff).Dispose();
                    }
                    else
                    {
                        Image.Identify(tiff);
                    }
                });

                return GC.GetAllocatedBytesForCurrentThread() - before;
            },
            TestContext.Current.CancellationToken));

        Assert.True(allocated < 512L << 20, $"Allocated {allocated} bytes.");
    }

    // An offset that points at other data gives any 64-bit count. Reading that many entries uses up the limit for
    // metadata values, which fails the image.
    [Theory]
    [InlineData(1)]
    [InlineData(255)]
    public void Load_PointerToOtherData_LoadsTheImage(byte data)
    {
        byte[] tiff = BuildPage(true, Entry.Numbers(ExifPointer, ExifDataType.Ifd8, 1000));
        int length = tiff.Length;
        Array.Resize(ref tiff, 16_000_000);
        tiff.AsSpan(length).Fill(data);

        AssertPixels(tiff);
    }

    // Each tag has a value that gives other pixels or an exception, or that cannot be read.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Load_ImageTagInASubDirectory_DoesNotChangeThePixels(bool bigTiff, bool inMainDirectory)
    {
        ExifDataType offsetType = bigTiff ? ExifDataType.Long8 : ExifDataType.Long;
        Entry[] entries =
        {
            Entry.Numbers(ExifTagValue.ImageWidth, ExifDataType.Long, 1),
            Entry.Numbers(ExifTagValue.ImageLength, ExifDataType.Long, 1),
            Entry.Numbers(ExifTagValue.BitsPerSample, ExifDataType.Short, 4),
            Entry.Numbers(ExifTagValue.Compression, ExifDataType.Short, 5),
            Entry.Numbers(ExifTagValue.PhotometricInterpretation, ExifDataType.Short, 0),
            Entry.Numbers(ExifTagValue.FillOrder, ExifDataType.Short, 2),
            Entry.Numbers(ExifTagValue.StripOffsets, offsetType, 0),
            Entry.Numbers(ExifTagValue.StripByteCounts, offsetType, 1),
            Entry.Numbers(ExifTagValue.SamplesPerPixel, ExifDataType.Short, 3),
            Entry.Numbers(ExifTagValue.RowsPerStrip, ExifDataType.Long, 1),
            Entry.Numbers(ExifTagValue.StripRowCounts, ExifDataType.Long, 1),
            Entry.Numbers(ExifTagValue.PlanarConfiguration, ExifDataType.Short, 2),
            Entry.Numbers(ExifTagValue.TileWidth, ExifDataType.Long, 16),
            Entry.Numbers(ExifTagValue.TileOffsets, offsetType, 16),
            Entry.Numbers(ExifTagValue.ExtraSamples, ExifDataType.Short, 0),
            Entry.Numbers(ExifTagValue.SampleFormat, ExifDataType.Short, 3),
            Entry.Numbers(ExifTagValue.SampleFormat, (ExifDataType)UndefinedType, 3),
            new(ExifTagValue.SampleFormat, ExifDataType.Short, 1 << 20, new byte[8]),
        };

        foreach (Entry entry in entries)
        {
            foreach (SubDirectory subDirectory in Enum.GetValues<SubDirectory>())
            {
                var writer = new FileWriter(bigTiff, false);
                writer.WriteStrip();
                Entry pointer = WriteSubDirectory(writer, subDirectory, entry);
                if (inMainDirectory)
                {
                    writer.WritePage(0, pointer);
                }
                else
                {
                    Entry[] main = GetImageEntries(bigTiff).Where(e => e.Tag != entry.Tag || IsRequired(e.Tag)).Append(pointer).ToArray();
                    writer.WriteFirstDirectory(main, 0);
                }

                AssertPixels(writer.ToArray());
            }
        }
    }

    // The values of the main directory do not fit in their entries, so they are read after the entries.
    [Theory]
    [InlineData((ushort)ExifTagValue.StripOffsets, true)]
    [InlineData((ushort)ExifTagValue.StripOffsets, false)]
    [InlineData((ushort)ExifTagValue.StripByteCounts, true)]
    [InlineData((ushort)ExifTagValue.StripByteCounts, false)]
    public void Load_StripTagInASubDirectory_DoesNotChangeTheStrips(ushort tag, bool bigTiff)
    {
        ExifDataType type = bigTiff ? ExifDataType.Long8 : ExifDataType.Long;
        foreach (SubDirectory subDirectory in Enum.GetValues<SubDirectory>())
        {
            for (int count = 1; count <= 3; count++)
            {
                var writer = new FileWriter(bigTiff, false);
                writer.WriteStrip();
                Entry pointer = WriteSubDirectory(writer, subDirectory, Entry.Numbers((ExifTagValue)tag, type, Enumerable.Repeat(1UL, count).ToArray()));
                writer.WritePage(
                    0,
                    Entry.Numbers(ExifTagValue.StripOffsets, type, StripOffset, StripOffset + 2),
                    Entry.Numbers(ExifTagValue.RowsPerStrip, ExifDataType.Short, 1),
                    Entry.Numbers(ExifTagValue.StripByteCounts, type, 2, 2),
                    pointer);

                AssertPixels(writer.ToArray());
            }
        }
    }

    [Theory]
    [InlineData((ushort)ExifTagValue.BitsPerSample, 4, true)]
    [InlineData((ushort)ExifTagValue.BitsPerSample, 4, false)]
    [InlineData((ushort)ExifTagValue.SampleFormat, 2, true)]
    [InlineData((ushort)ExifTagValue.SampleFormat, 2, false)]
    public void Load_SampleTagInASubDirectory_DoesNotChangeThePixels(ushort tag, ulong value, bool bigTiff)
    {
        foreach (SubDirectory subDirectory in Enum.GetValues<SubDirectory>())
        {
            for (int count = 1; count <= 3; count++)
            {
                var writer = new FileWriter(bigTiff, false);
                writer.WriteStrip();
                Entry pointer = WriteSubDirectory(writer, subDirectory, Entry.Numbers((ExifTagValue)tag, ExifDataType.Short, Enumerable.Repeat(value, count).ToArray()));
                writer.WritePage(
                    0,
                    Entry.Numbers(ExifTagValue.ImageWidth, ExifDataType.Short, 1),
                    Entry.Numbers(ExifTagValue.ImageLength, ExifDataType.Short, 1),
                    Entry.Numbers(ExifTagValue.BitsPerSample, ExifDataType.Short, 8, 8, 8),
                    Entry.Numbers(ExifTagValue.PhotometricInterpretation, ExifDataType.Short, 2),
                    Entry.Numbers(ExifTagValue.SamplesPerPixel, ExifDataType.Short, 3),
                    Entry.Numbers(ExifTagValue.SampleFormat, ExifDataType.Short, 1, 1, 1),
                    pointer);

                using Image<Rgb24> image = Image.Load<Rgb24>(writer.ToArray());

                Assert.Equal(new Rgb24(Pixels[0], Pixels[1], Pixels[2]), image[0, 0]);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_ImageTagInASubDirectory_IsAnInvalidTag(bool bigTiff)
    {
        var writer = new FileWriter(bigTiff, false);
        writer.WriteStrip();
        writer.WritePage(0, WriteSubDirectory(writer, SubDirectory.Exif, Entry.Numbers(ExifTagValue.Predictor, ExifDataType.Short, 2), ExifEntries[1]));

        using Image image = Image.Load(writer.ToArray());

        ExifProfile profile = image.Frames.RootFrame.Metadata.ExifProfile;
        Assert.Null(profile.GetValue(ExifTag.Predictor));
        Assert.Equal(ExifTag.Predictor, Assert.Single(profile.InvalidTags));
        Assert.Equal((ushort)2, profile.GetValue(ExifTag.ExposureProgram).Value);
    }

    // The metadata of another format does not describe pixels of its own, so it keeps the tag.
    [Fact]
    public void ExifProfile_ImageTagInASubDirectory_IsRead()
    {
        var writer = new FileWriter(false, false);
        writer.WriteStrip();
        writer.WritePage(0, WriteSubDirectory(writer, SubDirectory.Exif, Entry.Numbers(ExifTagValue.Predictor, ExifDataType.Short, 2)));

        var profile = new ExifProfile(writer.ToArray());

        Assert.Equal((ushort)2, profile.GetValue(ExifTag.Predictor).Value);
        Assert.Empty(profile.InvalidTags);
    }

    [Theory]
    [InlineData((ushort)ExifTagValue.StripOffsets, true)]
    [InlineData((ushort)ExifTagValue.StripOffsets, false)]
    [InlineData((ushort)ExifTagValue.ImageWidth, true)]
    [InlineData((ushort)ExifTagValue.ImageWidth, false)]
    public void Load_RequiredTagOnlyInASubDirectory_Throws(ushort tag, bool bigTiff)
    {
        var writer = new FileWriter(bigTiff, false);
        writer.WriteStrip();
        Entry[] main = GetImageEntries(bigTiff);
        Entry pointer = WriteSubDirectory(writer, SubDirectory.Exif, main.Single(e => e.Tag == (ExifTagValue)tag));
        writer.WriteFirstDirectory(main.Where(e => e.Tag != (ExifTagValue)tag).Append(pointer).ToArray(), 0);

        Assert.Throws<InvalidImageContentException>(() => Image.Load(writer.ToArray()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_UnreadableImageTagThatIsAlsoInASubDirectory_Throws(bool bigTiff)
    {
        var writer = new FileWriter(bigTiff, false);
        writer.WriteStrip();
        Entry pointer = WriteSubDirectory(writer, SubDirectory.Exif, Entry.Numbers(ExifTagValue.SampleFormat, ExifDataType.Short, 1));
        writer.WritePage(0, Entry.Numbers(ExifTagValue.SampleFormat, (ExifDataType)UndefinedType, 1), pointer);

        Assert.Throws<InvalidImageContentException>(() => Image.Load(writer.ToArray()));
    }

    [Theory]
    [InlineData("exi", true)]
    [InlineData("exi", false)]
    [InlineData("an exif text", true)]
    [InlineData("an exif text", false)]
    public void Load_TagInBothDirectories_GetsTheValueOfTheMainDirectory(string text, bool bigTiff)
    {
        var writer = new FileWriter(bigTiff, false);
        writer.WriteStrip();
        Entry pointer = WriteSubDirectory(writer, SubDirectory.Exif, Entry.Ascii(ExifTagValue.ImageDescription, text));
        writer.WritePage(0, Entry.Ascii(ExifTagValue.ImageDescription, "the main text"), pointer);

        using Image image = Image.Load(writer.ToArray());

        Assert.Equal("the main text", image.Frames.RootFrame.Metadata.ExifProfile.GetValue(ExifTag.ImageDescription).Value);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Load_ProfilesInASubDirectory_AreUsedOnlyIfTheMainDirectoryHasNone(bool bigTiff, bool inMainDirectory)
    {
        var writer = new FileWriter(bigTiff, false);
        writer.WriteStrip();
        Entry pointer = WriteSubDirectory(writer, SubDirectory.Exif, GetProfiles(1));
        writer.WritePage(0, inMainDirectory ? GetProfiles(2).Append(pointer).ToArray() : new[] { pointer });

        using Image image = Image.Load(writer.ToArray());

        byte expected = inMainDirectory ? (byte)2 : (byte)1;
        ImageFrameMetadata metadata = image.Frames.RootFrame.Metadata;
        Assert.Equal(expected, metadata.XmpProfile.ToByteArray()[^1]);
        Assert.Equal(expected, metadata.IptcProfile.Data[^1]);
        Assert.Equal(expected, metadata.IccProfile.ToByteArray()[^1]);

        static Entry[] GetProfiles(ulong value) => new[] { ExifTagValue.XMP, ExifTagValue.IPTC, ExifTagValue.IccProfile }
            .Select(tag => Entry.Numbers(tag, ExifDataType.Undefined, Enumerable.Repeat(value, 12).ToArray()))
            .ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_OtherMainTagsInASubDirectory_AreRead(bool bigTiff)
    {
        var writer = new FileWriter(bigTiff, false);
        writer.WriteStrip();
        writer.WritePage(0, WriteSubDirectory(
            writer,
            SubDirectory.Gps,
            Entry.Numbers(ExifTagValue.Orientation, ExifDataType.Short, 6),
            Entry.Rational(ExifTagValue.XResolution, 300, 1),
            Entry.Ascii(ExifTagValue.Artist, "an artist")));

        using Image image = Image.Load(writer.ToArray());

        ExifProfile profile = image.Frames.RootFrame.Metadata.ExifProfile;
        Assert.Equal((ushort)6, profile.GetValue(ExifTag.Orientation).Value);
        Assert.Equal("an artist", profile.GetValue(ExifTag.Artist).Value);
        Assert.Equal(300, image.Metadata.HorizontalResolution);
        Assert.Empty(profile.InvalidTags);
    }

    public static TheoryData<TagSource, ExifDataType> SourcesAndTypes()
    {
        TheoryData<TagSource, ExifDataType> data = new();
        foreach (TagSource source in Enum.GetValues<TagSource>())
        {
            foreach (ExifDataType type in Enum.GetValues<ExifDataType>())
            {
                // An unknown tag of these types is an invalid tag.
                if (type is not (ExifDataType.Unknown or ExifDataType.Ifd or ExifDataType.Ifd8))
                {
                    data.Add(source, type);
                }
            }
        }

        return data;
    }

    // One component fits in the entry, except for the types of 8 bytes in a classic TIFF. Nine components never fit.
    [Theory]
    [MemberData(nameof(SourcesAndTypes))]
    public void Values_TagInBothDirectories_GetTheValueOfTheMainDirectoryForEveryTypeAndLength(TagSource source, ExifDataType type)
    {
        const ExifTagValue tag = (ExifTagValue)0xC001;
        foreach (SubDirectory subDirectory in Enum.GetValues<SubDirectory>())
        {
            foreach (int mainCount in new[] { 1, 9 })
            {
                foreach (int subCount in new[] { 1, 9 })
                {
                    Entry main = Entry.Filled(tag, type, mainCount, (byte)'m');
                    ExifProfile expected = ReadProfile(source, subDirectory, new[] { main });

                    ExifProfile actual = ReadProfile(source, subDirectory, new[] { main }, Entry.Filled(tag, type, subCount, (byte)'s'));

                    Assert.Equal(expected.GetValueInternal(new UnkownExifTag(tag)).GetValue(), actual.GetValueInternal(new UnkownExifTag(tag)).GetValue());
                }
            }
        }
    }

    [Theory]
    [InlineData(TagSource.EmbeddedExif, "JS")]
    [InlineData(TagSource.EmbeddedExif, "John Smith")]
    [InlineData(TagSource.ClassicTiff, "JS")]
    [InlineData(TagSource.ClassicTiff, "John Smith")]
    [InlineData(TagSource.BigTiff, "JS")]
    [InlineData(TagSource.BigTiff, "John Smith")]
    public void Values_MainValueThatCannotBeRead_GetTheValueOfTheSubDirectory(TagSource source, string text)
    {
        Entry[] unreadable =
        {
            new(ExifTagValue.Artist, ExifDataType.Ascii, 1 << 20, new byte[9]),
            Entry.Numbers(ExifTagValue.Artist, ExifDataType.Short, 1, 2, 3, 4, 5),
            Entry.Numbers(ExifTagValue.Artist, (ExifDataType)UndefinedType, 1),
        };

        foreach (Entry main in unreadable)
        {
            ExifProfile profile = ReadProfile(source, SubDirectory.Exif, new[] { main }, Entry.Ascii(ExifTagValue.Artist, text));

            Assert.Equal(text, profile.GetValue(ExifTag.Artist).Value);
            Assert.Equal(ExifTag.Artist, Assert.Single(profile.InvalidTags));
        }
    }

    [Theory]
    [InlineData(TagSource.EmbeddedExif)]
    [InlineData(TagSource.ClassicTiff)]
    [InlineData(TagSource.BigTiff)]
    public void Values_TagRepeatedInTheMainDirectory_GetTheValueInsideTheEntryFirst(TagSource source)
    {
        Entry[] main = { Entry.Ascii(ExifTagValue.Artist, "Jane Smith"), Entry.Ascii(ExifTagValue.Artist, "JS") };

        ExifProfile profile = ReadProfile(source, SubDirectory.Exif, main, Entry.Ascii(ExifTagValue.Artist, "sub"));

        Assert.Equal(new[] { "JS", "Jane Smith", "sub" }, profile.Values.Where(v => v.Tag == ExifTag.Artist).Select(v => v.GetValue()));
    }

    public static TheoryData<string> OutputFormats { get; } = new() { "jpeg", "png", "webp", "jxl", "tiff" };

    [Theory]
    [MemberData(nameof(OutputFormats))]
    public void Save_TagInBothDirectories_KeepsTheValueOfTheMainDirectory(string format)
    {
        IImageEncoder encoder = format switch
        {
            "jpeg" => new JpegEncoder(),
            "png" => new PngEncoder(),
            "webp" => new WebpEncoder(),
            "jxl" => new JxlEncoder(),
            _ => new TiffEncoder(),
        };

        foreach (TagSource source in Enum.GetValues<TagSource>())
        {
            using var image = new Image<Rgba32>(4, 4);
            image.Metadata.ExifProfile = ReadProfile(
                source,
                SubDirectory.Exif,
                new[] { Entry.Ascii(ExifTagValue.Artist, "Jane Smith") },
                Entry.Ascii(ExifTagValue.Artist, "JS"));
            using MemoryStream stream = new();

            image.Save(stream, encoder);

            using Image saved = Image.Load(stream.ToArray());
            ExifProfile profile = saved.Metadata.ExifProfile ?? saved.Frames.RootFrame.Metadata.ExifProfile;
            Assert.Equal("Jane Smith", profile.GetValue(ExifTag.Artist).Value);
        }
    }

    [Fact]
    public void GetXmp_PacketInBothDirectories_ReadsOnlyTheOneOfTheMainDirectory()
    {
        const int size = 1 << 20;
        var writer = new FileWriter(false, false);
        writer.WriteStrip();
        Entry pointer = WriteSubDirectory(writer, SubDirectory.Exif, Entry.Filled(ExifTagValue.XMP, ExifDataType.Byte, size, (byte)'s'));
        writer.WritePage(0, Entry.Filled(ExifTagValue.XMP, ExifDataType.Byte, size, (byte)'m'), pointer);
        var profile = new ExifProfile(writer.ToArray());

        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] xmp = profile.GetXmp();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal((byte)'m', xmp[0]);
        Assert.True(allocated < 3 * size, $"Allocated {allocated} bytes.");
    }

    /// <summary>
    /// Reads the profile of a file whose main directory has the entries and a pointer to a directory with the sub-entries.
    /// </summary>
    private static ExifProfile ReadProfile(TagSource source, SubDirectory subDirectory, Entry[] entries, params Entry[] subEntries)
    {
        var writer = new FileWriter(source == TagSource.BigTiff, false);
        writer.WriteStrip();
        Entry pointer = WriteSubDirectory(writer, subDirectory, subEntries);
        writer.WritePage(0, entries.Append(pointer).ToArray());
        if (source == TagSource.EmbeddedExif)
        {
            return new ExifProfile(writer.ToArray());
        }

        using Image image = Image.Load(writer.ToArray());
        return image.Frames.RootFrame.Metadata.ExifProfile;
    }

    /// <summary>
    /// Writes a directory with the entries, and returns the pointer to it for the main directory.
    /// </summary>
    private static Entry WriteSubDirectory(FileWriter writer, SubDirectory subDirectory, params Entry[] entries)
    {
        ulong offset = writer.WriteDirectory(entries, 0);
        if (subDirectory == SubDirectory.GpsInExif)
        {
            offset = writer.WriteDirectory(new[] { Entry.Numbers(GpsPointer, ExifDataType.Long, offset) }, 0);
        }

        return Entry.Numbers(subDirectory == SubDirectory.Gps ? GpsPointer : ExifPointer, ExifDataType.Long, offset);
    }

    private static bool IsRequired(ExifTagValue tag)
        => tag is ExifTagValue.ImageWidth or ExifTagValue.ImageLength or ExifTagValue.BitsPerSample or ExifTagValue.PhotometricInterpretation
            or ExifTagValue.StripOffsets or ExifTagValue.StripByteCounts;

    private static void AssertPixels(byte[] tiff)
    {
        using Image<L8> image = Image.Load<L8>(tiff);

        Assert.Equal(new Size(2, 2), image.Size());
        Assert.Equal(Pixels, new[] { image[0, 0], image[1, 0], image[0, 1], image[1, 1] }.Select(p => p.PackedValue));
        Assert.Equal(new Size(2, 2), Image.Identify(tiff).Size());
    }

    // The offsets and the type of the byte counts depend on the kind of file.
    private static IEnumerable<string> Describe(ExifProfile profile)
        => profile.Values
            .Where(v => v.Tag != ExifTag.StripOffsets && v.Tag != ExifTag.StripByteCounts)
            .Select(v => $"{v.Tag} {v.DataType} {(v.GetValue() is Array array ? string.Join(",", array.Cast<object>()) : v.GetValue())}")
            .OrderBy(s => s, StringComparer.Ordinal);

    private static byte[] BuildPage(bool bigTiff, params Entry[] entries)
    {
        var writer = new FileWriter(bigTiff, false);
        writer.WriteStrip();
        writer.WritePage(0, entries);
        return writer.ToArray();
    }

    private static byte[] BuildTwoPages(bool bigTiff, bool bigEndian, ExifDataType pointerType)
    {
        var writer = new FileWriter(bigTiff, bigEndian);
        writer.WriteStrip();
        ulong next = 0;
        for (int page = 2; page > 0; page--)
        {
            ulong exif = writer.WriteDirectory(ExifEntries.Append(Entry.Ascii(ExifTagValue.LensModel, $"page {page}")).ToArray(), 0);
            ulong gps = writer.WriteDirectory(GpsEntries, 0);
            next = writer.WritePage(next, Entry.Numbers(ExifPointer, pointerType, exif), Entry.Numbers(GpsPointer, pointerType, gps));
        }

        return writer.ToArray();
    }

    /// <summary>
    /// The count of each directory after the first is the value field of an entry of the one before.
    /// </summary>
    private static byte[] BuildOverlappingDirectories(int directoryCount, int entriesPerDirectory)
    {
        var writer = new FileWriter(true, false);
        writer.WriteStrip();
        ulong first = writer.Position;
        Entry[] entries = Enumerable.Range(0, directoryCount + entriesPerDirectory)
            .Select(slot => slot >= directoryCount && slot < (2 * directoryCount) - 1
                ? Entry.Numbers(GpsPointer, ExifDataType.Long8, first + (ulong)(20 * (slot - directoryCount + 1)))
                : Entry.Numbers((ExifTagValue)0xC000, ExifDataType.Long8, (ulong)entriesPerDirectory))
            .ToArray();
        writer.WriteDirectory(entries, 0);
        writer.WritePage(0, Entry.Numbers(GpsPointer, ExifDataType.Long8, first));
        byte[] tiff = writer.ToArray();
        BinaryPrimitives.WriteUInt64LittleEndian(tiff.AsSpan((int)first), (ulong)entriesPerDirectory);
        return tiff;
    }

    private static Entry[] GetImageEntries(bool bigTiff) => new[]
    {
        Entry.Numbers(ExifTagValue.ImageWidth, ExifDataType.Short, 2),
        Entry.Numbers(ExifTagValue.ImageLength, ExifDataType.Short, 2),
        Entry.Numbers(ExifTagValue.BitsPerSample, ExifDataType.Short, 8),
        Entry.Numbers(ExifTagValue.Compression, ExifDataType.Short, 1),
        Entry.Numbers(ExifTagValue.PhotometricInterpretation, ExifDataType.Short, 1),
        Entry.Numbers(ExifTagValue.StripOffsets, bigTiff ? ExifDataType.Long8 : ExifDataType.Long, StripOffset),
        Entry.Numbers(ExifTagValue.SamplesPerPixel, ExifDataType.Short, 1),
        Entry.Numbers(ExifTagValue.RowsPerStrip, ExifDataType.Short, 2),
        Entry.Numbers(ExifTagValue.StripByteCounts, bigTiff ? ExifDataType.Long8 : ExifDataType.Long, (ulong)Pixels.Length),
    };

    public enum TagSource
    {
        EmbeddedExif,
        ClassicTiff,
        BigTiff
    }

    private enum SubDirectory
    {
        Exif,
        Gps,
        GpsInExif
    }

    private sealed record Entry(ExifTagValue Tag, ExifDataType Type, ulong Count, byte[] LittleEndianValue)
    {
        public static Entry Numbers(ExifTagValue tag, ExifDataType type, params ulong[] values)
        {
            int size = (ushort)type == UndefinedType ? 1 : (int)ExifDataTypes.GetSize(type);
            return new Entry(tag, type, (ulong)values.Length, values.SelectMany(v => BitConverter.GetBytes(v).Take(size)).ToArray());
        }

        public static Entry Filled(ExifTagValue tag, ExifDataType type, int count, byte value)
            => new(tag, type, (ulong)count, Enumerable.Repeat(value, count * (int)ExifDataTypes.GetSize(type)).ToArray());

        public static Entry Rational(ExifTagValue tag, params uint[] values)
            => new(tag, ExifDataType.Rational, (ulong)values.Length / 2, values.SelectMany(BitConverter.GetBytes).ToArray());

        public static Entry Ascii(ExifTagValue tag, string text)
            => new(tag, ExifDataType.Ascii, (ulong)text.Length + 1, Encoding.ASCII.GetBytes(text + "\0"));

        public byte[] GetValue(bool bigEndian)
        {
            int size = this.Type switch
            {
                ExifDataType.Short => 2,
                ExifDataType.Long or ExifDataType.Ifd or ExifDataType.Rational => 4,
                ExifDataType.Long8 or ExifDataType.SignedLong8 or ExifDataType.Ifd8 => 8,
                _ => 1,
            };
            return bigEndian ? this.LittleEndianValue.Chunk(size).SelectMany(n => n.Reverse()).ToArray() : this.LittleEndianValue;
        }
    }

    /// <summary>
    /// Writes a TIFF or BigTIFF from the last part to the first, so that every offset is known when it is written.
    /// </summary>
    private sealed class FileWriter
    {
        private readonly MemoryStream stream = new();
        private readonly bool bigTiff;
        private readonly bool bigEndian;
        private readonly long start;

        public FileWriter(bool bigTiff, bool bigEndian, long start = 0)
        {
            this.bigTiff = bigTiff;
            this.bigEndian = bigEndian;
            this.start = start;
        }

        public ulong Position => (ulong)(this.start + this.stream.Position);

        private int WordSize => this.bigTiff ? 8 : 4;

        public void WriteStrip()
        {
            this.stream.Write(Encoding.ASCII.GetBytes(this.bigEndian ? "MM" : "II"));
            this.WriteNumber(this.bigTiff ? 43U : 42U, 2);
            if (this.bigTiff)
            {
                this.WriteNumber(8, 2);
            }

            this.stream.Position = StripOffset;
            this.stream.Write(Pixels);
        }

        /// <summary>
        /// Writes a page with the image and the entries. The page written last is the first of the file.
        /// </summary>
        public ulong WritePage(ulong next, params Entry[] entries)
            => this.WriteFirstDirectory(GetImageEntries(this.bigTiff).Where(e => entries.All(x => x.Tag != e.Tag)).Concat(entries).ToArray(), next);

        public ulong WriteFirstDirectory(Entry[] entries, ulong next)
        {
            ulong offset = this.WriteDirectory(entries, next);
            this.stream.Position = this.bigTiff ? 8 : 4;
            this.WriteNumber(offset, this.WordSize);
            this.stream.Position = this.stream.Length;
            return offset;
        }

        public ulong WriteDirectory(Entry[] entries, ulong next)
        {
            var values = new List<byte[]>();
            foreach (Entry entry in entries)
            {
                byte[] value = entry.GetValue(this.bigEndian);
                if (value.Length > this.WordSize)
                {
                    ulong valueOffset = this.Position;
                    this.stream.Write(value);
                    byte[] word = BitConverter.GetBytes(valueOffset).Take(this.WordSize).ToArray();
                    value = this.bigEndian ? word.Reverse().ToArray() : word;
                }

                values.Add(value.Concat(new byte[this.WordSize - value.Length]).ToArray());
            }

            ulong offset = this.Position;
            this.WriteNumber((ulong)entries.Length, this.bigTiff ? 8 : 2);
            for (int i = 0; i < entries.Length; i++)
            {
                this.WriteNumber((ulong)entries[i].Tag, 2);
                this.WriteNumber((ulong)entries[i].Type, 2);
                this.WriteNumber(entries[i].Count, this.WordSize);
                this.stream.Write(values[i]);
            }

            this.WriteNumber(next, this.WordSize);
            return offset;
        }

        public byte[] ToArray() => this.stream.ToArray();

        private void WriteNumber(ulong value, int size)
        {
            byte[] bytes = BitConverter.GetBytes(value).Take(size).ToArray();
            this.stream.Write(this.bigEndian ? bytes.Reverse().ToArray() : bytes);
        }
    }

    /// <summary>
    /// A file with data at its start and its end, and zeros between them.
    /// </summary>
    private sealed class SparseStream : Stream
    {
        private readonly byte[] first;
        private readonly long secondOffset;
        private readonly byte[] second;

        public SparseStream(byte[] first, long secondOffset, byte[] second)
        {
            this.first = first;
            this.secondOffset = secondOffset;
            this.second = second;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => this.secondOffset + this.second.Length;

        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            count = (int)Math.Min(count, Math.Max(0, this.Length - this.Position));
            for (int i = 0; i < count; i++, this.Position++)
            {
                buffer[offset + i] = this.Position < this.first.Length ? this.first[this.Position]
                    : this.Position >= this.secondOffset ? this.second[this.Position - this.secondOffset]
                    : (byte)0;
            }

            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => this.Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => this.Position + offset,
            _ => this.Length + offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
