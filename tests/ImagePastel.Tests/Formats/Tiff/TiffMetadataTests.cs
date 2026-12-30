// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using PinataLabs.ImagePastel.Common.Helpers;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;
using static PinataLabs.ImagePastel.Tests.TestImages.Tiff;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

[Trait("Format", "Tiff")]
public class TiffMetadataTests
{
    private static TiffDecoder TiffDecoder => new();

    private class NumberComparer : IEqualityComparer<Number>
    {
        public bool Equals(Number x, Number y) => x.Equals(y);

        public int GetHashCode(Number obj) => obj.GetHashCode();
    }

    [Fact]
    public void TiffMetadata_CloneIsDeep()
    {
        var meta = new TiffMetadata
        {
            ByteOrder = ByteOrder.BigEndian,
        };

        var clone = (TiffMetadata)meta.DeepClone();

        clone.ByteOrder = ByteOrder.LittleEndian;

        Assert.False(meta.ByteOrder == clone.ByteOrder);
    }

    [Theory]
    [WithFile(SampleMetadata, PixelTypes.Rgba32)]
    public void TiffFrameMetadata_CloneIsDeep<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TiffDecoder))
        {
            TiffFrameMetadata meta = image.Frames.RootFrame.Metadata.GetTiffMetadata();
            var cloneSameAsSampleMetaData = (TiffFrameMetadata)meta.DeepClone();
            VerifyExpectedTiffFrameMetaDataIsPresent(cloneSameAsSampleMetaData);

            var clone = (TiffFrameMetadata)meta.DeepClone();

            clone.BitsPerPixel = TiffBitsPerPixel.Bit8;
            clone.Compression = TiffCompression.None;
            clone.PhotometricInterpretation = TiffPhotometricInterpretation.CieLab;
            clone.Predictor = TiffPredictor.Horizontal;

            Assert.False(meta.BitsPerPixel == clone.BitsPerPixel);
            Assert.False(meta.Compression == clone.Compression);
            Assert.False(meta.PhotometricInterpretation == clone.PhotometricInterpretation);
            Assert.False(meta.Predictor == clone.Predictor);
        }
    }

    private static void VerifyExpectedTiffFrameMetaDataIsPresent(TiffFrameMetadata frameMetaData)
    {
        Assert.NotNull(frameMetaData);
        Assert.NotNull(frameMetaData.BitsPerPixel);
        Assert.Equal(TiffBitsPerPixel.Bit4, frameMetaData.BitsPerPixel);
        Assert.Equal(TiffCompression.Lzw, frameMetaData.Compression);
        Assert.Equal(TiffPhotometricInterpretation.PaletteColor, frameMetaData.PhotometricInterpretation);
        Assert.Equal(TiffPredictor.None, frameMetaData.Predictor);
    }

    [Theory]
    [InlineData(Calliphora_BiColorUncompressed, 1)]
    [InlineData(GrayscaleUncompressed, 8)]
    [InlineData(RgbUncompressed, 24)]
    public void Identify_DetectsCorrectBitPerPixel(string imagePath, int expectedBitsPerPixel)
    {
        var testFile = TestFile.Create(imagePath);
        using var stream = new MemoryStream(testFile.Bytes, false);

        IImageInfo imageInfo = Image.Identify(stream);

        Assert.NotNull(imageInfo);
        TiffMetadata tiffMetadata = imageInfo.Metadata.GetTiffMetadata();
        Assert.NotNull(tiffMetadata);
        Assert.Equal(expectedBitsPerPixel, imageInfo.PixelType.BitsPerPixel);
    }

    [Theory]
    [InlineData(GrayscaleUncompressed, ByteOrder.BigEndian)]
    [InlineData(LittleEndianByteOrder, ByteOrder.LittleEndian)]
    public void Identify_DetectsCorrectByteOrder(string imagePath, ByteOrder expectedByteOrder)
    {
        var testFile = TestFile.Create(imagePath);
        using var stream = new MemoryStream(testFile.Bytes, false);

        IImageInfo imageInfo = Image.Identify(stream);

        Assert.NotNull(imageInfo);
        TiffMetadata tiffMetadata = imageInfo.Metadata.GetTiffMetadata();
        Assert.NotNull(tiffMetadata);
        Assert.Equal(expectedByteOrder, tiffMetadata.ByteOrder);
    }

    [Theory]
    [WithFile(SampleMetadata, PixelTypes.Rgba32, false)]
    [WithFile(SampleMetadata, PixelTypes.Rgba32, true)]
    public void MetadataProfiles<TPixel>(TestImageProvider<TPixel> provider, bool ignoreMetadata)
      where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(new TiffDecoder() { IgnoreMetadata = ignoreMetadata }))
        {
            TiffMetadata meta = image.Metadata.GetTiffMetadata();
            ImageFrameMetadata rootFrameMetaData = image.Frames.RootFrame.Metadata;
            Assert.NotNull(meta);
            if (ignoreMetadata)
            {
                Assert.Null(rootFrameMetaData.XmpProfile);
                Assert.Null(rootFrameMetaData.ExifProfile);
            }
            else
            {
                Assert.NotNull(rootFrameMetaData.XmpProfile);
                Assert.NotNull(rootFrameMetaData.ExifProfile);
                Assert.Equal(2599, rootFrameMetaData.XmpProfile.Data.Length);
                Assert.Equal(26, rootFrameMetaData.ExifProfile.Values.Count);
            }
        }
    }

    [Theory]
    [WithFile(InvalidIptcData, PixelTypes.Rgba32)]
    public void CanDecodeImage_WithIptcDataAsLong<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = provider.GetImage(TiffDecoder);

        IptcProfile iptcProfile = image.Frames.RootFrame.Metadata.IptcProfile;
        Assert.NotNull(iptcProfile);
        IptcValue byline = iptcProfile.Values.FirstOrDefault(data => data.Tag == IptcTag.Byline);
        Assert.NotNull(byline);
        Assert.Equal("Studio Mantyniemi", byline.Value);
    }

    [Theory]
    [WithFile(SampleMetadata, PixelTypes.Rgba32)]
    public void BaselineTags<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TiffDecoder))
        {
            ImageFrame<TPixel> rootFrame = image.Frames.RootFrame;
            Assert.Equal(32, rootFrame.Width);
            Assert.Equal(32, rootFrame.Height);
            Assert.NotNull(rootFrame.Metadata.XmpProfile);
            Assert.Equal(2599, rootFrame.Metadata.XmpProfile.Data.Length);

            ExifProfile exifProfile = rootFrame.Metadata.ExifProfile;
            TiffFrameMetadata tiffFrameMetadata = rootFrame.Metadata.GetTiffMetadata();
            Assert.NotNull(exifProfile);

            // The original exifProfile has 30 values, but 4 of those values will be stored in the TiffFrameMetaData
            // and removed from the profile on decode.
            Assert.Equal(26, exifProfile.Values.Count);
            Assert.Equal(TiffBitsPerPixel.Bit4, tiffFrameMetadata.BitsPerPixel);
            Assert.Equal(TiffCompression.Lzw, tiffFrameMetadata.Compression);
            Assert.Equal("This is Название", exifProfile.GetValue(ExifTag.ImageDescription).Value);
            Assert.Equal("This is Изготовитель камеры", exifProfile.GetValue(ExifTag.Make).Value);
            Assert.Equal("This is Модель камеры", exifProfile.GetValue(ExifTag.Model).Value);
            Assert.Equal("IrfanView", exifProfile.GetValue(ExifTag.Software).Value);
            Assert.Null(exifProfile.GetValue(ExifTag.DateTime)?.Value);
            Assert.Equal("This is author1;Author2", exifProfile.GetValue(ExifTag.Artist).Value);
            Assert.Null(exifProfile.GetValue(ExifTag.HostComputer)?.Value);
            Assert.Equal("This is Авторские права", exifProfile.GetValue(ExifTag.Copyright).Value);
            Assert.Equal(4, exifProfile.GetValue(ExifTag.Rating).Value);
            Assert.Equal(75, exifProfile.GetValue(ExifTag.RatingPercent).Value);
            var expectedResolution = new Rational(10000, 1000, simplify: false);
            Assert.Equal(expectedResolution, exifProfile.GetValue(ExifTag.XResolution).Value);
            Assert.Equal(expectedResolution, exifProfile.GetValue(ExifTag.YResolution).Value);
            Assert.Equal(new Number[] { 8u }, exifProfile.GetValue(ExifTag.StripOffsets)?.Value, new NumberComparer());
            Assert.Equal(new Number[] { 297u }, exifProfile.GetValue(ExifTag.StripByteCounts)?.Value, new NumberComparer());
            Assert.Null(exifProfile.GetValue(ExifTag.ExtraSamples)?.Value);
            Assert.Equal(32u, exifProfile.GetValue(ExifTag.RowsPerStrip).Value);
            Assert.Null(exifProfile.GetValue(ExifTag.SampleFormat));
            Assert.Equal(TiffPredictor.None, tiffFrameMetadata.Predictor);
            Assert.Equal(PixelResolutionUnit.PixelsPerInch, UnitConverter.ExifProfileToResolutionUnit(exifProfile));
            ushort[] colorMap = exifProfile.GetValue(ExifTag.ColorMap)?.Value;
            Assert.NotNull(colorMap);
            Assert.Equal(48, colorMap.Length);
            Assert.Equal(10537, colorMap[0]);
            Assert.Equal(14392, colorMap[1]);
            Assert.Equal(58596, colorMap[46]);
            Assert.Equal(3855, colorMap[47]);
            Assert.Equal(TiffPhotometricInterpretation.PaletteColor, tiffFrameMetadata.PhotometricInterpretation);
            Assert.Equal(1u, exifProfile.GetValue(ExifTag.SamplesPerPixel).Value);

            ImageMetadata imageMetaData = image.Metadata;
            Assert.NotNull(imageMetaData);
            Assert.Equal(PixelResolutionUnit.PixelsPerInch, imageMetaData.ResolutionUnits);
            Assert.Equal(10, imageMetaData.HorizontalResolution);
            Assert.Equal(10, imageMetaData.VerticalResolution);

            TiffMetadata tiffMetaData = image.Metadata.GetTiffMetadata();
            Assert.NotNull(tiffMetaData);
            Assert.Equal(ByteOrder.LittleEndian, tiffMetaData.ByteOrder);
        }
    }

    [Theory]
    [WithFile(MultiframeDeflateWithPreview, PixelTypes.Rgba32)]
    public void SubfileType<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage(TiffDecoder))
        {
            TiffMetadata meta = image.Metadata.GetTiffMetadata();
            Assert.NotNull(meta);

            Assert.Equal(2, image.Frames.Count);

            ExifProfile frame0Exif = image.Frames[0].Metadata.ExifProfile;
            Assert.Equal(TiffNewSubfileType.FullImage, (TiffNewSubfileType)frame0Exif.GetValue(ExifTag.SubfileType).Value);
            Assert.Equal(255, image.Frames[0].Width);
            Assert.Equal(255, image.Frames[0].Height);

            ExifProfile frame1Exif = image.Frames[1].Metadata.ExifProfile;
            Assert.Equal(TiffNewSubfileType.Preview, (TiffNewSubfileType)frame1Exif.GetValue(ExifTag.SubfileType).Value);
            Assert.Equal(255, image.Frames[1].Width);
            Assert.Equal(255, image.Frames[1].Height);
        }
    }

    [Theory]
    [WithFile(SampleMetadata, PixelTypes.Rgba32)]
    public void Encode_PreservesMetadata<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // Load Tiff image
        using Image<TPixel> image = provider.GetImage(new TiffDecoder() { IgnoreMetadata = false });

        ImageMetadata inputMetaData = image.Metadata;
        ImageFrame<TPixel> rootFrameInput = image.Frames.RootFrame;
        TiffFrameMetadata frameMetaInput = rootFrameInput.Metadata.GetTiffMetadata();
        XmpProfile xmpProfileInput = rootFrameInput.Metadata.XmpProfile;
        ExifProfile exifProfileInput = rootFrameInput.Metadata.ExifProfile;

        Assert.Equal(TiffCompression.Lzw, frameMetaInput.Compression);
        Assert.Equal(TiffBitsPerPixel.Bit4, frameMetaInput.BitsPerPixel);

        // Save to Tiff
        var tiffEncoder = new TiffEncoder() { PhotometricInterpretation = TiffPhotometricInterpretation.Rgb };
        using var ms = new MemoryStream();
        image.Save(ms, tiffEncoder);

        // Assert
        ms.Position = 0;
        using var encodedImage = Image.Load<Rgba32>(ms);

        ImageMetadata encodedImageMetaData = encodedImage.Metadata;
        ImageFrame<Rgba32> rootFrameEncodedImage = encodedImage.Frames.RootFrame;
        TiffFrameMetadata tiffMetaDataEncodedRootFrame = rootFrameEncodedImage.Metadata.GetTiffMetadata();
        ExifProfile encodedImageExifProfile = rootFrameEncodedImage.Metadata.ExifProfile;
        XmpProfile encodedImageXmpProfile = rootFrameEncodedImage.Metadata.XmpProfile;

        Assert.Equal(TiffBitsPerPixel.Bit4, tiffMetaDataEncodedRootFrame.BitsPerPixel);
        Assert.Equal(TiffCompression.Lzw, tiffMetaDataEncodedRootFrame.Compression);

        Assert.Equal(inputMetaData.HorizontalResolution, encodedImageMetaData.HorizontalResolution);
        Assert.Equal(inputMetaData.VerticalResolution, encodedImageMetaData.VerticalResolution);
        Assert.Equal(inputMetaData.ResolutionUnits, encodedImageMetaData.ResolutionUnits);

        Assert.Equal(rootFrameInput.Width, rootFrameEncodedImage.Width);
        Assert.Equal(rootFrameInput.Height, rootFrameEncodedImage.Height);

        PixelResolutionUnit resolutionUnitInput = UnitConverter.ExifProfileToResolutionUnit(exifProfileInput);
        PixelResolutionUnit resolutionUnitEncoded = UnitConverter.ExifProfileToResolutionUnit(encodedImageExifProfile);
        Assert.Equal(resolutionUnitInput, resolutionUnitEncoded);
        Assert.Equal(exifProfileInput.GetValue(ExifTag.XResolution).Value.ToDouble(), encodedImageExifProfile.GetValue(ExifTag.XResolution).Value.ToDouble());
        Assert.Equal(exifProfileInput.GetValue(ExifTag.YResolution).Value.ToDouble(), encodedImageExifProfile.GetValue(ExifTag.YResolution).Value.ToDouble());

        Assert.NotNull(xmpProfileInput);
        Assert.NotNull(encodedImageXmpProfile);
        Assert.Equal(xmpProfileInput.Data, encodedImageXmpProfile.Data);

        Assert.Equal("IrfanView", exifProfileInput.GetValue(ExifTag.Software).Value);
        Assert.Equal("This is Название", exifProfileInput.GetValue(ExifTag.ImageDescription).Value);
        Assert.Equal("This is Изготовитель камеры", exifProfileInput.GetValue(ExifTag.Make).Value);
        Assert.Equal("This is Авторские права", exifProfileInput.GetValue(ExifTag.Copyright).Value);

        Assert.Equal(exifProfileInput.GetValue(ExifTag.ImageDescription).Value, encodedImageExifProfile.GetValue(ExifTag.ImageDescription).Value);
        Assert.Equal(exifProfileInput.GetValue(ExifTag.Make).Value, encodedImageExifProfile.GetValue(ExifTag.Make).Value);
        Assert.Equal(exifProfileInput.GetValue(ExifTag.Copyright).Value, encodedImageExifProfile.GetValue(ExifTag.Copyright).Value);

        // Note that the encoded profile has PlanarConfiguration explicitly set, which is missing in the original image profile.
        Assert.Equal((ushort)TiffPlanarConfiguration.Chunky, encodedImageExifProfile.GetValue(ExifTag.PlanarConfiguration)?.Value);
        Assert.Equal(exifProfileInput.Values.Count + 1, encodedImageExifProfile.Values.Count);
    }

    [Fact]
    public void Decode_WithIccProfile_ExposesProfileOnImageAndRootFrame()
    {
        byte[] iccBytes = GetJpegIccProfileBytes();

        using Image<Rgba32> source = CreateImageWithIccProfile(iccBytes);

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        Assert.Equal(iccBytes, image.Metadata.IccProfile?.ToByteArray());
        Assert.Equal(iccBytes, image.Frames.RootFrame.Metadata.IccProfile?.ToByteArray());
    }

    [Fact]
    public void Decode_WithIccProfile_ImageProfileIsRootFrameProfile()
    {
        using Image<Rgba32> source = CreateImageWithIccProfile(GetJpegIccProfileBytes());

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        Assert.NotNull(image.Metadata.IccProfile);
        Assert.Same(image.Frames.RootFrame.Metadata.IccProfile, image.Metadata.IccProfile);
    }

    [Fact]
    public void Decode_WithIptcProfile_ImageProfileIsRootFrameProfile()
    {
        // Load the file directly: the test image provider returns clones, and cloning does not keep shared instances.
        using Image<Rgba32> image = Image.Load<Rgba32>(TestFile.Create(IptcData).Bytes);

        Assert.NotNull(image.Metadata.IptcProfile);
        Assert.Same(image.Frames.RootFrame.Metadata.IptcProfile, image.Metadata.IptcProfile);
    }

    [Fact]
    public void Identify_WithIccProfile_ExposesProfileOnImage()
    {
        byte[] iccBytes = GetJpegIccProfileBytes();
        using Image<Rgba32> source = CreateImageWithIccProfile(iccBytes);

        IImageInfo info = Image.Identify(EncodeTiff(source));

        Assert.Equal(iccBytes, info.Metadata.IccProfile?.ToByteArray());
    }

    [Theory]
    [InlineData(IptcData, "author")]
    [InlineData(InvalidIptcData, "Studio Mantyniemi")]
    public void Identify_WithIptcProfile_ExposesProfileOnImage(string imagePath, string expectedByline)
    {
        IImageInfo info = Image.Identify(TestFile.Create(imagePath).Bytes);

        Assert.Equal(expectedByline, info.Metadata.IptcProfile?.GetValues(IptcTag.Byline).Single().Value);
    }

    [Fact]
    public void Identify_IgnoreMetadata_ExposesNoProfiles()
    {
        using Image<Rgba32> source = CreateImageWithIccProfile(GetJpegIccProfileBytes());
        source.Metadata.IptcProfile = new IptcProfile();
        source.Metadata.IptcProfile.SetValue(IptcTag.Byline, "image author");
        using var stream = new MemoryStream(EncodeTiff(source));

        IImageInfo info = new TiffDecoder { IgnoreMetadata = true }.Identify(Configuration.Default, stream, TestContext.Current.CancellationToken);

        Assert.Null(info.Metadata.IccProfile);
        Assert.Null(info.Metadata.IptcProfile);
    }

    [Theory]
    [InlineData(ExifDataType.Byte, new byte[] { 0x1c })]
    [InlineData(ExifDataType.Undefined, new byte[] { 0x1c })]
    [InlineData(ExifDataType.Long, new byte[] { 0x1c, 0, 0, 0 })]
    public void IdentifyAndDecode_SingleValueIptcEntry_ExposesNoIptcProfile(ExifDataType type, byte[] value)
    {
        // A single value is too short to hold an IPTC record.
        var builder = new TiffTestFileBuilder();
        AddOnePixelRgbPage(builder, GetJpegIccProfileBytes());
        byte[] tiff = builder.AddEntry(ExifTagValue.IPTC, type, 1, value).Build();

        IImageInfo info = Image.Identify(tiff);
        using Image<Rgba32> image = Image.Load<Rgba32>(tiff);

        Assert.Null(info.Metadata.IptcProfile);
        Assert.Null(image.Frames.RootFrame.Metadata.IptcProfile);
        Assert.NotNull(image.Frames.RootFrame.Metadata.IccProfile);
    }

    [Theory]
    [InlineData(SampleMetadata)]
    [InlineData(IptcData)]
    [InlineData(InvalidIptcData)]
    [InlineData(RgbUncompressed)]
    [InlineData(LittleEndianByteOrder)]
    [InlineData(MultiframeDeflateWithPreview)]
    [InlineData(TestImages.BigTiff.BigTIFF)]
    public void Identify_ImageMetadata_MatchesDecode(string imagePath)
    {
        byte[] bytes = TestFile.Create(imagePath).Bytes;

        IImageInfo info = Image.Identify(bytes);
        using Image<Rgba32> image = Image.Load<Rgba32>(bytes);

        ImageMetadata expected = image.Metadata;
        ImageMetadata actual = info.Metadata;
        Assert.Equal(expected.IccProfile?.ToByteArray(), actual.IccProfile?.ToByteArray());
        Assert.Equal(GetIptcValues(expected.IptcProfile), GetIptcValues(actual.IptcProfile));
        Assert.Equal(expected.ExifProfile?.ToByteArray(), actual.ExifProfile?.ToByteArray());
        Assert.Equal(expected.XmpProfile?.ToByteArray(), actual.XmpProfile?.ToByteArray());
        Assert.Equal(expected.HorizontalResolution, actual.HorizontalResolution);
        Assert.Equal(expected.VerticalResolution, actual.VerticalResolution);
        Assert.Equal(expected.ResolutionUnits, actual.ResolutionUnits);
        Assert.Equal(expected.GetTiffMetadata().ByteOrder, actual.GetTiffMetadata().ByteOrder);
        Assert.Equal(expected.GetTiffMetadata().FormatType, actual.GetTiffMetadata().FormatType);
    }

    [Fact]
    public void Encode_DecodedTiffWithIccProfile_KeepsProfile()
    {
        byte[] iccBytes = GetJpegIccProfileBytes();
        using Image<Rgba32> source = CreateImageWithIccProfile(iccBytes);
        using Image<Rgba32> decoded = Image.Load<Rgba32>(EncodeTiff(source));

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(decoded));

        Assert.Equal(iccBytes, image.Metadata.IccProfile?.ToByteArray());
        Assert.Equal(iccBytes, image.Frames.RootFrame.Metadata.IccProfile?.ToByteArray());
    }

    [Fact]
    public void Encode_DecodedTiffWithIccProfileAsJpeg_KeepsProfile()
    {
        byte[] iccBytes = GetJpegIccProfileBytes();
        using Image<Rgba32> source = CreateImageWithIccProfile(iccBytes);
        using Image<Rgba32> decoded = Image.Load<Rgba32>(EncodeTiff(source));

        using var stream = new MemoryStream();
        decoded.SaveAsJpeg(stream);
        using Image<Rgba32> image = Image.Load<Rgba32>(stream.ToArray());

        Assert.Equal(iccBytes, image.Metadata.IccProfile?.ToByteArray());
    }

    [Fact]
    public void Decode_MultiframeWithIccProfiles_KeepsEachProfileOnItsFrame()
    {
        byte[] rootIccBytes = GetJpegIccProfileBytes();
        byte[] secondIccBytes = IccTestDataProfiles.Profile_Random_Array;
        var builder = new TiffTestFileBuilder();
        AddOnePixelRgbPage(builder, rootIccBytes);
        AddOnePixelRgbPage(builder, secondIccBytes);
        byte[] tiff = builder.Build();

        using Image<Rgba32> image = Image.Load<Rgba32>(tiff);

        Assert.Equal(2, image.Frames.Count);
        Assert.Equal(rootIccBytes, image.Metadata.IccProfile?.ToByteArray());
        Assert.Equal(rootIccBytes, image.Frames[0].Metadata.IccProfile?.ToByteArray());
        Assert.Equal(secondIccBytes, image.Frames[1].Metadata.IccProfile?.ToByteArray());
    }

    [Theory]
    [WithFile(IptcData, PixelTypes.Rgba32)]
    public void Encode_DecodedTiffWithIptcProfile_KeepsProfile<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> decoded = provider.GetImage(TiffDecoder);
        List<(IptcTag Tag, string Value)> expected = GetIptcValues(decoded.Frames.RootFrame.Metadata.IptcProfile);
        Assert.NotEmpty(expected);
        Assert.Equal(expected, GetIptcValues(decoded.Metadata.IptcProfile));

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(decoded));

        Assert.Equal(expected, GetIptcValues(image.Metadata.IptcProfile));
        Assert.Equal(expected, GetIptcValues(image.Frames.RootFrame.Metadata.IptcProfile));
    }

    [Theory]
    [WithFile(IptcData, PixelTypes.Rgba32)]
    public void Encode_EditedRootFrameIptcProfile_WritesEdit<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> decoded = provider.GetImage(TiffDecoder);
        decoded.Frames.RootFrame.Metadata.IptcProfile.SetValue(IptcTag.Caption, "edited caption");

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(decoded));

        IptcProfile iptcProfile = image.Frames.RootFrame.Metadata.IptcProfile;
        Assert.Equal("edited caption", iptcProfile.GetValues(IptcTag.Caption).Single().Value);
        Assert.Equal("author", iptcProfile.GetValues(IptcTag.Byline).Single().Value);
    }

    [Theory]
    [WithFile(IptcData, PixelTypes.Rgba32)]
    public void Encode_ReplacedRootFrameIptcProfile_WritesReplacement<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> decoded = provider.GetImage(TiffDecoder);
        var replacement = new IptcProfile();
        replacement.SetValue(IptcTag.Byline, "replaced author");
        decoded.Frames.RootFrame.Metadata.IptcProfile = replacement;

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(decoded));

        IptcProfile iptcProfile = image.Frames.RootFrame.Metadata.IptcProfile;
        Assert.Equal("replaced author", iptcProfile.GetValues(IptcTag.Byline).Single().Value);
        Assert.Empty(iptcProfile.GetValues(IptcTag.Caption));
    }

    [Fact]
    public void Encode_RootFrameProfilesWithoutImageProfiles_AreWritten()
    {
        byte[] iccBytes = GetJpegIccProfileBytes();
        using var source = new Image<Rgba32>(8, 8);
        source.Frames.RootFrame.Metadata.IccProfile = new IccProfile(iccBytes);
        source.Frames.RootFrame.Metadata.IptcProfile = new IptcProfile();
        source.Frames.RootFrame.Metadata.IptcProfile.SetValue(IptcTag.Byline, "frame author");

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        Assert.Equal(iccBytes, image.Frames.RootFrame.Metadata.IccProfile?.ToByteArray());
        Assert.Equal("frame author", image.Frames.RootFrame.Metadata.IptcProfile?.GetValues(IptcTag.Byline).Single().Value);
    }

    [Fact]
    public void Encode_ImageLevelProfiles_AreWritten()
    {
        byte[] iccBytes = GetJpegIccProfileBytes();
        using Image<Rgba32> source = CreateImageWithIccProfile(iccBytes);
        source.Metadata.IptcProfile = new IptcProfile();
        source.Metadata.IptcProfile.SetValue(IptcTag.Byline, "image author");

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        Assert.Equal(iccBytes, image.Frames.RootFrame.Metadata.IccProfile?.ToByteArray());
        Assert.Equal("image author", image.Frames.RootFrame.Metadata.IptcProfile?.GetValues(IptcTag.Byline).Single().Value);
    }

    [Fact]
    public void Encode_DecodedMultiframeWithIccProfiles_KeepsEachProfileOnItsFrame()
    {
        byte[] rootIccBytes = GetJpegIccProfileBytes();
        byte[] secondIccBytes = IccTestDataProfiles.Profile_Random_Array;
        var builder = new TiffTestFileBuilder();
        AddOnePixelRgbPage(builder, rootIccBytes);
        AddOnePixelRgbPage(builder, secondIccBytes);
        using Image<Rgba32> decoded = Image.Load<Rgba32>(builder.Build());

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(decoded));

        Assert.Equal(2, image.Frames.Count);
        Assert.Equal(rootIccBytes, image.Frames[0].Metadata.IccProfile?.ToByteArray());
        Assert.Equal(secondIccBytes, image.Frames[1].Metadata.IccProfile?.ToByteArray());
    }

    [Fact]
    public void Encode_MultiframeWithFrameProfiles_WritesEachFrameProfilesToItsOwnIfd()
    {
        byte[] rootIccBytes = GetJpegIccProfileBytes();
        byte[] secondIccBytes = IccTestDataProfiles.Profile_Random_Array;
        using var source = new Image<Rgba32>(8, 8);
        source.Frames.CreateFrame();
        source.Frames.CreateFrame();
        SetFrameProfiles(source.Frames[0].Metadata, rootIccBytes, "page 1");
        SetFrameProfiles(source.Frames[1].Metadata, secondIccBytes, "page 2");
        source.Metadata.IccProfile = new IccProfile(rootIccBytes);
        source.Metadata.IptcProfile = new IptcProfile();
        source.Metadata.IptcProfile.SetValue(IptcTag.Byline, "image author");

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        Assert.Equal(3, image.Frames.Count);
        AssertFrameProfiles(image.Frames[0].Metadata, rootIccBytes, "page 1");
        AssertFrameProfiles(image.Frames[1].Metadata, secondIccBytes, "page 2");

        // A frame without profiles of its own does not take those of another frame or of the image.
        ImageFrameMetadata thirdFrameMetadata = image.Frames[2].Metadata;
        Assert.Null(thirdFrameMetadata.IccProfile);
        Assert.Null(thirdFrameMetadata.IptcProfile);
        Assert.Null(thirdFrameMetadata.XmpProfile);
        Assert.Null(thirdFrameMetadata.ExifProfile.GetValue(ExifTag.ImageDescription));
    }

    [Fact]
    public void Encode_JpegWithExif_KeepsExif()
    {
        using Image<Rgba32> source = LoadImage(TestImages.Jpeg.Baseline.Exif);
        ExifProfile expected = source.Metadata.ExifProfile;

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        ExifProfile actual = image.Frames.RootFrame.Metadata.ExifProfile;
        AssertHasSameValue(expected, actual, ExifTag.Make);
        AssertHasSameValue(expected, actual, ExifTag.Model);
        AssertHasSameValue(expected, actual, ExifTag.ExposureTime);
        AssertHasSameValue(expected, actual, ExifTag.DateTimeOriginal);
        AssertHasSameValue(expected, actual, ExifTag.MakerNote);
    }

    [Theory]
    [InlineData(TestImages.Jpeg.Baseline.ExtendedXmp)]
    [InlineData(TestImages.Png.XmpColorPalette)]
    [InlineData(TestImages.Webp.Lossy.WithXmp)]
    public void Encode_ImageWithXmp_KeepsXmp(string imagePath)
    {
        using Image<Rgba32> source = LoadImage(imagePath);
        byte[] expected = source.Metadata.XmpProfile.ToByteArray();

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        Assert.Equal(expected, image.Frames.RootFrame.Metadata.XmpProfile?.ToByteArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Encode_RootFrameExifOrXmp_WinsOverImageProfileOfTheSameKind(bool frameHasExif)
    {
        using var source = new Image<Rgba32>(8, 8);
        source.Metadata.ExifProfile = CreateExifProfile("image");
        source.Metadata.XmpProfile = CreateXmpProfile("image");
        if (frameHasExif)
        {
            source.Frames.RootFrame.Metadata.ExifProfile = CreateExifProfile("frame");
        }
        else
        {
            source.Frames.RootFrame.Metadata.XmpProfile = CreateXmpProfile("frame");
        }

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        ImageFrameMetadata metadata = image.Frames.RootFrame.Metadata;
        Assert.Equal(frameHasExif ? "frame" : "image", metadata.ExifProfile.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal(CreateXmpProfile(frameHasExif ? "image" : "frame").Data, metadata.XmpProfile?.Data);
    }

    [Fact]
    public void Encode_MultiframeWithImageExifAndXmp_WritesThemToTheFirstPageOnly()
    {
        using var source = new Image<Rgba32>(8, 8);
        source.Frames.CreateFrame();
        source.Metadata.ExifProfile = CreateExifProfile("image");
        source.Metadata.XmpProfile = CreateXmpProfile("image");

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        Assert.Equal(2, image.Frames.Count);
        Assert.Equal("image", image.Frames[0].Metadata.ExifProfile.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal(CreateXmpProfile("image").Data, image.Frames[0].Metadata.XmpProfile?.Data);
        Assert.Null(image.Frames[1].Metadata.ExifProfile.GetValue(ExifTag.ImageDescription));
        Assert.Null(image.Frames[1].Metadata.XmpProfile);
    }

    [Fact]
    public void Encode_ImageExif_IsNotChanged()
    {
        byte[] xmpBytes = CreateXmpProfile("in Exif").Data;
        using var source = new Image<Rgba32>(8, 8);
        source.Metadata.ExifProfile = CreateExifProfile("image");
        source.Metadata.ExifProfile.SetValue(ExifTag.XMP, xmpBytes);

        EncodeTiff(source);

        Assert.Equal(2, source.Metadata.ExifProfile.Values.Count);
        Assert.Equal("image", source.Metadata.ExifProfile.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal(xmpBytes, source.Metadata.ExifProfile.GetValue(ExifTag.XMP)?.Value);
    }

    [Theory]
    [InlineData(SampleMetadata)]
    [InlineData(InvalidIptcData)]
    [InlineData(Rgba8BitUnassociatedAlpha)]
    [InlineData(Issues1716Rgb161616BitLittleEndian)]
    public void Encode_DecodedTiffWithXmpRemoved_WritesNoXmp(string imagePath)
    {
        using Image<Rgba32> source = LoadImage(imagePath);
        byte[] xmpBytes = source.Frames.RootFrame.Metadata.XmpProfile.ToByteArray();
        byte[] withXmp = EncodeTiff(source);
        Assert.True(withXmp.AsSpan().IndexOf(xmpBytes) >= 0);
        Assert.Contains((ushort)ExifTag.XMP, ReadPageTags(withXmp).Single());

        source.Metadata.XmpProfile = null;
        source.Frames.RootFrame.Metadata.XmpProfile = null;
        byte[] withoutXmp = EncodeTiff(source);

        Assert.True(withoutXmp.AsSpan().IndexOf(xmpBytes) < 0);
        Assert.True(withoutXmp.AsSpan().IndexOf(Encoding.ASCII.GetBytes("adobe:ns:meta")) < 0);
        Assert.DoesNotContain((ushort)ExifTag.XMP, ReadPageTags(withoutXmp).Single());
    }

    [Fact]
    public void Encode_DecodedMultiframeWithProfilesRemoved_WritesThemOnNoPage()
    {
        using Image<Rgba32> source = LoadTwoPagesWithProfiles();
        RemoveProfiles(source);

        byte[] tiff = EncodeTiff(source);

        Assert.True(tiff.AsSpan().IndexOf(Encoding.ASCII.GetBytes("adobe:ns:meta")) < 0);
        List<List<ushort>> pages = ReadPageTags(tiff);
        Assert.Equal(2, pages.Count);
        Assert.All(pages, tags =>
        {
            Assert.Contains((ushort)ExifTag.ImageDescription, tags);
            Assert.DoesNotContain((ushort)ExifTag.XMP, tags);
            Assert.DoesNotContain((ushort)ExifTag.IccProfile, tags);
            Assert.DoesNotContain((ushort)ExifTag.IPTC, tags);
        });
    }

    [Fact]
    public void Encode_DecodedMultiframeWithXmpEdits_AppliesThemToTheirOwnPage()
    {
        using Image<Rgba32> source = LoadTwoPagesWithProfiles();
        source.Frames[0].Metadata.XmpProfile = CreateXmpProfile("replaced");
        source.Frames[1].Metadata.XmpProfile = null;

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        Assert.Equal(CreateXmpProfile("replaced").Data, image.Frames[0].Metadata.XmpProfile?.Data);
        Assert.Null(image.Frames[1].Metadata.XmpProfile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Encode_DecodedMultiframeTwice_WritesTheSameAndKeepsTheExif(bool removeProfiles)
    {
        using Image<Rgba32> source = LoadTwoPagesWithProfiles();
        if (removeProfiles)
        {
            RemoveProfiles(source);
        }

        byte[][] expectedExif = GetExifBytes(source);

        byte[] first = EncodeTiff(source);
        byte[] second = EncodeTiff(source);

        Assert.Equal(expectedExif, GetExifBytes(source));
        Assert.Equal(first, second);
        if (!removeProfiles)
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(first);
            AssertFrameProfiles(image.Frames[0].Metadata, GetJpegIccProfileBytes(), "page 1");
            AssertFrameProfiles(image.Frames[1].Metadata, IccTestDataProfiles.Profile_Random_Array, "page 2");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Encode_ProfilesOnlyAsExifTags_AreNotWritten(bool onImage)
    {
        // The Exif of a decoded TIFF frame holds the XMP, ICC and IPTC tags as well.
        using Image<Rgba32> decoded = LoadTwoPagesWithProfiles();
        ExifProfile exifProfile = decoded.Frames.RootFrame.Metadata.ExifProfile;
        Assert.NotNull(exifProfile.GetValue(ExifTag.XMP));
        Assert.NotNull(exifProfile.GetValue(ExifTag.IccProfile));
        Assert.NotNull(exifProfile.GetValue(ExifTag.IPTC));
        byte[] expectedExif = exifProfile.ToByteArray();
        using var source = new Image<Rgba32>(8, 8);
        if (onImage)
        {
            source.Metadata.ExifProfile = exifProfile;
        }
        else
        {
            source.Frames.RootFrame.Metadata.ExifProfile = exifProfile;
        }

        List<ushort> tags = ReadPageTags(EncodeTiff(source)).Single();

        Assert.Contains((ushort)ExifTag.ImageDescription, tags);
        Assert.DoesNotContain((ushort)ExifTag.XMP, tags);
        Assert.DoesNotContain((ushort)ExifTag.IccProfile, tags);
        Assert.DoesNotContain((ushort)ExifTag.IPTC, tags);
        Assert.Equal(expectedExif, exifProfile.ToByteArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Encode_DecodedMultiframeWithPhotoshopData_WritesItOnNoPage(bool removeProfiles)
    {
        using Image<Rgba32> source = LoadTwoPagesWithPhotoshopData();
        if (removeProfiles)
        {
            RemoveProfiles(source);
        }

        byte[][] expectedExif = GetExifBytes(source);

        byte[] tiff = EncodeTiff(source);

        AssertHasNoPhotoshopData(tiff, expectedPages: 2);
        Assert.Equal(expectedExif, GetExifBytes(source));
        using Image<Rgba32> image = Image.Load<Rgba32>(tiff);
        for (int i = 0; i < 2; i++)
        {
            ImageFrameMetadata metadata = image.Frames[i].Metadata;
            if (removeProfiles)
            {
                Assert.Equal($"page {i}", metadata.ExifProfile.GetValue(ExifTag.ImageDescription)?.Value);
                Assert.Null(metadata.XmpProfile);
                Assert.Null(metadata.IptcProfile);
                Assert.Null(metadata.IccProfile);
            }
            else
            {
                AssertFrameProfiles(metadata, GetJpegIccProfileBytes(), $"page {i}");
            }
        }
    }

    [Fact]
    public void Encode_ImageExifWithPhotoshopData_LeavesItOut()
    {
        using Image<Rgba32> decoded = LoadTwoPagesWithPhotoshopData();
        ExifProfile exifProfile = decoded.Frames.RootFrame.Metadata.ExifProfile;
        byte[] expectedExif = exifProfile.ToByteArray();
        using var source = new Image<Rgba32>(8, 8);
        source.Metadata.ExifProfile = exifProfile;

        byte[] tiff = EncodeTiff(source);

        AssertHasNoPhotoshopData(tiff, expectedPages: 1);
        Assert.Equal(expectedExif, exifProfile.ToByteArray());
        using Image<Rgba32> image = Image.Load<Rgba32>(tiff);
        Assert.Equal("page 0", image.Frames.RootFrame.Metadata.ExifProfile.GetValue(ExifTag.ImageDescription)?.Value);
    }

    [Theory]
    [InlineData(0x5012)] // ThumbnailFormat
    [InlineData(0x501B)] // ThumbnailData
    [InlineData(0x5034)] // ThumbnailArtist
    [InlineData(0x503B)] // ThumbnailCopyright
    [InlineData(0x8568)] // AFCP IPTC
    [InlineData(0x8606)] // LeafData
    [InlineData(0xB4C3)] // HasselbladRawImage
    [InlineData(0xC51B)] // HasselbladExif
    [InlineData(0xC573)] // OriginalFileName
    [InlineData(0xC634)] // DNGPrivateData
    [InlineData(0xC68B)] // OriginalRawFileName
    [InlineData(0xC68C)] // OriginalRawFileData
    [InlineData(0xC68F)] // AsShotICCProfile
    [InlineData(0xC691)] // CurrentICCProfile
    [InlineData(0xCD41)] // JUMBF
    [InlineData(0xFE4C)] // RawFile
    public void Encode_TagWithCopyOfSourceData_IsWrittenOnNoPageAndNotFromTheImage(int tag)
    {
        byte[] marker = Encoding.ASCII.GetBytes("COPY-SECRET\0");
        using Image<Rgba32> decoded = LoadTwoPagesWithTag((ushort)tag, ExifDataType.Undefined, marker);
        RemoveProfiles(decoded);
        using var withImageExif = new Image<Rgba32>(8, 8);
        withImageExif.Metadata.ExifProfile = decoded.Frames.RootFrame.Metadata.ExifProfile.DeepClone();
        byte[][] expectedExif = GetTagData(decoded, (ushort)tag);
        Assert.All(expectedExif, data => Assert.Equal(marker, data));

        byte[] fromFrames = EncodeTiff(decoded);
        byte[] fromImage = EncodeTiff(withImageExif);

        Assert.True(fromFrames.AsSpan().IndexOf(marker) < 0);
        Assert.True(fromImage.AsSpan().IndexOf(marker) < 0);
        Assert.Equal(expectedExif, GetTagData(decoded, (ushort)tag));
        Assert.Contains(withImageExif.Metadata.ExifProfile.Values, value => (ushort)value.Tag == tag);
        using Image<Rgba32> saved = Image.Load<Rgba32>(fromFrames);
        Assert.Equal("page 0", saved.Frames[0].Metadata.ExifProfile.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal("page 1", saved.Frames[1].Metadata.ExifProfile.GetValue(ExifTag.ImageDescription)?.Value);
    }

    [Theory]
    [InlineData(0x013B, ExifDataType.Ascii)] // Artist
    [InlineData(0x8298, ExifDataType.Ascii)] // Copyright
    [InlineData(0x9213, ExifDataType.Ascii)] // ImageHistory
    [InlineData(0x927C, ExifDataType.Undefined)] // MakerNote
    [InlineData(0x9C9B, ExifDataType.Byte)] // XPTitle
    [InlineData(0x9C9D, ExifDataType.Byte)] // XPAuthor
    [InlineData(0x9C9E, ExifDataType.Byte)] // XPKeywords
    [InlineData(0xC4A5, ExifDataType.Undefined)] // PrintIM
    [InlineData(0xC7A5, ExifDataType.Undefined)] // BaselineExposureOffset
    [InlineData(0xEA1C, ExifDataType.Undefined)] // Padding
    public void Encode_ExifTagThatIsNoCopy_IsKept(int tag, object dataType)
    {
        // An even number of bytes, because the XP tags hold UTF-16.
        byte[] data = Encoding.ASCII.GetBytes("ORDINARY-VALUE.\0");
        using Image<Rgba32> decoded = LoadTwoPagesWithTag((ushort)tag, (ExifDataType)dataType, data);
        using var withImageExif = new Image<Rgba32>(8, 8);
        withImageExif.Metadata.ExifProfile = decoded.Frames.RootFrame.Metadata.ExifProfile.DeepClone();
        object expected = GetTagValue(decoded.Frames.RootFrame, (ushort)tag);
        Assert.NotNull(expected);

        using Image<Rgba32> fromFrames = Image.Load<Rgba32>(EncodeTiff(decoded));
        using Image<Rgba32> fromImage = Image.Load<Rgba32>(EncodeTiff(withImageExif));

        Assert.Equal(expected, GetTagValue(fromFrames.Frames[0], (ushort)tag));
        Assert.Equal(expected, GetTagValue(fromFrames.Frames[1], (ushort)tag));
        Assert.Equal(expected, GetTagValue(fromImage.Frames.RootFrame, (ushort)tag));
    }

    [Fact]
    public void Encode_ImageProfilesWithoutValue_AreLeftOut()
    {
        using var source = new Image<Rgba32>(8, 8);
        source.Metadata.ExifProfile = CreateExifProfile("image");
        source.Metadata.ExifProfile.SetValue(ExifTag.Make, null);
        source.Metadata.ExifProfile.SetValue(ExifTag.LensModel, null);
        source.Metadata.ExifProfile.SetValue(ExifTag.MakerNote, Array.Empty<byte>());
        source.Metadata.XmpProfile = new XmpProfile(Array.Empty<byte>());

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        ImageFrameMetadata metadata = image.Frames.RootFrame.Metadata;
        Assert.Equal("image", metadata.ExifProfile.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Null(metadata.ExifProfile.GetValue(ExifTag.Make));
        Assert.Null(metadata.ExifProfile.GetValue(ExifTag.LensModel));
        Assert.Null(metadata.ExifProfile.GetValue(ExifTag.MakerNote));
        Assert.Null(metadata.XmpProfile);
    }

    [Fact]
    public void Encode_EmptyValueForEveryTag_WritesNoEntryWithoutValues()
    {
        var profile = new ExifProfile();
        foreach (PropertyInfo property in typeof(ExifTag).GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            Type valueType = property.PropertyType.GenericTypeArguments[0];
            object emptyValue = valueType == typeof(string)
                ? string.Empty
                : valueType.IsArray ? Array.CreateInstance(valueType.GetElementType(), 0) : null;
            var tag = (ExifTag)property.GetValue(null);
            if (emptyValue is not null && ExifValues.Create(tag) is not null)
            {
                profile.SetValueInternal(tag, emptyValue);
            }
        }

        Assert.Contains(profile.Values, v => v.Tag == ExifTag.XPTitle);
        Assert.Contains(profile.Values, v => v.Tag == ExifTag.MakerNote);
        using var source = new Image<Rgb24>(8, 8);
        source.Metadata.ExifProfile = profile;

        byte[] tiff = EncodeTiff(source);

        Assert.DoesNotContain(ReadFirstIfd(tiff), e => e.Count == 0);
        Assert.DoesNotContain(ReadFirstIfd(tiff), e => e.Tag is (ushort)ExifTagValue.SubIFDOffset or (ushort)ExifTagValue.GPSIFDOffset);
        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);
        ImageComparer.Exact.VerifySimilarity(source, image);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Encode_EmptyProfile_WritesNoEntryWithoutValues(bool hasXmp, bool hasIptc, bool hasIcc)
    {
        using var source = new Image<Rgb24>(8, 8);
        source.Metadata.XmpProfile = hasXmp ? new XmpProfile(Array.Empty<byte>()) : null;
        source.Metadata.IptcProfile = hasIptc ? new IptcProfile() : null;
        source.Metadata.IccProfile = hasIcc ? new IccProfile(Array.Empty<byte>()) : null;

        byte[] tiff = EncodeTiff(source);

        Assert.DoesNotContain(ReadFirstIfd(tiff), e => e.Count == 0);
        using Image<Rgb24> image = Image.Load<Rgb24>(tiff);
        ImageComparer.Exact.VerifySimilarity(source, image);
    }

    [Theory]
    [InlineData((ushort)ExifTagValue.InteroperabilityIFD)]
    [InlineData((ushort)ExifTagValue.GlobalParametersIFD)]
    public void Encode_ImageExifWithDirectoryPointer_LeavesItOut(ushort pointerTag)
    {
        var pointer = new ExifLong((ExifTagValue)pointerTag) { Value = 8 };
        using var source = new Image<Rgba32>(8, 8);
        source.Metadata.ExifProfile = new ExifProfile(new List<IExifValue> { pointer }, Array.Empty<ExifTag>());

        byte[] tiff = EncodeTiff(source);

        Assert.DoesNotContain(ReadFirstIfd(tiff), e => e.Tag == pointerTag);
    }

    [Fact]
    public void Encode_ImageExifThatWasNotRead_KeepsItsBytes()
    {
        // Once the values of a profile are read, ToByteArray writes only those, so it loses the thumbnail. The extra byte stands for it.
        byte[] exifBytes = CreateExifProfile("image").ToByteArray().Append((byte)1).ToArray();
        using var source = new Image<Rgba32>(8, 8);
        source.Metadata.ExifProfile = new ExifProfile(exifBytes);

        EncodeTiff(source);

        Assert.Equal(exifBytes, source.Metadata.ExifProfile.ToByteArray());
    }

    [Fact]
    public void Encode_ImageExifWithImageDataTags_WritesTheTagsOfTheEncodedData()
    {
        using Image<Rgb24> source = Image.Load<Rgb24>(TestFile.Create(TestImages.Jpeg.Baseline.Exif).Bytes);
        ExifProfile exifProfile = source.Metadata.ExifProfile;
        exifProfile.SetValue(ExifTag.ImageWidth, 1U);
        exifProfile.SetValue(ExifTag.ImageLength, 1U);
        exifProfile.SetValue(ExifTag.BitsPerSample, new ushort[] { 1 });
        exifProfile.SetValue(ExifTag.Compression, (ushort)TiffCompression.OldJpeg);
        exifProfile.SetValue(ExifTag.StripOffsets, new Number[] { 1U });
        exifProfile.SetValue(ExifTag.StripByteCounts, new Number[] { 1U });
        exifProfile.SetValue(ExifTag.RowsPerStrip, 1U);
        exifProfile.SetValue(ExifTag.JPEGInterchangeFormat, 1U);
        exifProfile.SetValue(ExifTag.JPEGInterchangeFormatLength, 1U);

        using Image<Rgb24> image = Image.Load<Rgb24>(EncodeTiff(source));

        ImageComparer.Exact.VerifySimilarity(source, image);
    }

    [Theory]
    [InlineData(ExifParts.None)]
    [InlineData(ExifParts.IfdTags)]
    [InlineData(ExifParts.ExifTags)]
    [InlineData(ExifParts.GpsTags)]
    [InlineData(ExifParts.All)]
    public void Encode_ImageExifParts_AreRespected(ExifParts parts)
    {
        using var source = new Image<Rgba32>(8, 8);
        source.Metadata.ExifProfile = CreateExifProfile("image");
        source.Metadata.ExifProfile.SetValue(ExifTag.FNumber, new Rational(28, 10));
        source.Metadata.ExifProfile.SetValue(ExifTag.GPSMapDatum, "WGS-84");
        source.Metadata.ExifProfile.Parts = parts;

        using Image<Rgba32> image = Image.Load<Rgba32>(EncodeTiff(source));

        ExifProfile actual = image.Frames.RootFrame.Metadata.ExifProfile;
        Assert.Equal(parts.HasFlag(ExifParts.IfdTags), actual.GetValue(ExifTag.ImageDescription) is not null);
        Assert.Equal(parts.HasFlag(ExifParts.ExifTags), actual.GetValue(ExifTag.FNumber) is not null);
        Assert.Equal(parts.HasFlag(ExifParts.GpsTags), actual.GetValue(ExifTag.GPSMapDatum) is not null);
    }

    // The expected hashes were captured from the encoder output before the fix for #90,
    // which writes the metadata of every frame. Single-page output must not change.
    // A change that is meant to alter single-page output must check the new output and recapture these hashes.
    [Theory]
    [InlineData(false, "D2B1045E53C83749186F1CD6E419885D2173A7F0D4BD5EC416B898857E24F524")]
    [InlineData(true, "E07EDC36FDF3BC8DE5E9BAFD8252F418F21E38AD6D2B6E6048C6AB5E6073780C")]
    public void Encode_SinglePage_OutputIsUnchanged(bool withProfiles, string expectedSha256)
    {
        using var source = new Image<Rgba32>(5, 3);
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                source[x, y] = new Rgba32((byte)(x * 50), (byte)(y * 100), (byte)((x + y) * 30), 255);
            }
        }

        if (withProfiles)
        {
            source.Metadata.HorizontalResolution = 300;
            source.Metadata.VerticalResolution = 300;
            SetFrameProfiles(source.Frames.RootFrame.Metadata, GetJpegIccProfileBytes(), "single page");
        }

        string actualSha256 = Convert.ToHexString(SHA256.HashData(EncodeTiff(source)));

        Assert.Equal(expectedSha256, actualSha256);
    }

    private static Image<Rgba32> LoadImage(string path) => Image.Load<Rgba32>(TestFile.Create(path).Bytes);

    private static void AssertHasSameValue<TValueType>(ExifProfile expected, ExifProfile actual, ExifTag<TValueType> tag)
    {
        Assert.NotNull(expected.GetValue(tag));
        Assert.NotNull(actual.GetValue(tag));
        Assert.Equal(expected.GetValue(tag).Value, actual.GetValue(tag).Value);
    }

    private static ExifProfile CreateExifProfile(string description)
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.ImageDescription, description);
        return profile;
    }

    private static XmpProfile CreateXmpProfile(string text)
        => new(Encoding.UTF8.GetBytes($"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">{text}</x:xmpmeta>"));

    private static void SetFrameProfiles(ImageFrameMetadata metadata, byte[] iccBytes, string text)
    {
        metadata.IccProfile = new IccProfile(iccBytes);
        metadata.IptcProfile = new IptcProfile();
        metadata.IptcProfile.SetValue(IptcTag.Byline, text);
        metadata.XmpProfile = new XmpProfile(Encoding.UTF8.GetBytes($"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">{text}</x:xmpmeta>"));
        metadata.ExifProfile = new ExifProfile();
        metadata.ExifProfile.SetValue(ExifTag.ImageDescription, text);
    }

    private static void AssertFrameProfiles(ImageFrameMetadata metadata, byte[] iccBytes, string text)
    {
        Assert.Equal(iccBytes, metadata.IccProfile?.ToByteArray());
        Assert.Equal(text, metadata.IptcProfile?.GetValues(IptcTag.Byline).Single().Value);
        Assert.Equal(Encoding.UTF8.GetBytes($"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">{text}</x:xmpmeta>"), metadata.XmpProfile?.Data);
        Assert.Equal(text, metadata.ExifProfile?.GetValue(ExifTag.ImageDescription)?.Value);
    }

    private static byte[] GetJpegIccProfileBytes()
    {
        using Image<Rgba32> jpeg = Image.Load<Rgba32>(TestFile.Create(TestImages.Jpeg.Baseline.Snake).Bytes);
        return jpeg.Metadata.IccProfile.ToByteArray();
    }

    private static void AddOnePixelRgbPage(TiffTestFileBuilder builder, byte[] iccBytes)
        => builder
            .AddPage(new byte[] { 1, 2, 3 })
            .AddLong(ExifTagValue.ImageWidth, 1)
            .AddLong(ExifTagValue.ImageLength, 1)
            .AddShort(ExifTagValue.BitsPerSample, 8, 8, 8)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.Rgb)
            .AddShort(ExifTagValue.SamplesPerPixel, 3)
            .AddLong(ExifTagValue.RowsPerStrip, 1)
            .AddEntry(ExifTagValue.IccProfile, ExifDataType.Undefined, (uint)iccBytes.Length, iccBytes);

    private static Image<Rgba32> CreateImageWithIccProfile(byte[] iccBytes)
    {
        var image = new Image<Rgba32>(8, 8);
        image.Metadata.IccProfile = new IccProfile(iccBytes);
        return image;
    }

    private static Image<Rgba32> LoadTwoPagesWithProfiles()
    {
        using var source = new Image<Rgba32>(8, 8);
        source.Frames.CreateFrame();
        SetFrameProfiles(source.Frames[0].Metadata, GetJpegIccProfileBytes(), "page 1");
        SetFrameProfiles(source.Frames[1].Metadata, IccTestDataProfiles.Profile_Random_Array, "page 2");
        return Image.Load<Rgba32>(EncodeTiff(source));
    }

    private static Image<Rgba32> LoadTwoPagesWithPhotoshopData()
    {
        byte[] iccBytes = GetJpegIccProfileBytes();
        byte[] imageResources = CreateImageResource(0x0404, "IPTC-SECRET").Concat(CreateImageResource(0x0424, "XMP-SECRET")).ToArray();
        byte[] imageSourceData = Encoding.ASCII.GetBytes("Adobe Photoshop Document Data Block\0LAYER-SECRET");
        var builder = new TiffTestFileBuilder();
        for (int i = 0; i < 2; i++)
        {
            byte[] description = Encoding.ASCII.GetBytes($"page {i}\0");
            byte[] xmp = CreateXmpProfile($"page {i}").Data;
            var iptcProfile = new IptcProfile();
            iptcProfile.SetValue(IptcTag.Byline, $"page {i}");
            iptcProfile.UpdateData();
            AddOnePixelRgbPage(builder, iccBytes);
            builder
                .AddEntry(ExifTagValue.ImageDescription, ExifDataType.Ascii, (uint)description.Length, description)
                .AddEntry(ExifTagValue.XMP, ExifDataType.Byte, (uint)xmp.Length, xmp)
                .AddEntry(ExifTagValue.IPTC, ExifDataType.Byte, (uint)iptcProfile.Data.Length, iptcProfile.Data)
                .AddEntry(ExifTagValue.Photoshop, ExifDataType.Byte, (uint)imageResources.Length, imageResources)
                .AddEntry(ExifTagValue.ImageSourceData, ExifDataType.Undefined, (uint)imageSourceData.Length, imageSourceData);
        }

        Image<Rgba32> image = Image.Load<Rgba32>(builder.Build());
        Assert.All(image.Frames.Cast<ImageFrame>(), frame =>
        {
            Assert.Contains(frame.Metadata.ExifProfile.Values, value => (ushort)value.Tag == (ushort)ExifTagValue.Photoshop);
            Assert.Contains(frame.Metadata.ExifProfile.Values, value => (ushort)value.Tag == (ushort)ExifTagValue.ImageSourceData);
        });
        return image;
    }

    private static Image<Rgba32> LoadTwoPagesWithTag(ushort tag, ExifDataType dataType, byte[] data)
    {
        byte[] iccBytes = GetJpegIccProfileBytes();
        var builder = new TiffTestFileBuilder();
        for (int i = 0; i < 2; i++)
        {
            byte[] description = Encoding.ASCII.GetBytes($"page {i}\0");
            AddOnePixelRgbPage(builder, iccBytes);
            builder
                .AddEntry(ExifTagValue.ImageDescription, ExifDataType.Ascii, (uint)description.Length, description)
                .AddEntry((ExifTagValue)tag, dataType, (uint)data.Length, data);
        }

        return Image.Load<Rgba32>(builder.Build());
    }

    private static object GetTagValue(ImageFrame frame, ushort tag)
        => frame.Metadata.ExifProfile.Values.SingleOrDefault(value => (ushort)value.Tag == tag)?.GetValue();

    private static byte[][] GetTagData(Image<Rgba32> image, ushort tag)
        => image.Frames.Cast<ImageFrame>().Select(frame => (byte[])GetTagValue(frame, tag)).ToArray();

    private static byte[] CreateImageResource(ushort id, string text)
    {
        // Signature, ID, empty name, length and data, which is padded to an even length.
        byte[] resource = new byte[12 + text.Length + (text.Length % 2)];
        Encoding.ASCII.GetBytes("8BIM", resource);
        BinaryPrimitives.WriteUInt16BigEndian(resource.AsSpan(4), id);
        BinaryPrimitives.WriteInt32BigEndian(resource.AsSpan(8), text.Length);
        Encoding.ASCII.GetBytes(text, resource.AsSpan(12));
        return resource;
    }

    private static void AssertHasNoPhotoshopData(byte[] tiff, int expectedPages)
    {
        Assert.True(tiff.AsSpan().IndexOf(Encoding.ASCII.GetBytes("-SECRET")) < 0);
        List<List<ushort>> pages = ReadPageTags(tiff);
        Assert.Equal(expectedPages, pages.Count);
        Assert.All(pages, tags =>
        {
            Assert.DoesNotContain((ushort)ExifTagValue.Photoshop, tags);
            Assert.DoesNotContain((ushort)ExifTagValue.ImageSourceData, tags);
        });
    }

    private static void RemoveProfiles(Image image)
    {
        image.Metadata.IccProfile = null;
        image.Metadata.IptcProfile = null;
        foreach (ImageFrame frame in image.Frames)
        {
            frame.Metadata.XmpProfile = null;
            frame.Metadata.IccProfile = null;
            frame.Metadata.IptcProfile = null;
        }
    }

    private static byte[][] GetExifBytes(Image<Rgba32> image)
        => image.Frames.Cast<ImageFrame>().Select(frame => frame.Metadata.ExifProfile.ToByteArray()).ToArray();

    private static List<(ushort Tag, uint Count)> ReadFirstIfd(ReadOnlySpan<byte> tiff)
        => ReadIfd(tiff, BinaryPrimitives.ReadInt32LittleEndian(tiff.Slice(4)), out _);

    private static List<List<ushort>> ReadPageTags(ReadOnlySpan<byte> tiff)
    {
        var pages = new List<List<ushort>>();
        int offset = BinaryPrimitives.ReadInt32LittleEndian(tiff.Slice(4));
        while (offset != 0)
        {
            pages.Add(ReadIfd(tiff, offset, out offset).ConvertAll(entry => entry.Tag));
        }

        return pages;
    }

    private static List<(ushort Tag, uint Count)> ReadIfd(ReadOnlySpan<byte> tiff, int offset, out int nextOffset)
    {
        var entries = new List<(ushort Tag, uint Count)>();
        ReadOnlySpan<byte> ifd = tiff.Slice(offset);
        int entryCount = BinaryPrimitives.ReadUInt16LittleEndian(ifd);
        for (int i = 0; i < entryCount; i++)
        {
            ReadOnlySpan<byte> entry = ifd.Slice(2 + (i * 12), 12);
            entries.Add((BinaryPrimitives.ReadUInt16LittleEndian(entry), BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(4))));
        }

        nextOffset = BinaryPrimitives.ReadInt32LittleEndian(ifd.Slice(2 + (entryCount * 12)));
        return entries;
    }

    private static byte[] EncodeTiff(Image image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, new TiffEncoder());
        return stream.ToArray();
    }

    private static List<(IptcTag Tag, string Value)> GetIptcValues(IptcProfile profile)
        => profile?.Values.Select(v => (v.Tag, v.Value)).ToList();
}
