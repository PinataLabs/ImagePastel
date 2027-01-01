// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Gif;
using PinataLabs.ImagePastel.Formats.Ico;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.Xmp;

public class XmpProfileTests
{
    public static readonly TheoryData<string, bool> UnicodeEncodings = new()
    {
        { "utf-8", false },
        { "utf-16", true },
        { "utf-16", false },
        { "utf-16BE", true },
        { "utf-16BE", false },
        { "utf-32", true },
        { "utf-32", false },
        { "utf-32BE", true },
        { "utf-32BE", false },
    };

    public static readonly TheoryData<string, IImageEncoder> EncodersWithXmp = new()
    {
        { "gif", new GifEncoder() },
        { "ico", new IcoEncoder { EntryEncoding = IconEntryEncoding.Png } },
        { "jpeg", new JpegEncoder() },
        { "jxl lossy", new JxlEncoder() },
        { "jxl lossless", new JxlEncoder { Distance = 0 } },
        { "png", new PngEncoder() },
        { "tiff", new TiffEncoder() },
        { "webp lossy", new WebpEncoder { FileFormat = WebpFileFormatType.Lossy } },
        { "webp lossless", new WebpEncoder { FileFormat = WebpFileFormatType.Lossless } },
    };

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

        // The encoder divides the properties between two parts, so their order can change.
        List<string> expected = GetProperties(original);
        Assert.Contains(expected, x => x.Contains("RawFileName"));
        Assert.Equal(expected, GetProperties(actual));
    }

    private static List<string> GetProperties(XmpProfile profile)
    {
        XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        return profile.GetDocument().Descendants(rdf + "RDF").Single().Elements()
            .SelectMany(x => x.Attributes()
                .Where(y => !y.IsNamespaceDeclaration && y.Name.Namespace != rdf)
                .Select(y => y.ToString())
                .Concat(x.Elements().Select(y => y.ToString(SaveOptions.DisableFormatting))))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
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

    [Theory]
    [MemberData(nameof(EncodersWithXmp))]
    public void Writing_ProfileWithoutData_WritesNoXmp(string name, IImageEncoder encoder)
    {
        using var image = new Image<Rgba32>(8, 8);
        byte[] expected = Save();

        foreach (XmpProfile empty in new[] { new XmpProfile(), new XmpProfile(Array.Empty<byte>()) })
        {
            image.Metadata.XmpProfile = empty;
            image.Frames.RootFrame.Metadata.XmpProfile = null;
            Assert.True(expected.AsSpan().SequenceEqual(Save()), $"{name}, image profile");

            image.Metadata.XmpProfile = null;
            image.Frames.RootFrame.Metadata.XmpProfile = empty;
            Assert.True(expected.AsSpan().SequenceEqual(Save()), $"{name}, frame profile");
        }

        byte[] Save()
        {
            using var stream = new MemoryStream();
            image.Save(stream, encoder);
            return stream.ToArray();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Writing_ImageProfileWithoutData_DoesNotWriteTheFrameProfile(bool zeroLength)
    {
        var image = new Image<Rgba32>(8, 8);
        image.Metadata.XmpProfile = zeroLength ? new XmpProfile(Array.Empty<byte>()) : new XmpProfile();
        image.Frames.RootFrame.Metadata.XmpProfile = CreateMinimalXmlProfile();

        using Image<Rgba32> reloadedImage = WriteAndRead(image, new PngEncoder());

        Assert.Null(reloadedImage.Metadata.XmpProfile);
    }

    [Fact]
    public void ProfileWithoutData_HasNoBytesAndNoDocument()
    {
        var profile = new XmpProfile();

        foreach (XmpProfile actual in new[] { profile, profile.DeepClone() })
        {
            Assert.Empty(actual.ToByteArray());
            Assert.Null(actual.GetDocument());
        }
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
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("utf-32")]
    public void GetDocument_AtSizeLimit_Loads(string encoding)
    {
        XDocument document = new XmpProfile(PaddedXmp(encoding, 16 * 1024 * 1024)).GetDocument();

        Assert.Equal("a", document.Root.Name.LocalName);
    }

    [Theory]
    [InlineData("utf-8", 1)]
    [InlineData("utf-16", 2)]
    [InlineData("utf-32", 4)]
    public void GetDocument_AboveSizeLimit_Throws(string encoding, int extraBytes)
    {
        var profile = new XmpProfile(PaddedXmp(encoding, (16 * 1024 * 1024) + extraBytes));

        XmlException exception = Assert.Throws<XmlException>(() => profile.GetDocument());

        Assert.Contains("16777216 bytes", exception.Message);
    }

    [Fact]
    public void GetDocument_AboveSizeLimit_ThrowsBeforeParsing()
    {
        var profile = new XmpProfile(new byte[(16 * 1024 * 1024) + 1]);

        XmlException exception = Assert.Throws<XmlException>(() => profile.GetDocument());

        Assert.Contains("16777216 bytes", exception.Message);
    }

    [Fact]
    public void XmpAboveSizeLimit_IsCopiedAndSavedUnchanged()
    {
        byte[] data = PaddedXmp("utf-8", (16 * 1024 * 1024) + 1);
        var image = new Image<Rgba32>(1, 1);
        image.Metadata.XmpProfile = new XmpProfile(data);

        Assert.True(data.AsSpan().SequenceEqual(image.Metadata.XmpProfile.ToByteArray()));

        using Image<Rgba32> reloadedImage = WriteAndRead(image, new PngEncoder());

        Assert.True(data.AsSpan().SequenceEqual(reloadedImage.Metadata.XmpProfile.ToByteArray()));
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

        foreach (Encoding encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32, Encoding.GetEncoding("utf-32BE") })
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
        foreach (Encoding encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32, Encoding.GetEncoding("utf-32BE") })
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
    [InlineData(new byte[] { 0, 0, 0xFE, 0xFF, 0 })]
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
    [MemberData(nameof(UnicodeEncodings))]
    public void GetDocument_EachEncoding_GivesSameDocument(string name, bool byteOrderMark)
    {
        const string xml = "<?xpacket begin='\uFEFF'?><x:a xmlns:x='u' b='\u0100'>\u00E9 \u4E2D \U0001F600 \u3E00</x:a><?xpacket end='w'?>";
        foreach (string declaration in new[] { string.Empty, $"<?xml version='1.0' encoding='{name}'?>" })
        {
            XDocument expected = CreateProfile(declaration + xml).GetDocument();
            byte[] data = EncodeXmp(declaration + xml, name, byteOrderMark);

            // Zero bytes after the packet are not always a whole number of characters.
            for (int zeroBytes = 0; zeroBytes <= 9; zeroBytes++)
            {
                XDocument actual = new XmpProfile(data.Concat(new byte[zeroBytes]).ToArray()).GetDocument();

                Assert.True(XNode.DeepEquals(expected, actual));
                Assert.Equal(expected.Declaration?.ToString(), actual.Declaration?.ToString());
            }
        }
    }

    [Theory]
    [MemberData(nameof(UnicodeEncodings))]
    public void GetDocument_EachEncoding_HasSameLimits(string name, bool byteOrderMark)
    {
        Assert.Equal(256, Load(NestedXml(256)).Descendants().Count());
        Assert.Contains("256", Assert.Throws<XmlException>(() => Load(NestedXml(257))).Message);

        Assert.Equal(1024, Load(NamespaceXml(1024)).Root.Name.NamespaceName.Length);
        Assert.Contains("1024", Assert.Throws<XmlException>(() => Load(NamespaceXml(1025))).Message);

        Assert.Contains("DTD", Assert.Throws<XmlException>(() => Load("<!DOCTYPE a><a/>")).Message);

        XDocument Load(string xml) => new XmpProfile(EncodeXmp(xml, name, byteOrderMark).Append((byte)0).ToArray()).GetDocument();

        static string NamespaceXml(int length) => $"<a xmlns='{new string('n', length)}'/>";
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

    [Theory]
    [MemberData(nameof(UnicodeEncodings))]
    public void WritingGif_ConvertsXmpToUtf8(string name, bool byteOrderMark)
    {
        const string xml = "<?xpacket begin='\uFEFF'?><x:xmpmeta xmlns:x='adobe:ns:meta/'><a b='\u0100'>\u00E9 \u4E2D \U0001F600</a></x:xmpmeta><?xpacket end='w'?>";

        XmpProfile actual = SaveAsGifAndLoad(EncodeXmp(xml, name, byteOrderMark));

        Assert.Equal(xml, Encoding.UTF8.GetString(actual.Data));
        Assert.True(XNode.DeepEquals(XDocument.Parse(xml), actual.GetDocument()));
    }

    [Theory]
    [InlineData("<?xml version='1.0' encoding='UTF-16'?>")]
    [InlineData("<?xml\tversion='1.0'\nencoding='UTF-16'?>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"utf-16\" standalone=\"yes\"?>\r\n")]
    public void WritingGif_XmlDeclarationWithOtherEncoding_IsReadableAsBytes(string declaration)
    {
        const string xml = "<x:xmpmeta xmlns:x='adobe:ns:meta/'>\u00E9</x:xmpmeta>";
        XmpProfile profile = CreateProfile(declaration + xml, Encoding.Unicode);

        XmpProfile actual = SaveAsGifAndLoad(profile.Data);

        // Unlike GetDocument, a parser that reads bytes uses the encoding in the declaration.
        using var stream = new MemoryStream(actual.Data);
        Assert.True(XNode.DeepEquals(XDocument.Parse(xml).Root, XDocument.Load(stream).Root));
    }

    [Theory]
    [InlineData("<?xml version='1.0' encoding='UTF-16'><a/><?b?>")]
    [InlineData("<?xml version='1.0' encoding='UTF-16'")]
    [InlineData("<?xml-stylesheet href='a'?><a/>")]
    [InlineData("<a></b>")]
    public void WritingGif_WithoutValidXmlDeclaration_KeepsText(string xml)
        => Assert.Equal(xml, Encoding.UTF8.GetString(SaveAsGifAndLoad(CreateProfile(xml, Encoding.Unicode).Data).Data));

    [Theory]
    [InlineData("<a/>")]
    [InlineData("\uFEFF<?xml version='1.0' encoding='UTF-16'?><a>\u00E9</a> \n\u000F")]
    [InlineData("not XML")]
    public void WritingGif_Utf8XmpWithoutZeroBytes_IsUnchanged(string xml)
    {
        byte[] data = Encoding.UTF8.GetBytes(xml);

        Assert.Equal(data, SaveAsGifAndLoad(data).Data);
    }

    [Theory]
    [InlineData("<a/>\0", "<a/>")]
    [InlineData("<a/>\n\0\u000F\0\u000F", "<a/>\n")]
    [InlineData("<a/>\0\n", "<a/> \n")]
    [InlineData("<a>b\0c</a>", "<a>b c</a>")]
    public void WritingGif_ZeroCharacters_AreRemovedAtEndAndSpacesElsewhere(string xml, string expected)
    {
        foreach (Encoding encoding in new[] { new UTF8Encoding(false), Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32 })
        {
            XmpProfile actual = SaveAsGifAndLoad(CreateProfile(xml, encoding).Data);

            Assert.Equal(expected, Encoding.UTF8.GetString(actual.Data));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WritingGif_Utf16WithExtraByteAtEnd_KeepsText(bool bigEndian)
    {
        byte[] data = CreateProfile("<a/>", new UnicodeEncoding(bigEndian, byteOrderMark: true)).Data;

        XmpProfile actual = SaveAsGifAndLoad(data.Append((byte)0).ToArray());

        Assert.Equal("<a/>", Encoding.UTF8.GetString(actual.Data));
    }

    [Fact]
    public void WritingGif_InvalidUtf16_KeepsOtherText()
    {
        byte[] data = { 0xFF, 0xFE, (byte)'a', 0, 0x00, 0xD8, (byte)'b', 0 };

        Assert.Equal("a\uFFFDb", Encoding.UTF8.GetString(SaveAsGifAndLoad(data).Data));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0 })]
    [InlineData(new byte[] { 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0xFF, 0xFE, 0, 0 })]
    [InlineData(new byte[] { 0xFE, 0xFF, 0, 0, 0 })]
    public void WritingGif_XmpWithoutText_WritesNoXmp(byte[] data) => Assert.Null(SaveAsGifAndLoad(data));

    [Fact]
    public void WritingGif_AnyShortXmp_GivesValidGif()
    {
        byte[] values = { 0, 0x0F, (byte)'<', 0xD8, 0xFE, 0xFF };
        for (int length = 1; length <= 5; length++)
        {
            for (int n = 0; n < Math.Pow(values.Length, length); n++)
            {
                byte[] data = new byte[length];
                for (int i = 0, rest = n; i < length; i++, rest /= values.Length)
                {
                    data[i] = values[rest % values.Length];
                }

                SaveAsGifAndLoad(data);
            }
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

    private static byte[] PaddedXmp(string encoding, int length)
    {
        Encoding textEncoding = Encoding.GetEncoding(encoding);
        int characters = (length - textEncoding.GetPreamble().Length) / textEncoding.GetByteCount(" ");
        byte[] data = CreateProfile("<a/>".PadRight(characters), textEncoding).Data;
        Assert.Equal(length, data.Length);
        return data;
    }

    private static XmpProfile SaveAsGifAndLoad(byte[] data)
    {
        byte[] original = data?.ToArray();
        var profile = new XmpProfile(data);
        using var image = new Image<Rgba32>(2, 2, new Rgba32(255, 0, 0));
        image.Frames.AddFrame(new Rgba32[] { new(0, 0, 255), new(0, 0, 255), new(0, 0, 255), new(0, 0, 255) });
        image.Metadata.XmpProfile = profile;
        using var stream = new MemoryStream();

        image.Save(stream, new GifEncoder());

        Assert.Same(profile, image.Metadata.XmpProfile);
        Assert.Same(data, profile.Data);
        Assert.Equal(original, profile.Data);
        AssertGifBlocksAreValid(stream.ToArray());

        stream.Position = 0;
        using var reloaded = Image.Load<Rgba32>(stream);
        Assert.Equal(2, reloaded.Frames.Count);
        Assert.Equal(new Rgba32(255, 0, 0), reloaded.Frames[0][1, 1]);
        Assert.Equal(new Rgba32(0, 0, 255), reloaded.Frames[1][1, 1]);
        return reloaded.Metadata.XmpProfile;
    }

    // Reads the file as a program that does not know XMP does: every extension is a list of sub-blocks.
    private static void AssertGifBlocksAreValid(byte[] gif)
    {
        int position = 13 + ColorTableSize(gif[10]);
        while (gif[position] != 0x3B)
        {
            if (gif[position] == 0x21)
            {
                position += 2;
            }
            else
            {
                Assert.Equal(0x2C, gif[position]);
                position += 10 + ColorTableSize(gif[position + 9]) + 1;
            }

            while (gif[position] != 0)
            {
                position += gif[position] + 1;
            }

            position++;
        }

        Assert.Equal(gif.Length - 1, position);

        static int ColorTableSize(byte packed) => (packed & 0x80) == 0 ? 0 : 3 << ((packed & 7) + 1);
    }

    private static XmpProfile CreateProfile(string xml) => new(Encoding.UTF8.GetBytes(xml));

    private static XmpProfile CreateProfile(string xml, Encoding encoding)
        => new(encoding.GetPreamble().Concat(encoding.GetBytes(xml)).ToArray());

    private static byte[] EncodeXmp(string xml, string encoding, bool byteOrderMark)
        => Encoding.GetEncoding(encoding).GetBytes((byteOrderMark ? "\uFEFF" : string.Empty) + xml);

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
