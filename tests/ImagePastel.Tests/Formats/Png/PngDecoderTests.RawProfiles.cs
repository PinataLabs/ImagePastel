// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Png;

public partial class PngDecoderTests
{
    private const string Secret = "SECRET";

    private static readonly byte[] ExifTiff = CreateExif(Secret);

    private static readonly byte[] ExifWithHeader = [.. "Exif\0\0"u8, .. ExifTiff];

    private static readonly byte[] XmpBytes = Encoding.UTF8.GetBytes(XmpPacket);

    private static readonly byte[] XmpWithHeader = [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. XmpBytes];

    private static readonly byte[] IptcBytes = [0x1C, 2, 80, 0, 6, .. Encoding.ASCII.GetBytes(Secret)];

    private static readonly byte[] GrayIcc = IccProfileFactory.CreateGray(IccToneCurve.Linear).ToByteArray();

    public enum RawProfileKind
    {
        Exif,
        Xmp,
        Iptc,
        Icc,
    }

    [Theory]
    [InlineData("exif", RawProfileKind.Exif)]
    [InlineData("APP1", RawProfileKind.Exif)]
    [InlineData("APP1", RawProfileKind.Xmp)]
    [InlineData("exif", RawProfileKind.Xmp)]
    [InlineData("xmp", RawProfileKind.Xmp)]
    [InlineData("iptc", RawProfileKind.Iptc)]
    [InlineData("8bim", RawProfileKind.Iptc)]
    [InlineData("8bim", RawProfileKind.Xmp)]
    [InlineData("8bim", RawProfileKind.Icc)]
    [InlineData("icc", RawProfileKind.Icc)]
    [InlineData("icm", RawProfileKind.Icc)]
    [InlineData("ICM", RawProfileKind.Icc)]
    public void Decode_RawProfile_GivesTheProfileAndIsGoneWhenRemoved(string type, RawProfileKind kind)
    {
        byte[] data = kind switch
        {
            RawProfileKind.Exif => ExifWithHeader,
            RawProfileKind.Xmp => type == "8bim" ? ImageResource(0x0424, XmpBytes) : XmpWithHeader,
            RawProfileKind.Iptc => ImageResource(0x0404, IptcBytes),
            _ => type == "8bim" ? ImageResource(0x040F, GrayIcc) : GrayIcc,
        };

        foreach (byte[] chunk in RawProfileChunks(type, RawText(type, data)))
        {
            foreach (byte[] png in new[] { BuildGrayscalePng(chunk), BuildGrayscalePngWithTrailer(chunk) })
            {
                AssertOnlyProfile(Image.Identify(png).Metadata, kind);

                using Image<L8> image = Image.Load<L8>(png);
                AssertOnlyProfile(image.Metadata, kind);
                Assert.Equal(0x80, image[0, 0].PackedValue);

                ImageMetadata saved = Image.Identify(SaveAsPng(image)).Metadata;
                if (kind == RawProfileKind.Iptc)
                {
                    Assert.Null(saved.IptcProfile);
                    Assert.Empty(saved.GetPngMetadata().TextData);
                }
                else
                {
                    AssertOnlyProfile(saved, kind);
                }

                image.Metadata.ExifProfile = null;
                image.Metadata.XmpProfile = null;
                image.Metadata.IptcProfile = null;
                image.Metadata.IccProfile = null;

                Assert.DoesNotContain(
                    PngTestFileBuilder.ReadChunks(SaveAsPng(image)),
                    c => c.Type is "iTXt" or "zTXt" or "tEXt" or "eXIf" or "iCCP");
            }
        }
    }

    [Fact]
    public void Decode_RawIptc_IsKeptInAJpeg()
    {
        using Image image = Image.Load(BuildGrayscalePng(RawProfileChunk("iptc", IptcBytes)));
        using var jpeg = new MemoryStream();
        image.Save(jpeg, new JpegEncoder());

        Assert.Equal(Secret, Image.Identify(jpeg.ToArray()).Metadata.IptcProfile?.GetValues(IptcTag.Byline).Single().Value);
    }

    [Fact]
    public void Decode_RawImageResources_ReadsEachProfileAndDropsTheOthers()
    {
        byte[] resources =
        [
            .. ImageResource(0x03ED, new byte[16]),
            .. ImageResource(0x0404, IptcBytes),
            .. ImageResource(0x0424, XmpBytes),
            .. ImageResource(0x040F, GrayIcc),
            .. ImageResource(0x040C, new byte[33]),
        ];

        ImageMetadata metadata = Image.Identify(BuildGrayscalePng(RawProfileChunk("8bim", resources))).Metadata;

        Assert.Equal(IptcBytes, metadata.IptcProfile?.Data);
        Assert.Equal(XmpBytes, metadata.XmpProfile?.ToByteArray());
        Assert.Equal(GrayIcc, metadata.IccProfile?.ToByteArray());
        Assert.Empty(metadata.GetPngMetadata().TextData);
    }

    [Fact]
    public void Decode_RawExifWithoutTheExifHeader_ReadsProfile()
        => AssertOnlyProfile(Image.Identify(BuildGrayscalePng(RawProfileChunk("exif", ExifTiff))).Metadata, RawProfileKind.Exif);

    [Theory]
    [InlineData("\n{0}\n{1,8}\n{2}")]
    [InlineData("\n{0}\n{1}\n{2}")]
    [InlineData("{0}\n{1}\n{2}")]
    [InlineData("\n{0}\n\n{1,8}\n{2}")]
    [InlineData("\n{0}\n \r\n\n{1,8}\r\n{2}")]
    [InlineData("\n\n{1,8}\n{2}")]
    [InlineData("\n{0} {1}\n{2}")]
    [InlineData("\n{0}\n99999999999\n{2}")]
    [InlineData("\n{0}\n5000\n{2}")]
    [InlineData("\ngeneric profile\n{1,8}\n{2}")]
    public void Decode_RawProfileHeader_IsReadWhateverItsLayout(string layout)
    {
        foreach ((string type, RawProfileKind kind, byte[] data) in new[]
        {
            ("exif", RawProfileKind.Exif, ExifWithHeader),
            ("xmp", RawProfileKind.Xmp, XmpBytes),
            ("8bim", RawProfileKind.Iptc, ImageResource(0x0404, IptcBytes)),
        })
        {
            byte[] text = Encoding.ASCII.GetBytes(string.Format(layout, type, data.Length, Convert.ToHexString(data)));

            foreach (byte[] chunk in RawProfileChunks(type, text))
            {
                AssertOnlyProfile(Image.Identify(BuildGrayscalePng(chunk)).Metadata, kind);
            }
        }
    }

    [Fact]
    public void Decode_RawAndStandardProfiles_UsesTheStandardChunks()
    {
        byte[] standardIcc = IccProfileFactory.CreateGray(IccToneCurve.Srgb).ToByteArray();
        byte[] standardXmp = "<standard/>"u8.ToArray();
        byte[][] standard =
        [
            PngTestFileBuilder.Chunk("eXIf", CreateExif("standard")),
            XmpChunk(standardXmp, false),
            PngTestFileBuilder.EmbeddedProfile(standardIcc),
        ];
        byte[][] raw =
        [
            RawProfileChunk("APP1", ExifWithHeader),
            RawProfileChunk("exif", XmpWithHeader),
            RawProfileChunk("icc", GrayIcc),
            RawProfileChunk("8bim", [.. ImageResource(0x0424, XmpBytes), .. ImageResource(0x040F, GrayIcc)]),
        ];

        foreach (byte[] png in new[] { BuildGrayscalePng([.. standard, .. raw]), BuildGrayscalePng([.. raw, .. standard]) })
        {
            ImageMetadata metadata = Image.Identify(png).Metadata;

            Assert.Equal("standard", metadata.ExifProfile.GetValue(ExifTag.Artist).Value);
            Assert.Single(metadata.ExifProfile.Values);
            Assert.Equal(standardXmp, metadata.XmpProfile.ToByteArray());
            Assert.Equal(standardIcc, metadata.IccProfile.ToByteArray());
            Assert.Empty(metadata.GetPngMetadata().TextData);
        }
    }

    // The type of an unknown tag comes from the file, so the value of one chunk cannot be set on that of the other.
    [Fact]
    public void Decode_RawAndStandardExifWithOtherTypes_UsesTheStandardChunk()
    {
        byte[] standard = PngTestFileBuilder.Chunk("eXIf", UnknownTagExif(type: 3));
        byte[] raw = RawProfileChunk("exif", [.. "Exif\0\0"u8, .. UnknownTagExif(type: 4)]);

        foreach (byte[] png in new[] { BuildGrayscalePng(standard, raw), BuildGrayscalePng(raw, standard) })
        {
            Assert.Equal(ExifDataType.Short, Assert.Single(Image.Identify(png).Metadata.ExifProfile.Values).DataType);
        }
    }

    [Fact]
    public void Decode_RawIccProfile_LosesToEachStandardColorChunk()
    {
        byte[] gray = RawProfileChunk("icc", GrayIcc);
        byte[] chromaticities = PngTestFileBuilder.Chromaticities(31270, 32900, 64000, 33000, 30000, 60000, 15000, 6000);
        byte[] gamma = PngTestFileBuilder.Gamma(45455);

        foreach (byte[][] standard in new[]
        {
            new[] { PngTestFileBuilder.StandardRgb() },
            new[] { PngTestFileBuilder.Cicp(1, 13) },
            new[] { gamma, chromaticities },
        })
        {
            byte[] expected = Image.Identify(BuildGrayscalePng(standard)).Metadata.IccProfile?.ToByteArray();

            Assert.Equal(expected, Image.Identify(BuildGrayscalePng([.. standard, gray])).Metadata.IccProfile?.ToByteArray());
            Assert.Equal(expected, Image.Identify(BuildGrayscalePng([gray, .. standard])).Metadata.IccProfile?.ToByteArray());
        }

        Assert.Equal(GrayIcc, Image.Identify(BuildGrayscalePng(gamma, gray)).Metadata.IccProfile?.ToByteArray());
    }

    [Fact]
    public void Decode_UnusableRawIccProfile_IsIgnored()
    {
        byte[] wrongSize = (byte[])GrayIcc.Clone();
        BinaryPrimitives.WriteInt32BigEndian(wrongSize, wrongSize.Length + 1);
        byte[][] unusable =
        [
            [],
            [1, 2, 3],
            new byte[200],
            GrayIcc[..^1],
            wrongSize,
            IccProfileFactory.CreateDisplayP3().ToByteArray(),
        ];

        foreach (byte[] profile in unusable)
        {
            foreach (byte[] data in new[] { profile, ImageResource(0x040F, profile) })
            {
                byte[] png = BuildGrayscalePng(RawProfileChunk(data == profile ? "icc" : "8bim", data));
                using Image<L8> image = Image.Load<L8>(png, new PngDecoder { ColorProfileConversion = ColorProfileConversion.ToSrgb });

                Assert.Null(image.Metadata.IccProfile);
                Assert.Empty(image.Metadata.GetPngMetadata().TextData);
                Assert.Equal(0x80, image[0, 0].PackedValue);
            }
        }
    }

    [Fact]
    public void Decode_RawIccProfile_ConvertsThePixelsOnlyWhenAsked()
    {
        byte[] raw = BuildGrayscalePng(RawProfileChunk("icc", GrayIcc));
        byte[] standard = BuildGrayscalePng(PngTestFileBuilder.EmbeddedProfile(GrayIcc));

        Assert.Equal(0x80, Pixel(raw, ColorProfileConversion.None));
        Assert.NotEqual(0x80, Pixel(standard, ColorProfileConversion.ToSrgb));
        Assert.Equal(Pixel(standard, ColorProfileConversion.ToSrgb), Pixel(raw, ColorProfileConversion.ToSrgb));

        static byte Pixel(byte[] png, ColorProfileConversion conversion)
        {
            using Image<L8> image = Image.Load<L8>(png, new PngDecoder { ColorProfileConversion = conversion });
            return image[0, 0].PackedValue;
        }
    }

    [Fact]
    public void Decode_DamagedStandardXmp_DoesNotReplaceACompletePacket()
    {
        byte[] compressed = PngTestFileBuilder.Zlib(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 500).Select(i => $"<a{i}/>"))));
        byte[] cutShort = InternationalTextChunk(XmpKeyword, 1, compressed[..(compressed.Length / 2)]);
        byte[][] damagedChunks = [XmpChunk([], false), XmpChunk([], true), cutShort];
        byte[][] completeChunks =
        [
            LegacyXmpChunk("tEXt", false, XmpKeyword, XmpBytes),
            LegacyXmpChunk("zTXt", true, RawXmpKeyword, XmpBytes),
            XmpChunk(XmpBytes, true),
        ];

        foreach (byte[] damaged in damagedChunks)
        {
            foreach (byte[] complete in completeChunks)
            {
                foreach (byte[] png in new[] { BuildGrayscalePng(damaged, complete), BuildGrayscalePng(complete, damaged) })
                {
                    Assert.Equal(XmpBytes, Image.Identify(png).Metadata.XmpProfile?.ToByteArray());
                }
            }
        }
    }

    [Theory]
    [InlineData("exif")]
    [InlineData("APP1")]
    [InlineData("iptc")]
    [InlineData("8bim")]
    [InlineData("icc")]
    [InlineData("xmp")]
    public void Decode_DamagedRawProfile_NeverFailsAndIsNotKeptAsText(string type)
    {
        byte[] resources = [.. ImageResource(0x0404, IptcBytes), .. ImageResource(0x0424, XmpBytes), .. ImageResource(0x040F, GrayIcc)];
        byte[] data = type switch
        {
            "exif" => ExifWithHeader,
            "APP1" or "xmp" => XmpWithHeader,
            "icc" => GrayIcc,
            _ => resources,
        };
        byte[] text = RawText(type, data);

        for (int length = 0; length < text.Length; length++)
        {
            byte[] changed = (byte[])text.Clone();
            changed[length] = (byte)'f';
            foreach (byte[] damaged in new[] { text[..length], changed })
            {
                using Image<L8> image = Image.Load<L8>(BuildGrayscalePng(PngTestFileBuilder.Chunk("tEXt", [.. Encoding.ASCII.GetBytes($"Raw profile type {type}"), 0, .. damaged])));

                Assert.Equal(0x80, image[0, 0].PackedValue);
                Assert.Empty(image.Metadata.GetPngMetadata().TextData);
            }
        }
    }

    [Fact]
    public void Decode_OtherRawProfile_StaysText()
    {
        PngTextData text = Assert.Single(Image.Identify(BuildGrayscalePng(RawProfileChunk("other", [1, 2]))).Metadata.GetPngMetadata().TextData);

        Assert.Equal("Raw profile type other", text.Keyword);
        Assert.Equal("\nother\n       2\n0102\n", text.Value);
    }

    private static void AssertOnlyProfile(ImageMetadata metadata, RawProfileKind kind)
    {
        Assert.Equal(kind == RawProfileKind.Exif ? Secret : null, metadata.ExifProfile?.GetValue(ExifTag.Artist)?.Value);
        Assert.Equal(kind == RawProfileKind.Xmp ? XmpBytes : null, metadata.XmpProfile?.ToByteArray());
        Assert.Equal(kind == RawProfileKind.Iptc ? Secret : null, metadata.IptcProfile?.GetValues(IptcTag.Byline).Single().Value);
        Assert.Equal(kind == RawProfileKind.Icc ? GrayIcc : null, metadata.IccProfile?.ToByteArray());
        Assert.Empty(metadata.GetPngMetadata().TextData);
    }

    private static byte[] CreateExif(string artist)
    {
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Artist, artist);
        return exif.ToByteArray();
    }

    // One entry with a tag the library has no type for, and the value 7 in the entry.
    private static byte[] UnknownTagExif(byte type)
        => [.. "II*\0"u8, 8, 0, 0, 0, 1, 0, 0x00, 0xC0, type, 0, 1, 0, 0, 0, 7, 0, 0, 0, 0, 0, 0, 0];

    private static byte[] ImageResource(ushort id, byte[] data)
    {
        byte[] header = new byte[12];
        "8BIM"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), id);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8), data.Length);
        return [.. header, .. data, .. new byte[data.Length % 2]];
    }

    private static byte[] RawText(string name, byte[] data)
    {
        var lines = Convert.ToHexString(data).ToLowerInvariant().Chunk(72).Select(line => new string(line));
        return Encoding.ASCII.GetBytes($"\n{name}\n{data.Length,8}\n{string.Join('\n', lines)}\n");
    }

    private static byte[] RawProfileChunk(string type, byte[] data) => RawProfileChunks(type, RawText(type, data))[0];

    private static byte[][] RawProfileChunks(string type, byte[] text)
    {
        byte[] keyword = Encoding.ASCII.GetBytes($"Raw profile type {type}");
        byte[] compressed = PngTestFileBuilder.Zlib(text);
        return
        [
            PngTestFileBuilder.Chunk("tEXt", [.. keyword, 0, .. text]),
            PngTestFileBuilder.Chunk("zTXt", [.. keyword, 0, 0, .. compressed]),
            PngTestFileBuilder.Chunk("iTXt", [.. keyword, 0, 0, 0, 0, 0, .. text]),
            PngTestFileBuilder.Chunk("iTXt", [.. keyword, 0, 1, 0, 0, 0, .. compressed]),
        ];
    }

    private static byte[] BuildGrayscalePngWithTrailer(byte[] chunk)
        => PngTestFileBuilder.Build(
            PngTestFileBuilder.Header(1, 1, 8, PngColorType.Grayscale),
            PngTestFileBuilder.Chunk("IDAT", PngTestFileBuilder.Zlib([0, 0x80])),
            chunk,
            PngTestFileBuilder.End());
}
