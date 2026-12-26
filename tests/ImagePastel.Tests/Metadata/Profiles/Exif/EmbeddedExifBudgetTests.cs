// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Png;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.Exif;

/// <summary>
/// Embedded Exif (JPEG APP1, PNG eXIf, WebP EXIF) is read under a budget sized to the Exif block (#452).
/// </summary>
[Trait("Profile", "Exif")]
public class EmbeddedExifBudgetTests
{
    public enum Container
    {
        Jpeg,
        Png,
        Webp,
    }

    // A thousand directories that each start 12 bytes after the one before declare about 65 million entries
    // in a block of about 800 KB. Without a budget, reading the values took about a minute and allocated
    // about 25 GB.
    [Theory]
    [InlineData(Container.Jpeg)]
    [InlineData(Container.Png)]
    [InlineData(Container.Webp)]
    public async Task Identify_ThousandOverlappingDirectories_ReadsWithBoundedMemory(Container container)
    {
        byte[] file = Embed(container, OverlappingDirectoriesExif());

        long allocated = await HangGuard.WaitAsync(Task.Run(
            () =>
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                IImageInfo info = Image.Identify(file);
                Assert.NotEmpty(info.Metadata.ExifProfile.Values);
                return GC.GetAllocatedBytesForCurrentThread() - before;
            },
            TestContext.Current.CancellationToken));

        Assert.True(allocated < 64L << 20, $"Allocated {allocated} bytes.");
    }

    // The first directory holds 65,535 entries, 999 of them GPS pointers that are not values. It fits the
    // budget, so all its values are kept. The reading stops long before the 65 million entries in all.
    [Fact]
    public async Task Values_ThousandOverlappingDirectories_KeepsTheValuesReadBeforeTheBudgetRanOut()
    {
        var profile = new ExifProfile(OverlappingDirectoriesExif());

        int count = await HangGuard.WaitAsync(Task.Run(() => profile.Values.Count, TestContext.Current.CancellationToken));

        Assert.InRange(count, ushort.MaxValue - 999, 100_000);
    }

    [Fact]
    public void Values_SampleImages_MatchAnUnbudgetedRead()
    {
        int profiles = 0;
        foreach (string path in Directory.EnumerateFiles(TestEnvironment.InputImagesDirectoryFullPath, "*", SearchOption.AllDirectories))
        {
            byte[] exif = ExtractExif(path);
            if (exif is null)
            {
                continue;
            }

            var unbudgeted = new ExifReader(exif) { ValueBudget = null };
            List<IExifValue> expected = unbudgeted.ReadValues();
            var profile = new ExifProfile(exif);
            var budgeted = new ExifReader(exif);
            budgeted.ReadValues();

            Assert.True(Describe(expected).SequenceEqual(Describe(profile.Values)), path);
            Assert.Equal(unbudgeted.InvalidTags, profile.InvalidTags);
            Assert.Equal((unbudgeted.ThumbnailOffset, unbudgeted.ThumbnailLength), (budgeted.ThumbnailOffset, budgeted.ThumbnailLength));
            profiles++;
        }

        Assert.True(profiles >= 40, $"Found {profiles} embedded Exif profiles.");
    }

    // Entries that share one value are each charged its size. Twelve entries per value is more sharing than
    // 11 times the block length allows; the floor holds it.
    [Theory]
    [InlineData(1000, 12, 1)]
    [InlineData(64, 12, 3000)]
    public void Values_EntriesSharingValues_KeepsEveryValue(int valueSize, int sharers, int valueCount)
    {
        byte[] exif = SharedValuesExif(valueSize, sharers, valueCount);
        List<IExifValue> expected = new ExifReader(exif) { ValueBudget = null }.ReadValues();

        IReadOnlyList<IExifValue> values = new ExifProfile(exif).Values;

        Assert.Equal(sharers * valueCount, values.Count);
        Assert.True(Describe(expected).SequenceEqual(Describe(values)));
    }

    // IFD0 holds Make and Model outside their entries, then a GPS pointer to a thousand overlapping
    // directories. The budget runs out in those directories, after IFD0's values were charged.
    [Fact]
    public async Task Values_GoodFirstDirectoryThenOverlappingDirectories_KeepsMakeAndModel()
    {
        const uint ValuesOffset = 8 + 2 + (3 * 12) + 4;
        const uint DirectoriesOffset = ValuesOffset + 32;
        byte[] directories = OverlappingDirectories.Build(DirectoriesOffset, 1000, ushort.MaxValue);
        byte[] exif = new byte[DirectoriesOffset + directories.Length];
        "II*\0"u8.CopyTo(exif);
        BinaryPrimitives.WriteUInt32LittleEndian(exif.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(8), 3);
        WriteEntry(exif.AsSpan(10), 0x010F, 2, 16, ValuesOffset);
        WriteEntry(exif.AsSpan(22), 0x0110, 2, 16, ValuesOffset + 16);
        WriteEntry(exif.AsSpan(34), 0x8825, 4, 1, DirectoriesOffset);
        "Pastel Optics\0\0\0"u8.CopyTo(exif.AsSpan((int)ValuesOffset));
        "Model 452 Mark2\0"u8.CopyTo(exif.AsSpan((int)ValuesOffset + 16));
        directories.CopyTo(exif, DirectoriesOffset);
        var profile = new ExifProfile(exif);

        int count = await HangGuard.WaitAsync(Task.Run(() => profile.Values.Count, TestContext.Current.CancellationToken));

        Assert.InRange(count, ushort.MaxValue - 999, 100_000);
        Assert.Equal("Pastel Optics", profile.GetValue(ExifTag.Make).Value);
        Assert.Equal("Model 452 Mark2", profile.GetValue(ExifTag.Model).Value);
    }

    /// <summary>
    /// A little-endian Exif block whose only directory has <paramref name="sharers"/> BYTE entries pointing at
    /// each of <paramref name="valueCount"/> values of <paramref name="valueSize"/> bytes, stored after it.
    /// </summary>
    private static byte[] SharedValuesExif(int valueSize, int sharers, int valueCount)
    {
        int entryCount = sharers * valueCount;
        int valuesOffset = 8 + 2 + (entryCount * 12) + 4;
        byte[] exif = new byte[valuesOffset + (valueSize * valueCount)];
        "II*\0"u8.CopyTo(exif);
        BinaryPrimitives.WriteUInt32LittleEndian(exif.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(8), (ushort)entryCount);
        for (int i = 0; i < entryCount; i++)
        {
            int value = i / sharers;
            WriteEntry(exif.AsSpan(10 + (i * 12)), 0xC000, 1, (uint)valueSize, (uint)(valuesOffset + (value * valueSize)));
            exif[valuesOffset + (value * valueSize)] = (byte)value;
        }

        return exif;
    }

    private static void WriteEntry(Span<byte> entry, ushort tag, ushort type, uint count, uint valueOffset)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(entry, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.Slice(2), type);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(4), count);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.Slice(8), valueOffset);
    }

    private static IEnumerable<string> Describe(IEnumerable<IExifValue> values)
        => values.Select(v => $"{v.Tag} {v.DataType} {Format(v.GetValue())}");

    private static string Format(object value)
        => value is Array array ? string.Join(",", array.Cast<object>()) : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// A little-endian Exif block whose first directory, at offset 8, leads to a thousand overlapping ones.
    /// </summary>
    private static byte[] OverlappingDirectoriesExif()
    {
        byte[] directories = OverlappingDirectories.Build(8, 1000, ushort.MaxValue);
        byte[] exif = new byte[8 + directories.Length];
        "II*\0"u8.CopyTo(exif);
        BinaryPrimitives.WriteUInt32LittleEndian(exif.AsSpan(4), 8);
        directories.CopyTo(exif, 8);
        return exif;
    }

    private static byte[] Embed(Container container, byte[] exif)
    {
        using var image = new Image<Rgba32>(1, 1);
        using var stream = new MemoryStream();
        switch (container)
        {
            case Container.Jpeg:
                image.SaveAsJpeg(stream);
                return EmbedInJpeg(stream.ToArray(), exif);
            case Container.Png:
                image.SaveAsPng(stream);
                return EmbedInPng(stream.ToArray(), exif);
            default:
                image.SaveAsWebp(stream, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });
                return EmbedInWebp(stream.ToArray(), exif);
        }
    }

    // Splits the block over as many APP1 segments as it needs, each with the Exif marker, after SOI.
    private static byte[] EmbedInJpeg(byte[] jpeg, byte[] exif)
    {
        const int MaxPart = ushort.MaxValue - 2 - 6;
        using var stream = new MemoryStream();
        stream.Write(jpeg, 0, 2);
        for (int start = 0; start < exif.Length; start += MaxPart)
        {
            int length = Math.Min(MaxPart, exif.Length - start);
            stream.Write([0xFF, 0xE1, (byte)((length + 8) >> 8), (byte)(length + 8)]);
            stream.Write("Exif\0\0"u8);
            stream.Write(exif, start, length);
        }

        stream.Write(jpeg, 2, jpeg.Length - 2);
        return stream.ToArray();
    }

    // Puts an eXIf chunk before IEND, the last 12 bytes.
    private static byte[] EmbedInPng(byte[] png, byte[] exif)
        => [.. png.AsSpan(0, png.Length - 12), .. PngTestFileBuilder.Chunk("eXIf", exif), .. png.AsSpan(png.Length - 12)];

    // Rebuilds a simple lossless file as an extended one: VP8X with the Exif flag, the VP8L chunk, then EXIF.
    private static byte[] EmbedInWebp(byte[] webp, byte[] exif)
    {
        byte[] vp8x = new byte[10];
        vp8x[0] = 0x08;
        byte[] vp8l = webp.AsSpan(12).ToArray();

        using var stream = new MemoryStream();
        stream.Write("RIFF\0\0\0\0WEBP"u8);
        WriteChunk(stream, "VP8X", vp8x);
        stream.Write(vp8l);
        WriteChunk(stream, "EXIF", exif);
        byte[] data = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)(data.Length - 8));
        return data;
    }

    private static void WriteChunk(Stream stream, string id, byte[] payload)
    {
        stream.Write(Encoding.ASCII.GetBytes(id));
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)payload.Length);
        stream.Write(size);
        stream.Write(payload);
        if ((payload.Length & 1) == 1)
        {
            stream.WriteByte(0);
        }
    }

    /// <summary>
    /// Returns the Exif block a JPEG, PNG or WebP decoder passes to <see cref="ExifProfile"/>, or null.
    /// </summary>
    private static byte[] ExtractExif(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => ExtractJpegExif(data),
            ".png" => FindPngChunk(data, "eXIf"),
            ".webp" => FindWebpChunk(data, "EXIF"),
            _ => null,
        };
    }

    // Joins the APP1 Exif segments before the first scan, as the decoder does.
    private static byte[] ExtractJpegExif(byte[] data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
        {
            return null;
        }

        List<byte> exif = null;
        int position = 2;
        while (position + 4 <= data.Length && data[position] == 0xFF)
        {
            byte marker = data[position + 1];
            if (marker is 0xDA or 0xD9)
            {
                break;
            }

            if (marker is 0xFF)
            {
                position++;
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position + 2));
            if (length < 2 || position + 2 + length > data.Length)
            {
                break;
            }

            ReadOnlySpan<byte> segment = data.AsSpan(position + 4, length - 2);
            if (marker == 0xE1 && segment.StartsWith("Exif\0\0"u8))
            {
                (exif ??= new List<byte>()).AddRange(segment.Slice(6).ToArray());
            }

            position += 2 + length;
        }

        return exif?.ToArray();
    }

    private static byte[] FindPngChunk(byte[] data, string type)
    {
        int position = 8;
        while (position + 12 <= data.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(position));
            if (length < 0 || position + 12L + length > data.Length)
            {
                return null;
            }

            if (Encoding.ASCII.GetString(data, position + 4, 4) == type)
            {
                return data.AsSpan(position + 8, length).ToArray();
            }

            position += 12 + length;
        }

        return null;
    }

    private static byte[] FindWebpChunk(byte[] data, string id)
    {
        int position = 12;
        while (position + 8 <= data.Length)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position + 4));
            if (position + 8L + size > data.Length)
            {
                return null;
            }

            if (Encoding.ASCII.GetString(data, position, 4) == id)
            {
                return data.AsSpan(position + 8, (int)size).ToArray();
            }

            position += 8 + (int)size + (int)(size & 1);
        }

        return null;
    }
}
