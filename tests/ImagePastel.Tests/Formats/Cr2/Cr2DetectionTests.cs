// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Tiff;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public class Cr2DetectionTests
{
    private static readonly byte[] Cr2Header = { 0x49, 0x49, 0x2A, 0x00, 0x10, 0x00, 0x00, 0x00, 0x43, 0x52, 0x02, 0x00 };

    public static TheoryData<string> CommittedIds => Cr2Corpus.Ids(Cr2Tier.Committed);

    public static TheoryData<string> TiffFiles => new()
    {
        TestImages.Tiff.RgbUncompressed,
        TestImages.Tiff.LittleEndianByteOrder,
        TestImages.Tiff.GrayscaleUncompressed,
    };

    [Theory]
    [MemberData(nameof(CommittedIds))]
    public void DetectFormat_Cr2File_IsCr2NotTiff(string id)
    {
        using FileStream stream = File.OpenRead(Cr2Corpus.GetCommittedPath(Cr2Corpus.Get(id)));

        Assert.Same(Cr2Format.Instance, Image.DetectFormat(CreateConfiguration(), stream));
    }

    [Theory]
    [MemberData(nameof(TiffFiles))]
    public void DetectFormat_PlainTiffFile_IsStillTiff(string file)
    {
        byte[] bytes = TestFile.Create(file).Bytes;

        Assert.Same(TiffFormat.Instance, Image.DetectFormat(CreateConfiguration(), bytes));
    }

    // A CR2 header is a TIFF header too, so the order of the two modules decides which format a CR2 file
    // is. These two tests pin that order. If the second one fails, the format manager has changed the order
    // it offers its detectors in, and the CR2 module must move to the other side of the TIFF module.
    [Fact]
    public void DetectFormat_Cr2ModuleConfiguredBeforeTiff_WinsOverTiff()
    {
        var configuration = new Configuration(new Cr2ConfigurationModule(), new TiffConfigurationModule());

        Assert.Same(Cr2Format.Instance, Image.DetectFormat(configuration, Cr2Header));
    }

    [Fact]
    public void DetectFormat_Cr2ModuleConfiguredAfterTiff_LosesToTiff()
    {
        var configuration = new Configuration(new TiffConfigurationModule(), new Cr2ConfigurationModule());

        Assert.Same(TiffFormat.Instance, Image.DetectFormat(configuration, Cr2Header));
    }

    [Fact]
    public void Detector_Cr2Header_IsCr2()
        => Assert.Same(Cr2Format.Instance, new Cr2ImageFormatDetector().DetectFormat(Cr2Header));

    [Theory]
    [InlineData(new byte[] { 0x49, 0x49, 0x2A, 0x00, 0x10, 0x00, 0x00, 0x00, 0x43, 0x52, 0x02 })]
    [InlineData(new byte[] { 0x49, 0x49, 0x2A, 0x00, 0x10, 0x00, 0x00, 0x00, 0x43, 0x52, 0x03, 0x00 })]
    [InlineData(new byte[] { 0x49, 0x49, 0x2A, 0x00, 0x10, 0x00, 0x00, 0x00, 0x43, 0x53, 0x02, 0x00 })]
    [InlineData(new byte[] { 0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x10, 0x43, 0x52, 0x02, 0x00 })]
    [InlineData(new byte[] { 0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x00, 0x01 })]
    public void Detector_ShortHeaderOtherVersionOrPlainTiff_IsNotCr2(byte[] header)
        => Assert.Null(new Cr2ImageFormatDetector().DetectFormat(header));

    private static Configuration CreateConfiguration() => new(new Cr2ConfigurationModule(), new TiffConfigurationModule());
}
