// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.IPTC;

public class IptcProfileTests
{
    // 1:90 Coded Character Set with ESC % G, which declares UTF-8.
    private static readonly byte[] Utf8Declaration = [0x1C, 1, 90, 0, 3, 0x1B, 0x25, 0x47];

    private static readonly byte[] CaptionInUtf8 = [0x1C, 2, 120, 0, 9, .. "café 馬"u8];

    private static readonly byte[] CutKeyword = [0x1C, 2, 25, 0, 4, .. "caf"u8, 0xC3];

    // Has the record version (1:0), which the profile does not read as a value.
    private static readonly byte[] DataWithRecord1 = [0x1C, 1, 0, 0, 2, 0, 4, .. Utf8Declaration, .. CaptionInUtf8, .. CutKeyword];

    private static JpegDecoder JpegDecoder => new JpegDecoder() { IgnoreMetadata = false };

    private static TiffDecoder TiffDecoder => new TiffDecoder() { IgnoreMetadata = false };

    public static IEnumerable<object[]> EncodersThatWriteIptc()
    {
        yield return new object[] { new JpegEncoder() };
        yield return new object[] { new TiffEncoder() };
        yield return new object[] { new PngEncoder() };
    }

    public static IEnumerable<object[]> AllIptcTags()
    {
        foreach (object tag in Enum.GetValues(typeof(IptcTag)))
        {
            yield return new object[] { tag };
        }
    }

    [Theory]
    [MemberData(nameof(AllIptcTags))]
    public void IptcProfile_SetValue_WithStrictEnabled_Works(IptcTag tag)
    {
        // arrange
        var profile = new IptcProfile();
        var value = new string('s', tag.MaxLength() + 1);
        int expectedLength = tag.MaxLength();

        // act
        profile.SetValue(tag, value);

        // assert
        IptcValue actual = profile.GetValues(tag).First();
        Assert.Equal(expectedLength, actual.Value.Length);
    }

    [Theory]
    [MemberData(nameof(AllIptcTags))]
    public void IptcProfile_SetValue_WithStrictDisabled_Works(IptcTag tag)
    {
        // arrange
        var profile = new IptcProfile();
        var value = new string('s', tag.MaxLength() + 1);
        int expectedLength = value.Length;

        // act
        profile.SetValue(tag, value, false);

        // assert
        IptcValue actual = profile.GetValues(tag).First();
        Assert.Equal(expectedLength, actual.Value.Length);
    }

    [Theory]
    [InlineData(IptcTag.DigitalCreationDate)]
    [InlineData(IptcTag.ExpirationDate)]
    [InlineData(IptcTag.CreatedDate)]
    [InlineData(IptcTag.ReferenceDate)]
    [InlineData(IptcTag.ReleaseDate)]
    public void IptcProfile_SetDateValue_Works(IptcTag tag)
    {
        // arrange
        var profile = new IptcProfile();
        var datetime = new DateTimeOffset(new DateTime(1994, 3, 17));

        // act
        profile.SetDateTimeValue(tag, datetime);

        // assert
        IptcValue actual = profile.GetValues(tag).First();
        Assert.Equal("19940317", actual.Value);
    }

    [Theory]
    [InlineData(IptcTag.CreatedTime)]
    [InlineData(IptcTag.DigitalCreationTime)]
    [InlineData(IptcTag.ExpirationTime)]
    [InlineData(IptcTag.ReleaseTime)]
    public void IptcProfile_SetTimeValue_Works(IptcTag tag)
    {
        // arrange
        var profile = new IptcProfile();
        var dateTimeUtc = new DateTime(1994, 3, 17, 14, 15, 16, DateTimeKind.Utc);
        DateTimeOffset dateTimeOffset = new DateTimeOffset(dateTimeUtc).ToOffset(TimeSpan.FromHours(2));

        // act
        profile.SetDateTimeValue(tag, dateTimeOffset);

        // assert
        IptcValue actual = profile.GetValues(tag).First();
        Assert.Equal("161516+0200", actual.Value);
    }

    [Theory]
    [WithFile(TestImages.Jpeg.Baseline.Iptc, PixelTypes.Rgba32)]
    public void ReadIptcMetadata_FromJpg_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(JpegDecoder))
        {
            Assert.NotNull(image.Metadata.IptcProfile);
            var iptcValues = image.Metadata.IptcProfile.Values.ToList();
            IptcProfileContainsExpectedValues(iptcValues);
        }
    }

    [Theory]
    [WithFile(TestImages.Tiff.IptcData, PixelTypes.Rgba32)]
    public void ReadIptcMetadata_FromTiff_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TiffDecoder))
        {
            IptcProfile iptc = image.Frames.RootFrame.Metadata.IptcProfile;
            Assert.NotNull(iptc);
            var iptcValues = iptc.Values.ToList();
            IptcProfileContainsExpectedValues(iptcValues);
        }
    }

    private static void IptcProfileContainsExpectedValues(List<IptcValue> iptcValues)
    {
        ContainsIptcValue(iptcValues, IptcTag.Caption, "description");
        ContainsIptcValue(iptcValues, IptcTag.CaptionWriter, "description writer");
        ContainsIptcValue(iptcValues, IptcTag.Headline, "headline");
        ContainsIptcValue(iptcValues, IptcTag.SpecialInstructions, "special instructions");
        ContainsIptcValue(iptcValues, IptcTag.Byline, "author");
        ContainsIptcValue(iptcValues, IptcTag.BylineTitle, "author title");
        ContainsIptcValue(iptcValues, IptcTag.Credit, "credits");
        ContainsIptcValue(iptcValues, IptcTag.Source, "source");
        ContainsIptcValue(iptcValues, IptcTag.Name, "title");
        ContainsIptcValue(iptcValues, IptcTag.CreatedDate, "20200414");
        ContainsIptcValue(iptcValues, IptcTag.City, "city");
        ContainsIptcValue(iptcValues, IptcTag.SubLocation, "sublocation");
        ContainsIptcValue(iptcValues, IptcTag.ProvinceState, "province-state");
        ContainsIptcValue(iptcValues, IptcTag.Country, "country");
        ContainsIptcValue(iptcValues, IptcTag.Category, "category");
        ContainsIptcValue(iptcValues, IptcTag.Urgency, "1");
        ContainsIptcValue(iptcValues, IptcTag.Keywords, "keywords");
        ContainsIptcValue(iptcValues, IptcTag.CopyrightNotice, "copyright");
    }

    [Theory]
    [WithFile(TestImages.Jpeg.Baseline.App13WithEmptyIptc, PixelTypes.Rgba32)]
    public void ReadApp13_WithEmptyIptc_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = provider.GetImage(JpegDecoder);
        Assert.Null(image.Metadata.IptcProfile);
    }

    [Fact]
    public void IptcProfile_ToAndFromByteArray_Works()
    {
        // arrange
        var profile = new IptcProfile();
        var expectedCaptionWriter = "unittest";
        var expectedCaption = "test";
        profile.SetValue(IptcTag.CaptionWriter, expectedCaptionWriter);
        profile.SetValue(IptcTag.Caption, expectedCaption);

        // act
        profile.UpdateData();
        byte[] profileBytes = profile.Data;
        var profileFromBytes = new IptcProfile(profileBytes);

        // assert
        var iptcValues = profileFromBytes.Values.ToList();
        ContainsIptcValue(iptcValues, IptcTag.CaptionWriter, expectedCaptionWriter);
        ContainsIptcValue(iptcValues, IptcTag.Caption, expectedCaption);
    }

    [Fact]
    public void IptcProfile_WithoutValues_ToAndFromByteArray_Works()
    {
        var profile = new IptcProfile();
        profile.UpdateData();

        Assert.Empty(new IptcProfile(profile.Data).Values);
    }

    // 32,767 bytes is the most that a standard DataSet holds. At 65,536 bytes a 16-bit size wraps to 0.
    [Theory]
    [InlineData(32767)]
    [InlineData(32768)]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(100000)]
    public void IptcProfile_WithLongValue_KeepsItAndTheValuesAfterIt(int length)
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, new string('a', length), strict: false);
        profile.SetValue(IptcTag.City, "after");

        profile.UpdateData();
        var actual = new IptcProfile(profile.Data);

        Assert.Equal(profile.Values, actual.Values);
    }

    [Fact]
    public void IptcProfile_WithLongValue_TiffRoundTrip_KeepsAllValues()
    {
        using var image = new Image<Rgba32>(1, 1);
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, new string('a', 40000), strict: false);
        profile.SetValue(IptcTag.City, "after");
        image.Frames.RootFrame.Metadata.IptcProfile = profile;

        using var stream = new MemoryStream();
        image.SaveAsTiff(stream);
        stream.Position = 0;
        using var output = Image.Load<Rgba32>(stream);

        Assert.Equal(profile.Values, output.Frames.RootFrame.Metadata.IptcProfile.Values);
    }

    // IIM 4.2, section 1.5 (c): the top bit of the size marks an extended DataSet, and the other bits hold
    // the length of the size that follows.
    [Fact]
    public void IptcProfile_WithLongValue_WritesExtendedDataSet()
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, new string('a', 32768), strict: false);

        profile.UpdateData();

        byte[] expected = { 0x1C, 0x02, (byte)IptcTag.Caption, 0x80, 0x04, 0x00, 0x00, 0x80, 0x00, (byte)'a' };
        Assert.Equal(expected, profile.Data.AsSpan(0, expected.Length).ToArray());
        Assert.Equal(9 + 32768, profile.Data.Length);
    }

    // Other writers can use a shorter or longer size field, also for a value that a standard DataSet can hold.
    [Theory]
    [InlineData(new byte[] { 0x80, 0x01, 0x02 })]
    [InlineData(new byte[] { 0x80, 0x02, 0x00, 0x02 })]
    [InlineData(new byte[] { 0x80, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02 })]
    public void IptcProfile_ReadsExtendedDataSet(byte[] size)
    {
        byte[] data = new byte[] { 0x1C, 0x02, (byte)IptcTag.Caption }
            .Concat(size)
            .Concat(new byte[] { (byte)'h', (byte)'i', 0x1C, 0x02, (byte)IptcTag.City, 0x00, 0x01, (byte)'x' })
            .ToArray();

        var profile = new IptcProfile(data);

        Assert.Equal(new[] { "hi", "x" }, profile.Values.Select(v => v.Value));
    }

    [Theory]
    [InlineData(new byte[] { 0x80, 0x00 })]
    [InlineData(new byte[] { 0x80, 0x04, 0x00, 0x00 })]
    [InlineData(new byte[] { 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x01 })]
    [InlineData(new byte[] { 0x80, 0x04, 0x00, 0x00, 0x00, 0x09, (byte)'a' })]
    [InlineData(new byte[] { 0x80, 0x04, 0x7F, 0xFF, 0xFF, 0xFF, (byte)'a' })]
    [InlineData(new byte[] { 0x80, 0x04, 0xFF, 0xFF, 0xFF, 0xFF, (byte)'a' })]
    [InlineData(new byte[] { 0x80, 0x09, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, (byte)'a' })]
    public void IptcProfile_WithCorruptExtendedDataSet_KeepsTheValuesBeforeIt(byte[] sizeAndData)
    {
        byte[] data = new byte[] { 0x1C, 0x02, (byte)IptcTag.City, 0x00, 0x01, (byte)'x', 0x1C, 0x02, (byte)IptcTag.Caption }
            .Concat(sizeAndData)
            .ToArray();

        var profile = new IptcProfile(data);

        Assert.Equal("x", Assert.Single(profile.Values).Value);
    }

    [Fact]
    public void IptcProfile_WithUtf8Data_WritesEnvelopeRecord_Works()
    {
        // arrange
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, "ESPAÑA");
        byte[] expectedEnvelopeData = { 0x1C, 0x01, 0x5A, 0x00, 0x03, 0x1B, 0x25, 0x47 };

        // act
        profile.UpdateData();
        byte[] profileBytes = profile.Data;

        // assert
        Assert.Equal(expectedEnvelopeData, profileBytes.AsSpan(0, expectedEnvelopeData.Length).ToArray());
    }

    [Fact]
    public void IptcProfile_WithAsciiData_DoesNotWriteEnvelopeRecord()
    {
        // arrange
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, "test");

        // act
        profile.UpdateData();

        // assert
        Assert.Equal(new byte[] { 0x1C, 0x02, (byte)IptcTag.Caption }, profile.Data.AsSpan(0, 3).ToArray());
    }

    [Fact]
    public void IptcProfile_WithMixedEncodings_DoesNotWriteEnvelopeRecord()
    {
        // arrange
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, "ESPAÑA");
        profile.SetValue(IptcTag.City, Encoding.Latin1, "Málaga");

        // act
        profile.UpdateData();

        // assert
        Assert.Equal(new byte[] { 0x1C, 0x02, (byte)IptcTag.Caption }, profile.Data.AsSpan(0, 3).ToArray());
    }

    [Fact]
    public void IptcProfile_WithDecodedLatin1Data_DoesNotWriteEnvelopeRecord()
    {
        // arrange
        byte[] latin1Profile = { 0x1C, 0x02, (byte)IptcTag.Caption, 0x00, 0x06, 0x45, 0x53, 0x50, 0x41, 0xD1, 0x41 };
        var profile = new IptcProfile(latin1Profile);

        // act
        profile.UpdateData();

        // assert
        Assert.Equal(latin1Profile, profile.Data);
    }

    [Fact]
    public void IptcProfile_WithUtf8Data_ToAndFromByteArray_DoesNotAddEnvelopeValue()
    {
        // arrange
        var profile = new IptcProfile();
        const string expectedCaption = "ESPAÑA";
        profile.SetValue(IptcTag.Caption, expectedCaption);

        // act
        profile.UpdateData();
        var profileFromBytes = new IptcProfile(profile.Data);

        // assert
        IptcValue actual = Assert.Single(profileFromBytes.Values);
        Assert.Equal(IptcTag.Caption, actual.Tag);
        Assert.Equal(expectedCaption, actual.Value);
    }

    [Fact]
    public void IptcProfile_CloneIsDeep()
    {
        // arrange
        var profile = new IptcProfile();
        var captionWriter = "unittest";
        var caption = "test";
        profile.SetValue(IptcTag.CaptionWriter, captionWriter);
        profile.SetValue(IptcTag.Caption, caption);

        // act
        IptcProfile clone = profile.DeepClone();
        clone.SetValue(IptcTag.Caption, "changed");

        // assert
        Assert.Equal(2, clone.Values.Count());
        var cloneValues = clone.Values.ToList();
        ContainsIptcValue(cloneValues, IptcTag.CaptionWriter, captionWriter);
        ContainsIptcValue(cloneValues, IptcTag.Caption, "changed");
        ContainsIptcValue(profile.Values.ToList(), IptcTag.Caption, caption);
    }

    [Fact]
    public void IptcValue_CloneIsDeep()
    {
        // arrange
        var iptcValue = new IptcValue(IptcTag.Caption, System.Text.Encoding.UTF8, "test", true);

        // act
        IptcValue clone = iptcValue.DeepClone();
        clone.Value = "changed";

        // assert
        Assert.NotEqual(iptcValue.Value, clone.Value);
    }

    [Fact]
    public void WritingImage_PreservesIptcProfile()
    {
        // arrange
        var image = new Image<Rgba32>(1, 1);
        image.Metadata.IptcProfile = new IptcProfile();
        var expectedCaptionWriter = "unittest";
        var expectedCaption = "test";
        image.Metadata.IptcProfile.SetValue(IptcTag.CaptionWriter, expectedCaptionWriter);
        image.Metadata.IptcProfile.SetValue(IptcTag.Caption, expectedCaption);

        // act
        using Image<Rgba32> reloadedImage = WriteAndReadJpeg(image);

        // assert
        IptcProfile actual = reloadedImage.Metadata.IptcProfile;
        Assert.NotNull(actual);
        var iptcValues = actual.Values.ToList();
        ContainsIptcValue(iptcValues, IptcTag.CaptionWriter, expectedCaptionWriter);
        ContainsIptcValue(iptcValues, IptcTag.Caption, expectedCaption);
    }

    [Theory]
    [InlineData(IptcTag.ObjectAttribute)]
    [InlineData(IptcTag.SubjectReference)]
    [InlineData(IptcTag.SupplementalCategories)]
    [InlineData(IptcTag.Keywords)]
    [InlineData(IptcTag.LocationCode)]
    [InlineData(IptcTag.LocationName)]
    [InlineData(IptcTag.ReferenceService)]
    [InlineData(IptcTag.ReferenceDate)]
    [InlineData(IptcTag.ReferenceNumber)]
    [InlineData(IptcTag.Byline)]
    [InlineData(IptcTag.BylineTitle)]
    [InlineData(IptcTag.Contact)]
    [InlineData(IptcTag.LocalCaption)]
    [InlineData(IptcTag.CaptionWriter)]
    public void IptcProfile_AddRepeatable_Works(IptcTag tag)
    {
        // arrange
        var profile = new IptcProfile();
        var expectedValue1 = "test";
        var expectedValue2 = "another one";
        profile.SetValue(tag, expectedValue1, false);

        // act
        profile.SetValue(tag, expectedValue2, false);

        // assert
        var values = profile.Values.ToList();
        Assert.Equal(2, values.Count);
        ContainsIptcValue(values, tag, expectedValue1);
        ContainsIptcValue(values, tag, expectedValue2);
    }

    [Theory]
    [InlineData(IptcTag.RecordVersion)]
    [InlineData(IptcTag.ObjectType)]
    [InlineData(IptcTag.Name)]
    [InlineData(IptcTag.EditStatus)]
    [InlineData(IptcTag.EditorialUpdate)]
    [InlineData(IptcTag.Urgency)]
    [InlineData(IptcTag.Category)]
    [InlineData(IptcTag.FixtureIdentifier)]
    [InlineData(IptcTag.ReleaseDate)]
    [InlineData(IptcTag.ReleaseTime)]
    [InlineData(IptcTag.ExpirationDate)]
    [InlineData(IptcTag.ExpirationTime)]
    [InlineData(IptcTag.SpecialInstructions)]
    [InlineData(IptcTag.ActionAdvised)]
    [InlineData(IptcTag.CreatedDate)]
    [InlineData(IptcTag.CreatedTime)]
    [InlineData(IptcTag.DigitalCreationDate)]
    [InlineData(IptcTag.DigitalCreationTime)]
    [InlineData(IptcTag.OriginatingProgram)]
    [InlineData(IptcTag.ProgramVersion)]
    [InlineData(IptcTag.ObjectCycle)]
    [InlineData(IptcTag.City)]
    [InlineData(IptcTag.SubLocation)]
    [InlineData(IptcTag.ProvinceState)]
    [InlineData(IptcTag.CountryCode)]
    [InlineData(IptcTag.Country)]
    [InlineData(IptcTag.OriginalTransmissionReference)]
    [InlineData(IptcTag.Headline)]
    [InlineData(IptcTag.Credit)]
    [InlineData(IptcTag.CopyrightNotice)]
    [InlineData(IptcTag.Caption)]
    [InlineData(IptcTag.ImageType)]
    [InlineData(IptcTag.ImageOrientation)]
    public void IptcProfile_AddNoneRepeatable_DoesOverrideOldValue(IptcTag tag)
    {
        // arrange
        var profile = new IptcProfile();
        var expectedValue = "another one";
        profile.SetValue(tag, "test", false);

        // act
        profile.SetValue(tag, expectedValue, false);

        // assert
        var values = profile.Values.ToList();
        Assert.Equal(1, values.Count);
        ContainsIptcValue(values, tag, expectedValue);
    }

    [Fact]
    public void IptcProfile_RemoveByTag_RemovesAllEntrys()
    {
        // arrange
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Byline, "test");
        profile.SetValue(IptcTag.Byline, "test2");

        // act
        var result = profile.RemoveValue(IptcTag.Byline);

        // assert
        Assert.True(result, "removed result should be true");
        Assert.Empty(profile.Values);
    }

    [Fact]
    public void IptcProfile_RemoveByTagAndValue_Works()
    {
        // arrange
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Byline, "test");
        profile.SetValue(IptcTag.Byline, "test2");

        // act
        var result = profile.RemoveValue(IptcTag.Byline, "test2");

        // assert
        Assert.True(result, "removed result should be true");
        ContainsIptcValue(profile.Values.ToList(), IptcTag.Byline, "test");
    }

    [Theory]
    [InlineData(null, "K1,K2,K3")]
    [InlineData("B1", "K1,K2,B2,K3")]
    public void IptcProfile_Remove_KeepsTheOtherValuesInOrder(string value, string expected)
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Keywords, "K1");
        profile.SetValue(IptcTag.Byline, "B1");
        profile.SetValue(IptcTag.Keywords, "K2");
        profile.SetValue(IptcTag.Byline, "B2");
        profile.SetValue(IptcTag.Byline, "B1");
        profile.SetValue(IptcTag.Keywords, "K3");

        bool Remove() => value is null ? profile.RemoveValue(IptcTag.Byline) : profile.RemoveValue(IptcTag.Byline, value);

        Assert.True(Remove());
        Assert.Equal(expected, string.Join(",", profile.Values.Select(v => v.Value)));
        Assert.False(Remove());
    }

    [Fact]
    public void IptcProfile_GetValue_RetrievesAllEntries()
    {
        // arrange
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Byline, "test");
        profile.SetValue(IptcTag.Byline, "test2");
        profile.SetValue(IptcTag.Caption, "test");

        // act
        List<IptcValue> result = profile.GetValues(IptcTag.Byline);

        // assert
        Assert.NotNull(result);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void IptcProfile_WithUtf8Value_WritesCodedCharacterSetFirst()
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, "ESPAÑA");

        profile.UpdateData();

        // 1:90 Coded Character Set holding ESC % G (UTF-8), then 2:120 Caption.
        byte[] expected =
        {
            0x1C, 0x01, 0x5A, 0x00, 0x03, 0x1B, 0x25, 0x47,
            0x1C, 0x02, 0x78, 0x00, 0x07, 0x45, 0x53, 0x50, 0x41, 0xC3, 0x91, 0x41
        };
        Assert.Equal(expected, profile.Data);
    }

    [Fact]
    public void IptcProfile_WithUtf8Value_JpegRoundTrip_KeepsValueAndOneCodedCharacterSet()
    {
        var image = new Image<Rgba32>(8, 8);
        image.Metadata.IptcProfile = new IptcProfile();
        image.Metadata.IptcProfile.SetValue(IptcTag.Caption, "ESPAÑA");

        using Image<Rgba32> once = WriteAndReadJpeg(image);
        using Image<Rgba32> twice = WriteAndReadJpeg(once.Clone());

        IptcProfile profile = twice.Metadata.IptcProfile;
        IptcValue value = Assert.Single(profile.Values);
        Assert.Equal(IptcTag.Caption, value.Tag);
        Assert.Equal("ESPAÑA", value.Value);
        Assert.Equal(new byte[] { 0x1C, 0x01, 0x5A, 0x00, 0x03, 0x1B, 0x25, 0x47 }, profile.Data.Take(8));
        Assert.Equal(20, profile.Data.Length);
    }

    [Fact]
    public void IptcProfile_WithAsciiValues_DoesNotWriteCodedCharacterSet()
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, "SPAIN");
        profile.SetValue(IptcTag.City, "Madrid");

        profile.UpdateData();

        Assert.Equal(new byte[] { 0x1C, 0x02, 0x78, 0x00, 0x05 }, profile.Data.Take(5));
        Assert.Equal(5 + 5 + 5 + 6, profile.Data.Length);
    }

    [Fact]
    public void IptcProfile_WithNonUtf8Value_DoesNotWriteCodedCharacterSet()
    {
        var profile = new IptcProfile();
        profile.SetValue(IptcTag.Caption, "ESPAÑA");
        profile.SetValue(IptcTag.City, System.Text.Encoding.Latin1, "Logroño");

        profile.UpdateData();

        Assert.Equal(new byte[] { 0x1C, 0x02, 0x78 }, profile.Data.Take(3));
    }

    [Fact]
    public void IptcProfile_WithDecodedNonUtf8Bytes_DoesNotWriteCodedCharacterSet()
    {
        // 2:120 Caption holding "ESPAÑA" in Latin-1, with no character set declared.
        byte[] data = { 0x1C, 0x02, 0x78, 0x00, 0x06, 0x45, 0x53, 0x50, 0x41, 0xD1, 0x41 };
        var profile = new IptcProfile(data);

        profile.UpdateData();

        Assert.Equal(data, profile.Data);
    }

    // The keyword is cut in the middle of a character. The caption must still be read as UTF-8.
    [Fact]
    public void IptcProfile_ThatDeclaresUtf8_KeepsTheDeclarationWithInvalidValues()
    {
        byte[] data = [.. Utf8Declaration, .. CaptionInUtf8, .. CutKeyword];
        var profile = new IptcProfile(data);

        profile.UpdateData();
        Assert.Equal(data, profile.Data);

        profile.SetValue(IptcTag.City, "Málaga");
        IptcProfile clone = profile.DeepClone();
        clone.UpdateData();
        Assert.Equal(new byte[] { 0x1C, 2, 90, 0, 7, (byte)'M', 0xC3, 0xA1, (byte)'l', (byte)'a', (byte)'g', (byte)'a' }, clone.Data[data.Length..]);
        Assert.Equal(data, clone.Data[..data.Length]);
    }

    [Fact]
    public void IptcProfile_ThatDeclaresUtf8_KeepsTheDeclarationInEveryFormat()
    {
        byte[] data = [.. Utf8Declaration, .. CaptionInUtf8, .. CutKeyword];
        using var image = new Image<Rgba32>(1, 1);
        image.Metadata.IptcProfile = new IptcProfile(data);

        foreach (IImageEncoder encoder in new IImageEncoder[] { new JpegEncoder(), new TiffEncoder(), new PngEncoder() })
        {
            using var stream = new MemoryStream();
            image.Save(stream, encoder);
            stream.Position = 0;
            Assert.Equal(data, Image.Identify(stream).Metadata.IptcProfile.Data);
        }
    }

    [Theory]
    [MemberData(nameof(EncodersThatWriteIptc))]
    public void Save_DoesNotChangeTheIptcProfile(IImageEncoder encoder)
    {
        using var image = new Image<Rgba32>(1, 1);
        image.Metadata.IptcProfile = CreateEditedProfile();

        SaveToArray(image, encoder);

        AssertIsUnchanged(image.Metadata.IptcProfile);
    }

    [Fact]
    public void Save_AsTiff_DoesNotChangeTheIptcProfilesOfTheFrames()
    {
        using var image = new Image<Rgba32>(1, 1);
        image.Frames.CreateFrame();
        image.Metadata.IptcProfile = CreateEditedProfile();
        image.Frames[0].Metadata.IptcProfile = CreateEditedProfile();
        image.Frames[1].Metadata.IptcProfile = CreateEditedProfile();

        SaveToArray(image, new TiffEncoder());

        AssertIsUnchanged(image.Metadata.IptcProfile);
        AssertIsUnchanged(image.Frames[0].Metadata.IptcProfile);
        AssertIsUnchanged(image.Frames[1].Metadata.IptcProfile);
    }

    [Theory]
    [MemberData(nameof(EncodersThatWriteIptc))]
    public void Save_AfterSavesInOtherFormats_WritesTheSameFile(IImageEncoder encoder)
    {
        using var image = new Image<Rgba32>(1, 1);
        image.Metadata.IptcProfile = CreateEditedProfile();
        byte[] expected = SaveToArray(image, encoder);

        foreach (object[] other in EncodersThatWriteIptc())
        {
            SaveToArray(image, (IImageEncoder)other[0]);
        }

        Assert.Equal(expected, SaveToArray(image, encoder));
        using Image loaded = Image.Load(expected);
        byte[] city = [0x1C, 2, 90, 0, 5, .. "added"u8];
        Assert.Equal([.. Utf8Declaration, .. CaptionInUtf8, .. CutKeyword, .. city], loaded.Metadata.IptcProfile.Data);
    }

    // A value cut in the middle of a character, and valid UTF-8 for U+FFFD.
    [Theory]
    [InlineData(new byte[] { (byte)'c', 0xC3, 0xA9, 0xC3 })]
    [InlineData(new byte[] { (byte)'c', 0xEF, 0xBF, 0xBD })]
    public void IptcProfile_ThatDeclaresUtf8_KeepsTheDeclarationForOneValue(byte[] caption)
    {
        byte[] data = [.. Utf8Declaration, 0x1C, 2, 120, 0, 4, .. caption];
        var profile = new IptcProfile(data);

        profile.UpdateData();

        Assert.Equal(data, profile.Data);
    }

    // One added value in another encoding must not make the values of the source unreadable.
    [Fact]
    public void IptcProfile_ThatDeclaresUtf8_KeepsTheDeclarationWithAnAddedLatin1Value()
    {
        byte[] data = [.. Utf8Declaration, .. CaptionInUtf8];
        var profile = new IptcProfile(data);
        profile.SetValue(IptcTag.City, Encoding.Latin1, "Málaga");

        profile.UpdateData();

        Assert.Equal(data, profile.Data[..data.Length]);
    }

    // Latin-1 text under a wrong declaration is written without it, so that other programs can read it.
    [Fact]
    public void IptcProfile_ThatDeclaresUtf8ForLatin1Text_DropsTheDeclaration()
    {
        byte[] values = [0x1C, 2, 120, 0, 5, (byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'s', 0x1C, 2, 90, 0, 2, (byte)'P', 0xE9];
        var profile = new IptcProfile([.. Utf8Declaration, .. values]);

        profile.UpdateData();

        Assert.Equal(values, profile.Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IptcProfile_ThatDeclaresUtf8_DropsTheDeclarationWhenNoTextIsUtf8(bool isAscii)
    {
        var profile = new IptcProfile([.. Utf8Declaration, .. CaptionInUtf8, .. CutKeyword]);
        profile.RemoveValue(IptcTag.Keywords);
        profile.SetValue(IptcTag.Caption, Encoding.Latin1, isAscii ? "cafe" : "café");

        profile.UpdateData();

        Assert.Equal(new byte[] { 0x1C, 2, 120, 0, 4, (byte)'c', (byte)'a', (byte)'f', isAscii ? (byte)'e' : (byte)0xE9 }, profile.Data);
    }

    // Some bytes of the preview are valid UTF-8 by chance. They do not tell the encoding of the text.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IptcProfile_ThatDeclaresUtf8_WithABinaryPreview_FollowsTheText(bool isUtf8)
    {
        byte[] caption = isUtf8 ? CaptionInUtf8 : [0x1C, 2, 120, 0, 4, (byte)'c', (byte)'a', (byte)'f', 0xE9];
        byte[] values = [.. caption, 0x1C, 2, 202, 0, 5, 0xFF, 0xD8, 0xC3, 0xA9, 0xFF];
        var profile = new IptcProfile([.. Utf8Declaration, .. values]);

        profile.UpdateData();

        Assert.Equal(isUtf8 ? [.. Utf8Declaration, .. values] : values, profile.Data);
    }

    // No character set, ISO 8859-1 and ISO 2022-JP.
    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x1C, 1, 90, 0, 3, 0x1B, 0x2E, 0x41 })]
    [InlineData(new byte[] { 0x1C, 1, 90, 0, 3, 0x1B, 0x24, 0x42 })]
    public void IptcProfile_ThatDoesNotDeclareUtf8_GetsNoDeclarationWithInvalidValues(byte[] declaration)
    {
        byte[] values = [.. CaptionInUtf8, .. CutKeyword];
        var profile = new IptcProfile([.. declaration, .. values]);

        profile.UpdateData();

        Assert.Equal(values, profile.Data);
    }

    [Fact]
    public void IptcProfile_WithCodedCharacterSet_DoesNotReadItAsValue()
    {
        byte[] data =
        {
            0x1C, 0x01, 0x5A, 0x00, 0x03, 0x1B, 0x25, 0x47,
            0x1C, 0x02, 0x78, 0x00, 0x07, 0x45, 0x53, 0x50, 0x41, 0xC3, 0x91, 0x41
        };

        var profile = new IptcProfile(data);

        IptcValue value = Assert.Single(profile.Values);
        Assert.Equal(IptcTag.Caption, value.Tag);
        Assert.Equal("ESPAÑA", value.Value);
    }

    private static void ContainsIptcValue(List<IptcValue> values, IptcTag tag, string value)
    {
        Assert.True(values.Any(val => val.Tag == tag), $"Missing iptc tag {tag}");
        Assert.True(values.Contains(new IptcValue(tag, System.Text.Encoding.UTF8.GetBytes(value), false)), $"expected iptc value '{value}' was not found for tag '{tag}'");
    }

    private static Image<Rgba32> WriteAndReadJpeg(Image<Rgba32> image)
    {
        using (var memStream = new MemoryStream())
        {
            image.SaveAsJpeg(memStream);
            image.Dispose();

            memStream.Position = 0;
            return Image.Load<Rgba32>(memStream);
        }
    }

    private static IptcProfile CreateEditedProfile()
    {
        var profile = new IptcProfile((byte[])DataWithRecord1.Clone());
        profile.SetValue(IptcTag.City, "added");
        return profile;
    }

    private static void AssertIsUnchanged(IptcProfile profile)
    {
        Assert.Equal(DataWithRecord1, profile.Data);
        Assert.Equal(CreateEditedProfile().Values, profile.Values);
    }

    private static byte[] SaveToArray(Image image, IImageEncoder encoder)
    {
        using var stream = new MemoryStream();
        image.Save(stream, encoder);
        return stream.ToArray();
    }
}
