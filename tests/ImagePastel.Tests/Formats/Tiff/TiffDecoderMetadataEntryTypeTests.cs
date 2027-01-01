// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Loads hand-built files whose metadata entries have unusual field types (#665).
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderMetadataEntryTypeTests
{
    // The ICC and XMP profiles are not parsed here, so any bytes do. The length fits every field type.
    private static readonly byte[] Block = Encoding.ASCII.GetBytes("<x:xmpmeta/>\0\x7F").Concat(new byte[] { 0xFF, 0xD8, 1, 2, 3, 4, 5, 0x80, 0, 0 }).ToArray();

    // Two records: 2:05 (object name) and 2:80 (by-line).
    private static readonly byte[] Iptc =
    {
        0x1C, 2, 5, 0, 5, (byte)'t', (byte)'i', (byte)'t', (byte)'l', (byte)'e',
        0x1C, 2, 80, 0, 4, (byte)'a', (byte)'n', (byte)'n', (byte)'a', 0, 0, 0, 0, 0
    };

    private static readonly ExifTag<SignedRational>[] SignedRationalTags =
    {
        ExifTag.ShutterSpeedValue,
        ExifTag.BrightnessValue,
        ExifTag.ExposureBiasValue,
        ExifTag.AmbientTemperature,
        ExifTag.WaterDepth,
        ExifTag.CameraElevationAngle,
    };

    // JPEGTables decides the pixels, and the value of IPTC keeps its type if that is LONG. Each has a test of its own.
    private static readonly ExifTag<byte[]>[] ByteBlockTags = typeof(ExifTag).GetProperties(BindingFlags.Public | BindingFlags.Static)
        .Where(p => p.PropertyType == typeof(ExifTag<byte[]>))
        .Select(p => (ExifTag<byte[]>)p.GetValue(null))
        .Where(tag => tag != ExifTag.JPEGTables && tag != ExifTag.IPTC)
        .ToArray();

    private static readonly ExifDataType[] IntegerTypes =
    {
        ExifDataType.SignedByte,
        ExifDataType.Short,
        ExifDataType.SignedShort,
        ExifDataType.Long,
        ExifDataType.SignedLong,
        ExifDataType.Ifd,
        ExifDataType.Long8,
        ExifDataType.SignedLong8,
        ExifDataType.Ifd8,
    };

    public static TheoryData<bool, bool> Containers => new()
    {
        { false, false },
        { false, true },
        { true, false },
        { true, true },
    };

    public static TheoryData<ExifDataType, string, int, int> SignedRationalValues => new()
    {
        { ExifDataType.Byte, "255", 255, 1 },
        { ExifDataType.SignedByte, "-128", -128, 1 },
        { ExifDataType.Short, "65535", 65535, 1 },
        { ExifDataType.SignedShort, "-3", -3, 1 },
        { ExifDataType.Long, "2147483647", int.MaxValue, 1 },
        { ExifDataType.SignedLong, "-2147483648", int.MinValue, 1 },
        { ExifDataType.SignedLong, "0", 0, 1 },
        { ExifDataType.Long8, "2147483647", int.MaxValue, 1 },
        { ExifDataType.SignedLong8, "-2147483648", int.MinValue, 1 },
        { ExifDataType.Ifd8, "7", 7, 1 },
        { ExifDataType.Rational, "1/3", 1, 3 },
        { ExifDataType.Rational, "20/10", 20, 10 },
        { ExifDataType.Rational, "2147483647/3", int.MaxValue, 3 },
        { ExifDataType.Rational, "1/2147483647", 1, int.MaxValue },
        { ExifDataType.Rational, "2147483647/2147483647", int.MaxValue, int.MaxValue },
        { ExifDataType.SignedRational, "-2147483648/6", int.MinValue, 6 },
        { ExifDataType.SingleFloat, "-0.5", -1, 2 },
        { ExifDataType.SingleFloat, "0.1", 1, 10 },
        { ExifDataType.SingleFloat, "-2147483648", int.MinValue, 1 },
        { ExifDataType.DoubleFloat, "-0.1", -1, 10 },
        { ExifDataType.DoubleFloat, "-33.333333333333336", -100, 3 },
        { ExifDataType.DoubleFloat, "-2147483648", int.MinValue, 1 },
        { ExifDataType.DoubleFloat, "-715827882.6666666", int.MinValue, 3 },
        { ExifDataType.DoubleFloat, "9.3132257461547852E-10", 1, 1 << 30 },
    };

    public static TheoryData<ExifDataType, string> ValuesThatNoSignedRationalHolds => new()
    {
        { ExifDataType.Long, "2147483648" },
        { ExifDataType.Long, "4294967295" },
        { ExifDataType.Long8, "18446744073709551615" },
        { ExifDataType.Long8, "4294967297" },
        { ExifDataType.SignedLong8, "-2147483649" },
        { ExifDataType.Rational, "4294967295/2" },
        { ExifDataType.Rational, "1/4294967295" },
        { ExifDataType.Rational, "4294967294/4" },
        { ExifDataType.Rational, "2147483648/2" },
        { ExifDataType.Rational, "2/2147483648" },

        // A program that stores a negative value with the unsigned type writes these. Some can be reduced to a positive
        // value that fits, which would be wrong.
        { ExifDataType.Rational, "-1/3" },
        { ExifDataType.Rational, "-2/10" },
        { ExifDataType.Rational, "-10/10" },
        { ExifDataType.Rational, "-6/6" },
        { ExifDataType.Rational, "-7/10" },
        { ExifDataType.Rational, "3/-3" },
        { ExifDataType.Rational, "-2/-4" },
        { ExifDataType.Long, "-1" },
        { ExifDataType.Ifd, "-1" },
        { ExifDataType.Long8, "-1" },
        { ExifDataType.Ifd8, "-1" },
        { ExifDataType.Rational, "1/0" },
        { ExifDataType.Rational, "0/0" },
        { ExifDataType.SingleFloat, "NaN" },
        { ExifDataType.SingleFloat, "-Infinity" },
        { ExifDataType.SingleFloat, "2147483648" },
        { ExifDataType.DoubleFloat, "NaN" },
        { ExifDataType.DoubleFloat, "715827882.6666666" },
        { ExifDataType.DoubleFloat, "Infinity" },
        { ExifDataType.DoubleFloat, "-Infinity" },
        { ExifDataType.DoubleFloat, "-2147483648.5" },
        { ExifDataType.DoubleFloat, "-4.94065645841247E-324" },
        { ExifDataType.DoubleFloat, "-1E+300" },
        { ExifDataType.Ascii, "1" },
    };

    [Theory]
    [MemberData(nameof(SignedRationalValues))]
    public void Load_SignedRationalTagOfAnotherType_ReadsTheExactValue(ExifDataType type, string text, int numerator, int denominator)
        => AssertForEachContainer(type, (bigTiff, bigEndian) =>
        {
            SignedRational expected = new(numerator, denominator, false);
            byte[] value = Encode(type, bigEndian, text);
            byte[] repeated = Encode(type, bigEndian, text, text, text);
            IEnumerable<(ExifTag, ExifDataType, byte[])> entries = SignedRationalTags.Select((tag, i) => ((ExifTag)tag, type, i == 0 ? repeated : value))
                .Append((ExifTag.Decode, type, Encode(type, bigEndian, text, "1", text)));
            byte[] tiff = Build(bigTiff, bigEndian, entries.ToArray());

            using Image image = LoadWithTheRightPixels(tiff);
            ExifProfile exif = image.Frames.RootFrame.Metadata.ExifProfile;
            using Image saved = SaveAndLoad(image);
            ExifProfile savedExif = saved.Frames.RootFrame.Metadata.ExifProfile;

            Assert.Empty(exif.InvalidTags);
            Assert.All(SignedRationalTags, tag => Assert.Equal(expected, exif.GetValue(tag).Value));
            Assert.All(SignedRationalTags, tag => Assert.Equal(expected, savedExif.GetValue(tag).Value));
            Assert.Equal(new[] { expected, new SignedRational(1, 1, false), expected }, exif.GetValue(ExifTag.Decode).Value);
        });

    [Theory]
    [MemberData(nameof(ValuesThatNoSignedRationalHolds))]
    public void Load_ValueThatNoSignedRationalHolds_IsAnInvalidTag(ExifDataType type, string text)
        => AssertForEachContainer(type, (bigTiff, bigEndian) =>
        {
            byte[] tiff = Build(
                bigTiff,
                bigEndian,
                (ExifTag.ExposureBiasValue, type, Encode(type, bigEndian, text)),
                (ExifTag.Decode, type, Encode(type, bigEndian, "1", text)));

            using Image image = LoadWithTheRightPixels(tiff);

            ExifProfile exif = image.Frames.RootFrame.Metadata.ExifProfile;
            Assert.Null(exif.GetValue(ExifTag.ExposureBiasValue));
            Assert.Null(exif.GetValue(ExifTag.Decode));
            Assert.Equal(new ExifTag[] { ExifTag.Decode, ExifTag.ExposureBiasValue }.ToHashSet(), exif.InvalidTags.ToHashSet());
        });

    [Theory]
    [MemberData(nameof(Containers))]
    public void Load_DifferentValuesForASignedRationalTagWithOne_IsAnInvalidTag(bool bigTiff, bool bigEndian)
    {
        byte[] tiff = Build(bigTiff, bigEndian, (ExifTag.WaterDepth, ExifDataType.SignedShort, Encode(ExifDataType.SignedShort, bigEndian, "-1", "2")));

        using Image image = LoadWithTheRightPixels(tiff);

        Assert.Equal(new ExifTag[] { ExifTag.WaterDepth }, image.Frames.RootFrame.Metadata.ExifProfile.InvalidTags);
    }

    [Theory]
    [MemberData(nameof(Containers))]
    public void Load_ByteBlockOfAnotherIntegerType_ReadsTheBytes(bool bigTiff, bool bigEndian)
    {
        ExifTag<byte[]>[] tags = ByteBlockTags;
        Assert.Contains(ExifTag.XMP, tags);
        Assert.Contains(ExifTag.IccProfile, tags);

        foreach (ExifDataType type in IntegerTypes.Where(t => bigTiff || !Is64Bit(t)))
        {
            AssertBytes(type, Block, tag => (tag, type, Block));
            if (type != ExifDataType.SignedByte)
            {
                byte[] numbers = Encode(type, bigEndian, Block.Select(b => b.ToString(CultureInfo.InvariantCulture)).ToArray());
                AssertBytes(type, Block, tag => (tag, type, numbers));
            }
        }

        void AssertBytes(ExifDataType type, byte[] expected, Func<ExifTag, (ExifTag Tag, ExifDataType Type, byte[] Value)> createEntry)
        {
            using Image image = LoadWithTheRightPixels(Build(bigTiff, bigEndian, tags.Select(createEntry).ToArray()));
            ImageFrameMetadata metadata = image.Frames.RootFrame.Metadata;
            using Image saved = SaveAndLoad(image);
            ImageFrameMetadata savedMetadata = saved.Frames.RootFrame.Metadata;

            Assert.All(tags, tag => Assert.Equal((type, Convert.ToHexString(expected)), (type, Convert.ToHexString(metadata.ExifProfile.GetValue(tag).Value))));
            foreach (ImageFrameMetadata loaded in new[] { metadata, savedMetadata })
            {
                Assert.Equal(expected, loaded.XmpProfile.ToByteArray());
                Assert.Equal(expected, loaded.IccProfile.ToByteArray());
                Assert.Equal(expected, loaded.ExifProfile.GetValue(ExifTag.MakerNote).Value);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Containers))]
    public void Load_ByteBlockOfATypeThatIsNotAnInteger_IsAnInvalidTag(bool bigTiff, bool bigEndian)
    {
        foreach (ExifDataType type in new[] { ExifDataType.SingleFloat, ExifDataType.DoubleFloat, ExifDataType.Rational, ExifDataType.SignedRational })
        {
            byte[] value = Encode(type, bigEndian, "60", "62");
            using Image image = LoadWithTheRightPixels(Build(bigTiff, bigEndian, (ExifTag.XMP, type, value), (ExifTag.IccProfile, type, value)));

            Assert.Null(image.Frames.RootFrame.Metadata.XmpProfile);
            Assert.Null(image.Metadata.IccProfile);
            Assert.Equal(new ExifTag[] { ExifTag.XMP, ExifTag.IccProfile }.ToHashSet(), image.Frames.RootFrame.Metadata.ExifProfile.InvalidTags.ToHashSet());
        }
    }

    [Theory]
    [MemberData(nameof(Containers))]
    public void Load_IptcOfAnotherIntegerType_SetsTheIptcProfile(bool bigTiff, bool bigEndian)
    {
        foreach (ExifDataType type in IntegerTypes.Where(t => bigTiff || !Is64Bit(t)))
        {
            AssertIptc(type, Iptc);

            // LONG always holds four bytes of IPTC.
            if (type != ExifDataType.Long)
            {
                AssertIptc(type, Encode(type, bigEndian, Iptc.Select(b => b.ToString(CultureInfo.InvariantCulture)).ToArray()));
            }
        }

        void AssertIptc(ExifDataType type, byte[] value)
        {
            using Image image = LoadWithTheRightPixels(Build(bigTiff, bigEndian, (ExifTag.IPTC, type, value)));
            using Image saved = SaveAndLoad(image);

            foreach (IptcProfile iptc in new[] { image.Metadata.IptcProfile, image.Frames.RootFrame.Metadata.IptcProfile, saved.Metadata.IptcProfile })
            {
                Assert.True(iptc is not null, $"{type}: no profile");
                Assert.Equal("title", Assert.Single(iptc.GetValues(IptcTag.Name)).Value);
                Assert.Equal("anna", Assert.Single(iptc.GetValues(IptcTag.Byline)).Value);
            }
        }
    }

    // A complete JPEG file in each strip has its own tables, and its markers tell the color space. JPEGTables would change that.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_JpegTablesOfAnotherIntegerType_DoesNotChangeThePixels(bool bigEndian)
    {
        using Image<Rgb24> source = new(16, 16, new Rgb24(200, 40, 90));
        using MemoryStream stream = new();
        source.SaveAsJpeg(stream, new JpegEncoder { ColorType = JpegColorType.YCbCrRatio420 });
        byte[] strip = stream.ToArray();
        byte[] tables = GetTables(strip);

        using Image<Rgb24> expected = Load();
        foreach (ExifDataType type in new[] { ExifDataType.Short, ExifDataType.SignedShort, ExifDataType.Long, ExifDataType.Ifd })
        {
            using Image<Rgb24> actual = Load((ExifTag.JPEGTables, type, tables));

            Assert.Equal(expected[3, 3], actual[3, 3]);
            Assert.Contains(ExifTag.JPEGTables, actual.Frames.RootFrame.Metadata.ExifProfile.InvalidTags);
        }

        Image<Rgb24> Load(params (ExifTag Tag, ExifDataType Type, byte[] Value)[] entries) => Image.Load<Rgb24>(Build(
            false,
            bigEndian,
            strip,
            entries.Concat(new[]
            {
                Short(ExifTag.Compression, (int)TiffCompression.Jpeg),
                Short(ExifTag.PhotometricInterpretation, (int)TiffPhotometricInterpretation.Rgb),
                Short(ExifTag.SamplesPerPixel, 3),
                Short(ExifTag.BitsPerSample, 8, 8, 8),
            }).ToArray()));

        (ExifTag Tag, ExifDataType Type, byte[] Value) Short(ExifTag tag, params int[] values)
            => (tag, ExifDataType.Short, Encode(ExifDataType.Short, bigEndian, values.Select(v => v.ToString(CultureInfo.InvariantCulture)).ToArray()));
    }

    // Fractions are found by steps. These values need the most of them, or have none that fits.
    [Theory]
    [InlineData("NaN")]
    [InlineData("-Infinity")]
    [InlineData("-4.94065645841247E-324")]
    [InlineData("-1E-09")]
    [InlineData("-2147483647.4999998")]
    [InlineData("-1.6180339887498949")]
    public async Task Load_HostileFloatingPointValuesForASignedRationalTag_EndsQuickly(string value)
    {
        byte[] values = Encode(ExifDataType.DoubleFloat, false, Enumerable.Repeat(value, 2000).ToArray());
        byte[] tiff = Build(false, false, (ExifTag.Decode, ExifDataType.DoubleFloat, values), (ExifTag.WaterDepth, ExifDataType.DoubleFloat, values));

        await Task.Run(() => Image.Load(tiff).Dispose(), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
    }

    // The limit is 64 MiB and the length of the file. The entries share a value, so reading it takes only half of that.
    [Fact]
    public void Load_ConvertedValuesOverTheLimit_ThrowsInvalidImageContentException()
    {
        byte[] block = new byte[2 * 1024 * 1024];
        Array.Fill<byte>(block, 1);
        (ExifTag Tag, ExifDataType Type, byte[] Value)[] blocks = ByteBlockTags.Take(17).Select(tag => ((ExifTag)tag, ExifDataType.Short, block)).ToArray();
        byte[] numbers = new byte[9 * 1024 * 1024];

        foreach (byte[] tiff in new[] { Build(false, false, blocks), Build(false, false, (ExifTag.Decode, ExifDataType.Byte, numbers)) })
        {
            InvalidImageContentException exception = Assert.Throws<InvalidImageContentException>(() => Image.Identify(tiff));

            Assert.Equal("The metadata values are larger than the limit allows.", exception.Message);
        }
    }

    private static bool Is64Bit(ExifDataType type) => type is ExifDataType.Long8 or ExifDataType.SignedLong8 or ExifDataType.Ifd8;

    private static void AssertForEachContainer(ExifDataType type, Action<bool, bool> assert)
    {
        foreach (bool bigTiff in Is64Bit(type) ? new[] { true } : new[] { false, true })
        {
            assert(bigTiff, false);
            assert(bigTiff, true);
        }
    }

    private static Image LoadWithTheRightPixels(byte[] tiff)
    {
        Image<L8> image = Image.Load<L8>(tiff);
        Assert.All(Enumerable.Range(0, 256), i => Assert.Equal(i, image[i % 16, i / 16].PackedValue));
        return image;
    }

    private static Image SaveAndLoad(Image image)
    {
        using MemoryStream stream = new();
        image.SaveAsTiff(stream);
        stream.Position = 0;
        return Image.Load(stream);
    }

    /// <summary>
    /// Returns the DQT and DHT segments of a JPEG file between an SOI and an EOI marker, with an even length.
    /// </summary>
    private static byte[] GetTables(byte[] jpeg)
    {
        List<byte> tables = new() { 0xFF, 0xD8 };
        for (int i = 2; jpeg[i + 1] != 0xDA; i += 2 + (jpeg[i + 2] << 8) + jpeg[i + 3])
        {
            if (jpeg[i + 1] is 0xDB or 0xC4)
            {
                tables.AddRange(jpeg.Skip(i).Take(2 + (jpeg[i + 2] << 8) + jpeg[i + 3]));
            }
        }

        tables.AddRange(new byte[] { 0xFF, 0xD9 });
        tables.AddRange(new byte[(4 - (tables.Count % 4)) % 4]);
        return tables.ToArray();
    }

    private static byte[] Encode(ExifDataType type, bool bigEndian, params string[] values)
    {
        return values.SelectMany(v => EncodeOne(v)).ToArray();

        byte[] EncodeOne(string text)
        {
            CultureInfo culture = CultureInfo.InvariantCulture;
            switch (type)
            {
                case ExifDataType.Ascii:
                    return Encoding.ASCII.GetBytes(text + "\0");
                case ExifDataType.Rational:
                case ExifDataType.SignedRational:
                    return text.Split('/').Append("1").Take(2).SelectMany(part => Order(BitConverter.GetBytes((uint)long.Parse(part, culture)))).ToArray();
                case ExifDataType.SingleFloat:
                    return Order(BitConverter.GetBytes(float.Parse(text, culture)));
                case ExifDataType.DoubleFloat:
                    return Order(BitConverter.GetBytes(double.Parse(text, culture)));
                default:
                    ulong bits = text[0] == '-' ? unchecked((ulong)long.Parse(text, culture)) : ulong.Parse(text, culture);
                    return Order(BitConverter.GetBytes(bits).Take((int)ExifDataTypes.GetSize(type)).ToArray());
            }
        }

        byte[] Order(byte[] littleEndian) => bigEndian ? littleEndian.Reverse().ToArray() : littleEndian;
    }

    private static byte[] Build(bool bigTiff, bool bigEndian, params (ExifTag Tag, ExifDataType Type, byte[] Value)[] entries)
        => Build(bigTiff, bigEndian, Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(), entries);

    /// <summary>
    /// Writes a 16x16 image of one strip, which is gray unless the entries say something else. Entries with the same array
    /// share its place in the file.
    /// </summary>
    private static byte[] Build(bool bigTiff, bool bigEndian, byte[] strip, params (ExifTag Tag, ExifDataType Type, byte[] Value)[] entries)
    {
        int wordSize = bigTiff ? 8 : 4;
        int header = bigTiff ? 16 : 8;
        SortedDictionary<ushort, (ExifDataType Type, byte[] Value)> directory = new();
        foreach ((ExifTagValue tag, int value) in new[]
        {
            (ExifTagValue.ImageWidth, 16),
            (ExifTagValue.ImageLength, 16),
            (ExifTagValue.BitsPerSample, 8),
            (ExifTagValue.Compression, (int)TiffCompression.None),
            (ExifTagValue.PhotometricInterpretation, (int)TiffPhotometricInterpretation.BlackIsZero),
            (ExifTagValue.StripOffsets, header),
            (ExifTagValue.SamplesPerPixel, 1),
            (ExifTagValue.RowsPerStrip, 16),
            (ExifTagValue.StripByteCounts, strip.Length),
        })
        {
            directory[(ushort)tag] = (ExifDataType.Short, Number(value, 2));
        }

        foreach ((ExifTag tag, ExifDataType type, byte[] value) in entries)
        {
            directory[(ushort)tag] = (type, value);
        }

        int directoryOffset = header + strip.Length;
        int valueOffset = directoryOffset + (bigTiff ? 8 + (20 * directory.Count) + 8 : 2 + (12 * directory.Count) + 4);
        using MemoryStream stream = new();
        using MemoryStream largeValues = new();
        Dictionary<byte[], long> offsets = new();
        stream.Write(Encoding.ASCII.GetBytes(bigEndian ? "MM" : "II"));
        stream.Write(Number(bigTiff ? 43 : 42, 2));
        if (bigTiff)
        {
            stream.Write(Number(8, 2));
            stream.Write(Number(0, 2));
        }

        stream.Write(Number(directoryOffset, wordSize));
        stream.Write(strip);
        stream.Write(Number(directory.Count, bigTiff ? 8 : 2));
        foreach ((ushort tag, (ExifDataType type, byte[] value)) in directory)
        {
            stream.Write(Number(tag, 2));
            stream.Write(Number((int)type, 2));
            stream.Write(Number(value.Length / (int)ExifDataTypes.GetSize(type), wordSize));
            if (value.Length > wordSize)
            {
                if (!offsets.TryGetValue(value, out long offset))
                {
                    offset = valueOffset + largeValues.Length;
                    offsets.Add(value, offset);
                    largeValues.Write(value);
                }

                stream.Write(Number(offset, wordSize));
            }
            else
            {
                stream.Write(value);
                stream.Write(new byte[wordSize - value.Length]);
            }
        }

        stream.Write(Number(0, wordSize));
        largeValues.WriteTo(stream);
        return stream.ToArray();

        byte[] Number(long value, int size)
        {
            byte[] bytes = BitConverter.GetBytes(value).Take(size).ToArray();
            return bigEndian ? bytes.Reverse().ToArray() : bytes;
        }
    }
}
