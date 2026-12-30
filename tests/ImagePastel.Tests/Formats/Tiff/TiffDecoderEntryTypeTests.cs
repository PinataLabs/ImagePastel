// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Loads hand-built files whose entries have unusual field types (#641). An entry that decides the pixels is read, or
/// the file throws.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderEntryTypeTests
{
    private const ushort UndefinedType = 99;

    private const ulong SignedMinusOne = ulong.MaxValue;

    private static readonly byte[] Pixels = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();

    /// <summary>
    /// Gets the entries of the gray image that <see cref="Build"/> writes, each with the value it needs.
    /// </summary>
    private static readonly Dictionary<ExifTagValue, ulong> GrayLayout = new()
    {
        [ExifTagValue.ImageWidth] = 16,
        [ExifTagValue.ImageLength] = 16,
        [ExifTagValue.BitsPerSample] = 8,
        [ExifTagValue.Compression] = (ulong)TiffCompression.None,
        [ExifTagValue.PhotometricInterpretation] = (ulong)TiffPhotometricInterpretation.BlackIsZero,
        [ExifTagValue.FillOrder] = (ulong)TiffFillOrder.MostSignificantBitFirst,
        [ExifTagValue.SamplesPerPixel] = 1,
        [ExifTagValue.RowsPerStrip] = 8,
        [ExifTagValue.PlanarConfiguration] = (ulong)TiffPlanarConfiguration.Chunky,
        [ExifTagValue.Predictor] = (ulong)TiffPredictor.None,
        [ExifTagValue.SampleFormat] = (ulong)TiffSampleFormat.UnsignedInteger,
    };

    public static TheoryData<string, ExifDataType> LayoutTagsAs64Bit()
    {
        TheoryData<string, ExifDataType> data = new();
        foreach (ExifTagValue tag in GrayLayout.Keys)
        {
            data.Add(tag.ToString(), ExifDataType.Long8);
            data.Add(tag.ToString(), ExifDataType.SignedLong8);
            data.Add(tag.ToString(), ExifDataType.Ifd8);
        }

        return data;
    }

    public static TheoryData<bool, string> PixelTags()
    {
        TheoryData<bool, string> data = new();
        foreach (bool bigTiff in new[] { false, true })
        {
            foreach (ExifTagValue tag in GrayLayout.Keys.Concat(new[]
            {
                ExifTagValue.StripOffsets,
                ExifTagValue.StripByteCounts,
                ExifTagValue.StripRowCounts,
                ExifTagValue.TileOffsets,
                ExifTagValue.TileByteCounts,
                ExifTagValue.ExtraSamples,
                ExifTagValue.ColorMap,
                ExifTagValue.InkSet,
                ExifTagValue.NumberOfInks,
                ExifTagValue.YCbCrSubsampling,
                ExifTagValue.YCbCrCoefficients,
                ExifTagValue.ReferenceBlackWhite,
                ExifTagValue.T4Options,
                ExifTagValue.T6Options,
                ExifTagValue.JPEGTables,
            }))
            {
                data.Add(bigTiff, tag.ToString());
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(LayoutTagsAs64Bit))]
    public void Decode_BigTiffLayoutTagAs64BitInteger_GivesTheRightPixels(string tagName, ExifDataType type)
    {
        ExifTagValue tag = Enum.Parse<ExifTagValue>(tagName);
        byte[] tiff = Build(true, (tag, (ushort)type, new[] { GrayLayout[tag] }));

        AssertPixels(tiff);
    }

    [Fact]
    public void Decode_BigTiffLayoutTagsAllAsLong8_GivesTheRightPixels()
        => AssertPixels(Build(true, GrayLayout.Select(e => (e.Key, (ushort)ExifDataType.Long8, new[] { e.Value })).ToArray()));

    // Such a file loaded by luck while the entry was ignored, because each value here is the default. RowsPerStrip is not in
    // the list because LONG is one of its types.
    [Theory]
    [InlineData(nameof(ExifTagValue.Compression))]
    [InlineData(nameof(ExifTagValue.FillOrder))]
    [InlineData(nameof(ExifTagValue.SamplesPerPixel))]
    [InlineData(nameof(ExifTagValue.PlanarConfiguration))]
    [InlineData(nameof(ExifTagValue.Predictor))]
    public void Decode_ShortTagAsLong_GivesTheRightPixels(string tagName)
    {
        ExifTagValue tag = Enum.Parse<ExifTagValue>(tagName);

        AssertPixels(Build(false, (tag, (ushort)ExifDataType.Long, new[] { GrayLayout[tag] })));
    }

    [Fact]
    public void Decode_BigTiffRgbWithLong8Arrays_GivesTheRightPixels()
    {
        byte[] tiff = Build(
            true,
            (ExifTagValue.ImageLength, (ushort)ExifDataType.Long8, new ulong[] { 5 }),
            (ExifTagValue.RowsPerStrip, (ushort)ExifDataType.Long8, new ulong[] { 5 }),
            (ExifTagValue.PhotometricInterpretation, (ushort)ExifDataType.Long8, new[] { (ulong)TiffPhotometricInterpretation.Rgb }),
            (ExifTagValue.SamplesPerPixel, (ushort)ExifDataType.Long8, new ulong[] { 3 }),
            (ExifTagValue.BitsPerSample, (ushort)ExifDataType.Long8, new ulong[] { 8, 8, 8 }),
            (ExifTagValue.SampleFormat, (ushort)ExifDataType.SignedLong8, new ulong[] { 1, 1, 1 }));

        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);

        // The first strip holds only the first 128 bytes.
        Assert.Equal(new Rgb24(0, 1, 2), image[0, 0]);
        Assert.Equal(new Rgb24(3, 4, 5), image[1, 0]);
        Assert.Equal(new Rgb24(48, 49, 50), image[0, 1]);
    }

    [Fact]
    public void Decode_BigTiffPaletteAsLong8_GivesTheRightPixels()
    {
        // Red is the inverted index. Green and blue are 0.
        ulong[] colorMap = Enumerable.Range(0, 768).Select(i => i < 256 ? (ulong)((255 - i) * 257) : 0).ToArray();
        byte[] tiff = Build(
            true,
            (ExifTagValue.PhotometricInterpretation, (ushort)ExifDataType.Short, new[] { (ulong)TiffPhotometricInterpretation.PaletteColor }),
            (ExifTagValue.ColorMap, (ushort)ExifDataType.Long8, colorMap));

        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);

        Assert.Equal(new Rgb24(255, 0, 0), image[0, 0]);
        Assert.Equal(new Rgb24(0, 0, 0), image[15, 15]);
    }

    [Theory]
    [MemberData(nameof(PixelTags))]
    public void Load_PixelTagThatCannotBeRead_Throws(bool bigTiff, string tagName)
    {
        ExifTagValue tag = Enum.Parse<ExifTagValue>(tagName);
        List<(string Name, ushort Type, ulong[] Values)> unreadable = new()
        {
            ("undefined type", UndefinedType, new ulong[] { 1 }),
            ("ASCII", (ushort)ExifDataType.Ascii, new ulong[] { '8', 0 }),
        };

        if (tag is not (ExifTagValue.YCbCrCoefficients or ExifTagValue.ReferenceBlackWhite))
        {
            unreadable.Add(("RATIONAL", (ushort)ExifDataType.Rational, new ulong[] { 8 | (1UL << 32) }));
        }

        unreadable.Add(("FLOAT", (ushort)ExifDataType.SingleFloat, new ulong[] { 0x41000000 }));
        unreadable.Add(("DOUBLE", (ushort)ExifDataType.DoubleFloat, new ulong[] { 0x4020000000000000 }));
        if (tag != ExifTagValue.JPEGTables)
        {
            unreadable.Add(("negative SLONG", (ushort)ExifDataType.SignedLong, new[] { SignedMinusOne }));
        }

        if (bigTiff)
        {
            bool isOffset = tag is ExifTagValue.StripOffsets or ExifTagValue.StripByteCounts or ExifTagValue.TileOffsets or ExifTagValue.TileByteCounts;
            unreadable.Add(("negative SLONG8", (ushort)ExifDataType.SignedLong8, new[] { SignedMinusOne }));
            unreadable.Add(("negative SLONG8 array", (ushort)ExifDataType.SignedLong8, new[] { 16UL, SignedMinusOne }));
            if (!isOffset)
            {
                // The low 32 bits, and the low 16 bits, are a valid value.
                ulong valid = GrayLayout.TryGetValue(tag, out ulong value) ? value : 1;
                unreadable.Add(("LONG8 over 32 bits", (ushort)ExifDataType.Long8, new[] { (1UL << 32) + valid }));
                unreadable.Add(("LONG8 array over 32 bits", (ushort)ExifDataType.Long8, new[] { valid, (1UL << 32) + valid }));
            }
        }

        foreach ((string name, ushort type, ulong[] values) in unreadable)
        {
            byte[] tiff = Build(bigTiff, LayoutThatUses(tag).Append((tag, type, values)).ToArray());

            Exception exception = Record.Exception(() => Image.Load<Rgba32>(tiff).Dispose());

            Assert.True(exception is InvalidImageContentException, $"{name}: {exception?.GetType().Name ?? "no exception"}");
            Assert.True(exception.Message == $"The TIFF {tag} entry cannot be read.", $"{name}: {exception.Message}");
            Assert.Throws<InvalidImageContentException>(() => Image.Identify(tiff));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_SeveralValuesForATagWithOne_ThrowsInvalidImageContentException(bool bigTiff)
    {
        byte[] tiff = Build(bigTiff, (ExifTagValue.RowsPerStrip, (ushort)ExifDataType.Short, new ulong[] { 8, 8 }));

        Assert.Throws<InvalidImageContentException>(() => Image.Load<L8>(tiff).Dispose());
    }

    // A RATIONAL entry with a count of 0 has no value. It was read as 0, which is WhiteIsZero.
    [Fact]
    public void Decode_PixelTagWithoutAValue_ThrowsInvalidImageContentException()
    {
        byte[] tiff = Build(false, (ExifTagValue.PhotometricInterpretation, (ushort)ExifDataType.Rational, Array.Empty<ulong>()));

        Assert.Throws<InvalidImageContentException>(() => Image.Load<L8>(tiff).Dispose());
    }

    [Theory]
    [InlineData(nameof(ExifTagValue.ColorMap))]
    [InlineData(nameof(ExifTagValue.InkSet))]
    [InlineData(nameof(ExifTagValue.YCbCrCoefficients))]
    [InlineData(nameof(ExifTagValue.T4Options))]
    [InlineData(nameof(ExifTagValue.JPEGTables))]
    [InlineData(nameof(ExifTagValue.XResolution))]
    public void Decode_UnreadableTagThatThePixelsDoNotNeed_IsAnInvalidTag(string tagName)
    {
        ExifTagValue tag = Enum.Parse<ExifTagValue>(tagName);
        byte[] tiff = Build(true, (tag, (ushort)ExifDataType.Ascii, new ulong[] { '8', 0 }));

        AssertPixels(tiff);
        using Image image = Image.Load(tiff);
        Assert.Contains(image.Frames.RootFrame.Metadata.ExifProfile.InvalidTags, t => (ExifTagValue)(ushort)t == tag);
    }

    // An Exif pointer can point at other data. What it holds says nothing about the pixels.
    [Fact]
    public void Decode_UnreadablePixelTagInASubDirectory_GivesTheRightPixels()
    {
        byte[] tiff = Build(
            false,
            (ExifTagValue.SubIFDOffset, (ushort)ExifDataType.Long, new ulong[] { 0 }));
        using MemoryStream stream = new();
        stream.Write(tiff, 0, tiff.Length);
        using BinaryWriter writer = new(stream);
        writer.Write((ushort)2);
        foreach (ExifTagValue tag in new[] { ExifTagValue.StripRowCounts, ExifTagValue.ExtraSamples })
        {
            writer.Write((ushort)tag);
            writer.Write(UndefinedType);
            writer.Write(1U);
            writer.Write(0U);
        }

        writer.Write(0U);
        writer.Flush();
        byte[] withSubDirectory = stream.ToArray();
        int entry = tiff.AsSpan().IndexOf(new byte[] { 0x69, 0x87, (byte)ExifDataType.Long, 0, 1, 0, 0, 0 });
        BitConverter.GetBytes((uint)tiff.Length).CopyTo(withSubDirectory, entry + 8);

        AssertPixels(withSubDirectory);
        using Image image = Image.Load(withSubDirectory);
        Assert.Contains(ExifTag.ExtraSamples, image.Frames.RootFrame.Metadata.ExifProfile.InvalidTags);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Load_BigTiffKnownTagAsLong8_ReadsAsLong(int count)
    {
        // IPTC keeps the type of the file.
        ushort[] tags = typeof(ExifTag).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => typeof(ExifTag).IsAssignableFrom(p.PropertyType))
            .Select(p => (ushort)(ExifTag)p.GetValue(null))
            .Except(new[] { (ushort)ExifTagValue.StripOffsets, (ushort)ExifTagValue.StripByteCounts, (ushort)ExifTagValue.IPTC })
            .Distinct()
            .ToArray();
        Assert.True(tags.Length > 200);

        int loaded = 0;
        foreach (ushort tag in tags)
        {
            string asLong = Read(tag, ExifDataType.Long, count);
            loaded += asLong.StartsWith("=", StringComparison.Ordinal) ? 1 : 0;

            Assert.Equal((tag, asLong), (tag, Read(tag, ExifDataType.Long8, count)));
            Assert.Equal((tag, asLong), (tag, Read(tag, ExifDataType.SignedLong8, count)));
        }

        Assert.True(loaded > 40, $"Only {loaded} tags load from LONG.");

        static string Read(ushort tag, ExifDataType type, int count)
        {
            ulong value = GrayLayout.TryGetValue((ExifTagValue)tag, out ulong known) ? known : 1;
            byte[] tiff = Build(true, ((ExifTagValue)tag, (ushort)type, Enumerable.Repeat(value, count).ToArray()));
            try
            {
                using Image image = Image.Load(tiff);
                object read = image.Frames.RootFrame.Metadata.ExifProfile.Values.FirstOrDefault(v => (ushort)v.Tag == tag)?.GetValue();
                return read is null ? "absent" : $"={read.GetType()} {(read is Array array ? string.Join(",", array.Cast<object>()) : read)}";
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ex.Message;
            }
        }
    }

    [Fact]
    public void Load_BigTiffWithLong8ValueOver32Bits_ListsTheTagAsInvalid()
    {
        byte[] tiff = Build(
            true,
            (ExifTagValue.PixelXDimension, (ushort)ExifDataType.Long8, new[] { (1UL << 32) + 5 }),
            (ExifTagValue.PageNumber, (ushort)ExifDataType.Long8, new ulong[] { 1, 65536 }));

        using Image image = Image.Load(tiff);

        ExifProfile exif = image.Frames.RootFrame.Metadata.ExifProfile;
        Assert.Null(exif.GetValue(ExifTag.PixelXDimension));
        Assert.Null(exif.GetValue(ExifTag.PageNumber));
        Assert.Contains(ExifTag.PixelXDimension, exif.InvalidTags);
        Assert.Contains(ExifTag.PageNumber, exif.InvalidTags);
    }

    [Theory]
    [InlineData(new long[] { -1, 5 })]
    [InlineData(new long[] { long.MinValue, 0, long.MaxValue })]
    public void Load_BigTiffWithSignedLong8Array_ReadsLongArray(long[] values)
    {
        const ushort tag = 0xC5A0;
        byte[] tiff = Build(true, ((ExifTagValue)tag, (ushort)ExifDataType.SignedLong8, values.Select(v => unchecked((ulong)v)).ToArray()));

        using Image image = Image.Load(tiff);

        object actual = image.Frames.RootFrame.Metadata.ExifProfile.Values.Single(v => (ushort)v.Tag == tag).GetValue();
        Assert.Equal(typeof(long[]), actual.GetType());
        Assert.Equal(values, (long[])actual);
    }

    [Fact]
    public void Load_BigTiffWithNegativeSignedLong8_ReadsAsSignedLong()
    {
        byte[] tiff = Build(true, (ExifTagValue.TimeZoneOffset, (ushort)ExifDataType.SignedLong8, new[] { SignedMinusOne, 2UL }));

        using Image image = Image.Load(tiff);

        Assert.Equal(new short[] { -1, 2 }, image.Frames.RootFrame.Metadata.ExifProfile.GetValue(ExifTag.TimeZoneOffset).Value);
    }

    [Fact]
    public void Load_BigTiffWithXmpAsLong8_SetsTheXmpProfile()
    {
        byte[] xmp = { (byte)'<', (byte)'x', (byte)'/', (byte)'>' };
        byte[] tiff = Build(true, (ExifTagValue.XMP, (ushort)ExifDataType.Long8, xmp.Select(b => (ulong)b).ToArray()));

        using Image image = Image.Load(tiff);

        Assert.Equal(xmp, image.Frames.RootFrame.Metadata.XmpProfile.ToByteArray());
    }

    private static void AssertPixels(byte[] tiff)
    {
        using Image<L8> image = Image.Load<L8>(tiff);

        Assert.Equal(new Size(16, 16), image.Size());
        Assert.Equal(Pixels, Pixels.Select((_, i) => image[i % 16, i / 16].PackedValue));
        Assert.Equal(new Size(16, 16), Image.Identify(tiff).Size());
    }

    /// <summary>
    /// Gets the entries with which the decoder needs the tag for the pixels.
    /// </summary>
    private static IEnumerable<(ExifTagValue Tag, ushort Type, ulong[] Values)> LayoutThatUses(ExifTagValue tag)
    {
        switch (tag)
        {
            case ExifTagValue.ColorMap:
                return new[] { Short(ExifTagValue.PhotometricInterpretation, (ulong)TiffPhotometricInterpretation.PaletteColor) };
            case ExifTagValue.InkSet:
            case ExifTagValue.NumberOfInks:
                return new[] { Short(ExifTagValue.PhotometricInterpretation, (ulong)TiffPhotometricInterpretation.Separated), Short(ExifTagValue.SamplesPerPixel, 4) };
            case ExifTagValue.YCbCrSubsampling:
            case ExifTagValue.YCbCrCoefficients:
            case ExifTagValue.ReferenceBlackWhite:
                return new[] { Short(ExifTagValue.PhotometricInterpretation, (ulong)TiffPhotometricInterpretation.YCbCr), Short(ExifTagValue.SamplesPerPixel, 3) };
            case ExifTagValue.T4Options:
                return new[] { Short(ExifTagValue.Compression, (ulong)TiffCompression.CcittGroup3Fax) };
            case ExifTagValue.T6Options:
                return new[] { Short(ExifTagValue.Compression, (ulong)TiffCompression.CcittGroup4Fax) };
            case ExifTagValue.JPEGTables:
                return new[] { Short(ExifTagValue.Compression, (ulong)TiffCompression.Jpeg) };
            default:
                return Array.Empty<(ExifTagValue, ushort, ulong[])>();
        }

        static (ExifTagValue Tag, ushort Type, ulong[] Values) Short(ExifTagValue tag, ulong value) => (tag, (ushort)ExifDataType.Short, new[] { value });
    }

    /// <summary>
    /// Writes a 16x16 gray image as two strips with a gap between them, so a wrong strip layout gives wrong pixels.
    /// </summary>
    private static byte[] Build(bool bigTiff, params (ExifTagValue Tag, ushort Type, ulong[] Values)[] entries)
    {
        const int gap = 32;
        ulong header = bigTiff ? 16UL : 8UL;
        ExifDataType offsetType = bigTiff ? ExifDataType.Long8 : ExifDataType.Long;
        SortedDictionary<ushort, (ushort Type, ulong[] Values)> directory = new();
        foreach (KeyValuePair<ExifTagValue, ulong> entry in GrayLayout)
        {
            directory[(ushort)entry.Key] = ((ushort)ExifDataType.Short, new[] { entry.Value });
        }

        directory[(ushort)ExifTagValue.StripOffsets] = ((ushort)offsetType, new[] { header, header + 128 + gap });
        directory[(ushort)ExifTagValue.StripByteCounts] = ((ushort)offsetType, new[] { 128UL, 128UL });
        foreach ((ExifTagValue tag, ushort type, ulong[] values) in entries)
        {
            directory[(ushort)tag] = (type, values);
        }

        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        ulong directoryOffset = header + 256 + gap;
        writer.Write((ushort)0x4949);
        writer.Write((ushort)(bigTiff ? 43 : 42));
        if (bigTiff)
        {
            writer.Write(8U);
        }

        WriteWord(directoryOffset);
        writer.Write(Pixels, 0, 128);
        writer.Write(Enumerable.Repeat((byte)0xAA, gap).ToArray());
        writer.Write(Pixels, 128, 128);

        int wordSize = bigTiff ? 8 : 4;
        ulong valueOffset = directoryOffset + (ulong)(bigTiff ? 8 + (20 * directory.Count) + 8 : 2 + (12 * directory.Count) + 4);
        using MemoryStream largeValues = new();
        if (bigTiff)
        {
            writer.Write((ulong)directory.Count);
        }
        else
        {
            writer.Write((ushort)directory.Count);
        }

        foreach (KeyValuePair<ushort, (ushort Type, ulong[] Values)> entry in directory)
        {
            int size = entry.Value.Type == UndefinedType ? 1 : (int)ExifDataTypes.GetSize((ExifDataType)entry.Value.Type);
            byte[] value = entry.Value.Values.SelectMany(v => BitConverter.GetBytes(v).Take(size)).ToArray();
            writer.Write(entry.Key);
            writer.Write(entry.Value.Type);
            WriteWord((ulong)entry.Value.Values.Length);
            if (value.Length > wordSize)
            {
                WriteWord(valueOffset + (ulong)largeValues.Length);
                largeValues.Write(value, 0, value.Length);
            }
            else
            {
                writer.Write(value.Concat(new byte[wordSize - value.Length]).ToArray());
            }
        }

        WriteWord(0);
        writer.Write(largeValues.ToArray());
        return stream.ToArray();

        void WriteWord(ulong value)
        {
            if (bigTiff)
            {
                writer.Write(value);
            }
            else
            {
                writer.Write((uint)value);
            }
        }
    }
}
