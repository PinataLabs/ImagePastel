// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

[Trait("Format", "Jpeg2000")]
public class Jpeg2000FormatTests
{
    private static readonly Jpeg2000ImageFormatDetector Detector = new();

    [Fact]
    public void Format_Describes_Jpeg2000()
    {
        Jpeg2000Format format = Jpeg2000Format.Instance;

        Assert.Equal("JPEG 2000", format.Name);
        Assert.Equal("image/jp2", format.DefaultMimeType);
        Assert.Equal(new[] { "image/jp2", "image/jpx", "image/j2k" }, format.MimeTypes.ToArray());
        Assert.Equal(new[] { "jp2", "jpx", "jpf", "j2k", "j2c", "jpc" }, format.FileExtensions.ToArray());
        Assert.NotNull(format.CreateDefaultFormatMetadata());
        Assert.NotNull(format.CreateDefaultFormatFrameMetadata());
    }

    [Fact]
    public void Detector_RecognisesTheSignatureBox()
        => Assert.Same(Jpeg2000Format.Instance, Detector.DetectFormat(Jp2BoxWriter.Signature()));

    [Fact]
    public void Detector_RecognisesACodestream()
        => Assert.Same(Jpeg2000Format.Instance, Detector.DetectFormat([0xFF, 0x4F, 0xFF, 0x51, 0x00, 0x2F]));

    [Fact]
    public void DetectFormat_PicksJpeg2000NotTga_ForAJp2Header()
        => Assert.Same(Jpeg2000Format.Instance, Image.DetectFormat(new byte[] { 0, 0, 0, 12, 106, 80, 32, 32, 13, 10, 135, 10, 0, 0, 0, 20, 102, 116 }));

    [Fact]
    public void Detector_HeaderSizeHoldsTheSignatureBox()
        => Assert.Equal(12, Detector.HeaderSize);

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0xFF, 0x4F })]
    [InlineData(new byte[] { 0xFF, 0x4F, 0xFF, 0x52 })]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 })]
    [InlineData(new byte[] { 0xFF, 0x0A, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0B })]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x0C, 0x4A, 0x58, 0x4C, 0x20, 0x0D, 0x0A, 0x87, 0x0A })]
    public void Detector_RejectsOtherData(byte[] header)
        => Assert.Null(Detector.DetectFormat(header));

    [Fact]
    public void JxlDetector_RejectsJpeg2000()
    {
        JxlImageFormatDetector jxl = new();

        Assert.Null(jxl.DetectFormat(Jp2BoxWriter.Signature()));
        Assert.Null(jxl.DetectFormat([0xFF, 0x4F, 0xFF, 0x51]));
    }

    [Theory]
    [InlineData("rgb_jp2.jp2")]
    [InlineData("gray_jp2.jp2")]
    [InlineData("rgb_default.j2k")]
    [InlineData("rgb_97_tiles_prec.j2k")]
    public void DetectFormat_WithDefaultConfiguration_FindsJpeg2000(string name)
        => Assert.Same(Jpeg2000Format.Instance, Image.DetectFormat(System.IO.Path.Combine(Jpeg2000Fixtures.Directory, name)));

    [Fact]
    public void DefaultConfiguration_RegistersTheDecoderAndNoEncoder()
    {
        ImageFormatManager manager = Configuration.Default.ImageFormatsManager;

        Assert.Contains(Jpeg2000Format.Instance, Configuration.Default.ImageFormats);
        Assert.IsType<Jpeg2000Decoder>(manager.FindDecoder(Jpeg2000Format.Instance));
        Assert.Null(manager.FindEncoder(Jpeg2000Format.Instance));
        Assert.Contains(manager.FormatDetectors, d => d is Jpeg2000ImageFormatDetector);
    }

    [Theory]
    [InlineData("jp2")]
    [InlineData("jpx")]
    [InlineData("jpf")]
    [InlineData("j2k")]
    [InlineData("j2c")]
    [InlineData("jpc")]
    public void FindFormatByFileExtension_GivesJpeg2000(string extension)
        => Assert.Same(Jpeg2000Format.Instance, Configuration.Default.ImageFormatsManager.FindFormatByFileExtension(extension));

    [Theory]
    [InlineData("image/jp2")]
    [InlineData("image/jpx")]
    [InlineData("image/j2k")]
    public void FindFormatByMimeType_GivesJpeg2000(string mimeType)
        => Assert.Same(Jpeg2000Format.Instance, Configuration.Default.ImageFormatsManager.FindFormatByMimeType(mimeType));

    [Fact]
    public void Metadata_DeepClone_CopiesTheProfile()
    {
        Jpeg2000Metadata metadata = new() { EmbeddedIccProfile = new IccProfile([1, 2, 3]), ColorMetadata = Jpeg2000ColorMetadata.Empty };

        Jpeg2000Metadata clone = (Jpeg2000Metadata)metadata.DeepClone();

        Assert.NotSame(metadata.EmbeddedIccProfile, clone.EmbeddedIccProfile);
        Assert.Equal(metadata.EmbeddedIccProfile.ToByteArray(), clone.EmbeddedIccProfile.ToByteArray());
        Assert.Same(metadata.ColorMetadata, clone.ColorMetadata);
        Assert.IsType<Jpeg2000FrameMetadata>(new Jpeg2000FrameMetadata().DeepClone());
    }

    [Fact]
    public void Decoder_Defaults()
    {
        Jpeg2000Decoder decoder = new();

        Assert.False(decoder.IgnoreMetadata);
        Assert.Equal(ColorProfileConversion.None, decoder.ColorProfileConversion);
        Assert.Null(decoder.ColorProfileConversionTarget);
        Assert.Equal(0, decoder.DiscardLevels);
        Assert.Equal(1L << 28, decoder.MaxSamples);
        Assert.Equal(1L << 31, decoder.MaxMemoryBytes);
    }

    [Fact]
    public void Decoder_NotAJpeg2000File_Throws()
    {
        using System.IO.MemoryStream stream = new([1, 2, 3, 4, 5]);

        Assert.Throws<InvalidImageContentException>(() => new Jpeg2000Decoder().Decode(Configuration.Default, stream, TestContext.Current.CancellationToken));
    }
}
