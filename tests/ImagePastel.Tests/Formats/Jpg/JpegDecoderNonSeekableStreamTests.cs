// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// Tests for JPEG data in a stream that cannot seek (#429).
/// </summary>
[Trait("Format", "Jpg")]
public class JpegDecoderNonSeekableStreamTests
{
    [Fact]
    public void Decode_WithoutPixelType_ThrowsLikeDecodeWithPixelType()
    {
        var decoder = new JpegDecoder();
        using Stream stream = CreateStream();

        ArgumentException expected = Assert.Throws<ArgumentException>(
            () => decoder.Decode<Rgb24>(Configuration.Default, stream, TestContext.Current.CancellationToken));
        ArgumentException actual = Assert.Throws<ArgumentException>(
            () => decoder.Decode(Configuration.Default, stream, TestContext.Current.CancellationToken));

        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(expected.ParamName, actual.ParamName);
    }

    [Fact]
    public void ImageLoad_LoadsTheImage()
    {
        using Stream stream = CreateStream();
        using Stream typedStream = CreateStream();
        using var image = Image.Load(stream);
        using var typedImage = Image.Load<Rgb24>(typedStream);

        Assert.Equal(new Size(20, 10), image.Size());
        Assert.Equal(new Size(20, 10), typedImage.Size());
    }

    private static NonSeekableStream CreateStream()
    {
        using var image = new Image<Rgb24>(20, 10);
        var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        stream.Position = 0;
        return new NonSeekableStream(stream);
    }
}
