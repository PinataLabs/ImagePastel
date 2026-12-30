// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Png;

public partial class PngDecoderTests
{
    private const string XmpKeyword = "XML:com.adobe.xmp";

    private const string RawXmpKeyword = "Raw profile type xmp";

    public static readonly TheoryData<string, bool, string> LegacyXmpChunks = new()
    {
        { "tEXt", false, XmpKeyword },
        { "zTXt", true, XmpKeyword },
        { "tEXt", false, RawXmpKeyword },
        { "zTXt", true, RawXmpKeyword },
        { "iTXt", false, RawXmpKeyword },
        { "iTXt", true, RawXmpKeyword },
    };

    [Theory]
    [MemberData(nameof(LegacyXmpChunks))]
    public void Decode_LegacyXmp_GivesTheSameProfileAsTheStandardChunk(string type, bool compressed, string keyword)
    {
        foreach (Encoding encoding in new[] { new UTF8Encoding(false), Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            byte[] xmp = [.. encoding.GetPreamble(), .. encoding.GetBytes(XmpPacket)];
            byte[] png = BuildGrayscalePng(LegacyXmpChunk(type, compressed, keyword, xmp));

            using (Image image = Image.Load(png))
            {
                Assert.Equal(xmp, image.Metadata.XmpProfile?.ToByteArray());
                Assert.Empty(image.Metadata.GetPngMetadata().TextData);
            }

            IImageInfo info = Image.Identify(png);
            Assert.Equal(xmp, info.Metadata.XmpProfile?.ToByteArray());
            Assert.Empty(info.Metadata.GetPngMetadata().TextData);
        }
    }

    [Theory]
    [MemberData(nameof(LegacyXmpChunks))]
    public void Decode_LegacyAndStandardXmp_UsesTheStandardChunk(string type, bool compressed, string keyword)
    {
        byte[] standard = "<standard/>"u8.ToArray();
        byte[] standardChunk = XmpChunk(standard, false);
        byte[] legacyChunk = LegacyXmpChunk(type, compressed, keyword, "<legacy/>"u8.ToArray());

        foreach (byte[] png in new[] { BuildGrayscalePng(standardChunk, legacyChunk), BuildGrayscalePng(legacyChunk, standardChunk) })
        {
            using Image image = Image.Load(png);

            Assert.Equal(standard, image.Metadata.XmpProfile?.ToByteArray());
            Assert.Empty(image.Metadata.GetPngMetadata().TextData);
        }
    }

    [Theory]
    [MemberData(nameof(LegacyXmpChunks))]
    public void Save_LegacyXmp_IsKeptUnlessRemoved(string type, bool compressed, string keyword)
    {
        byte[] xmp = Encoding.UTF8.GetBytes(XmpPacket);
        using Image image = Image.Load(BuildGrayscalePng(LegacyXmpChunk(type, compressed, keyword, xmp)));

        using (var jpeg = new MemoryStream())
        {
            image.Save(jpeg, new JpegEncoder());
            Assert.Equal(xmp, Image.Identify(jpeg.ToArray()).Metadata.XmpProfile?.ToByteArray());
        }

        Assert.Equal(xmp, Image.Identify(SaveAsPng(image)).Metadata.XmpProfile?.ToByteArray());

        image.Metadata.XmpProfile = null;

        Assert.DoesNotContain(
            PngTestFileBuilder.ReadChunks(SaveAsPng(image)),
            chunk => chunk.Type is "iTXt" or "zTXt" or "tEXt");
    }

    [Theory]
    [InlineData("\nxmp\n       4\n3c612f3e\n", "<a/>")]
    [InlineData("\nxmp\n4\n3C612F3E", "<a/>")]
    [InlineData("\r\nxmp\r\n       4\r\n3c61\r\n2f3e\r\n", "<a/>")]
    [InlineData("\nxmp\n       4\n3c6\n12 f3e\n", "<a/>")]
    [InlineData("\nxmp\n       2\n3c612f3e\n", "<a/>")]
    [InlineData("\nxmp\n    5000\n3c612f3e\n", "<a/>")]
    [InlineData("\nxmp\n2147483647\n3c612f3e\n", "<a/>")]
    [InlineData("\nxmp\n99999999999\n3c612f3e\n", "<a/>")]
    [InlineData("\nxmp\n      -1\n3c612f3e\n", "<a/>")]
    [InlineData("\nxmp\n       4\n3c612f3\n", "<a/")]
    [InlineData("\nxmp\n       4\n3c61zz3e\n", "<a")]
    [InlineData("\nxmp\n       4\n3c61\u01303e\n", "<a")]
    [InlineData("\nxmp\n       4\nzz\n", null)]
    [InlineData("\nxmp\n       4\n", null)]
    [InlineData("\nxmp\n       4", null)]
    [InlineData("\nxmp", null)]
    [InlineData("\n", null)]
    [InlineData("", null)]
    public void Decode_RawXmpText_GivesTheBytesUpToTheFirstDamage(string text, string expected)
    {
        byte[] png = BuildGrayscalePng(InternationalTextChunk(RawXmpKeyword, 0, Encoding.UTF8.GetBytes(text)));

        using Image<L8> image = Image.Load<L8>(png);

        Assert.Equal(expected, image.Metadata.XmpProfile is { } xmp ? Encoding.UTF8.GetString(xmp.ToByteArray()) : null);
        Assert.Empty(image.Metadata.GetPngMetadata().TextData);
        Assert.Equal(0x80, image[0, 0].PackedValue);
    }

    [Fact]
    public void Decode_UnreadableLegacyXmp_DoesNotHideALaterOne()
    {
        byte[] xmp = Encoding.UTF8.GetBytes(XmpPacket);
        byte[] png = BuildGrayscalePng(
            LegacyXmpChunk("tEXt", false, XmpKeyword, []),
            LegacyXmpChunk("tEXt", false, RawXmpKeyword, []),
            LegacyXmpChunk("tEXt", false, XmpKeyword, xmp),
            LegacyXmpChunk("tEXt", false, XmpKeyword, "<later/>"u8.ToArray()));

        using Image image = Image.Load(png);

        Assert.Equal(xmp, image.Metadata.XmpProfile?.ToByteArray());
        Assert.Empty(image.Metadata.GetPngMetadata().TextData);
    }

    private static byte[] LegacyXmpChunk(string type, bool compressed, string keyword, byte[] xmp)
    {
        byte[] text = keyword == RawXmpKeyword ? RawXmpText(xmp) : xmp;
        text = compressed ? PngTestFileBuilder.Zlib(text) : text;
        return type switch
        {
            "tEXt" => PngTestFileBuilder.Chunk(type, [.. Encoding.Latin1.GetBytes(keyword), 0, .. text]),
            "zTXt" => PngTestFileBuilder.Chunk(type, [.. Encoding.Latin1.GetBytes(keyword), 0, 0, .. text]),
            _ => InternationalTextChunk(keyword, compressed ? (byte)1 : (byte)0, text),
        };
    }

    private static byte[] RawXmpText(byte[] xmp)
    {
        var lines = Convert.ToHexString(xmp).ToLowerInvariant().Chunk(72).Select(line => new string(line));
        return Encoding.ASCII.GetBytes($"\nxmp\n{xmp.Length,8}\n{string.Join('\n', lines)}\n");
    }
}
