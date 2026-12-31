// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Jpeg;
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
                ExifTagValue.ExtraSamples,
                ExifTagValue.ColorMap,
                ExifTagValue.InkSet,
                ExifTagValue.YCbCrSubsampling,
                ExifTagValue.YCbCrCoefficients,
                ExifTagValue.ReferenceBlackWhite,
                ExifTagValue.T4Options,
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

    [Theory]
    [InlineData(ExifDataType.Byte, 0)]
    [InlineData(ExifDataType.SignedByte, 0)]
    [InlineData(ExifDataType.Undefined, 0)]
    [InlineData(ExifDataType.SignedShort, 0)]
    [InlineData(ExifDataType.Long, 0)]
    [InlineData(ExifDataType.SignedLong, 0)]
    [InlineData(ExifDataType.Ifd, 0)]
    [InlineData(ExifDataType.SingleFloat, 0)]
    [InlineData(ExifDataType.DoubleFloat, 0)]
    [InlineData(ExifDataType.Rational, 1UL << 32)]
    [InlineData(ExifDataType.SignedRational, 1UL << 32)]
    public void Decode_LayoutTagsAsAnyNumericType_GivesTheRightPixels(ExifDataType type, ulong denominator)
    {
        foreach (ExifTagValue tag in GrayLayout.Keys)
        {
            ulong value = type switch
            {
                ExifDataType.SingleFloat => BitConverter.SingleToUInt32Bits(GrayLayout[tag]),
                ExifDataType.DoubleFloat => BitConverter.DoubleToUInt64Bits(GrayLayout[tag]),
                _ => GrayLayout[tag] | denominator,
            };

            AssertPixels(Build(false, (tag, (ushort)type, new[] { value })));
        }
    }

    // Some writers repeat a value for each sample, or have zeros after it.
    [Theory]
    [InlineData(ExifDataType.Short)]
    [InlineData(ExifDataType.Byte)]
    [InlineData(ExifDataType.Long)]
    public void Decode_RepeatedOrPaddedValueForATagWithOne_GivesTheRightPixels(ExifDataType type)
    {
        foreach (ExifTagValue tag in GrayLayout.Keys.Except(new[] { ExifTagValue.BitsPerSample, ExifTagValue.SampleFormat }))
        {
            AssertPixels(Build(false, (tag, (ushort)type, new[] { GrayLayout[tag], GrayLayout[tag], GrayLayout[tag] })));
            AssertPixels(Build(false, (tag, (ushort)type, new[] { GrayLayout[tag], 0UL })));
        }
    }

    [Theory]
    [InlineData(nameof(ExifTagValue.SampleFormat), new ulong[] { 1, 0 })]
    [InlineData(nameof(ExifTagValue.ExtraSamples), new ulong[] { 0 })]
    [InlineData(nameof(ExifTagValue.StripRowCounts), new ulong[] { 8, 8 })]
    [InlineData(nameof(ExifTagValue.TileOffsets), new ulong[] { 16 })]
    [InlineData(nameof(ExifTagValue.YCbCrSubsampling), new ulong[] { 1 })]
    public void Decode_ValuesThatDescribeNoOtherLayout_GivesTheRightPixels(string tagName, ulong[] values)
    {
        ExifTagValue tag = Enum.Parse<ExifTagValue>(tagName);

        AssertPixels(Build(false, (tag, (ushort)ExifDataType.Short, values)));
        AssertPixels(Build(true, (tag, (ushort)ExifDataType.Long8, values)));
    }

    [Theory]
    [InlineData(new ulong[] { 4, 12 })]
    [InlineData(new ulong[] { 8 })]
    [InlineData(new ulong[] { 8, 8, 8 })]
    public void Decode_StripRowCountsOtherThanRowsPerStrip_ThrowsNotSupportedException(ulong[] rows)
    {
        byte[] tiff = Build(true, (ExifTagValue.StripRowCounts, (ushort)ExifDataType.Long8, rows));

        Assert.Throws<NotSupportedException>(() => Image.Load<L8>(tiff).Dispose());
    }

    [Theory]
    [InlineData(TiffCompression.CcittGroup3Fax, 0xAA, 6, nameof(ExifTagValue.T4Options))]
    [InlineData(TiffCompression.CcittGroup4Fax, 0xFF, 1, nameof(ExifTagValue.T6Options))]
    public void Decode_FaxOptionsAsShort_AreRead(TiffCompression compression, byte rows, int length, string optionsName)
    {
        byte[] white = Enumerable.Repeat(rows, length).ToArray();
        byte[] tiff = BuildFax(0);

        using (Image<L8> image = Image.Load<L8>(tiff))
        {
            Assert.All(Enumerable.Range(0, 256), i => Assert.Equal(255, image[i % 16, i / 16].PackedValue));
        }

        // Bit 3 is not defined for either tag.
        Assert.Throws<InvalidImageContentException>(() => Image.Load<L8>(BuildFax(8)).Dispose());

        byte[] BuildFax(ulong options) => Build(
            false,
            white,
            white,
            (ExifTagValue.Compression, (ushort)ExifDataType.Short, new[] { (ulong)compression }),
            (ExifTagValue.PhotometricInterpretation, (ushort)ExifDataType.Short, new[] { (ulong)TiffPhotometricInterpretation.WhiteIsZero }),
            (ExifTagValue.BitsPerSample, (ushort)ExifDataType.Ascii, new ulong[] { '1', 0 }),
            (Enum.Parse<ExifTagValue>(optionsName), (ushort)ExifDataType.Short, new[] { options }));
    }

    [Fact]
    public void Decode_YCbCrConversionEntriesOfOtherNumericTypes_GivesThePixelsOfRationals()
    {
        ulong[] range = { 15, 235, 128, 240, 128, 240 };
        ulong[] fullRange = { 0, 255, 128, 255, 128, 255 };
        const ulong one = 1UL << 32;

        using Image<Rgb24> expected = Load(ExifDataType.Rational, range.Select(v => v | one).ToArray(), ExifDataType.Rational, new[] { 1 | (2 * one), 1 | (4 * one), 1 | (4 * one) });
        using Image<Rgb24> actual = Load(ExifDataType.Long, range, ExifDataType.SingleFloat, new ulong[] { 0x3F000000, 0x3E800000, 0x3E800000 });
        using Image<Rgb24> defaults = Load(ExifDataType.Long, fullRange, ExifDataType.Rational, new[] { 299 | (1000 * one), 587 | (1000 * one), 114 | (1000 * one) });
        using Image<Rgb24> signedHundredths = Load(ExifDataType.SignedRational, fullRange.Select(v => (v * 100) | (100 * one)).ToArray(), ExifDataType.Rational, new[] { 299 | (1000 * one), 587 | (1000 * one), 114 | (1000 * one) });

        Assert.Equal(expected[3, 1], actual[3, 1]);
        Assert.NotEqual(defaults[3, 1], actual[3, 1]);
        Assert.Equal(defaults[3, 1], signedHundredths[3, 1]);

        static Image<Rgb24> Load(ExifDataType rangeType, ulong[] range, ExifDataType coefficientType, ulong[] coefficients) => Image.Load<Rgb24>(Build(
            false,
            LayoutThatUses(ExifTagValue.YCbCrCoefficients).Concat(new[]
            {
                (ExifTagValue.ImageLength, (ushort)ExifDataType.Short, new ulong[] { 2 }),
                (ExifTagValue.YCbCrSubsampling, (ushort)ExifDataType.Byte, new ulong[] { 1, 1 }),
                (ExifTagValue.ReferenceBlackWhite, (ushort)rangeType, range),
                (ExifTagValue.YCbCrCoefficients, (ushort)coefficientType, coefficients),
            }).ToArray()));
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
            ("different values", (ushort)ExifDataType.SignedLong, new[] { 8UL, 4UL, SignedMinusOne }),
        };

        if (tag is not (ExifTagValue.YCbCrCoefficients or ExifTagValue.ReferenceBlackWhite))
        {
            unreadable.Add(("RATIONAL 8.5", (ushort)ExifDataType.Rational, new ulong[] { 17 | (2UL << 32) }));
            unreadable.Add(("FLOAT 8.5", (ushort)ExifDataType.SingleFloat, new ulong[] { 0x41080000 }));
            unreadable.Add(("DOUBLE 8.5", (ushort)ExifDataType.DoubleFloat, new ulong[] { 0x4021000000000000 }));
        }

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
            // This image has one sample, so only the first value of Compression counts. That must be the unreadable one.
            ulong[] entry = tag == ExifTagValue.Compression ? values.Reverse().ToArray() : values;
            byte[] tiff = Build(bigTiff, LayoutThatUses(tag).Append((tag, type, entry)).ToArray());

            Exception exception = Record.Exception(() => Image.Load<Rgba32>(tiff).Dispose());

            Assert.True(exception is InvalidImageContentException, $"{name}: {exception?.GetType().Name ?? "no exception"}");
            Assert.True(exception.Message == $"The TIFF {tag} entry cannot be read.", $"{name}: {exception.Message}");

            // Identify does not read the strips, which can make these entries unnecessary.
            if (tag is not (ExifTagValue.YCbCrSubsampling or ExifTagValue.YCbCrCoefficients or ExifTagValue.ReferenceBlackWhite or ExifTagValue.JPEGTables))
            {
                Assert.Throws<InvalidImageContentException>(() => Image.Identify(tiff));
            }
        }
    }

    [Theory]
    [InlineData(ExifDataType.Byte)]
    [InlineData(ExifDataType.SignedByte)]
    [InlineData(ExifDataType.Undefined)]
    [InlineData(ExifDataType.Short)]
    [InlineData(ExifDataType.SignedShort)]
    [InlineData(ExifDataType.Long)]
    [InlineData(ExifDataType.SignedLong)]
    [InlineData(ExifDataType.Ifd)]
    [InlineData(ExifDataType.Long8)]
    [InlineData(ExifDataType.SignedLong8)]
    [InlineData(ExifDataType.Ifd8)]
    public void Decode_DifferentCompressionValues_UsesTheFirst(ExifDataType type)
    {
        bool isBigTiffType = type is ExifDataType.Long8 or ExifDataType.SignedLong8 or ExifDataType.Ifd8;
        foreach (bool bigTiff in isBigTiffType ? new[] { true } : new[] { false, true })
        {
            AssertPixels(Build(bigTiff, Compression(1, 7)));
            AssertPixels(Build(bigTiff, Compression(1, 0, 7, 5, 5, 5, 5, 5, 5)));

            byte[] lzw = Build(bigTiff, ToLzw(Pixels.Take(128)), ToLzw(Pixels.Skip(128)), Compression(5, 1));
            AssertPixels(lzw);

            using Image image = Image.Load(lzw);
            Assert.Equal(TiffCompression.Lzw, image.Frames.RootFrame.Metadata.GetTiffMetadata().Compression);
        }

        (ExifTagValue Tag, ushort Type, ulong[] Values) Compression(params ulong[] values) => (ExifTagValue.Compression, (ushort)type, values);
    }

    // The values must be equal for each sample. Values after those do not count.
    [Theory]
    [InlineData(1, new ulong[] { 5, 7 })]
    [InlineData(1, new ulong[] { 5, 1, 1 })]
    [InlineData(3, new ulong[] { 5, 5, 5, 7 })]
    [InlineData(3, new ulong[] { 5, 5, 5, 1, 1, 1 })]
    [InlineData(4, new ulong[] { 5, 5, 5, 5, 7 })]
    [InlineData(3, new ulong[] { 5, 5 })]
    [InlineData(4, new ulong[] { 5, 5, 5 })]
    [InlineData(1, new ulong[] { 5, 0 })]
    [InlineData(3, new ulong[] { 5, 0, 0 })]
    [InlineData(4, new ulong[] { 5, 0 })]
    public void Decode_CompressionIsEqualForEachSample_UsesTheFirst(int samples, ulong[] compression)
        => Assert.All(BuildSampleVariants(samples, compression), tiff =>
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(tiff);

            Assert.Equal(TiffCompression.Lzw, image.Frames.RootFrame.Metadata.GetTiffMetadata().Compression);
            Assert.DoesNotContain(ExifTag.Compression, image.Frames.RootFrame.Metadata.ExifProfile.InvalidTags);
            Assert.All(Enumerable.Range(0, 64), i => Assert.Equal(ExpectedPixel(i), image[i % 8, i / 8]));

            Rgba32 ExpectedPixel(int i) => samples == 1
                ? new Rgba32(Pixels[i], Pixels[i], Pixels[i])
                : new Rgba32(Pixels[i * samples], Pixels[(i * samples) + 1], Pixels[(i * samples) + 2], samples == 4 ? Pixels[(i * samples) + 3] : byte.MaxValue);
        });

    [Theory]
    [InlineData(3, new ulong[] { 5, 7 })]
    [InlineData(3, new ulong[] { 5, 7, 7 })]
    [InlineData(3, new ulong[] { 5, 5, 7 })]
    [InlineData(3, new ulong[] { 5, 5, 0 })]
    [InlineData(3, new ulong[] { 5, 5, 7, 5 })]
    [InlineData(3, new ulong[] { 1, 5, 5 })]
    [InlineData(3, new ulong[] { 32773, 5, 5 })]
    [InlineData(4, new ulong[] { 5, 5, 5, 7 })]
    [InlineData(4, new ulong[] { 5, 5, 7 })]
    public void Decode_CompressionDiffersBetweenSamples_ThrowsInvalidImageContentException(int samples, ulong[] compression)
        => Assert.All(BuildSampleVariants(samples, compression), tiff =>
        {
            Assert.Throws<InvalidImageContentException>(() => Image.Load(tiff).Dispose());
            Assert.Throws<InvalidImageContentException>(() => Image.Identify(tiff));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_SecondCompressionEntryAfterOneWithDifferentValues_CountsOnlyIfReadable(bool bigTiff)
    {
        AssertPixels(BuildWithTwoEntries(1));
        Assert.Throws<InvalidImageContentException>(() => Image.Load(BuildWithTwoEntries(1, 7)).Dispose());

        byte[] BuildWithTwoEntries(params ulong[] second)
        {
            const ushort placeholder = (ushort)ExifTagValue.Compression + 1;
            byte[] tiff = Build(
                bigTiff,
                (ExifTagValue.Compression, (ushort)ExifDataType.Short, new ulong[] { 5, 7 }),
                ((ExifTagValue)placeholder, (ushort)ExifDataType.Short, second));
            int entry = tiff.AsSpan().IndexOf(new byte[] { placeholder & 0xFF, placeholder >> 8, (byte)ExifDataType.Short, 0 });
            BitConverter.GetBytes((ushort)ExifTagValue.Compression).CopyTo(tiff, entry);
            return tiff;
        }
    }

    [Theory]
    [InlineData(new ulong[] { 0, 1 }, typeof(InvalidImageContentException))]
    [InlineData(new ulong[] { 0x10001, 1 }, typeof(InvalidImageContentException))]
    [InlineData(new ulong[] { 6, 1 }, typeof(NotSupportedException))]
    public void Decode_FirstOfSeveralCompressionValuesIsNotUsable_Throws(ulong[] values, Type exception)
    {
        Assert.Throws(exception, () => Image.Load<L8>(Build(false, (ExifTagValue.Compression, (ushort)ExifDataType.Long, values))).Dispose());
        Assert.Throws(exception, () => Image.Load<L8>(Build(true, (ExifTagValue.Compression, (ushort)ExifDataType.Long8, values))).Dispose());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_DifferentValuesForATagWithOne_ThrowsInvalidImageContentException(bool bigTiff)
    {
        byte[] tiff = Build(bigTiff, (ExifTagValue.RowsPerStrip, (ushort)ExifDataType.Short, new ulong[] { 8, 4 }));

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
    [InlineData(nameof(ExifTagValue.YCbCrSubsampling))]
    [InlineData(nameof(ExifTagValue.T4Options))]
    [InlineData(nameof(ExifTagValue.JPEGTables))]
    [InlineData(nameof(ExifTagValue.XResolution))]
    [InlineData(nameof(ExifTagValue.Predictor))]
    [InlineData(nameof(ExifTagValue.SamplesPerPixel))]
    [InlineData(nameof(ExifTagValue.PlanarConfiguration))]
    [InlineData(nameof(ExifTagValue.ExtraSamples))]
    [InlineData(nameof(ExifTagValue.StripRowCounts))]
    [InlineData(nameof(ExifTagValue.TileOffsets))]
    [InlineData(nameof(ExifTagValue.TileByteCounts))]
    public void Decode_UnreadableTagThatThePixelsDoNotNeed_IsAnInvalidTag(string tagName)
    {
        ExifTagValue tag = Enum.Parse<ExifTagValue>(tagName);
        byte[] tiff = Build(true, (tag, (ushort)ExifDataType.Ascii, new ulong[] { '8', 0 }));

        AssertPixels(tiff);
        using Image image = Image.Load(tiff);
        Assert.Contains(image.Frames.RootFrame.Metadata.ExifProfile.InvalidTags, t => (ExifTagValue)(ushort)t == tag);
    }

    [Fact]
    public void Decode_UnreadableRowsPerStripOfAnImageWithOneStrip_GivesTheRightPixels()
    {
        byte[] tiff = Build(
            false,
            (ExifTagValue.ImageLength, (ushort)ExifDataType.Short, new ulong[] { 8 }),
            (ExifTagValue.StripOffsets, (ushort)ExifDataType.Long, new ulong[] { 8 }),
            (ExifTagValue.StripByteCounts, (ushort)ExifDataType.Long, new ulong[] { 128 }),
            (ExifTagValue.RowsPerStrip, (ushort)ExifDataType.Ascii, new ulong[] { '8', 0 }));

        using Image<L8> image = Image.Load<L8>(tiff);

        Assert.Equal(Pixels.Take(128), Enumerable.Range(0, 128).Select(i => image[i % 16, i / 16].PackedValue));
    }

    // Reversed bits are not a valid start of LZW data.
    [Fact]
    public void Decode_UnreadableFillOrderOfLzwData_GivesTheRightPixels()
        => AssertPixels(Build(
            false,
            ToLzw(Pixels.Take(128)),
            ToLzw(Pixels.Skip(128)),
            (ExifTagValue.Compression, (ushort)ExifDataType.Short, new[] { (ulong)TiffCompression.Lzw }),
            (ExifTagValue.FillOrder, (ushort)ExifDataType.Ascii, new ulong[] { '1', 0 })));

    [Fact]
    public void Decode_UnreadableJpegTablesOfStripsWithTheirOwnTables_GivesTheRightPixels()
    {
        using Image<L8> source = Image.LoadPixelData<L8>(Pixels, 16, 8);
        using MemoryStream stream = new();
        source.SaveAsJpeg(stream, new JpegEncoder { ColorType = JpegColorType.Luminance });
        byte[] strip = stream.ToArray();
        (ExifTagValue, ushort, ulong[]) compression = (ExifTagValue.Compression, (ushort)ExifDataType.Short, new[] { (ulong)TiffCompression.Jpeg });

        using Image<L8> expected = Image.Load<L8>(Build(false, strip, strip, compression));
        using Image<L8> actual = Image.Load<L8>(Build(false, strip, strip, compression, (ExifTagValue.JPEGTables, (ushort)ExifDataType.Ascii, new ulong[] { '8', 0 })));

        Assert.All(Enumerable.Range(0, 256), i => Assert.Equal(expected[i % 16, i / 16], actual[i % 16, i / 16]));
    }

    // Fractions are found by steps. These values need the most of them, or have none that fits.
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.Epsilon)]
    [InlineData(1e-9)]
    [InlineData(4294967294.5)]
    [InlineData(-0.5)]
    [InlineData(1.6180339887498949)]
    public async Task Load_HostileFloatingPointValuesForARationalTag_EndsQuickly(double value)
    {
        ulong[] values = Enumerable.Repeat(BitConverter.DoubleToUInt64Bits(value), 2000).ToArray();
        byte[] tiff = Build(false, (ExifTagValue.ReferenceBlackWhite, (ushort)ExifDataType.DoubleFloat, values));

        await Task.Run(() => Image.Load(tiff).Dispose(), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
    }

    // Each BYTE needs 8 bytes as a RATIONAL.
    [Fact]
    public void Load_ConvertedValuesOverTheLimit_ThrowsInvalidImageContentException()
    {
        byte[] tiff = Build(false, (ExifTagValue.ReferenceBlackWhite, (ushort)ExifDataType.Byte, new ulong[9]));
        int entry = tiff.AsSpan().IndexOf(new byte[] { 0x14, 0x02, (byte)ExifDataType.Byte, 0, 9, 0, 0, 0 });
        const int count = 9_000_000;
        BitConverter.GetBytes(count).CopyTo(tiff, entry + 4);
        BitConverter.GetBytes(tiff.Length).CopyTo(tiff, entry + 8);
        Array.Resize(ref tiff, tiff.Length + count);

        InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(() => Image.Identify(tiff));

        Assert.Equal("The metadata values are larger than the limit allows.", exception.Message);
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
            case ExifTagValue.SamplesPerPixel:
                return new[] { Short(ExifTagValue.ExtraSamples, 2) };
            case ExifTagValue.ExtraSamples:
                return new[] { Short(ExifTagValue.PhotometricInterpretation, (ulong)TiffPhotometricInterpretation.Rgb), Short(ExifTagValue.SamplesPerPixel, 4) };
            case ExifTagValue.PlanarConfiguration:
                return new[] { Short(ExifTagValue.PhotometricInterpretation, (ulong)TiffPhotometricInterpretation.Rgb), Short(ExifTagValue.SamplesPerPixel, 3), Short(ExifTagValue.RowsPerStrip, 16) };
            case ExifTagValue.StripRowCounts:
                return new[] { (ExifTagValue.RowsPerStrip, (ushort)ExifDataType.Short, (ulong[])null) };
            case ExifTagValue.Predictor:
                return new[] { Short(ExifTagValue.Compression, (ulong)TiffCompression.Lzw) };
            case ExifTagValue.InkSet:
                return new[] { Short(ExifTagValue.PhotometricInterpretation, (ulong)TiffPhotometricInterpretation.Separated), Short(ExifTagValue.SamplesPerPixel, 4) };
            case ExifTagValue.YCbCrSubsampling:
            case ExifTagValue.YCbCrCoefficients:
            case ExifTagValue.ReferenceBlackWhite:
                return new[] { Short(ExifTagValue.PhotometricInterpretation, (ulong)TiffPhotometricInterpretation.YCbCr), Short(ExifTagValue.SamplesPerPixel, 3) };
            case ExifTagValue.T4Options:
                return new[] { Short(ExifTagValue.Compression, (ulong)TiffCompression.CcittGroup3Fax) };
            case ExifTagValue.JPEGTables:
                return new[] { Short(ExifTagValue.Compression, (ulong)TiffCompression.Jpeg) };
            default:
                return Array.Empty<(ExifTagValue, ushort, ulong[])>();
        }

        static (ExifTagValue Tag, ushort Type, ulong[] Values) Short(ExifTagValue tag, ulong value) => (tag, (ushort)ExifDataType.Short, new[] { value });
    }

    /// <summary>
    /// Writes the bytes as LZW literals. Up to 253 of them need no code of more than 9 bits.
    /// </summary>
    private static byte[] ToLzw(IEnumerable<byte> bytes)
    {
        const int clear = 256;
        const int end = 257;
        string bits = string.Concat(bytes.Select(b => (int)b).Prepend(clear).Append(end).Select(code => Convert.ToString(code, 2).PadLeft(9, '0')));
        return bits.PadRight((bits.Length + 7) / 8 * 8, '0').Chunk(8).Select(b => Convert.ToByte(new string(b), 2)).ToArray();
    }

    /// <summary>
    /// Writes an 8x8 image of LZW strips as classic TIFF and BigTIFF, chunky and planar, with and without SamplesPerPixel, and
    /// with each field type that can hold the Compression values, so they are inside the entry in some files only.
    /// </summary>
    private static List<byte[]> BuildSampleVariants(int samples, ulong[] compression)
    {
        List<byte[]> files = new();
        foreach (bool bigTiff in new[] { false, true })
        {
            foreach (bool isPlanar in samples == 1 ? new[] { false } : new[] { false, true })
            {
                byte[][] strips = isPlanar
                    ? Enumerable.Range(0, samples).Select(s => ToLzw(Enumerable.Range(0, 64).Select(i => Pixels[(i * samples) + s]))).ToArray()
                    : new[] { ToLzw(Pixels.Take(32 * samples)), ToLzw(Pixels.Skip(32 * samples).Take(32 * samples)) };
                ulong[] offsets = strips.Select((_, i) => (bigTiff ? 16UL : 8UL) + (ulong)strips.Take(i).Sum(s => s.Length)).ToArray();

                foreach (ulong[] samplesPerPixel in new[] { new[] { (ulong)samples }, null })
                {
                    foreach (ExifDataType type in new[] { ExifDataType.Byte, ExifDataType.Short, ExifDataType.Long })
                    {
                        if (type == ExifDataType.Byte && compression.Max() > byte.MaxValue)
                        {
                            continue;
                        }

                        files.Add(Build(
                            bigTiff,
                            strips.SelectMany(s => s).ToArray(),
                            Array.Empty<byte>(),
                            (ExifTagValue.ImageWidth, (ushort)ExifDataType.Short, new ulong[] { 8 }),
                            (ExifTagValue.ImageLength, (ushort)ExifDataType.Short, new ulong[] { 8 }),
                            (ExifTagValue.RowsPerStrip, (ushort)ExifDataType.Short, new[] { isPlanar ? 8UL : 4UL }),
                            (ExifTagValue.StripOffsets, (ushort)ExifDataType.Long, offsets),
                            (ExifTagValue.StripByteCounts, (ushort)ExifDataType.Long, strips.Select(s => (ulong)s.Length).ToArray()),
                            (ExifTagValue.PlanarConfiguration, (ushort)ExifDataType.Short, new[] { (ulong)(isPlanar ? TiffPlanarConfiguration.Planar : TiffPlanarConfiguration.Chunky) }),
                            (ExifTagValue.PhotometricInterpretation, (ushort)ExifDataType.Short, new[] { (ulong)(samples == 1 ? TiffPhotometricInterpretation.BlackIsZero : TiffPhotometricInterpretation.Rgb) }),
                            (ExifTagValue.ExtraSamples, (ushort)ExifDataType.Short, samples == 4 ? new[] { (ulong)TiffExtraSampleType.UnassociatedAlphaData } : null),
                            (ExifTagValue.BitsPerSample, (ushort)ExifDataType.Short, Enumerable.Repeat(8UL, samples).ToArray()),
                            (ExifTagValue.SampleFormat, (ushort)ExifDataType.Short, Enumerable.Repeat((ulong)TiffSampleFormat.UnsignedInteger, samples).ToArray()),
                            (ExifTagValue.SamplesPerPixel, (ushort)ExifDataType.Short, samplesPerPixel),
                            (ExifTagValue.Compression, (ushort)type, compression)));
                    }
                }
            }
        }

        return files;
    }

    private static byte[] Build(bool bigTiff, params (ExifTagValue Tag, ushort Type, ulong[] Values)[] entries)
        => Build(bigTiff, Pixels.Take(128).ToArray(), Pixels.Skip(128).ToArray(), entries);

    /// <summary>
    /// Writes a 16x16 gray image as two strips with a gap between them, so a wrong strip layout gives wrong pixels. An entry
    /// whose values are null is left out.
    /// </summary>
    private static byte[] Build(bool bigTiff, byte[] firstStrip, byte[] secondStrip, params (ExifTagValue Tag, ushort Type, ulong[] Values)[] entries)
    {
        const int gap = 32;
        ulong header = bigTiff ? 16UL : 8UL;
        ExifDataType offsetType = bigTiff ? ExifDataType.Long8 : ExifDataType.Long;
        SortedDictionary<ushort, (ushort Type, ulong[] Values)> directory = new();
        foreach (KeyValuePair<ExifTagValue, ulong> entry in GrayLayout)
        {
            directory[(ushort)entry.Key] = ((ushort)ExifDataType.Short, new[] { entry.Value });
        }

        directory[(ushort)ExifTagValue.StripOffsets] = ((ushort)offsetType, new[] { header, header + (ulong)firstStrip.Length + gap });
        directory[(ushort)ExifTagValue.StripByteCounts] = ((ushort)offsetType, new[] { (ulong)firstStrip.Length, (ulong)secondStrip.Length });
        foreach ((ExifTagValue tag, ushort type, ulong[] values) in entries)
        {
            directory[(ushort)tag] = (type, values);
            if (values is null)
            {
                directory.Remove((ushort)tag);
            }
        }

        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        ulong directoryOffset = header + (ulong)(firstStrip.Length + gap + secondStrip.Length);
        writer.Write((ushort)0x4949);
        writer.Write((ushort)(bigTiff ? 43 : 42));
        if (bigTiff)
        {
            writer.Write(8U);
        }

        WriteWord(directoryOffset);
        writer.Write(firstStrip);
        writer.Write(Enumerable.Repeat((byte)0xAA, gap).ToArray());
        writer.Write(secondStrip);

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
