// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.Formats.Gif;
using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats;

public class EncoderSizeLimitTests
{
    public static readonly TheoryData<string> SixteenBitSizeFormats = new() { "gif", "gif-local", "tga", "tga-rle" };

    [Theory]
    [MemberData(nameof(SixteenBitSizeFormats))]
    public void Encode_SideOver65535_ThrowsBeforeWriting(string format)
    {
        foreach ((int width, int height) in new[] { (65536, 1), (1, 65536) })
        {
            using Image<L8> image = new(width, height);
            image.Frames.CreateFrame();
            using MemoryStream stream = new();

            Assert.Throws<ImageFormatException>(() => image.Save(stream, CreateEncoder(format)));
            Assert.Equal(0, stream.Length);
        }
    }

    [Theory]
    [MemberData(nameof(SixteenBitSizeFormats))]
    public void Encode_SideOf65535_RoundTrips(string format)
    {
        foreach ((int width, int height) in new[] { (65535, 1), (1, 65535), (40000, 2) })
        {
            using Image<L8> image = new(width, height);
            image[0, 0] = new L8(50);
            image[width / 2, height / 2] = new L8(100);
            image[width - 1, height - 1] = new L8(200);
            using MemoryStream stream = new();
            image.Save(stream, CreateEncoder(format));

            stream.Position = 0;
            using Image<L8> actual = Image.Load<L8>(stream);
            Assert.Equal(image.Size(), actual.Size());
            for (int y = 0; y < height; y++)
            {
                Assert.True(image.DangerousGetPixelRowMemory(y).Span.SequenceEqual(actual.DangerousGetPixelRowMemory(y).Span));
            }

            stream.Position = 0;
            Assert.Equal(image.Size(), Image.Identify(stream).Size());
        }
    }

    // A few bytes must not make the decoder allocate a very large image.
    [Theory]
    [InlineData(2, 24, 40000, 2, 239_999)]
    [InlineData(2, 24, 65535, 65535, 0)]
    [InlineData(3, 8, 2, 40000, 79_999)]
    [InlineData(10, 24, 40000, 2, 2499)]
    [InlineData(10, 24, 65535, 65535, 0)]
    [InlineData(11, 8, 65535, 65535, 1000)]
    public void TgaDecoder_SideOver32767WithoutTheData_ThrowsBeforeAllocating(byte imageType, byte pixelDepth, int width, int height, int dataLength)
    {
        byte[] data = new byte[18 + dataLength];
        data[2] = imageType;
        data[12] = (byte)width;
        data[13] = (byte)(width >> 8);
        data[14] = (byte)height;
        data[15] = (byte)(height >> 8);
        data[16] = pixelDepth;
        data[17] = 0x20;
        var allocator = new TestMemoryAllocator();
        allocator.EnableNonThreadSafeLogging();
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = allocator;

        Assert.Throws<InvalidImageContentException>(() => Image.Load<Rgba32>(configuration, data));
        Assert.DoesNotContain(allocator.AllocationLog, x => x.Length >= Math.Max(width, height));
    }

    // The rows of these images have more than 2^24 bytes.
    [Theory]
    [InlineData(5600001, 1)]
    [InlineData(6000001, 1)]
    [InlineData(6000003, 3)]
    public void Bmp24_WideImage_HasExactRowPadding(int width, int padding)
        => AssertBmpRoundTrips<Rgb24>(width, 3, BmpBitsPerPixel.Pixel24, 54 + (3L * ((width * 3L) + padding)));

    [Theory]
    [InlineData(16777217, 3)]
    [InlineData(16777219, 1)]
    public void Bmp8_WideImage_HasExactRowPadding(int width, int padding)
        => AssertBmpRoundTrips<L8>(width, 2, BmpBitsPerPixel.Pixel8, 54 + 1024 + (2L * (width + padding)));

    private static void AssertBmpRoundTrips<TPixel>(int width, int height, BmpBitsPerPixel bitsPerPixel, long expectedLength)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = new(width, height);
        TPixel first = default;
        first.FromRgb24(new Rgb24(40, 40, 40));
        TPixel last = default;
        last.FromRgb24(new Rgb24(200, 200, 200));
        for (int y = 0; y < height; y++)
        {
            image[y, y] = first;
            image[width - 1 - y, y] = last;
        }

        using MemoryStream stream = new((int)expectedLength);
        image.Save(stream, new BmpEncoder { BitsPerPixel = bitsPerPixel });
        Assert.Equal(expectedLength, stream.Length);

        stream.Position = 0;
        using Image<TPixel> actual = Image.Load<TPixel>(stream);
        Assert.Equal(image.Size(), actual.Size());
        for (int y = 0; y < height; y++)
        {
            Assert.True(image.DangerousGetPixelRowMemory(y).Span.SequenceEqual(actual.DangerousGetPixelRowMemory(y).Span));
        }
    }

    private static IImageEncoder CreateEncoder(string format) => format switch
    {
        "gif" => new GifEncoder { ColorTableMode = GifColorTableMode.Global },
        "gif-local" => new GifEncoder { ColorTableMode = GifColorTableMode.Local },
        "tga" => new TgaEncoder { BitsPerPixel = TgaBitsPerPixel.Pixel8, Compression = TgaCompression.None },
        _ => new TgaEncoder { BitsPerPixel = TgaBitsPerPixel.Pixel8, Compression = TgaCompression.RunLength },
    };
}
