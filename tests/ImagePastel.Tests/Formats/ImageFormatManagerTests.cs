// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Moq;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.Formats.Gif;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Pbm;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats;

public class ImageFormatManagerTests
{
    public ImageFormatManager FormatsManagerEmpty { get; }

    public ImageFormatManager DefaultFormatsManager { get; }

    private sealed class FixedDetector : IImageFormatDetector
    {
        private readonly IImageFormat format;

        public FixedDetector(IImageFormat format) => this.format = format;

        public int HeaderSize => 4;

        public IImageFormat DetectFormat(ReadOnlySpan<byte> header) => this.format;
    }

    public ImageFormatManagerTests()
    {
        this.DefaultFormatsManager = Configuration.CreateDefaultInstance().ImageFormatsManager;
        this.FormatsManagerEmpty = new ImageFormatManager();
    }

    [Fact]
    public void IfAutoLoadWellKnownFormatsIsTrueAllFormatsAreLoaded()
    {
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<PbmEncoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<PngEncoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<BmpEncoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<JpegEncoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<GifEncoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<TgaEncoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<TiffEncoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<WebpEncoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageEncoders.Select(item => item.Value).OfType<JxlEncoder>().Count());

        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<PbmDecoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<PngDecoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<BmpDecoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<JpegDecoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<BmpDecoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<TgaDecoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<TiffDecoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<WebpDecoder>().Count());
        Assert.Equal(1, this.DefaultFormatsManager.ImageDecoders.Select(item => item.Value).OfType<JxlDecoder>().Count());
    }

    [Fact]
    public void DefaultFormatsManager_RegistersTheJxlEncoder()
    {
        Assert.Same(JxlFormat.Instance, this.DefaultFormatsManager.FindFormatByFileExtension("jxl"));
        Assert.IsType<JxlEncoder>(this.DefaultFormatsManager.FindEncoder(JxlFormat.Instance));
    }

    [Fact]
    public void FormatDetectors_FirstRegisteredMatchWins()
    {
        var first = new FixedDetector(PngFormat.Instance);
        var second = new FixedDetector(BmpFormat.Instance);

        this.FormatsManagerEmpty.AddImageFormatDetector(first);
        this.FormatsManagerEmpty.AddImageFormatDetector(second);
        var configuration = new Configuration();
        configuration.ImageFormatsManager.AddImageFormatDetector(first);
        configuration.ImageFormatsManager.AddImageFormatDetector(second);

        Assert.Equal(new[] { first, second }, this.FormatsManagerEmpty.FormatDetectors);
        Assert.Same(PngFormat.Instance, Image.DetectFormat(configuration, new byte[8]));
    }

    [Fact]
    public void AddImageFormatDetectorBefore_PlacesDetectorAheadOfTheNamedType()
    {
        var tiff = new TiffImageFormatDetector();
        var other = new FixedDetector(PngFormat.Instance);
        var added = new FixedDetector(PngFormat.Instance);
        this.FormatsManagerEmpty.AddImageFormatDetector(other);
        this.FormatsManagerEmpty.AddImageFormatDetector(tiff);

        this.FormatsManagerEmpty.AddImageFormatDetectorBefore<TiffImageFormatDetector>(added);

        Assert.Equal(new IImageFormatDetector[] { other, added, tiff }, this.FormatsManagerEmpty.FormatDetectors);
    }

    [Fact]
    public void AddImageFormatDetectorBefore_NoDetectorOfThatType_Appends()
    {
        var other = new FixedDetector(PngFormat.Instance);
        var added = new FixedDetector(PngFormat.Instance);
        this.FormatsManagerEmpty.AddImageFormatDetector(other);

        this.FormatsManagerEmpty.AddImageFormatDetectorBefore<TiffImageFormatDetector>(added);

        Assert.Equal(new[] { other, added }, this.FormatsManagerEmpty.FormatDetectors);
    }

    [Fact]
    public void AddImageFormatDetectorNullThrows()
        => Assert.Throws<ArgumentNullException>(() => this.DefaultFormatsManager.AddImageFormatDetector(null));

    [Fact]
    public void RegisterNullMimeTypeEncoder()
    {
        Assert.Throws<ArgumentNullException>(() => this.DefaultFormatsManager.SetEncoder(null, new Mock<IImageEncoder>().Object));
        Assert.Throws<ArgumentNullException>(() => this.DefaultFormatsManager.SetEncoder(BmpFormat.Instance, null));
        Assert.Throws<ArgumentNullException>(() => this.DefaultFormatsManager.SetEncoder(null, null));
    }

    [Fact]
    public void RegisterNullSetDecoder()
    {
        Assert.Throws<ArgumentNullException>(() => this.DefaultFormatsManager.SetDecoder(null, new Mock<IImageDecoder>().Object));
        Assert.Throws<ArgumentNullException>(() => this.DefaultFormatsManager.SetDecoder(BmpFormat.Instance, null));
        Assert.Throws<ArgumentNullException>(() => this.DefaultFormatsManager.SetDecoder(null, null));
    }

    [Fact]
    public void RegisterMimeTypeEncoderReplacesLast()
    {
        IImageEncoder encoder1 = new Mock<IImageEncoder>().Object;
        this.FormatsManagerEmpty.SetEncoder(TestFormat.GlobalTestFormat, encoder1);
        IImageEncoder found = this.FormatsManagerEmpty.FindEncoder(TestFormat.GlobalTestFormat);
        Assert.Equal(encoder1, found);

        IImageEncoder encoder2 = new Mock<IImageEncoder>().Object;
        this.FormatsManagerEmpty.SetEncoder(TestFormat.GlobalTestFormat, encoder2);
        IImageEncoder found2 = this.FormatsManagerEmpty.FindEncoder(TestFormat.GlobalTestFormat);
        Assert.Equal(encoder2, found2);
        Assert.NotEqual(found, found2);
    }

    [Fact]
    public void RegisterMimeTypeDecoderReplacesLast()
    {
        IImageDecoder decoder1 = new Mock<IImageDecoder>().Object;
        this.FormatsManagerEmpty.SetDecoder(TestFormat.GlobalTestFormat, decoder1);
        IImageDecoder found = this.FormatsManagerEmpty.FindDecoder(TestFormat.GlobalTestFormat);
        Assert.Equal(decoder1, found);

        IImageDecoder decoder2 = new Mock<IImageDecoder>().Object;
        this.FormatsManagerEmpty.SetDecoder(TestFormat.GlobalTestFormat, decoder2);
        IImageDecoder found2 = this.FormatsManagerEmpty.FindDecoder(TestFormat.GlobalTestFormat);
        Assert.Equal(decoder2, found2);
        Assert.NotEqual(found, found2);
    }

    [Fact]
    public void AddFormatCallsConfig()
    {
        var provider = new Mock<IConfigurationModule>();
        var config = new Configuration();
        config.Configure(provider.Object);

        provider.Verify(x => x.Configure(config));
    }

    [Fact]
    public void DetectFormatAllocatesCleanBuffer()
    {
        byte[] jpegImage;
        using (var buffer = new MemoryStream())
        {
            using var image = new Image<Rgba32>(100, 100);
            image.SaveAsJpeg(buffer);
            jpegImage = buffer.ToArray();
        }

        byte[] invalidImage = { 1, 2, 3 };

        Assert.Equal(Image.DetectFormat(jpegImage), JpegFormat.Instance);
        Assert.True(Image.DetectFormat(invalidImage) is null);
    }
}
