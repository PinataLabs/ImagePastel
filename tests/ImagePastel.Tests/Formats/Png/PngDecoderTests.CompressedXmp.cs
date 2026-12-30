// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Text;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Png;

public partial class PngDecoderTests
{
    private const string XmpPacket = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><a>h\u00E9llo \u4E16</a></x:xmpmeta>";

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    public void Decode_CompressedXmp_GivesTheSameProfileAsUncompressed(string encodingName)
    {
        Encoding encoding = Encoding.GetEncoding(encodingName);
        byte[] xmp = [.. encoding.GetPreamble(), .. encoding.GetBytes(XmpPacket)];

        foreach (bool compressed in new[] { false, true })
        {
            byte[] png = BuildGrayscalePng(XmpChunk(xmp, compressed));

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
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Decode_TwoXmpChunks_KeepsTheLast(bool firstCompressed, bool secondCompressed)
    {
        byte[] first = "<first/>"u8.ToArray();
        byte[] second = "<second/>"u8.ToArray();
        byte[] png = BuildGrayscalePng(XmpChunk(first, firstCompressed), XmpChunk(second, secondCompressed));

        using Image image = Image.Load(png);

        Assert.Equal(second, image.Metadata.XmpProfile?.ToByteArray());
        Assert.Empty(image.Metadata.GetPngMetadata().TextData);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFF, 1, 2, 3 })]
    [InlineData(new byte[] { 0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF })]
    public void Decode_CorruptCompressedXmp_IsIgnored(byte[] corrupt)
    {
        byte[] xmp = Encoding.UTF8.GetBytes(XmpPacket);
        byte[] corruptChunk = InternationalTextChunk("XML:com.adobe.xmp", 1, corrupt);

        using (Image<L8> image = Image.Load<L8>(BuildGrayscalePng(corruptChunk)))
        {
            Assert.Null(image.Metadata.XmpProfile);
            Assert.Empty(image.Metadata.GetPngMetadata().TextData);
            Assert.Equal(0x80, image[0, 0].PackedValue);
        }

        using (Image image = Image.Load(BuildGrayscalePng(XmpChunk(xmp, false), corruptChunk)))
        {
            Assert.Equal(xmp, image.Metadata.XmpProfile?.ToByteArray());
        }
    }

    [Fact]
    public void Decode_OtherCompressedInternationalText_StaysText()
    {
        byte[] png = BuildGrayscalePng(InternationalTextChunk("Comment", 1, PngTestFileBuilder.Zlib(Encoding.UTF8.GetBytes(XmpPacket))));

        using Image image = Image.Load(png);

        Assert.Null(image.Metadata.XmpProfile);
        Assert.Equal(
            new PngTextData("Comment", XmpPacket, string.Empty, string.Empty),
            Assert.Single(image.Metadata.GetPngMetadata().TextData));
    }

    [Fact]
    public void Save_CompressedXmp_IsKeptUnlessRemoved()
    {
        byte[] xmp = Encoding.UTF8.GetBytes(XmpPacket);
        using Image image = Image.Load(BuildGrayscalePng(XmpChunk(xmp, true)));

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

    private static byte[] SaveAsPng(Image image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    private static byte[] XmpChunk(byte[] xmp, bool compressed)
        => InternationalTextChunk("XML:com.adobe.xmp", compressed ? (byte)1 : (byte)0, compressed ? PngTestFileBuilder.Zlib(xmp) : xmp);

    private static byte[] InternationalTextChunk(string keyword, byte compressionFlag, byte[] text)
        => PngTestFileBuilder.Chunk("iTXt", [.. Encoding.Latin1.GetBytes(keyword), 0, compressionFlag, 0, 0, 0, .. text]);
}
