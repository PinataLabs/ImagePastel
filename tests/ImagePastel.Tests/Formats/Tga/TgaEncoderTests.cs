// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tga;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;
using static PinataLabs.ImagePastel.Tests.TestImages.Tga;

// ReSharper disable InconsistentNaming
namespace PinataLabs.ImagePastel.Tests.Formats.Tga;

[Trait("Format", "Tga")]
public class TgaEncoderTests
{
    public static readonly TheoryData<TgaBitsPerPixel> BitsPerPixel =
        new()
        {
            TgaBitsPerPixel.Pixel24,
            TgaBitsPerPixel.Pixel32
        };

    public static readonly TheoryData<string, TgaBitsPerPixel> TgaBitsPerPixelFiles =
        new()
        {
            { Gray8BitBottomLeft, TgaBitsPerPixel.Pixel8 },
            { Bit16BottomLeft, TgaBitsPerPixel.Pixel16 },
            { Bit24BottomLeft, TgaBitsPerPixel.Pixel24 },
            { Bit32BottomLeft, TgaBitsPerPixel.Pixel32 },
        };

    // PixelTypes has no NormalizedShort2, so WithFile cannot cover all of these formats.
    private static readonly Dictionary<string, Func<int>> MaxGrayDifferences =
        new()
        {
            [nameof(Byte4)] = GetMaxGrayDifference<Byte4>,
            [nameof(Short2)] = GetMaxGrayDifference<Short2>,
            [nameof(Short4)] = GetMaxGrayDifference<Short4>,
            [nameof(NormalizedByte2)] = GetMaxGrayDifference<NormalizedByte2>,
            [nameof(NormalizedByte4)] = GetMaxGrayDifference<NormalizedByte4>,
            [nameof(NormalizedShort2)] = GetMaxGrayDifference<NormalizedShort2>,
            [nameof(NormalizedShort4)] = GetMaxGrayDifference<NormalizedShort4>,
            [nameof(HalfSingle)] = GetMaxGrayDifference<HalfSingle>,
            [nameof(HalfVector2)] = GetMaxGrayDifference<HalfVector2>,
            [nameof(HalfVector4)] = GetMaxGrayDifference<HalfVector4>,
        };

    public static TheoryData<string> FormatsWithAnotherVectorRange => new(MaxGrayDifferences.Keys.ToArray());

    [Theory]
    [MemberData(nameof(TgaBitsPerPixelFiles))]
    public void TgaEncoder_PreserveBitsPerPixel(string imagePath, TgaBitsPerPixel bmpBitsPerPixel)
    {
        var options = new TgaEncoder();

        var testFile = TestFile.Create(imagePath);
        using (Image<Rgba32> input = testFile.CreateRgba32Image())
        {
            using (var memStream = new MemoryStream())
            {
                input.Save(memStream, options);
                memStream.Position = 0;
                using (var output = Image.Load<Rgba32>(memStream))
                {
                    TgaMetadata meta = output.Metadata.GetTgaMetadata();
                    Assert.Equal(bmpBitsPerPixel, meta.BitsPerPixel);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(TgaBitsPerPixelFiles))]
    public void TgaEncoder_WithCompression_PreserveBitsPerPixel(string imagePath, TgaBitsPerPixel bmpBitsPerPixel)
    {
        var options = new TgaEncoder()
                      {
                          Compression = TgaCompression.RunLength
                      };

        TestFile testFile = TestFile.Create(imagePath);
        using (Image<Rgba32> input = testFile.CreateRgba32Image())
        {
            using (var memStream = new MemoryStream())
            {
                input.Save(memStream, options);
                memStream.Position = 0;
                using (var output = Image.Load<Rgba32>(memStream))
                {
                    TgaMetadata meta = output.Metadata.GetTgaMetadata();
                    Assert.Equal(bmpBitsPerPixel, meta.BitsPerPixel);
                }
            }
        }
    }

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaEncoder_Bit8_Works<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel = TgaBitsPerPixel.Pixel8)

        // Using tolerant comparer here. The results from magick differ slightly. Maybe a different ToGrey method is used. The image looks otherwise ok.
        where TPixel : unmanaged, IPixel<TPixel> => TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.None, useExactComparer: false, compareTolerance: 0.03f);

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaEncoder_Bit16_Works<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel = TgaBitsPerPixel.Pixel16)
        where TPixel : unmanaged, IPixel<TPixel> => TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.None, useExactComparer: false);

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaEncoder_Bit24_Works<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel = TgaBitsPerPixel.Pixel24)
        where TPixel : unmanaged, IPixel<TPixel> => TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.None);

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaEncoder_Bit32_Works<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel = TgaBitsPerPixel.Pixel32)
        where TPixel : unmanaged, IPixel<TPixel> => TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.None);

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaEncoder_Bit8_WithRunLengthEncoding_Works<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel = TgaBitsPerPixel.Pixel8)

        // Using tolerant comparer here. The results from magick differ slightly. Maybe a different ToGrey method is used. The image looks otherwise ok.
        where TPixel : unmanaged, IPixel<TPixel> => TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.RunLength, useExactComparer: false, compareTolerance: 0.03f);

    [Theory]
    [MemberData(nameof(FormatsWithAnotherVectorRange))]
    public void TgaEncoder_Bit8_WithRunLengthEncoding_GivesSameGraysAsWithout(string pixelFormat)

        // The two paths round differently, so a gray can differ by 1.
        => Assert.InRange(MaxGrayDifferences[pixelFormat](), 0, 1);

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaEncoder_Bit16_WithRunLengthEncoding_Works<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel = TgaBitsPerPixel.Pixel16)
        where TPixel : unmanaged, IPixel<TPixel> => TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.RunLength, useExactComparer: false);

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaEncoder_Bit24_WithRunLengthEncoding_Works<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel = TgaBitsPerPixel.Pixel24)
        where TPixel : unmanaged, IPixel<TPixel> => TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.RunLength);

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32)]
    public void TgaEncoder_Bit32_WithRunLengthEncoding_Works<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel = TgaBitsPerPixel.Pixel32)
        where TPixel : unmanaged, IPixel<TPixel> => TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.RunLength);

    [Theory]
    [WithFile(Bit32BottomLeft, PixelTypes.Rgba32, TgaBitsPerPixel.Pixel32)]
    [WithFile(Bit24BottomLeft, PixelTypes.Rgba32, TgaBitsPerPixel.Pixel24)]
    public void TgaEncoder_WorksWithDiscontiguousBuffers<TPixel>(TestImageProvider<TPixel> provider, TgaBitsPerPixel bitsPerPixel)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        provider.LimitAllocatorBufferCapacity().InPixelsSqrt(100);
        TestTgaEncoderCore(provider, bitsPerPixel, TgaCompression.RunLength);
    }

    private static int GetMaxGrayDifference<TPixel>()
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<Rgba32> source = TestFile.Create(Bit32BottomLeft).CreateRgba32Image();
        using Image<TPixel> image = source.CloneAs<TPixel>();
        using Image<L8> uncompressed = SaveAndLoadGray(image, TgaCompression.None);
        using Image<L8> runLength = SaveAndLoadGray(image, TgaCompression.RunLength);

        int maxDifference = 0;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                int difference = Math.Abs(uncompressed[x, y].PackedValue - runLength[x, y].PackedValue);
                maxDifference = Math.Max(maxDifference, difference);
            }
        }

        return maxDifference;
    }

    private static Image<L8> SaveAndLoadGray<TPixel>(Image<TPixel> image, TgaCompression compression)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using var memStream = new MemoryStream();
        image.Save(memStream, new TgaEncoder { BitsPerPixel = TgaBitsPerPixel.Pixel8, Compression = compression });
        memStream.Position = 0;
        return Image.Load<L8>(memStream);
    }

    private static void TestTgaEncoderCore<TPixel>(
        TestImageProvider<TPixel> provider,
        TgaBitsPerPixel bitsPerPixel,
        TgaCompression compression = TgaCompression.None,
        bool useExactComparer = true,
        float compareTolerance = 0.01f)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (Image<TPixel> image = provider.GetImage())
        {
            var encoder = new TgaEncoder { BitsPerPixel = bitsPerPixel, Compression = compression };

            using (var memStream = new MemoryStream())
            {
                image.Save(memStream, encoder);
                memStream.Position = 0;
                using (var encodedImage = (Image<TPixel>)Image.Load(memStream))
                {
                    ImageComparingUtils.CompareWithReferenceDecoder(provider, encodedImage, useExactComparer, compareTolerance);
                }
            }
        }
    }
}
