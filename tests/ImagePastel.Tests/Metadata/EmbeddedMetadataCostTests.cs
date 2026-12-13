// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Png;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata;

/// <summary>
/// Metadata that a file splits over many chunks or segments, or compresses, is read in time and memory
/// bounded by the file (#455).
/// </summary>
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

    // Each value merged used to be looked up by a scan of the profile. Six chunks of 60,000 entries merged
    // into one of 65,000 make 23 billion steps of that scan, about 90 s; the merge itself takes well
    // under a second. Only time tells the two apart, so the timeout is far above the merge and far below
    // the scan.
    [Fact(Timeout = 30_000)]
    public async Task Identify_LargeExifChunksMergedIntoALargeProfile_MergeInLinearTime()
    {
        byte[] file = Png(
            [Chunk("eXIf", ExifBlock(Enumerable.Repeat((Orientation, Short, 1u), 65_000).ToArray())),
            .. Enumerable.Repeat(Chunk("eXIf", ExifBlock(Enumerable.Repeat((ResolutionUnit, Short, 2u), 60_000).ToArray())), 6)]);

        (IImageInfo info, _) = await IdentifyMeasured(file, TestContext.Current.CancellationToken);

        Assert.Equal(65_001, info.Metadata.ExifProfile.Values.Count);
    }

    // Many tiny chunks merged into a large profile. Indexing the profile for each chunk, as the first fix
    // did, allocated 1.2 MB per chunk: 10,000 chunks allocated 11.7 GB. An unknown tag in a later chunk
    // threw NotSupportedException.
    [Theory(Timeout = 30_000)]
    [InlineData(MergeShape.TinyExifChunks, 40_001)]
    [InlineData(MergeShape.TinyRawProfileTextChunks, 40_001)]
    [InlineData(MergeShape.TinyExifChunksOfDistinctTags, 50_000)]
    public async Task Identify_TinyChunksMergedIntoALargeProfile_AllocateLinearly(MergeShape shape, int values)
    {
        IEnumerable<byte[]> tinyChunks = shape switch
        {
            MergeShape.TinyExifChunks => Enumerable.Repeat(Chunk("eXIf", ExifBlock((ResolutionUnit, Short, 2))), 10_000),
            MergeShape.TinyRawProfileTextChunks => Enumerable.Repeat(Chunk("tEXt", RawProfileText(ExifBlock((Model, Ascii, 'B')))), 10_000),
            _ => Enumerable.Range(0, 10_000).Select(i => Chunk("eXIf", ExifBlock(((ushort)(0xA500 + i), 1, 7)))),
        };
        byte[] file = Png([Chunk("eXIf", ExifBlock(Enumerable.Repeat((Orientation, Short, 1u), 40_000).ToArray())), .. tinyChunks]);

        (IImageInfo info, long allocated) = await IdentifyMeasured(file, TestContext.Current.CancellationToken);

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
    [Theory(Timeout = 30_000)]
    [InlineData(Profile.Exif)]
    [InlineData(Profile.Xmp)]
    [InlineData(Profile.Icc)]
    public async Task Identify_60000TinyJpegSegments_JoinsThemInLinearTime(Profile profile)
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

        (IImageInfo info, long allocated) = await IdentifyMeasured(file, TestContext.Current.CancellationToken);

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
    [Theory(Timeout = 30_000)]
    [InlineData("zTXt", "Comment\0\0")]
    [InlineData("zTXt", "Raw profile type exif\0\0")]
    [InlineData("iTXt", "Comment\0\u0001\0\0\0")]
    public async Task Identify_TextChunkThatInflatesOverTheCap_IsDropped(string type, string header)
    {
        byte[] file = Png(Chunk(type, [.. Encoding.Latin1.GetBytes(header), .. Zlib(new byte[80 << 20])]));

        (IImageInfo info, long allocated) = await IdentifyMeasured(file, TestContext.Current.CancellationToken);

        Assert.Empty(info.Metadata.GetPngMetadata().TextData);
        Assert.Null(info.Metadata.ExifProfile);
        Assert.True(allocated < 192L << 20, $"Allocated {allocated} bytes.");
    }

    // The zTXt and iCCP chunks of a file share one budget: twenty chunks of 40 MiB used to inflate 800 MiB.
    [Theory(Timeout = 30_000)]
    [InlineData("zTXt")]
    [InlineData("iCCP")]
    public async Task Identify_ManyChunksUnderTheCap_InflateWithinOneBudget(string type)
    {
        byte[] profile = new byte[40 << 20];
        BinaryPrimitives.WriteInt32BigEndian(profile, profile.Length);
        byte[] chunk = Chunk(type, [.. "Name\0\0"u8, .. Zlib(profile)]);
        byte[] file = type == "iCCP"
            ? PngTestFileBuilder.InsertAfterHeader(Png(), Enumerable.Repeat(chunk, 20).ToArray())
            : Png(Enumerable.Repeat(chunk, 20).ToArray());

        (IImageInfo info, long allocated) = await IdentifyMeasured(file, TestContext.Current.CancellationToken);

        Assert.True(info.Metadata.GetPngMetadata().TextData.Count <= 1);
        Assert.True(allocated < 512L << 20, $"Allocated {allocated} bytes.");
    }

    // An iCCP chunk whose declared size cannot be valid is rejected after its first bytes, so it does not
    // spend the budget a later text chunk needs.
    [Fact(Timeout = 30_000)]
    public async Task Identify_InvalidIccpThenTextChunk_KeepsTheText()
    {
        byte[] profile = new byte[49 << 20];
        BinaryPrimitives.WriteInt32BigEndian(profile, 16);
        byte[] text = new byte[20 << 20];
        text.AsSpan().Fill((byte)'a');
        byte[] file = PngTestFileBuilder.InsertAfterHeader(
            Png(Chunk("zTXt", [.. "Comment\0\0"u8, .. Zlib(text)])),
            Chunk("iCCP", [.. "Name\0\0"u8, .. Zlib(profile)]));

        (IImageInfo info, _) = await IdentifyMeasured(file, TestContext.Current.CancellationToken);

        Assert.Equal(text.Length, Assert.Single(info.Metadata.GetPngMetadata().TextData).Value.Length);
    }

    private static async Task<(IImageInfo Info, long Allocated)> IdentifyMeasured(byte[] file, CancellationToken cancellationToken)
        => await Task.Run(
            () =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                IImageInfo info = Image.Identify(file);
                return (info, GC.GetAllocatedBytesForCurrentThread() - before);
            },
            cancellationToken);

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
}
