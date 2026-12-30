// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats;

/// <summary>
/// Tests for the Exif and XMP that encoders take from the root frame. TIFF is the format that has them there.
/// </summary>
public class EncoderFrameProfileTests
{
    private static readonly Dictionary<string, IImageEncoder> Encoders = new()
    {
        { "jpeg", new JpegEncoder() },
        { "png", new PngEncoder() },
        { "webp lossy", new WebpEncoder { FileFormat = WebpFileFormatType.Lossy } },
        { "webp lossless", new WebpEncoder { FileFormat = WebpFileFormatType.Lossless } },
        { "jxl", new JxlEncoder() },
        { "tiff", new TiffEncoder() },
    };

    public static TheoryData<string> OtherFormats { get; } = new() { "jpeg", "png", "webp lossy", "webp lossless", "jxl" };

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_DecodedTiff_KeepsExifAndXmpAndDoesNotChangeTheSource(string format)
    {
        using Image<Rgba32> image = LoadTiff(CreateExif("page"), CreateXmp("page"));
        ImageFrameMetadata frame = image.Frames.RootFrame.Metadata;
        byte[] exifBefore = frame.ExifProfile.ToByteArray();

        using Image<Rgba32> saved = SaveAndLoad(image, format);

        ExifProfile exif = saved.Metadata.ExifProfile;
        Assert.Equal("page", exif?.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal("Canon", exif.GetValue(ExifTag.Make)?.Value);
        Assert.Equal("EOS", exif.GetValue(ExifTag.Model)?.Value);
        Assert.Equal(new Rational(1, 125), exif.GetValue(ExifTag.ExposureTime)?.Value);
        Assert.Equal(CreateXmp("page").Data, saved.Metadata.XmpProfile?.Data);

        Assert.Null(image.Metadata.ExifProfile);
        Assert.Null(image.Metadata.XmpProfile);
        Assert.Equal(exifBefore, frame.ExifProfile.ToByteArray());
        Assert.Equal(CreateXmp("page").Data, frame.XmpProfile.Data);
    }

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_ImageProfile_WinsOverTheFrameProfileOfTheSameKind(string format)
    {
        using Image<Rgba32> image = LoadTiff(CreateExif("page"), CreateXmp("page"));

        image.Metadata.ExifProfile = CreateExif("image");
        using Image<Rgba32> withImageExif = SaveAndLoad(image, format);
        image.Metadata.ExifProfile = null;
        image.Metadata.XmpProfile = CreateXmp("image");
        using Image<Rgba32> withImageXmp = SaveAndLoad(image, format);

        Assert.Equal("image", withImageExif.Metadata.ExifProfile?.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal(CreateXmp("page").Data, withImageExif.Metadata.XmpProfile?.Data);
        Assert.Equal("page", withImageXmp.Metadata.ExifProfile?.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal(CreateXmp("image").Data, withImageXmp.Metadata.XmpProfile?.Data);
    }

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_FrameExif_LeavesOutTagsThatAreOnlyValidInTheTiff(string format)
    {
        using var image = new Image<Rgba32>(8, 8);
        ExifProfile exif = CreateExif("page");
        exif.SetValue(ExifTag.ImageWidth, 1U);
        exif.SetValue(ExifTag.BitsPerSample, new ushort[] { 8, 8, 8 });
        exif.SetValue(ExifTag.Compression, (ushort)5);
        exif.SetValue(ExifTag.StripOffsets, new Number[] { 8U });
        exif.SetValue(ExifTag.StripByteCounts, new Number[] { 8U });
        exif.SetValue(ExifTag.TileWidth, 16U);
        exif.SetValue(ExifTag.JPEGTables, new byte[] { 1, 2, 3 });
        exif.SetValue(ExifTag.XMP, new byte[] { 1, 2, 3 });
        var values = new List<IExifValue>(exif.Values)
        {
            new ExifLong(ExifTagValue.SubfileType) { Value = 0 },
            new ExifLong(ExifTagValue.InteroperabilityIFD) { Value = 8 },
            new ExifByteArray(ExifTagValue.IPTC, ExifDataType.Undefined) { Value = new byte[] { 1, 2, 3 } },
            new ExifByteArray(ExifTagValue.IccProfile, ExifDataType.Undefined) { Value = new byte[] { 1, 2, 3 } },
            new ExifByteArray(ExifTagValue.Photoshop, ExifDataType.Undefined) { Value = new byte[] { 1, 2, 3 } },
            new ExifByteArray(ExifTagValue.ImageSourceData, ExifDataType.Undefined) { Value = new byte[] { 1, 2, 3 } },
        };
        image.Frames.RootFrame.Metadata.ExifProfile = new ExifProfile(values, Array.Empty<ExifTag>());

        using Image<Rgba32> saved = SaveAndLoad(image, format);

        ExifTag[] expected =
        {
            ExifTag.ImageDescription, ExifTag.Make, ExifTag.Model, ExifTag.XResolution, ExifTag.YResolution, ExifTag.ResolutionUnit,
            ExifTag.ExposureTime
        };
        Assert.Equal(
            expected.Select(tag => (ushort)tag).OrderBy(tag => tag),
            saved.Metadata.ExifProfile.Values.Select(value => (ushort)value.Tag).OrderBy(tag => tag));
        Assert.Null(saved.Metadata.XmpProfile);
    }

    [Theory]
    [InlineData(TestImages.Tiff.SampleMetadata)]
    [InlineData(TestImages.Tiff.RgbPaletteDeflate)]
    [InlineData(TestImages.Tiff.Rgba8BitUnassociatedAlpha)]
    [InlineData(TestImages.Tiff.MultiframeDeflateWithPreview)]
    public void Encode_TiffFile_WritesNoLayoutTag(string path)
    {
        ExifTag[] layoutTags =
        {
            ExifTag.ImageWidth, ExifTag.ImageLength, ExifTag.BitsPerSample, ExifTag.Compression, ExifTag.PhotometricInterpretation,
            ExifTag.StripOffsets, ExifTag.StripByteCounts, ExifTag.RowsPerStrip, ExifTag.SamplesPerPixel, ExifTag.PlanarConfiguration,
            ExifTag.TileWidth, ExifTag.TileLength, ExifTag.TileOffsets, ExifTag.TileByteCounts, ExifTag.ExtraSamples,
            ExifTag.SampleFormat, ExifTag.Predictor, ExifTag.SubfileType
        };
        using Image<Rgba32> image = Image.Load<Rgba32>(TestFile.Create(path).Bytes);

        using Image<Rgba32> saved = SaveAndLoad(image, "jpeg");

        Assert.NotEmpty(saved.Metadata.ExifProfile.Values);
        Assert.DoesNotContain(saved.Metadata.ExifProfile.Values, value => layoutTags.Contains(value.Tag));
    }

    [Theory]
    [InlineData(PixelResolutionUnit.PixelsPerInch, 300, 2, 300)]
    [InlineData(PixelResolutionUnit.PixelsPerCentimeter, 120, 3, 120)]
    [InlineData(PixelResolutionUnit.PixelsPerMeter, 12000, 3, 120)]
    [InlineData(PixelResolutionUnit.AspectRatio, 2, 1, 2)]
    public void Encode_FrameExif_HasTheResolutionOfTheImage(PixelResolutionUnit unit, double resolution, ushort exifUnit, double exifResolution)
    {
        using Image<Rgba32> image = LoadTiff(CreateExif("page"), null);
        image.Metadata.ResolutionUnits = unit;
        image.Metadata.HorizontalResolution = resolution;
        image.Metadata.VerticalResolution = resolution;

        using Image<Rgba32> saved = SaveAndLoad(image, "webp lossless");

        ExifProfile exif = saved.Metadata.ExifProfile;
        Assert.Equal(exifUnit, exif.GetValue(ExifTag.ResolutionUnit)?.Value);
        Assert.Equal(exifResolution, exif.GetValue(ExifTag.XResolution).Value.ToDouble());
        Assert.Equal(exifResolution, exif.GetValue(ExifTag.YResolution).Value.ToDouble());
        Assert.Equal(96, image.Frames.RootFrame.Metadata.ExifProfile.GetValue(ExifTag.XResolution).Value.ToDouble());
    }

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_ExtremeResolution_WritesTheNearestExifValue(string format)
    {
        using var image = new Image<Rgba32>(8, 8);
        image.Metadata.ExifProfile = new ExifProfile();
        image.Metadata.ExifProfile.SetValue(ExifTag.XResolution, new Rational(72));
        image.Metadata.ExifProfile.SetValue(ExifTag.YResolution, new Rational(72));
        image.Metadata.HorizontalResolution = 1e300;
        image.Metadata.VerticalResolution = 42949672.91;

        using Image<Rgba32> saved = SaveAndLoad(image, format);

        ExifProfile exif = saved.Metadata.ExifProfile;
        Assert.Equal(new Rational(uint.MaxValue), exif.GetValue(ExifTag.XResolution)?.Value);
        Assert.Equal(new Rational(4294967291, 100), exif.GetValue(ExifTag.YResolution)?.Value);
    }

    [Fact]
    public void Encode_Tiff_ExtremeResolution_WritesTheNearestValue()
    {
        using var image = new Image<Rgba32>(8, 8);
        image.Metadata.HorizontalResolution = 1e300;
        image.Metadata.VerticalResolution = 42949672.91;

        using Image<Rgba32> saved = SaveAndLoad(image, "tiff");

        Assert.Equal(uint.MaxValue, saved.Metadata.HorizontalResolution);
        Assert.Equal(42949672.91, saved.Metadata.VerticalResolution);
    }

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_FrameExifWithOnlyResolution_KeepsIt(string format)
    {
        using var image = new Image<Rgba32>(8, 8);
        image.Metadata.HorizontalResolution = 300;
        image.Frames.RootFrame.Metadata.ExifProfile = new ExifProfile();
        image.Frames.RootFrame.Metadata.ExifProfile.SetValue(ExifTag.XResolution, new Rational(72));

        using Image<Rgba32> saved = SaveAndLoad(image, format);

        Assert.Equal(300, saved.Metadata.ExifProfile?.GetValue(ExifTag.XResolution)?.Value.ToDouble());
    }

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_ImageExif_IsNotChangedBySaving(string format)
    {
        using var image = new Image<Rgba32>(8, 8);
        image.Metadata.HorizontalResolution = 300;
        image.Metadata.ExifProfile = CreateExif("image");
        image.Metadata.ExifProfile.SetValue(ExifTag.XResolution, new Rational(72));

        using Image<Rgba32> saved = SaveAndLoad(image, format);

        Assert.Equal(300, saved.Metadata.ExifProfile.GetValue(ExifTag.XResolution).Value.ToDouble());
        Assert.Equal(72, image.Metadata.ExifProfile.GetValue(ExifTag.XResolution).Value.ToDouble());
    }

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_ImageExifWithPhotoshopLayers_LeavesThemOut(string format)
    {
        byte[] marker = Encoding.ASCII.GetBytes("LAYER-SECRET");
        var layers = new ExifByteArray(ExifTagValue.ImageSourceData, ExifDataType.Undefined) { Value = marker };
        using var image = new Image<Rgba32>(8, 8);
        image.Metadata.ExifProfile = new ExifProfile(new List<IExifValue>(CreateExif("image").Values) { layers }, Array.Empty<ExifTag>());
        byte[] exifBefore = image.Metadata.ExifProfile.ToByteArray();
        using var imageWithOnlyLayers = new Image<Rgba32>(8, 8);
        imageWithOnlyLayers.Metadata.ExifProfile = new ExifProfile(new List<IExifValue> { layers.DeepClone() }, Array.Empty<ExifTag>());

        byte[] saved = Save(image, format);
        byte[] savedWithOnlyLayers = Save(imageWithOnlyLayers, format);

        Assert.True(saved.AsSpan().IndexOf(marker) < 0);
        Assert.True(savedWithOnlyLayers.AsSpan().IndexOf(marker) < 0);
        Assert.Equal(exifBefore, image.Metadata.ExifProfile.ToByteArray());
        Assert.Single(imageWithOnlyLayers.Metadata.ExifProfile.Values);
        using Image<Rgba32> loaded = Load(saved);
        using Image<Rgba32> loadedWithOnlyLayers = Load(savedWithOnlyLayers);
        Assert.Equal("image", loaded.Metadata.ExifProfile?.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Null(loadedWithOnlyLayers.Metadata.ExifProfile);
    }

    // A damaged file can hold the same tag more than once.
    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_ImageExifWithRepeatedPhotoshopLayers_LeavesAllOut(string format)
    {
        byte[] marker = Encoding.ASCII.GetBytes("LAYER-SECRET");
        var layers = new ExifByteArray(ExifTagValue.ImageSourceData, ExifDataType.Undefined) { Value = marker };
        var values = new List<IExifValue> { layers };
        values.AddRange(CreateExif("image").Values);
        values.Add(layers.DeepClone());
        values.Add(layers.DeepClone());
        using var image = new Image<Rgba32>(8, 8);
        image.Metadata.ExifProfile = new ExifProfile(values, Array.Empty<ExifTag>());

        byte[] saved = Save(image, format);

        Assert.True(saved.AsSpan().IndexOf(marker) < 0);
        using Image<Rgba32> loaded = Load(saved);
        Assert.Equal("image", loaded.Metadata.ExifProfile?.GetValue(ExifTag.ImageDescription)?.Value);
    }

    [Fact]
    public void Encode_ResizedTiff_WritesTheNewPixelDimensions()
    {
        ExifProfile exif = CreateExif("page");
        exif.SetValue(ExifTag.PixelXDimension, 4);
        exif.SetValue(ExifTag.PixelYDimension, 2);
        using Image<Rgba32> image = LoadTiff(exif, null);
        image.Mutate(x => x.Resize(10, 5));

        using Image<Rgba32> saved = SaveAndLoad(image, "jpeg");

        Assert.Equal(10, (int)saved.Metadata.ExifProfile.GetValue(ExifTag.PixelXDimension).Value);
        Assert.Equal(5, (int)saved.Metadata.ExifProfile.GetValue(ExifTag.PixelYDimension).Value);
    }

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_NoProfileOnImageOrRootFrame_WritesNone(string format)
    {
        using Image<Rgba32> image = LoadTiff(CreateExif("page"), CreateXmp("page"));
        image.Frames.RootFrame.Metadata.ExifProfile = null;
        image.Frames.RootFrame.Metadata.XmpProfile = null;

        using Image<Rgba32> saved = SaveAndLoad(image, format);

        Assert.Null(saved.Metadata.ExifProfile);
        Assert.Null(saved.Metadata.XmpProfile);
    }

    [Theory]
    [MemberData(nameof(OtherFormats))]
    public void Encode_FrameProfilesWithNothingToWrite_WritesNone(string format)
    {
        using var image = new Image<Rgba32>(8, 8);
        ImageFrameMetadata frame = image.Frames.RootFrame.Metadata;
        frame.ExifProfile = new ExifProfile();
        frame.ExifProfile.SetValue(ExifTag.StripOffsets, new Number[] { 8U });
        frame.ExifProfile.SetValue(ExifTag.ImageDescription, string.Empty);

        foreach (XmpProfile emptyXmp in new[] { new XmpProfile(), new XmpProfile(Array.Empty<byte>()) })
        {
            frame.XmpProfile = emptyXmp;

            using Image<Rgba32> saved = SaveAndLoad(image, format);

            Assert.Null(saved.Metadata.ExifProfile);
            Assert.Null(saved.Metadata.XmpProfile);
        }
    }

    [Fact]
    public void Encode_MultiPageTiff_UsesTheRootFrameOfTheSavedImage()
    {
        using var source = new Image<Rgba32>(4, 2);
        source.Frames.CreateFrame();
        for (int i = 0; i < 2; i++)
        {
            source.Frames[i].Metadata.ExifProfile = CreateExif($"page {i}");
            source.Frames[i].Metadata.XmpProfile = CreateXmp($"page {i}");
        }

        using Image<Rgba32> image = Load(Save(source, "tiff"));
        using Image<Rgba32> secondPage = image.Frames.CloneFrame(1);

        using Image<Rgba32> savedImage = SaveAndLoad(image, "jpeg");
        using Image<Rgba32> savedSecondPage = SaveAndLoad(secondPage, "jpeg");

        Assert.Equal("page 0", savedImage.Metadata.ExifProfile?.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal(CreateXmp("page 0").Data, savedImage.Metadata.XmpProfile?.Data);
        Assert.Equal("page 1", savedSecondPage.Metadata.ExifProfile?.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Equal(CreateXmp("page 1").Data, savedSecondPage.Metadata.XmpProfile?.Data);
    }

    [Theory]
    [InlineData("jpeg")]
    [InlineData("png")]
    [InlineData("webp lossy")]
    [InlineData("webp lossless")]
    [InlineData("tiff")]
    public void Encode_TiffWithOrientation_KeepsIt(string format)
    {
        using Image<Rgba32> image = LoadTiffWithOrientation(6);

        using Image<Rgba32> saved = SaveAndLoad(image, format);

        Assert.Equal((ushort)6, GetOrientation(saved));
        Assert.Equal(new Size(4, 2), saved.Size());
    }

    [Fact]
    public void Encode_TiffWithOrientationAsJxl_IsDecodedUpright()
    {
        using Image<Rgba32> image = LoadTiffWithOrientation(6);

        using Image<Rgba32> saved = SaveAndLoad(image, "jxl");

        // The JPEG XL decoder applies the orientation.
        Assert.Equal(new Size(2, 4), saved.Size());
        Assert.Equal((ushort)1, GetOrientation(saved));
    }

    [Theory]
    [InlineData("jpeg", false, 90)]
    [InlineData("jpeg", true, 90)]
    [InlineData("tiff", false, 90)]
    [InlineData("tiff", true, 90)]
    [InlineData("jpeg", false, 33)]
    [InlineData("jpeg", true, 33)]
    [InlineData("tiff", false, 33)]
    [InlineData("tiff", true, 33)]
    public void Encode_RotatedTiff_HasNoOrientation(string format, bool clone, float degrees)
    {
        using Image<Rgba32> image = LoadTiffWithOrientation(6);

        using Image<Rgba32> rotated = Process(image, clone, x => x.Rotate(degrees));

        using Image<Rgba32> saved = SaveAndLoad(rotated, format);
        Assert.Equal("page", GetExif(saved)?.GetValue(ExifTag.ImageDescription)?.Value);
        Assert.Null(GetOrientation(saved));
        Assert.Equal(clone ? (ushort)6 : null, GetOrientation(image));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RotateFlip_RemovesTheOrientationOfEveryFrame(bool clone)
    {
        using Image<Rgba32> image = LoadTiffWithOrientation(6, 8);

        using Image<Rgba32> rotated = Process(image, clone, x => x.RotateFlip(RotateMode.Rotate180, FlipMode.Horizontal));

        Assert.Equal(2, rotated.Frames.Count);
        Assert.All(rotated.Frames.Cast<ImageFrame>(), frame => Assert.Null(frame.Metadata.ExifProfile.GetValue(ExifTag.Orientation)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProcessorsThatDoNotRotate_KeepTheOrientationOfTheFrame(bool clone)
    {
        using Image<Rgba32> image = LoadTiffWithOrientation(6);

        using Image<Rgba32> processed = Process(image, clone, x => x.Rotate(RotateMode.None).Rotate(360).Flip(FlipMode.Horizontal).Resize(8, 4));

        Assert.Equal((ushort)6, GetOrientation(processed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoOrient_ThatRotatesByTheImageExif_CorrectsTheOrientationOfTheFrame(bool clone)
    {
        using Image<Rgba32> image = LoadTiffWithOrientation(6);
        image.Metadata.ExifProfile = new ExifProfile();
        image.Metadata.ExifProfile.SetValue(ExifTag.Orientation, (ushort)6);

        using Image<Rgba32> processed = Process(image, clone, x => x.AutoOrient());

        Assert.Equal(new Size(2, 4), processed.Size());
        using Image<Rgba32> saved = SaveAndLoad(processed, "tiff");
        Assert.Equal((ushort)1, GetOrientation(saved));
    }

    private static Image<Rgba32> Process(Image<Rgba32> image, bool clone, Action<IImageProcessingContext> operation)
    {
        if (clone)
        {
            return image.Clone(operation);
        }

        image.Mutate(operation);
        return image;
    }

    private static ExifProfile GetExif(Image image)
        => image.Metadata.ExifProfile ?? image.Frames.RootFrame.Metadata.ExifProfile;

    private static ushort? GetOrientation(Image image) => GetExif(image)?.GetValue(ExifTag.Orientation)?.Value;

    private static ExifProfile CreateExif(string description)
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.ImageDescription, description);
        profile.SetValue(ExifTag.Make, "Canon");
        profile.SetValue(ExifTag.Model, "EOS");
        profile.SetValue(ExifTag.ExposureTime, new Rational(1, 125));
        return profile;
    }

    private static XmpProfile CreateXmp(string text)
        => new(Encoding.UTF8.GetBytes($"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">{text}</x:xmpmeta>"));

    private static Image<Rgba32> LoadTiffWithOrientation(params int[] orientations)
    {
        using var source = new Image<Rgba32>(4, 2);
        for (int i = 0; i < orientations.Length; i++)
        {
            ImageFrame frame = i == 0 ? source.Frames.RootFrame : source.Frames.CreateFrame();
            frame.Metadata.ExifProfile = CreateExif("page");
            frame.Metadata.ExifProfile.SetValue(ExifTag.Orientation, (ushort)orientations[i]);
        }

        return Load(Save(source, "tiff"));
    }

    private static Image<Rgba32> LoadTiff(ExifProfile exif, XmpProfile xmp)
    {
        using var source = new Image<Rgba32>(4, 2);
        source.Frames.RootFrame.Metadata.ExifProfile = exif;
        source.Frames.RootFrame.Metadata.XmpProfile = xmp;
        return Load(Save(source, "tiff"));
    }

    private static Image<Rgba32> SaveAndLoad(Image image, string format) => Load(Save(image, format));

    private static Image<Rgba32> Load(byte[] bytes) => Image.Load<Rgba32>(bytes);

    private static byte[] Save(Image image, string format)
    {
        using var stream = new MemoryStream();
        image.Save(stream, Encoders[format]);
        return stream.ToArray();
    }
}
