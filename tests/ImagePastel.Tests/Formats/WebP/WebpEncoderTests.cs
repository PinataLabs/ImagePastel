// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Formats.Webp.Lossless;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;
using static PinataLabs.ImagePastel.Tests.TestImages.Webp;

namespace PinataLabs.ImagePastel.Tests.Formats.Webp;

[Trait("Format", "Webp")]
public class WebpEncoderTests
{
    private static string TestImageLossyFullPath => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, Lossy.NoFilter06);

    // No alpha value is below 128, which the check for opaque rows took for 255.
    [Theory]
    [InlineData(WebpFileFormatType.Lossless, 128)]
    [InlineData(WebpFileFormatType.Lossless, 254)]
    [InlineData(WebpFileFormatType.Lossy, 128)]
    [InlineData(WebpFileFormatType.Lossy, 254)]
    public void Encode_AlphaOfAtLeast128_KeepsTheAlpha(WebpFileFormatType format, byte alpha)
    {
        using var image = new Image<Rgba32>(40, 20, new Rgba32(200, 100, 50, 255));
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < 15; x++)
            {
                image[x, y] = new Rgba32(200, 100, 50, alpha);
            }
        }

        using var stream = new MemoryStream();
        image.Save(stream, new WebpEncoder { FileFormat = format });
        byte[] file = stream.ToArray();

        if (format == WebpFileFormatType.Lossless)
        {
            // Our decoder keeps the alpha without the alpha_is_used bit of the VP8L header, but other decoders do not.
            int header = file.AsSpan().IndexOf("VP8L"u8) + 8;
            Assert.Equal(0x10, file[header + 4] & 0x10);
        }

        using Image<Rgba32> actual = Image.Load<Rgba32>(file);
        Assert.Equal(alpha, actual[0, 0].A);
        Assert.Equal(255, actual[39, 19].A);
    }

    [Theory]
    [WithFile(Flag, PixelTypes.Rgba32, WebpFileFormatType.Lossy)] // If its not a webp input image, it should default to lossy.
    [WithFile(Lossless.NoTransform1, PixelTypes.Rgba32, WebpFileFormatType.Lossless)]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32, WebpFileFormatType.Lossy)]
    public void Encode_PreserveRatio<TPixel>(TestImageProvider<TPixel> provider, WebpFileFormatType expectedFormat)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var options = new WebpEncoder();
        using Image<TPixel> input = provider.GetImage();
        using var memoryStream = new MemoryStream();
        input.Save(memoryStream, options);

        memoryStream.Position = 0;
        using var output = Image.Load<Rgba32>(memoryStream);

        ImageMetadata meta = output.Metadata;
        WebpMetadata webpMetaData = meta.GetWebpMetadata();
        Assert.Equal(expectedFormat, webpMetaData.FileFormat);
    }

    [Theory]
    [WithFile(Flag, PixelTypes.Rgba32)]
    [WithFile(TestImages.Png.PalettedTwoColor, PixelTypes.Rgba32)]
    [WithFile(TestImages.Png.Paletted256Colors, PixelTypes.Rgba32)]
    public void Encode_Lossless_WithPalette_Works<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossless,
            Quality = 100,
            Method = WebpEncodingMethod.BestQuality
        };

        using Image<TPixel> image = provider.GetImage();
        image.VerifyEncoder(provider, "webp", string.Empty, encoder);
    }

    [Theory]
    [WithFile(TestImages.Bmp.Car, PixelTypes.Rgba32, 100)]
    [WithFile(TestImages.Bmp.Car, PixelTypes.Rgba32, 80)]
    [WithFile(TestImages.Bmp.Car, PixelTypes.Rgba32, 20)]
    public void Encode_Lossless_WithDifferentQuality_Works<TPixel>(TestImageProvider<TPixel> provider, int quality)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossless,
            Quality = quality
        };

        using Image<TPixel> image = provider.GetImage();
        string testOutputDetails = string.Concat("lossless", "_q", quality);
        image.VerifyEncoder(provider, "webp", testOutputDetails, encoder);
    }

    [Theory]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 0, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 1, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 2, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 3, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 4, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 5, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 6, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 0, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 1, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 2, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 3, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 4, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 5, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 6, 100)]
    public void Encode_Lossless_WithDifferentMethodAndQuality_Works<TPixel>(TestImageProvider<TPixel> provider, WebpEncodingMethod method, int quality)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossless,
            Method = method,
            Quality = quality
        };

        using Image<TPixel> image = provider.GetImage();
        string testOutputDetails = string.Concat("lossless", "_m", method, "_q", quality);
        image.VerifyEncoder(provider, "webp", testOutputDetails, encoder);
    }

    [Theory]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 15114)]
    public void Encode_Lossless_WithBestQuality_HasExpectedSize<TPixel>(TestImageProvider<TPixel> provider, int expectedBytes)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossless,
            Method = WebpEncodingMethod.BestQuality
        };

        using Image<TPixel> image = provider.GetImage();
        using var memoryStream = new MemoryStream();
        image.Save(memoryStream, encoder);

        Assert.Equal(memoryStream.Length, expectedBytes);
    }

    [Theory]
    [WithFile(RgbTestPattern100x100, PixelTypes.Rgba32, 85)]
    [WithFile(RgbTestPattern100x100, PixelTypes.Rgba32, 60)]
    [WithFile(RgbTestPattern80x80, PixelTypes.Rgba32, 40)]
    [WithFile(RgbTestPattern80x80, PixelTypes.Rgba32, 20)]
    [WithFile(RgbTestPattern80x80, PixelTypes.Rgba32, 10)]
    [WithFile(RgbTestPattern63x63, PixelTypes.Rgba32, 40)]
    public void Encode_Lossless_WithNearLosslessFlag_Works<TPixel>(TestImageProvider<TPixel> provider, int nearLosslessQuality)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossless,
            NearLossless = true,
            NearLosslessQuality = nearLosslessQuality
        };

        using Image<TPixel> image = provider.GetImage();
        string testOutputDetails = string.Concat("nearlossless", "_q", nearLosslessQuality);
        image.VerifyEncoder(provider, "webp", testOutputDetails, encoder, customComparer: GetComparer(nearLosslessQuality));
    }

    [Theory]
    [InlineData(64, 3, 200, 60)]
    [InlineData(64, 64, 200, 0)]
    [InlineData(65, 70, 8, 0)]
    public void Encode_NearLossless_WithFewColorsAndBestQuality_StaysNearTheImage(int width, int height, int colors, int nearLosslessQuality)
    {
        var random = new Random(1);
        Rgba32[] palette = new Rgba32[colors];
        for (int i = 0; i < colors; i++)
        {
            palette[i] = new Rgba32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 255);
        }

        using var image = new Image<Rgba32>(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                image[x, y] = palette[random.Next(colors)];
            }
        }

        using var stream = new MemoryStream();
        image.Save(stream, new WebpEncoder
        {
            FileFormat = WebpFileFormatType.Lossless,
            Method = WebpEncodingMethod.BestQuality,
            Quality = 100,
            NearLossless = true,
            NearLosslessQuality = nearLosslessQuality
        });

        stream.Position = 0;
        using Image<Rgba32> actual = Image.Load<Rgba32>(stream);
        int bound = 1 << LosslessUtils.NearLosslessBits(nearLosslessQuality) >> 1;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Assert.InRange(actual[x, y].R, image[x, y].R - bound, image[x, y].R + bound);
                Assert.InRange(actual[x, y].G, image[x, y].G - bound, image[x, y].G + bound);
                Assert.InRange(actual[x, y].B, image[x, y].B - bound, image[x, y].B + bound);
            }
        }
    }

    [Fact]
    public void Encode_Lossless_LastHuffmanGroupIsNotUsed_IsLossless()
    {
        // Merging the Huffman groups of this image leaves no tile for the last group.
        const int size = 200;
        var random = new Random(105849);
        for (int i = 0; i < 15; i++)
        {
            random.Next();
        }

        uint[] pixels = new uint[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = (uint)((random.Next(256) << 16) | (random.Next(256) << 8) | random.Next(256) | (random.Next(256) << 24));
        }

        NearLosslessEnc.ApplyNearLossless(size, size, 20, pixels, pixels, size);
        using var image = Image.LoadPixelData<Bgra32>(MemoryMarshal.Cast<uint, Bgra32>(pixels), size, size);
        using var stream = new MemoryStream();
        image.Save(stream, new WebpEncoder
        {
            FileFormat = WebpFileFormatType.Lossless,
            Method = WebpEncodingMethod.Level5,
            Quality = 100,
            TransparentColorMode = WebpTransparentColorMode.Preserve
        });

        stream.Position = 0;
        using Image<Bgra32> actual = Image.Load<Bgra32>(stream);
        ImageComparer.Exact.VerifySimilarity(image, actual);
    }

    [Fact]
    public void Vp8LEncoder_NearLossless_KeepsTheSourcePixels()
    {
        // The encoder tries several transforms at this quality, and each of them starts from these pixels.
        using Image<Rgba32> image = CreateNoisyImage(64, 64);
        using var encoder = new Vp8LEncoder(Configuration.Default.MemoryAllocator, Configuration.Default, 64, 64, 100, WebpEncodingMethod.BestQuality, WebpTransparentColorMode.Preserve, true, 0);

        encoder.Encode(image, new MemoryStream());

        using Image<Bgra32> expected = image.CloneAs<Bgra32>();
        Bgra32[] pixels = new Bgra32[64 * 64];
        expected.CopyPixelDataTo(pixels);
        Assert.Equal(pixels, MemoryMarshal.Cast<uint, Bgra32>(encoder.Bgra.GetSpan().Slice(0, pixels.Length)).ToArray());
    }

    [Theory]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 0)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 1)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 2)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 3)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 4)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 5)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 6)]
    [WithFile(Lossy.Alpha1, PixelTypes.Rgba32, 4)]
    public void Encode_Lossless_WithPreserveTransparentColor_Works<TPixel>(TestImageProvider<TPixel> provider, WebpEncodingMethod method)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossless,
            Method = method,
            TransparentColorMode = WebpTransparentColorMode.Preserve
        };

        using Image<TPixel> image = provider.GetImage();
        string testOutputDetails = string.Concat("lossless", "_m", method);
        image.VerifyEncoder(provider, "webp", testOutputDetails, encoder);
    }

    [Fact]
    public void Encode_Lossless_OneByOnePixel_Works()
    {
        // Just make sure, encoding 1 pixel by 1 pixel does not throw an exception.
        using var image = new Image<Rgba32>(1, 1);
        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossless };
        using (var memStream = new MemoryStream())
        {
            image.SaveAsWebp(memStream, encoder);
        }
    }

    [Theory]
    [InlineData(16383, 4)]
    [InlineData(4, 16383)]
    [InlineData(16384, 4)]
    [InlineData(4, 16384)]
    public void Encode_Lossless_WithMaximumDimension_Works(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(255, 0, 0));
        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossless, Method = WebpEncodingMethod.Fastest };
        using var memStream = new MemoryStream();

        image.SaveAsWebp(memStream, encoder);
        memStream.Position = 0;
        using var decoded = Image.Load<Rgba32>(memStream);

        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.Equal(new Rgba32(255, 0, 0), decoded[width - 1, height - 1]);
    }

    [Theory]
    [InlineData(16385, 4)]
    [InlineData(4, 16385)]
    public void Encode_Lossless_WithDimensionAboveMaximum_Throws(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(255, 0, 0));
        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossless, Method = WebpEncodingMethod.Fastest };
        using var memStream = new MemoryStream();

        Assert.Throws<ArgumentOutOfRangeException>(() => image.SaveAsWebp(memStream, encoder));
        Assert.Equal(0, memStream.Length);
    }

    [Theory]
    [InlineData(16384, 4)]
    [InlineData(4, 16384)]
    [InlineData(20000, 4)]
    public void Encode_Lossy_WithDimensionAboveMaximum_Throws(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(255, 0, 0));
        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy, Method = WebpEncodingMethod.Fastest };
        using var memStream = new MemoryStream();

        Assert.Throws<ArgumentOutOfRangeException>(() => image.SaveAsWebp(memStream, encoder));
        Assert.Equal(0, memStream.Length);
    }

    [Theory]
    [InlineData(16383, 4)]
    [InlineData(4, 16383)]
    public void Encode_Lossy_WithMaximumDimension_Works(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(255, 0, 0));
        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy, Method = WebpEncodingMethod.Fastest };
        using var memStream = new MemoryStream();

        image.SaveAsWebp(memStream, encoder);
        memStream.Position = 0;
        using var decoded = Image.Load<Rgba32>(memStream);

        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
    }

    [Theory]
    [InlineData(16, 4)]
    [InlineData(16, 5)]
    [InlineData(15, 14)]
    public void Encode_Lossy_WithOneTransparentPixel_KeepsAlpha(int height, int transparentRow)
    {
        using var image = new Image<Rgba32>(16, height, new Rgba32(255, 0, 0));
        image[5, transparentRow] = new Rgba32(255, 0, 0, 0);
        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy };
        using var memStream = new MemoryStream();

        image.SaveAsWebp(memStream, encoder);
        Assert.True(memStream.ToArray().AsSpan().IndexOf("ALPH"u8) >= 0, "The ALPH chunk is missing.");
        memStream.Position = 0;
        using var decoded = Image.Load<Rgba32>(memStream);

        Assert.Equal(0, decoded[5, transparentRow].A);
        Assert.Equal(255, decoded[5, transparentRow == 4 ? 5 : 4].A);
    }

    [Fact]
    public void Encode_Lossy_WithOpaqueImage_WritesNoAlpha()
    {
        using var image = new Image<Rgba32>(16, 15, new Rgba32(255, 0, 0));
        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy };
        using var memStream = new MemoryStream();

        image.SaveAsWebp(memStream, encoder);

        Assert.True(memStream.ToArray().AsSpan().IndexOf("ALPH"u8) < 0, "An opaque image has an ALPH chunk.");
    }

    [Theory]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32, WebpEncodingMethod.Level0)]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32, WebpEncodingMethod.Level1)]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32, WebpEncodingMethod.Level2)]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32, WebpEncodingMethod.Level3)]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32, WebpEncodingMethod.Level4)]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32, WebpEncodingMethod.Level5)]
    [WithFile(Lossy.Bike, PixelTypes.Rgba32, WebpEncodingMethod.Level6)]
    public void Encode_Lossy_IsTheSameForAnyDegreeOfParallelism<TPixel>(TestImageProvider<TPixel> provider, WebpEncodingMethod method)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = provider.GetImage();
        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy, Method = method };

        byte[] Encode(int maxDegreeOfParallelism)
        {
            Configuration configuration = Configuration.Default.Clone();
            configuration.MaxDegreeOfParallelism = maxDegreeOfParallelism;
            using Image<TPixel> clone = image.Clone(configuration);
            using var memStream = new MemoryStream();
            clone.SaveAsWebp(memStream, encoder);
            return memStream.ToArray();
        }

        byte[] expected = Encode(1);
        Assert.Equal(expected, Encode(3));
        Assert.Equal(expected, Encode(Configuration.Default.MaxDegreeOfParallelism));
    }

    [Theory]
    [InlineData(WebpEncodingMethod.Level0)]
    [InlineData(WebpEncodingMethod.Level3)]
    [InlineData(WebpEncodingMethod.Level4)]
    [InlineData(WebpEncodingMethod.Level6)]
    public void Encode_Lossy_WithMostlyFlatImage_DecodesCodedBlocksAfterSkippedBlocks(WebpEncodingMethod method)
    {
        const byte gray = 128;
        using var image = new Image<Rgb24>(256, 256, new Rgb24(gray, gray, gray));
        var random = new Random(7);
        foreach ((int left, int top) in new[] { (16, 16), (144, 96), (48, 160), (208, 224) })
        {
            for (int y = top; y < top + 24; y++)
            {
                for (int x = left; x < left + 24; x++)
                {
                    byte v = (byte)random.Next(256);
                    image[x, y] = new Rgb24(v, (byte)(255 - v), (byte)(v / 2));
                }
            }
        }

        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy, Method = method };
        using var memStream = new MemoryStream();
        image.SaveAsWebp(memStream, encoder);
        memStream.Position = 0;
        using Image<Rgb24> decoded = Image.Load<Rgb24>(memStream);

        Rgb24 corner = decoded[255, 255];
        Assert.InRange(corner.R, gray - 4, gray + 4);
        Assert.InRange(corner.G, gray - 4, gray + 4);
        Assert.InRange(corner.B, gray - 4, gray + 4);
        ImageComparer.Tolerant(0.05f).VerifySimilarity(image, decoded);
    }

    [Fact]
    public void Encode_Lossy_WithNoisyImage_AllocatesInProportionToImageSize()
    {
        const int width = 1000;
        const int height = 750;

        // Run on a single thread so that all allocations are made on the current thread.
        Configuration configuration = Configuration.Default.Clone();
        configuration.MaxDegreeOfParallelism = 1;
        using var image = new Image<Rgb24>(configuration, width, height);
        var random = new Random(42);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                random.NextBytes(MemoryMarshal.AsBytes(accessor.GetRowSpan(y)));
            }
        });

        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy, Quality = 90 };
        using var memStream = new MemoryStream();

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        image.SaveAsWebp(memStream, encoder);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        // A bit writer that copies its buffer each time the output grows by 1 KiB allocates over 200 MB here,
        // and mode selection that creates scratch objects for each macroblock allocates about 14 times the pixel and output size.
        long pixelBytes = width * height * 3;
        Assert.True(allocated < 4 * (pixelBytes + memStream.Length), $"Allocated {allocated} bytes for {memStream.Length} bytes of output.");
    }

    [Fact]
    public void Encode_Lossy_WithRandomAlpha_AllocatesInProportionToImageSize()
    {
        const int width = 1000;
        const int height = 750;

        // Run on a single thread so that all allocations are made on the current thread.
        Configuration configuration = Configuration.Default.Clone();
        configuration.MaxDegreeOfParallelism = 1;
        using var image = new Image<Rgba32>(configuration, width, height);
        var random = new Random(42);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                random.NextBytes(MemoryMarshal.AsBytes(accessor.GetRowSpan(y)));
            }
        });

        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy, UseAlphaCompression = true };
        using var memStream = new MemoryStream();

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        image.SaveAsWebp(memStream, encoder);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        // Lossless alpha compression that creates an object for each backward reference allocates about 21 times
        // the pixel and output size here. The bound leaves room for the histograms of the alpha encoder, whose
        // number is capped and so does not shrink with the image.
        long pixelBytes = width * height * 4;
        Assert.True(allocated < 8 * (pixelBytes + memStream.Length), $"Allocated {allocated} bytes for {memStream.Length} bytes of output.");
    }

    [Fact]
    public void Encode_Lossless_WithBackwardReferencesOverAllocationLimit_Works()
    {
        // The image buffers fit in 1 MB, but its backward references (8 bytes per pixel) do not.
        Configuration configuration = Configuration.Default.Clone();
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = 1 });
        using var image = new Image<Rgba32>(configuration, 500, 400);
        var random = new Random(42);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                Span<Rgba32> row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = new Rgba32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                }
            }
        });

        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossless };
        using var memStream = new MemoryStream();
        image.SaveAsWebp(memStream, encoder);

        memStream.Position = 0;
        using var decoded = Image.Load<Rgba32>(memStream);
        ImageComparer.Exact.VerifySimilarity(image, decoded);
    }

    [Theory]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 20)]
    public void Encode_Lossy_WithDifferentQuality_Works<TPixel>(TestImageProvider<TPixel> provider, int quality)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossy,
            Quality = quality
        };

        using Image<TPixel> image = provider.GetImage();
        string testOutputDetails = string.Concat("lossy", "_q", quality);
        image.VerifyEncoder(provider, "webp", testOutputDetails, encoder, customComparer: GetComparer(quality));
    }

    [Theory]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 80)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 50)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 30)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 10)]
    public void Encode_Lossy_WithDifferentFilterStrength_Works<TPixel>(TestImageProvider<TPixel> provider, int filterStrength)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossy,
            FilterStrength = filterStrength
        };

        using Image<TPixel> image = provider.GetImage();
        string testOutputDetails = string.Concat("lossy", "_f", filterStrength);
        image.VerifyEncoder(provider, "webp", testOutputDetails, encoder, customComparer: GetComparer(75));
    }

    [Theory]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 80)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 50)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 30)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 10)]
    public void Encode_Lossy_WithDifferentSpatialNoiseShapingStrength_Works<TPixel>(TestImageProvider<TPixel> provider, int snsStrength)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossy,
            SpatialNoiseShaping = snsStrength
        };

        using Image<TPixel> image = provider.GetImage();
        string testOutputDetails = string.Concat("lossy", "_sns", snsStrength);
        image.VerifyEncoder(provider, "webp", testOutputDetails, encoder, customComparer: GetComparer(75));
    }

    [Theory]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 0, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 1, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 2, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 3, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 4, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 5, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 6, 75)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 0, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 1, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 2, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 3, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 4, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 5, 100)]
    [WithFile(Lossy.NoFilter06, PixelTypes.Rgba32, 6, 100)]
    public void Encode_Lossy_WithDifferentMethodsAndQuality_Works<TPixel>(TestImageProvider<TPixel> provider, WebpEncodingMethod method, int quality)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossy,
            Method = method,
            Quality = quality
        };

        using Image<TPixel> image = provider.GetImage();
        string testOutputDetails = string.Concat("lossy", "_m", method, "_q", quality);
        image.VerifyEncoder(provider, "webp", testOutputDetails, encoder, customComparer: GetComparer(quality));
    }

    [Theory]
    [WithFile(TestImages.Png.Transparency, PixelTypes.Rgba32, false)]
    [WithFile(TestImages.Png.Transparency, PixelTypes.Rgba32, true)]
    public void Encode_Lossy_WithAlpha_Works<TPixel>(TestImageProvider<TPixel> provider, bool compressed)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoder = new WebpEncoder()
        {
            FileFormat = WebpFileFormatType.Lossy,
            UseAlphaCompression = compressed
        };

        using Image<TPixel> image = provider.GetImage();
        image.VerifyEncoder(provider, "webp", $"with_alpha_compressed_{compressed}", encoder, ImageComparer.Tolerant(0.04f));
    }

    [Theory]
    [WithFile(TestPatternOpaque, PixelTypes.Rgba32)]
    [WithFile(TestPatternOpaqueSmall, PixelTypes.Rgba32)]
    public void Encode_Lossless_WorksWithTestPattern<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = provider.GetImage();

        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossless };
        image.VerifyEncoder(provider, "webp", string.Empty, encoder);
    }

    [Theory]
    [WithFile(TestPatternOpaque, PixelTypes.Rgba32)]
    [WithFile(TestPatternOpaqueSmall, PixelTypes.Rgba32)]
    public void Encode_Lossy_WorksWithTestPattern<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> image = provider.GetImage();

        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy };
        image.VerifyEncoder(provider, "webp", string.Empty, encoder, ImageComparer.Tolerant(0.04f));
    }

    public static void RunEncodeLossy_WithPeakImage()
    {
        var provider = TestImageProvider<Rgba32>.File(TestImageLossyFullPath);
        using Image<Rgba32> image = provider.GetImage();

        var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy };
        image.VerifyEncoder(provider, "webp", string.Empty, encoder, ImageComparer.Tolerant(0.04f));
    }

    [Fact]
    public void RunEncodeLossy_WithPeakImage_WithHardwareIntrinsics_Works() => FeatureTestRunner.RunWithHwIntrinsicsFeature(RunEncodeLossy_WithPeakImage, HwIntrinsics.AllowAll);

    [Fact]
    public void RunEncodeLossy_WithPeakImage_WithoutHardwareIntrinsics_Works() => FeatureTestRunner.RunWithHwIntrinsicsFeature(RunEncodeLossy_WithPeakImage, HwIntrinsics.DisableHWIntrinsic);

    // PNG sources: the JPEG decoder's output depends on the instruction set (#363), which would change the encoder's input.
    private static readonly string[] IntrinsicsParityImages = { TestImages.Png.Bike, TestImages.Png.CalliphoraPartial };

    private static string GetIntrinsicsOutputPath(string intrinsics, int image, int method)
        => Path.Combine(TestEnvironment.CreateOutputDirectory(nameof(WebpEncoderTests)), $"Encode_Lossy_IsTheSameWithAndWithoutHardwareIntrinsics_{intrinsics}_{image}_m{method}.webp");

    private static void RunEncodeLossy_AllMethods_ToFile(string intrinsics)
    {
        for (int i = 0; i < IntrinsicsParityImages.Length; i++)
        {
            using var image = Image.Load<Rgb24>(Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, IntrinsicsParityImages[i]));
            for (int method = 0; method <= 6; method++)
            {
                var encoder = new WebpEncoder() { FileFormat = WebpFileFormatType.Lossy, Method = (WebpEncodingMethod)method };
                image.Save(GetIntrinsicsOutputPath(intrinsics, i, method), encoder);
            }
        }
    }

    [Fact]
    public void Encode_Lossy_IsTheSameWithAndWithoutHardwareIntrinsics()
    {
        HwIntrinsics[] reduced = { HwIntrinsics.DisableAVX2, HwIntrinsics.DisableSSE42, HwIntrinsics.DisableHWIntrinsic };
        foreach (HwIntrinsics intrinsics in reduced.Append(HwIntrinsics.AllowAll))
        {
            for (int i = 0; i < IntrinsicsParityImages.Length; i++)
            {
                for (int method = 0; method <= 6; method++)
                {
                    File.Delete(GetIntrinsicsOutputPath(intrinsics.ToString(), i, method));
                }
            }
        }

        FeatureTestRunner.RunWithHwIntrinsicsFeature(
            RunEncodeLossy_AllMethods_ToFile,
            HwIntrinsics.AllowAll | HwIntrinsics.DisableAVX2 | HwIntrinsics.DisableSSE42 | HwIntrinsics.DisableHWIntrinsic);

        if (!File.Exists(GetIntrinsicsOutputPath(nameof(HwIntrinsics.AllowAll), 0, 0)))
        {
            // Remote execution is not supported on this platform.
            return;
        }

        var mismatches = new System.Collections.Generic.List<string>();
        for (int i = 0; i < IntrinsicsParityImages.Length; i++)
        {
            for (int method = 0; method <= 6; method++)
            {
                byte[] expected = File.ReadAllBytes(GetIntrinsicsOutputPath(nameof(HwIntrinsics.AllowAll), i, method));
                foreach (HwIntrinsics intrinsics in reduced)
                {
                    byte[] actual = File.ReadAllBytes(GetIntrinsicsOutputPath(intrinsics.ToString(), i, method));
                    if (!expected.AsSpan().SequenceEqual(actual))
                    {
                        mismatches.Add($"{IntrinsicsParityImages[i]} method {method}: AllowAll {expected.Length} bytes, {intrinsics} {actual.Length} bytes");
                    }
                }
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    [Fact]
    [ValidateDisposedMemoryAllocations]
    public void Vp8LEncoder_DisposeBeforeEncoding_ReturnsBuffers()
    {
        Configuration configuration = Configuration.Default;
        var encoder = new Vp8LEncoder(configuration.MemoryAllocator, configuration, 16, 16, 75, WebpEncodingMethod.Default, WebpTransparentColorMode.Clear, false, 100);

        encoder.Dispose();
        encoder.Dispose();
    }

    [Fact]
    public void Vp8LEncoder_OutOfMemoryBeforeTransformBuffers_ThrowsOutOfMemoryException()
    {
        using Image<Rgba32> image = CreateNoisyImage(32, 24);
        var allocator = new FailingAllocator();
        allocator.EnableNonThreadSafeLogging();
        using var memStream = new MemoryStream();

        Assert.Throws<OutOfMemoryException>(() =>
        {
            using var encoder = new Vp8LEncoder(allocator, Configuration.Default, image.Width, image.Height, 75, WebpEncodingMethod.Default, WebpTransparentColorMode.Clear, false, 100);

            // The image has too many colors for a palette, so the first allocation after the constructor is
            // the entropy histogram made while the image is analyzed, before the transform buffers.
            allocator.AllocationsBeforeFailure = 0;
            encoder.Encode(image, memStream);
        });

        Assert.NotEmpty(allocator.AllocationLog);
        AssertEachBufferReturnedOnce(allocator);
    }

    [Fact]
    public void Vp8LEncoder_OutOfMemoryAtAnyAllocation_ReturnsEachBufferOnce()
    {
        // Best quality at quality 100 tries every crunch config, so later failures also hit
        // the transform buffers that replace the ones of an earlier config.
        using Image<Rgba32> image = CreateNoisyImage(32, 24);
        bool completed = false;
        for (int allowed = 0; !completed; allowed++)
        {
            var allocator = new FailingAllocator();
            allocator.EnableNonThreadSafeLogging();
            using var memStream = new MemoryStream();
            try
            {
                using var encoder = new Vp8LEncoder(allocator, Configuration.Default, image.Width, image.Height, 100, WebpEncodingMethod.BestQuality, WebpTransparentColorMode.Clear, false, 100);
                allocator.AllocationsBeforeFailure = allowed;
                encoder.Encode(image, memStream);
                completed = true;
            }
            catch (OutOfMemoryException)
            {
            }

            AssertEachBufferReturnedOnce(allocator);
        }
    }

    [Theory]
    [ValidateDisposedMemoryAllocations]
    [InlineData(WebpFileFormatType.Lossless, WebpEncodingMethod.Default, 75, false)]
    [InlineData(WebpFileFormatType.Lossless, WebpEncodingMethod.BestQuality, 100, false)]
    [InlineData(WebpFileFormatType.Lossless, WebpEncodingMethod.Default, 75, true)]
    [InlineData(WebpFileFormatType.Lossy, WebpEncodingMethod.Default, 75, false)]
    public void Encode_WithNoisyImage_ReturnsBuffers(WebpFileFormatType fileFormat, WebpEncodingMethod method, int quality, bool nearLossless)
    {
        using Image<Rgba32> image = CreateNoisyImage(32, 24);
        var encoder = new WebpEncoder()
        {
            FileFormat = fileFormat,
            Method = method,
            Quality = quality,
            NearLossless = nearLossless,
            NearLosslessQuality = 60
        };
        using var memStream = new MemoryStream();

        image.SaveAsWebp(memStream, encoder);
    }

    [Theory]
    [InlineData(WebpEncodingMethod.Default)]
    [InlineData(WebpEncodingMethod.BestQuality)]
    public void Encode_NearLossless_DoesNotDependOnOldBufferContent(WebpEncodingMethod method)
    {
        byte[] expected = Encode(method, 0);
        Assert.Equal(expected, Encode(method, 0x7F));
        Assert.Equal(expected, Encode(method, 0xFF));

        static byte[] Encode(WebpEncodingMethod method, byte dirtyValue)
        {
            Configuration configuration = Configuration.CreateDefaultInstance();
            configuration.MemoryAllocator = new TestMemoryAllocator(dirtyValue);

            // Several prediction tiles wide, with steps that near lossless coding can round.
            using var image = new Image<Rgba32>(configuration, 200, 70);
            var random = new Random(42);
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    image[x, y] = new Rgba32((byte)(x + random.Next(9)), (byte)((y * 2) + random.Next(9)), (byte)(x + y), 255);
                }
            }

            using var stream = new MemoryStream();
            image.Save(stream, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless, Method = method, NearLossless = true, NearLosslessQuality = 0 });
            return stream.ToArray();
        }
    }

    private static Image<Rgba32> CreateNoisyImage(int width, int height)
    {
        var image = new Image<Rgba32>(width, height);
        var random = new Random(42);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                random.NextBytes(MemoryMarshal.AsBytes(accessor.GetRowSpan(y)));
            }
        });

        return image;
    }

    private static void AssertEachBufferReturnedOnce(TestMemoryAllocator allocator)
    {
        int[] allocated = allocator.AllocationLog.Select(a => a.HashCodeOfBuffer).OrderBy(h => h).ToArray();
        int[] returned = allocator.ReturnLog.Select(r => r.HashCodeOfBuffer).OrderBy(h => h).ToArray();
        Assert.Equal(allocated, returned);
    }

    private static ImageComparer GetComparer(int quality)
    {
        float tolerance = 0.01f; // ~1.0%

        if (quality < 30)
        {
            tolerance = 0.02f; // ~2.0%
        }

        return ImageComparer.Tolerant(tolerance);
    }

    // Throws OutOfMemoryException once AllocationsBeforeFailure more allocations have been made.
    private sealed class FailingAllocator : TestMemoryAllocator
    {
        public int AllocationsBeforeFailure { get; set; } = -1;

        public override IMemoryOwner<T> Allocate<T>(int length, AllocationOptions options = AllocationOptions.None)
        {
            if (this.AllocationsBeforeFailure == 0)
            {
                throw new OutOfMemoryException();
            }

            if (this.AllocationsBeforeFailure > 0)
            {
                this.AllocationsBeforeFailure--;
            }

            return base.Allocate<T>(length, options);
        }
    }
}
