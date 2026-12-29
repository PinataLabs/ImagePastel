// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Gif;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.Xmp;

public class XmpProfileTests
{
    private static GifDecoder GifDecoder => new() { IgnoreMetadata = false };

    private static JpegDecoder JpegDecoder => new() { IgnoreMetadata = false };

    private static PngDecoder PngDecoder => new() { IgnoreMetadata = false };

    private static TiffDecoder TiffDecoder => new() { IgnoreMetadata = false };

    private static WebpDecoder WebpDecoder => new() { IgnoreMetadata = false };

    [Theory]
    [WithFile(TestImages.Gif.Receipt, PixelTypes.Rgba32)]
    public async Task ReadXmpMetadata_FromGif_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = await provider.GetImageAsync(GifDecoder))
        {
            XmpProfile actual = image.Metadata.XmpProfile ?? image.Frames.RootFrame.Metadata.XmpProfile;
            XmpProfileContainsExpectedValues(actual);
        }
    }

    [Theory]
    [WithFile(TestImages.Jpeg.Baseline.Lake, PixelTypes.Rgba32)]
    [WithFile(TestImages.Jpeg.Baseline.Metadata, PixelTypes.Rgba32)]
    [WithFile(TestImages.Jpeg.Baseline.ExtendedXmp, PixelTypes.Rgba32)]
    public async Task ReadXmpMetadata_FromJpg_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = await provider.GetImageAsync(JpegDecoder))
        {
            XmpProfile actual = image.Metadata.XmpProfile ?? image.Frames.RootFrame.Metadata.XmpProfile;
            XmpProfileContainsExpectedValues(actual);
        }
    }

    [Theory]
    [WithFile(TestImages.Png.XmpColorPalette, PixelTypes.Rgba32)]
    public async Task ReadXmpMetadata_FromPng_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = await provider.GetImageAsync(PngDecoder))
        {
            XmpProfile actual = image.Metadata.XmpProfile ?? image.Frames.RootFrame.Metadata.XmpProfile;
            XmpProfileContainsExpectedValues(actual);
        }
    }

    [Theory]
    [WithFile(TestImages.Tiff.SampleMetadata, PixelTypes.Rgba32)]
    public async Task ReadXmpMetadata_FromTiff_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = await provider.GetImageAsync(TiffDecoder))
        {
            XmpProfile actual = image.Metadata.XmpProfile ?? image.Frames.RootFrame.Metadata.XmpProfile;
            XmpProfileContainsExpectedValues(actual);
        }
    }

    [Theory]
    [WithFile(TestImages.Webp.Lossy.WithXmp, PixelTypes.Rgba32)]
    public async Task ReadXmpMetadata_FromWebp_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = await provider.GetImageAsync(WebpDecoder))
        {
            XmpProfile actual = image.Metadata.XmpProfile ?? image.Frames.RootFrame.Metadata.XmpProfile;
            XmpProfileContainsExpectedValues(actual);
        }
    }

    [Fact]
    public void XmpProfile_ToFromByteArray_ReturnsClone()
    {
        // arrange
        XmpProfile profile = CreateMinimalXmlProfile();
        byte[] original = profile.ToByteArray();

        // act
        byte[] actual = profile.ToByteArray();

        // assert
        Assert.False(ReferenceEquals(original, actual));
    }

    [Fact]
    public void XmpProfile_CloneIsDeep()
    {
        // arrange
        XmpProfile profile = CreateMinimalXmlProfile();
        byte[] original = profile.ToByteArray();

        // act
        XmpProfile clone = profile.DeepClone();
        byte[] actual = clone.ToByteArray();

        // assert
        Assert.False(ReferenceEquals(original, actual));
    }

    [Fact]
    public void WritingGif_PreservesXmpProfile()
    {
        // arrange
        var image = new Image<Rgba32>(1, 1);
        XmpProfile original = CreateMinimalXmlProfile();
        image.Metadata.XmpProfile = original;
        var encoder = new GifEncoder();

        // act
        using Image<Rgba32> reloadedImage = WriteAndRead(image, encoder);

        // assert
        XmpProfile actual = reloadedImage.Metadata.XmpProfile ?? reloadedImage.Frames.RootFrame.Metadata.XmpProfile;
        XmpProfileContainsExpectedValues(actual);
        Assert.Equal(original.Data, actual.Data);
    }

    [Fact]
    public void WritingJpeg_PreservesXmpProfile()
    {
        // arrange
        var image = new Image<Rgba32>(1, 1);
        XmpProfile original = CreateMinimalXmlProfile();
        image.Metadata.XmpProfile = original;
        var encoder = new JpegEncoder();

        // act
        using Image<Rgba32> reloadedImage = WriteAndRead(image, encoder);

        // assert
        XmpProfile actual = reloadedImage.Metadata.XmpProfile ?? reloadedImage.Frames.RootFrame.Metadata.XmpProfile;
        XmpProfileContainsExpectedValues(actual);
        Assert.Equal(original.Data, actual.Data);
    }

    [Fact]
    public async Task WritingJpeg_PreservesExtendedXmpProfile()
    {
        // arrange
        var provider = TestImageProvider<Rgba32>.File(TestImages.Jpeg.Baseline.ExtendedXmp);
        using Image<Rgba32> image = await provider.GetImageAsync(JpegDecoder);
        XmpProfile original = image.Metadata.XmpProfile;
        var encoder = new JpegEncoder();

        // act
        using Image<Rgba32> reloadedImage = WriteAndRead(image, encoder);

        // assert
        XmpProfile actual = reloadedImage.Metadata.XmpProfile ?? reloadedImage.Frames.RootFrame.Metadata.XmpProfile;
        XmpProfileContainsExpectedValues(actual);
        Assert.Equal(original.Data, actual.Data);
    }

    [Fact]
    public void WritingPng_PreservesXmpProfile()
    {
        // arrange
        var image = new Image<Rgba32>(1, 1);
        XmpProfile original = CreateMinimalXmlProfile();
        image.Metadata.XmpProfile = original;
        var encoder = new PngEncoder();

        // act
        using Image<Rgba32> reloadedImage = WriteAndRead(image, encoder);

        // assert
        XmpProfile actual = reloadedImage.Metadata.XmpProfile ?? reloadedImage.Frames.RootFrame.Metadata.XmpProfile;
        XmpProfileContainsExpectedValues(actual);
        Assert.Equal(original.Data, actual.Data);
    }

    [Fact]
    public void WritingTiff_PreservesXmpProfile()
    {
        // arrange
        var image = new Image<Rgba32>(1, 1);
        XmpProfile original = CreateMinimalXmlProfile();
        image.Frames.RootFrame.Metadata.XmpProfile = original;
        var encoder = new TiffEncoder();

        // act
        using Image<Rgba32> reloadedImage = WriteAndRead(image, encoder);

        // assert
        XmpProfile actual = reloadedImage.Metadata.XmpProfile ?? reloadedImage.Frames.RootFrame.Metadata.XmpProfile;
        XmpProfileContainsExpectedValues(actual);
        Assert.Equal(original.Data, actual.Data);
    }

    [Fact]
    public void WritingWebp_PreservesXmpProfile()
    {
        // arrange
        var image = new Image<Rgba32>(1, 1);
        XmpProfile original = CreateMinimalXmlProfile();
        image.Metadata.XmpProfile = original;
        var encoder = new WebpEncoder();

        // act
        using Image<Rgba32> reloadedImage = WriteAndRead(image, encoder);

        // assert
        XmpProfile actual = reloadedImage.Metadata.XmpProfile ?? reloadedImage.Frames.RootFrame.Metadata.XmpProfile;
        XmpProfileContainsExpectedValues(actual);
        Assert.Equal(original.Data, actual.Data);
    }

    [Fact]
    public void GetDocument_NullData_ReturnsNull() => Assert.Null(new XmpProfile().GetDocument());

    [Theory]
    [InlineData("")]
    [InlineData("<a>")]
    [InlineData("<a></b>")]
    [InlineData("<a>&undefined;</a>")]
    public void GetDocument_MalformedXml_Throws(string xml)
        => Assert.Throws<XmlException>(() => CreateProfile(xml).GetDocument());

    [Theory]
    [InlineData("<a>\n  <b> </b>\t<c xml:space='preserve'> <d/> </c>\r\n  text  <e/>\n</a>")]
    [InlineData("\uFEFF<?xpacket begin='\uFEFF'?><!-- c --><x:a xmlns:x='u' x:b='1&#10;2'><![CDATA[ <z> ]]>&lt;</x:a><?xpacket end='w'?>  \n")]
    public void GetDocument_WithinDepthLimit_MatchesXDocumentLoad(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        using var reader = new StreamReader(stream, Encoding.UTF8);
        XDocument expected = XDocument.Load(reader);

        XDocument actual = CreateProfile(xml).GetDocument();

        Assert.True(XNode.DeepEquals(expected, actual));
        Assert.Equal(expected.ToString(SaveOptions.DisableFormatting), actual.ToString(SaveOptions.DisableFormatting));
    }

    [Fact]
    public void GetDocument_AtDepthLimit_Loads()
    {
        XDocument document = CreateProfile(NestedXml(256, "text")).GetDocument();

        Assert.Equal(256, document.Descendants().Count());
        Assert.Equal("text", document.Root.Value);
    }

    [Theory]
    [InlineData(257)]
    [InlineData(100_000)]
    public void GetDocument_AboveDepthLimit_Throws(int depth)
    {
        XmlException exception = Assert.Throws<XmlException>(() => CreateProfile(NestedXml(depth)).GetDocument());

        Assert.Contains("256", exception.Message);
    }

    [Fact]
    public void GetDocument_AboveDepthLimit_StopsBeforeLaterContent()
    {
        string xml = string.Concat(Enumerable.Repeat("<a>", 257)) + "</malformed>";

        XmlException exception = Assert.Throws<XmlException>(() => CreateProfile(xml).GetDocument());

        Assert.Contains("256", exception.Message);
    }

    [Theory]
    [InlineData("<!DOCTYPE a><a/>")]
    [InlineData("<!DOCTYPE a SYSTEM 'a.dtd'><a/>")]
    [InlineData("<!DOCTYPE a [<!ENTITY t 'text'><!ENTITY e ' <b c=\"&t;\">&t;</b> '>]><a>&e; <d/>&e;</a>")]
    [InlineData("<!DOCTYPE a [<!ATTLIST a b CDATA 'default'>]><a/>")]
    [InlineData("\uFEFF<?xpacket begin='\uFEFF'?><!-- c -->\n<!DOCTYPE a><a/>")]
    public void GetDocument_DocumentTypeDeclaration_Throws(string xml)
        => Assert.Throws<XmlException>(() => CreateProfile(xml).GetDocument());

    [Fact]
    public void GetDocument_ManyDefaultAttributes_Throws()
    {
        const int count = 4000;
        string attributes = string.Concat(Enumerable.Range(0, count).Select(i => $"a{i} CDATA ''\n"));
        string elements = string.Concat(Enumerable.Repeat("<b/>", count));
        XmpProfile profile = CreateProfile($"<!DOCTYPE a [<!ATTLIST b {attributes}>]><a>{elements}</a>");

        Assert.Throws<XmlException>(() => profile.GetDocument());
    }

    [Theory]
    [InlineData("<x:a xmlns:x='{0}'/>")]
    [InlineData("<a xmlns='{0}'/>")]
    [InlineData("<a xmlns:x='{0}' b='' x:c=''/>")]
    [InlineData("<a xmlns:x='{0}'><b/><b c='' x:d=''/></a>")]
    public void GetDocument_NamespaceLength_IsLimited(string format)
    {
        foreach (Encoding encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            string xml = string.Format(format, new string('n', 1024));
            XDocument document = CreateProfile(xml, encoding).GetDocument();
            Assert.True(XNode.DeepEquals(XDocument.Parse(xml), document));

            XmpProfile profile = CreateProfile(string.Format(format, new string('n', 1025)), encoding);
            XmlException exception = Assert.Throws<XmlException>(() => profile.GetDocument());
            Assert.Contains("1024", exception.Message);
        }
    }

    [Fact]
    public void GetDocument_UnusedLongNamespace_Loads()
    {
        string xml = $"<a xmlns:x='{new string('n', 1025)}'><b/></a>";

        Assert.True(XNode.DeepEquals(XDocument.Parse(xml), CreateProfile(xml).GetDocument()));
    }

    [Fact]
    public void GetDocument_LongNamespaceUsedAlternately_Throws()
    {
        string elements = string.Concat(Enumerable.Repeat("<x:a/><b/>", 50_000));
        XmpProfile profile = CreateProfile($"<a xmlns:x='{new string('n', 500_000)}'>{elements}</a>");

        XmlException exception = Assert.Throws<XmlException>(() => profile.GetDocument());

        Assert.Contains("1024", exception.Message);
    }

    [Fact]
    public void GetDocument_SmallJxlWithLongNamespace_Throws()
    {
        // The compressed XMP box expands to 1 MB, half of which is one namespace URI.
        byte[] file = Convert.FromBase64String(
            "AAAADEpYTCANCocKAAAAFGZ0eXBqeGwgAAAAAGp4bCAAAAAqanhsY/8KABCQFDcCABOIAgBMALWf4CWMzfbCICGhkBgbDLFGJQkAAABQ" +
            "YnJvYnhtbCBfPUKP31lgt6a18ojB3SXzWjEUPClXZ9cnOj0++iUMLg5swGngEshKk9hgeCOwwUtiaeF02ZgHRcgaNB9YzIM55RWDAQ==");
        IImageInfo info = Image.Identify(file);

        XmlException exception = Assert.Throws<XmlException>(() => info.Metadata.XmpProfile.GetDocument());

        Assert.Contains("1024", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0")]
    [InlineData("\u000F")]
    [InlineData("\0\u000F\0\0")]
    [InlineData(" \n\0\0")]
    public void GetDocument_PaddingAtEnd_IsIgnored(string padding)
    {
        const string xml = "<x>\u0F00<a>one</a><b>\u0100</b></x>";

        foreach (Encoding encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            XDocument document = CreateProfile(xml + padding, encoding).GetDocument();

            Assert.Equal(xml, document.ToString(SaveOptions.DisableFormatting));
        }
    }

    [Theory]
    [InlineData("<a>\0</a>")]
    [InlineData("<a/>\0 ")]
    [InlineData("<a/>\0\u000F\n\0")]
    public void GetDocument_PaddingCharacterBeforeEnd_Throws(string xml)
    {
        foreach (Encoding encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            Assert.Throws<XmlException>(() => CreateProfile(xml, encoding).GetDocument());
        }
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0 })]
    [InlineData(new byte[] { 0, 0x0F, 0 })]
    [InlineData(new byte[] { 0xFF })]
    [InlineData(new byte[] { 0xFF, 0xFE })]
    [InlineData(new byte[] { 0xFE, 0xFF, 0 })]
    [InlineData(new byte[] { 0xFF, 0xFE, 0, 0, 0 })]
    public void GetDocument_NoText_Throws(byte[] data)
        => Assert.Throws<XmlException>(() => new XmpProfile(data).GetDocument());

    [Fact]
    public void GetDocument_JpegWithPaddingByteAfterXmp_Loads()
    {
        IImageInfo info = Image.Identify(TestFile.GetInputFileFullPath(TestImages.Jpeg.Issues.NoEoiProgressive517));

        Assert.Equal(0, info.Metadata.XmpProfile.Data[^1]);
        XmpProfileContainsExpectedValues(info.Metadata.XmpProfile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetDocument_Utf16_HasSameLimits(bool bigEndian)
    {
        var encoding = new UnicodeEncoding(bigEndian, byteOrderMark: true);

        Assert.Equal(256, CreateProfile(NestedXml(256), encoding).GetDocument().Descendants().Count());

        XmlException exception = Assert.Throws<XmlException>(() => CreateProfile(NestedXml(257), encoding).GetDocument());
        Assert.Contains("256", exception.Message);

        Assert.Throws<XmlException>(() => CreateProfile("<!DOCTYPE a><a/>", encoding).GetDocument());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Utf16Xmp_IsSavedUnchangedAndLoads(bool bigEndian)
    {
        const string xml = "<x:xmpmeta xmlns:x='adobe:ns:meta/'></x:xmpmeta>\0";
        byte[] data = CreateProfile(xml, new UnicodeEncoding(bigEndian, byteOrderMark: true)).Data;

        foreach (IImageEncoder encoder in new IImageEncoder[] { new PngEncoder(), new WebpEncoder(), new JpegEncoder() })
        {
            var image = new Image<Rgba32>(1, 1);
            image.Metadata.XmpProfile = new XmpProfile(data);

            using Image<Rgba32> reloadedImage = WriteAndRead(image, encoder);

            XmpProfileContainsExpectedValues(reloadedImage.Metadata.XmpProfile);
            Assert.Equal(data, reloadedImage.Metadata.XmpProfile.ToByteArray());
        }
    }

    [Fact]
    public void DeeplyNestedXmp_IsCopiedAndSavedUnchanged()
    {
        byte[] data = Encoding.UTF8.GetBytes(NestedXml(1000));
        var image = new Image<Rgba32>(1, 1);
        image.Metadata.XmpProfile = new XmpProfile(data);

        Assert.Equal(data, image.Metadata.XmpProfile.ToByteArray());

        using Image<Rgba32> reloadedImage = WriteAndRead(image, new PngEncoder());

        Assert.Equal(data, reloadedImage.Metadata.XmpProfile.ToByteArray());
    }

    private static void XmpProfileContainsExpectedValues(XmpProfile xmp)
    {
        Assert.NotNull(xmp);
        XDocument document = xmp.GetDocument();
        Assert.NotNull(document);
        Assert.Equal("xmpmeta", document.Root.Name.LocalName);
        Assert.Equal("adobe:ns:meta/", document.Root.Name.NamespaceName);
    }

    private static XmpProfile CreateProfile(string xml) => new(Encoding.UTF8.GetBytes(xml));

    private static XmpProfile CreateProfile(string xml, Encoding encoding)
        => new(encoding.GetPreamble().Concat(encoding.GetBytes(xml)).ToArray());

    private static string NestedXml(int depth, string content = "")
        => string.Concat(Enumerable.Repeat("<a>", depth)) + content + string.Concat(Enumerable.Repeat("</a>", depth));

    private static XmpProfile CreateMinimalXmlProfile()
    {
        string content = $"<?xpacket begin='' id='{Guid.NewGuid()}'?><x:xmpmeta xmlns:x='adobe:ns:meta/'></x:xmpmeta><?xpacket end='w'?> ";
        byte[] data = Encoding.UTF8.GetBytes(content);
        var profile = new XmpProfile(data);
        return profile;
    }

    private static Image<Rgba32> WriteAndRead(Image<Rgba32> image, IImageEncoder encoder)
    {
        using (var memStream = new MemoryStream())
        {
            image.Save(memStream, encoder);
            image.Dispose();

            memStream.Position = 0;
            return Image.Load<Rgba32>(memStream);
        }
    }
}
