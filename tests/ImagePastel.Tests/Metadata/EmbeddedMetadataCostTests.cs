// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Tests.Formats.Png;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata;

/// <summary>
/// Metadata that a file splits over many chunks or segments, or compresses, is read in time and memory
/// bounded by the file (#455).
/// </summary>
/// <remarks>
/// The tests count allocated bytes or tag reads. They set no time limit, as a busy CI runner can pass any
/// (#465).
/// </remarks>
public class EmbeddedMetadataCostTests
{
    private const ushort Short = 3;

    private const ushort Ascii = 2;

    private const ushort Orientation = 0x0112;

    private const ushort ResolutionUnit = 0x0128;

    private const ushort Make = 0x010F;

    private const ushort Model = 0x0110;

    private const ushort UnknownTag = 0xC000;

    public enum Profile
    {
        Exif,
        Xmp,
        Icc,
    }

    public enum MergeShape
    {
        TinyExifChunks,
        TinyRawProfileTextChunks,
        TinyExifChunksOfDistinctTags,
    }

    // Each value merged used to be looked up by a scan of the profile, so six chunks of 1,000 values merged
    // into a profile of 1,000 read a tag at least 6 million times. An index reads each tag a fixed number of
    // times. The test counts the reads, as the scan allocates nothing that tells the two apart.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MergeOrSetExifProfile_LargeProfiles_ReadsEachTagAFixedNumberOfTimes(bool replaceExistingKeys)
    {
        const int ValuesPerProfile = 1_000;
        const int Merges = 6;
        var reads = new TagReadCounter();
        var metadata = new ImageMetadata();
        var decoder = new PngDecoderCore(Configuration.Default, new PngDecoder());

        decoder.MergeOrSetExifProfile(metadata, CountedProfile(ExifTag.Orientation, 1, ValuesPerProfile, reads), replaceExistingKeys);
        for (int i = 0; i < Merges; i++)
        {
            decoder.MergeOrSetExifProfile(metadata, CountedProfile(ExifTag.ResolutionUnit, 2, ValuesPerProfile, reads), replaceExistingKeys);
        }

        Assert.Equal(ValuesPerProfile + 1, metadata.ExifProfile.Values.Count);
        Assert.InRange(reads.Count, 1, 4 * ValuesPerProfile * (Merges + 1));
    }

    // Each repeated Orientation used to be removed by a scan of the profile from its start.
    [Fact]
    public void AutoOrient_RepeatedOrientation_ReadsEachTagAFixedNumberOfTimes()
    {
        const int ValuesPerTag = 1_000;
        var reads = new TagReadCounter();
        List<IExifValue> values =
        [
            .. CountedProfile(ExifTag.ResolutionUnit, 2, ValuesPerTag, reads).Values,
            new ExifShort(ExifTag.Orientation) { Value = 6 },
            .. CountedProfile(ExifTag.Orientation, 6, ValuesPerTag, reads).Values
        ];
        using var image = new Image<L8>(2, 1);
        image.Metadata.ExifProfile = new ExifProfile(values, []);

        image.Mutate(x => x.AutoOrient());

        Assert.Equal(new Size(1, 2), image.Size());
        Assert.Single(image.Metadata.ExifProfile.Values, value => value.Tag == ExifTag.Orientation);
        Assert.InRange(reads.Count, 1, 40 * ValuesPerTag);
    }

    // Each removal used to go through the profile from its start.
    [Fact]
    public void RemoveValue_ManyRepeatedTags_ReadsEachTagAFixedNumberOfTimes()
    {
        const int Tags = 1_000;
        var reads = new TagReadCounter();
        ExifTag[] tags = Enumerable.Range(0xE000, Tags).Select(tag => (ExifTag)new UnkownExifTag((ExifTagValue)tag)).ToArray();
        List<IExifValue> values = tags.Concat(tags).Append(ExifTag.ResolutionUnit)
            .Select(tag => (IExifValue)new CountedValue(tag, (ushort)1, reads))
            .ToList();
        var profile = new ExifProfile(values, []);

        foreach (ExifTag tag in tags.Reverse())
        {
            Assert.True(profile.RemoveValue(tag));
        }

        Assert.Equal(ExifTag.ResolutionUnit, Assert.Single(profile.Values).Tag);
        Assert.InRange(reads.Count, 1, 10 * Tags);
    }

    // A read between removals used to go through all the values and copy them.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RemoveValue_ReadsBetweenRemovals_DoNotReadTagsAgainOrAllocate(int copies)
    {
        const int Tags = 1_000;
        var reads = new TagReadCounter();
        ExifTag[] tags = Enumerable.Range(0xE000, Tags).Select(tag => (ExifTag)new UnkownExifTag((ExifTagValue)tag)).ToArray();
        List<IExifValue> values = Enumerable.Repeat(tags, copies).SelectMany(tag => tag)
            .Select(tag => (IExifValue)new CountedValue(tag, (ushort)1, reads))
            .ToList();
        var profile = new ExifProfile(values, []);
        int removed = 0;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Tags; i++)
        {
            if (i % 3 != 0 && profile.RemoveValue(tags[i]))
            {
                removed++;
            }

            _ = profile.Values[0];
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal((Tags - removed) * copies, profile.Values.Count);
        Assert.InRange(reads.Count, 0, 10 * Tags);
        Assert.InRange(allocated, 0, 64 << 10);
    }

    // Many tiny chunks merged into a large profile. Indexing the profile for each chunk, as the first fix
    // did, allocated 1.2 MB per chunk: 10,000 chunks allocated 11.7 GB. An unknown tag in a later chunk
    // threw NotSupportedException.
    [Theory]
    [InlineData(MergeShape.TinyExifChunks, 40_001)]
    [InlineData(MergeShape.TinyRawProfileTextChunks, 40_001)]
    [InlineData(MergeShape.TinyExifChunksOfDistinctTags, 50_000)]
    public void Identify_TinyChunksMergedIntoALargeProfile_AllocateLinearly(MergeShape shape, int values)
    {
        IEnumerable<byte[]> tinyChunks = shape switch
        {
            MergeShape.TinyExifChunks => Enumerable.Repeat(Chunk("eXIf", ExifBlock((ResolutionUnit, Short, 2))), 10_000),
            MergeShape.TinyRawProfileTextChunks => Enumerable.Repeat(Chunk("tEXt", RawProfileText(ExifBlock((Model, Ascii, 'B')))), 10_000),
            _ => Enumerable.Range(0, 10_000).Select(i => Chunk("eXIf", ExifBlock(((ushort)(0xA500 + i), 1, 7)))),
        };
        byte[] file = Png([Chunk("eXIf", ExifBlock(Enumerable.Repeat((Orientation, Short, 1u), 40_000).ToArray())), .. tinyChunks]);

        (IImageInfo info, long allocated) = IdentifyMeasured(file);

        Assert.Equal(values, info.Metadata.ExifProfile.Values.Count);
        Assert.True(allocated < 256L << 20, $"Allocated {allocated} bytes.");
    }

    // A later eXIf chunk replaces the first value of each tag the profile holds, and appends the others in
    // its order. A tag with no known type is kept as the reader made it, as it is in a single chunk.
    [Fact]
    public void Identify_SecondExifChunk_ReplacesFirstValuesAndAppendsNewTags()
    {
        byte[] file = Png(
            Chunk("eXIf", ExifBlock((Orientation, Short, 1), (Make, Ascii, 'A'), (Orientation, Short, 8))),
            Chunk("eXIf", ExifBlock((Orientation, Short, 6), (Model, Ascii, 'B'), (Orientation, Short, 3), (UnknownTag, 1, 7))));

        IImageInfo info = Image.Identify(file);

        Assert.Equal(
            ["Orientation Short 3", "Make Ascii A", "Orientation Short 8", "Model Ascii B", "49152 Byte 7"],
            Describe(info.Metadata.ExifProfile.Values));
        Assert.Equal(
            Describe(new ExifProfile(ExifBlock((UnknownTag, 1, 7))).Values),
            Describe(info.Metadata.ExifProfile.Values.Skip(4)));
    }

    // Each repeated tag that is left out used to be removed by a scan of the profile from its start.
    [Fact]
    public void EncoderProfiles_RepeatedSourceCopies_ReadEachTagAFixedNumberOfTimes()
    {
        const int ValuesPerTag = 1_000;
        var reads = new TagReadCounter();
        List<IExifValue> values =
        [
            .. CountedProfile(ExifTag.ResolutionUnit, 2, ValuesPerTag, reads).Values,
            .. Enumerable.Range(0, ValuesPerTag).Select(_ => new CountedValue(ExifTag.ImageSourceData, new byte[1], reads))
        ];
        using var image = new Image<L8>(1, 1);
        image.Metadata.ExifProfile = new ExifProfile(values, []);

        ExifProfile profile = EncoderProfiles.GetExif(image);

        Assert.DoesNotContain(profile.Values, value => value.Tag == ExifTag.ImageSourceData);
        Assert.InRange(reads.Count, 1, 40 * ValuesPerTag);
    }

    // Each tag used to be looked up by a scan of the entries collected before it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveAsTiff_ManyDifferentTags_ReadsEachTagAFixedNumberOfTimes(bool onFrame)
    {
        const int Tags = 1_000;
        var reads = new TagReadCounter();
        List<IExifValue> values = Enumerable.Range(0xE000, Tags)
            .Select(tag => (IExifValue)new CountedValue(new UnkownExifTag((ExifTagValue)tag), (ushort)1, reads))
            .ToList();
        using var image = new Image<L8>(1, 1);
        SetExif(image, new ExifProfile(values, []), onFrame);

        using Image saved = SaveAsTiffAndLoad(image);

        Assert.Equal(Tags, saved.Frames.RootFrame.Metadata.ExifProfile.Values.Count(value => (ushort)value.Tag >= 0xE000));
        Assert.InRange(reads.Count, 1, 100 * Tags);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveAsTiff_RepeatedTag_WritesTheFirstValue(bool onFrame)
    {
        using var image = new Image<L8>(1, 1);
        SetExif(image, new ExifProfile(ExifBlock((Make, Ascii, 'A'), (UnknownTag, Short, 1), (Make, Ascii, 'B'), (UnknownTag, Short, 2))), onFrame);

        using Image saved = SaveAsTiffAndLoad(image);

        Assert.Equal(
            ["Make Ascii A", "49152 Short 1"],
            Describe(saved.Frames.RootFrame.Metadata.ExifProfile.Values.Where(value => (ushort)value.Tag is Make or UnknownTag)));
    }

    // A "Raw profile type exif" text chunk adds the tags the profile lacks, and keeps the values it holds.
    [Fact]
    public void Identify_RawProfileTextAfterExifChunk_KeepsExistingValues()
    {
        byte[] exif = ExifBlock((Orientation, Short, 6), (Model, Ascii, 'B'), (UnknownTag, 1, 7));
        byte[] text = [.. "Raw profile type exif\0\0"u8, .. Zlib(RawProfileText(exif).AsSpan(22).ToArray())];
        byte[] file = Png(Chunk("eXIf", ExifBlock((Orientation, Short, 1))), Chunk("zTXt", text));

        IImageInfo info = Image.Identify(file);

        Assert.Equal(["Orientation Short 1", "Model Ascii B", "49152 Byte 7"], Describe(info.Metadata.ExifProfile.Values));
    }

    // 60,000 segments of 10 bytes. Appending each to an array of the ones before it allocated about 17 GB.
    [Theory]
    [InlineData(Profile.Exif)]
    [InlineData(Profile.Xmp)]
    [InlineData(Profile.Icc)]
    public void Identify_60000TinyJpegSegments_JoinsThemInLinearTime(Profile profile)
    {
        const int Segments = 60_000;
        const int SegmentLength = 10;
        byte[] data = new byte[Segments * SegmentLength];
        ExifBlock((Make, Ascii, 'A')).CopyTo(data, 0);
        (byte marker, byte[] identifier) = profile switch
        {
            Profile.Exif => ((byte)0xE1, "Exif\0\0"u8.ToArray()),
            Profile.Xmp => ((byte)0xE1, "http://ns.adobe.com/xap/1.0/\0"u8.ToArray()),
            _ => ((byte)0xE2, "ICC_PROFILE\0\u0001\u0001"u8.ToArray()),
        };

        byte[] file = Jpeg(Enumerable.Range(0, Segments).Select(i => (marker, (byte[])[.. identifier, .. data.AsSpan(i * SegmentLength, SegmentLength)])));

        (IImageInfo info, long allocated) = IdentifyMeasured(file);

        Assert.True(allocated < 64L << 20, $"Allocated {allocated} bytes.");
        switch (profile)
        {
            case Profile.Exif:
                Assert.Equal("A", info.Metadata.ExifProfile.GetValue(ExifTag.Make).Value);
                break;
            case Profile.Xmp:
                Assert.Equal(data, info.Metadata.XmpProfile.ToByteArray());
                break;
        }
    }

    // 80 MiB of text in a chunk of 80 KB. Without a cap the decoder held it as bytes and as a string.
    [Theory]
    [InlineData("zTXt", "Comment\0\0")]
    [InlineData("zTXt", "Raw profile type exif\0\0")]
    [InlineData("iTXt", "Comment\0\u0001\0\0\0")]
    [InlineData("zTXt", "XML:com.adobe.xmp\0\0")]
    [InlineData("zTXt", "Raw profile type xmp\0\0")]
    [InlineData("iTXt", "Raw profile type xmp\0\u0001\0\0\0")]
    [InlineData("zTXt", "Raw profile type 8bim\0\0")]
    [InlineData("zTXt", "Raw profile type icc\0\0")]
    [InlineData("iTXt", "XML:com.adobe.xmp\0\u0001\0\0\0")]
    public void Identify_TextChunkThatInflatesOverTheCap_IsDropped(string type, string header)
    {
        byte[] file = Png(Chunk(type, [.. Encoding.Latin1.GetBytes(header), .. Zlib(new byte[80 << 20])]));

        (IImageInfo info, long allocated) = IdentifyMeasured(file);

        // First, as describing 80 MiB of text in a failure message runs the test host out of memory.
        Assert.True(allocated < 192L << 20, $"Allocated {allocated} bytes.");
        Assert.Empty(info.Metadata.GetPngMetadata().TextData);
        Assert.Null(info.Metadata.ExifProfile);
        Assert.Null(info.Metadata.XmpProfile);
    }

    // The zTXt and iCCP chunks of a file share one budget: twenty chunks of 40 MiB used to inflate 800 MiB.
    [Theory]
    [InlineData("zTXt")]
    [InlineData("iCCP")]
    public void Identify_ManyChunksUnderTheCap_InflateWithinOneBudget(string type)
    {
        byte[] profile = new byte[40 << 20];
        BinaryPrimitives.WriteInt32BigEndian(profile, profile.Length);
        byte[] chunk = Chunk(type, [.. "Name\0\0"u8, .. Zlib(profile)]);
        byte[] file = type == "iCCP"
            ? PngTestFileBuilder.InsertAfterHeader(Png(), Enumerable.Repeat(chunk, 20).ToArray())
            : Png(Enumerable.Repeat(chunk, 20).ToArray());

        (IImageInfo info, long allocated) = IdentifyMeasured(file);

        Assert.True(info.Metadata.GetPngMetadata().TextData.Count <= 1);
        Assert.True(allocated < 512L << 20, $"Allocated {allocated} bytes.");
    }

    // An iCCP chunk whose declared size cannot be valid is rejected after its first bytes, so it does not
    // spend the budget a later text chunk needs.
    [Fact]
    public void Identify_InvalidIccpThenTextChunk_KeepsTheText()
    {
        byte[] profile = new byte[49 << 20];
        BinaryPrimitives.WriteInt32BigEndian(profile, 16);
        byte[] text = new byte[20 << 20];
        text.AsSpan().Fill((byte)'a');
        byte[] file = PngTestFileBuilder.InsertAfterHeader(
            Png(Chunk("zTXt", [.. "Comment\0\0"u8, .. Zlib(text)])),
            Chunk("iCCP", [.. "Name\0\0"u8, .. Zlib(profile)]));

        (IImageInfo info, _) = IdentifyMeasured(file);

        Assert.Equal(text.Length, Assert.Single(info.Metadata.GetPngMetadata().TextData).Value.Length);
    }

    // The budget is 64 MiB. The text after 40 MiB of XMP fits only if it is at most 24 MiB.
    [Theory]
    [InlineData(20 << 20, true)]
    [InlineData(25 << 20, false)]
    public void Identify_CompressedXmpThenTextChunk_CountsTheXmpOnce(int textLength, bool textFits)
    {
        byte[] xmp = new byte[40 << 20];
        byte[] file = Png(
            Chunk("iTXt", [.. "XML:com.adobe.xmp\0\u0001\0\0\0"u8, .. Zlib(xmp)]),
            Chunk("zTXt", [.. "Comment\0\0"u8, .. Zlib(new byte[textLength])]));

        (IImageInfo info, _) = IdentifyMeasured(file);

        Assert.Equal(xmp.Length, info.Metadata.XmpProfile?.ToByteArray().Length);
        Assert.Equal(textFits ? 1 : 0, info.Metadata.GetPngMetadata().TextData.Count);
    }

    // The packet is half as long as its hexadecimal text. The stated length allocates nothing.
    [Fact]
    public void Identify_RawXmpText_AllocatesInProportionToTheChunk()
    {
        const int PacketLength = 8 << 20;
        byte[] hex = new byte[PacketLength * 2];
        hex.AsSpan().Fill((byte)'4');
        byte[] file = Png(Chunk("tEXt", [.. "Raw profile type xmp\0\nxmp\n2147483647\n"u8, .. hex]));

        (IImageInfo info, long allocated) = IdentifyMeasured(file);

        Assert.Equal(PacketLength, info.Metadata.XmpProfile?.ToByteArray().Length);
        Assert.True(allocated < 64L << 20, $"Allocated {allocated} bytes.");
    }

    // An image has one profile of each kind. The data of the others in the file is read once and not kept.
    [Theory]
    [InlineData("iptc", 0x0404)]
    [InlineData("8bim", 0x0424)]
    [InlineData("8bim", 0x040F)]
    [InlineData("8bim", 0x0400)]
    public void Identify_ManyRawImageResources_AllocateLinearly(string type, int id)
    {
        byte[] resource = [.. "8BIM"u8, (byte)(id >> 8), (byte)id, 0, 0, 0, 0, 0, 2, 0x1C, 2];
        string hex = string.Concat(Enumerable.Repeat(Convert.ToHexString(resource), 1_000));
        byte[] chunk = Chunk("tEXt", Encoding.ASCII.GetBytes($"Raw profile type {type}\0\n{type}\n14000\n{hex}\n"));

        (IImageInfo info, long allocated) = IdentifyMeasured(Png(Enumerable.Repeat(chunk, 500).ToArray()));

        Assert.True(allocated < 256L << 20, $"Allocated {allocated} bytes.");
        Assert.Empty(info.Metadata.GetPngMetadata().TextData);
    }

    private static (IImageInfo Info, long Allocated) IdentifyMeasured(byte[] file)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        IImageInfo info = Image.Identify(file);
        return (info, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static void SetExif(Image image, ExifProfile profile, bool onFrame)
    {
        if (onFrame)
        {
            image.Frames.RootFrame.Metadata.ExifProfile = profile;
        }
        else
        {
            image.Metadata.ExifProfile = profile;
        }
    }

    private static Image SaveAsTiffAndLoad(Image image)
    {
        using var stream = new MemoryStream();
        image.SaveAsTiff(stream);
        stream.Position = 0;
        return Image.Load(stream);
    }

    private static ExifProfile CountedProfile(ExifTag<ushort> tag, ushort value, int count, TagReadCounter reads)
        => new(Enumerable.Range(0, count).Select(_ => (IExifValue)new CountedValue(tag, value, reads)).ToList(), []);

    // A tEXt "Raw profile type exif" chunk: the keyword, then the block in hex after its length.
    private static byte[] RawProfileText(byte[] exif)
    {
        string hex = Convert.ToHexString([.. "Exif\0\0"u8, .. exif]);
        return Encoding.ASCII.GetBytes($"Raw profile type exif\0\nexif\n{exif.Length + 6}\n{hex}\n");
    }

    private static string[] Describe(IEnumerable<IExifValue> values)
        => values.Select(v => $"{v.Tag} {v.DataType} {(v.GetValue() is Array a ? string.Join(",", a.Cast<object>()) : v.GetValue())}").ToArray();

    /// <summary>
    /// A little-endian Exif block of one directory whose entries each hold one value inside the entry. An
    /// ASCII value is the character and its terminator.
    /// </summary>
    private static byte[] ExifBlock(params (ushort Tag, ushort Type, uint Value)[] entries)
    {
        byte[] exif = new byte[8 + 2 + (entries.Length * 12) + 4];
        "II*\0"u8.CopyTo(exif);
        BinaryPrimitives.WriteUInt32LittleEndian(exif.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(8), (ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            Span<byte> entry = exif.AsSpan(10 + (i * 12));
            BinaryPrimitives.WriteUInt16LittleEndian(entry, entries[i].Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), entries[i].Type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), entries[i].Type == Ascii ? 2u : 1u);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(8), entries[i].Value);
        }

        return exif;
    }

    private static byte[] Chunk(string type, byte[] data) => PngTestFileBuilder.Chunk(type, data);

    // A 1 x 1 PNG with the chunks before IEND.
    private static byte[] Png(params byte[][] chunks)
    {
        using var image = new Image<Rgba32>(1, 1);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        byte[] png = stream.ToArray();
        return [.. png.AsSpan(0, png.Length - 12), .. chunks.SelectMany(c => c), .. png.AsSpan(png.Length - 12)];
    }

    // A 1 x 1 JPEG with the segments after SOI.
    private static byte[] Jpeg(IEnumerable<(byte Marker, byte[] Data)> segments)
    {
        using var image = new Image<Rgba32>(1, 1);
        using var encoded = new MemoryStream();
        image.SaveAsJpeg(encoded);
        byte[] jpeg = encoded.ToArray();

        using var stream = new MemoryStream();
        stream.Write(jpeg, 0, 2);
        foreach ((byte marker, byte[] data) in segments)
        {
            int length = data.Length + 2;
            stream.Write([0xFF, marker, (byte)(length >> 8), (byte)length]);
            stream.Write(data);
        }

        stream.Write(jpeg, 2, jpeg.Length - 2);
        return stream.ToArray();
    }

    private static byte[] Zlib(byte[] data)
    {
        using var stream = new MemoryStream();
        using (var zlib = new ZLibStream(stream, CompressionLevel.Fastest))
        {
            zlib.Write(data);
        }

        return stream.ToArray();
    }

    private sealed class TagReadCounter
    {
        public long Count { get; set; }
    }

    /// <summary>
    /// An Exif value that counts the reads of its tag.
    /// </summary>
    private sealed class CountedValue(ExifTag tag, object value, TagReadCounter reads) : IExifValue
    {
        private object value = value;

        public ExifDataType DataType => ExifDataType.Short;

        public bool IsArray => false;

        public ExifTag Tag
        {
            get
            {
                reads.Count++;
                return tag;
            }
        }

        public object GetValue() => this.value;

        public bool TrySetValue(object value)
        {
            this.value = value;
            return true;
        }

        public IExifValue DeepClone() => new CountedValue(tag, this.value, reads);
    }
}
