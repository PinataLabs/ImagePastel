// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Compressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using Xunit;
using static PinataLabs.ImagePastel.Formats.Tiff.Constants.TiffPhotometricInterpretation;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes hand-built TIFF files with each SampleFormat and bit depth. A file must give the right pixels or throw.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderSampleFormatTests
{
    private const int Width = 4;

    private const int Height = 3;

    private const ushort Unsigned = (ushort)TiffSampleFormat.UnsignedInteger;

    private const ushort Float = (ushort)TiffSampleFormat.Float;

    // The first four pixels of the image, which repeat. Each has a red, a green, a blue and an alpha sample.
    private static readonly float[][] Samples =
    {
        new[] { 0.5F, 0.25F, 1F, 1F },
        new[] { 0F, 0.75F, 0.5F, 0.5F },
        new[] { 1F, 0F, 0.25F, 0.25F },
        new[] { 0.25F, 1F, 0F, 0.75F },
    };

    private static readonly byte[][] Bytes = Samples.Select(p => p.Select(v => (byte)((v * 255) + 0.5F)).ToArray()).ToArray();

    public static TheoryData<TiffCompression, TiffPredictor> Codings => new()
    {
        { TiffCompression.None, TiffPredictor.None },
        { TiffCompression.PackBits, TiffPredictor.None },
        { TiffCompression.Lzw, TiffPredictor.None },
        { TiffCompression.Lzw, TiffPredictor.Horizontal },
        { TiffCompression.Deflate, TiffPredictor.Horizontal },
    };

    [Theory]
    [MemberData(nameof(Codings))]
    public void Decode_PlanarFloat32_GivesThePixelsOfTheSamples(TiffCompression compression, TiffPredictor predictor)
    {
        foreach (bool bigEndian in new[] { false, true })
        {
            foreach (int samples in new[] { 3, 4 })
            {
                foreach (int rowsPerStrip in new[] { Height, 2 })
                {
                    byte[] tiff = CreateTiff(Rgb, 32, Enumerable.Repeat(Float, samples).ToArray(), true, bigEndian, compression, predictor, rowsPerStrip);

                    using Image<Rgba32> image = Image.Load<Rgba32>(tiff);

                    VerifyPixels(image, samples);
                }
            }
        }
    }

    [Fact]
    public void Decode_PlanarFloat32WithAssociatedAlpha_DividesTheColorsByAlpha()
    {
        byte[] tiff = CreateTiff(Rgb, 32, new[] { Float, Float, Float, Float }, true, extraSample: TiffExtraSampleType.AssociatedAlphaData);

        using Image<Rgba32> image = Image.Load<Rgba32>(tiff);

        Assert.Equal(new Rgba32(128, 64, 255, 255), image[0, 0]);
        Assert.Equal(new Rgba32(0, 255, 255, 128), image[1, 0]);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(64)]
    public void Decode_FloatWithoutDecoder_ThrowsNotSupportedException(int bits)
    {
        foreach (bool bigEndian in new[] { false, true })
        {
            VerifyNotSupported(CreateTiff(BlackIsZero, bits, new[] { Float }, false, bigEndian));
            VerifyNotSupported(CreateTiff(WhiteIsZero, bits, new[] { Float }, false, bigEndian));
            foreach (bool planar in new[] { false, true })
            {
                VerifyNotSupported(CreateTiff(Rgb, bits, new[] { Float, Float, Float }, planar, bigEndian));
                VerifyNotSupported(CreateTiff(Rgb, bits, new[] { Float, Float, Float, Float }, planar, bigEndian));

                // One value applies to every sample.
                VerifyNotSupported(CreateTiff(Rgb, bits, new[] { Float }, planar, bigEndian, samples: 3));
            }
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void Decode_IntegerAndFloatSamplesInOneImage_ThrowsNotSupportedException(int bits)
    {
        foreach (bool planar in new[] { false, true })
        {
            VerifyNotSupported(CreateTiff(Rgb, bits, new[] { Unsigned, Float, Float }, planar));
            VerifyNotSupported(CreateTiff(Rgb, bits, new[] { Float, Float, Float, Unsigned }, planar));
        }
    }

    [Fact]
    public void Decode_UnsignedInteger64_ThrowsNotSupportedException()
    {
        VerifyNotSupported(CreateTiff(BlackIsZero, 64, new[] { Unsigned }, false));
        VerifyNotSupported(CreateTiff(Rgb, 64, new[] { Unsigned, Unsigned, Unsigned }, false));
        VerifyNotSupported(CreateTiff(Rgb, 64, new[] { Unsigned, Unsigned, Unsigned }, true));
    }

    // There are no floating point samples of 8 bits. ImageMagick reads such a file as integers too.
    [Fact]
    public void Decode_Float8_ReadsIntegers()
    {
        foreach (bool planar in new[] { false, true })
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(CreateTiff(Rgb, 8, new[] { Float, Float, Float }, planar));

            VerifyPixels(image, 3);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_UnsignedInteger_GivesThePixelsOfTheSamples(bool planar)
    {
        foreach (int bits in new[] { 8, 16, 24, 32 })
        {
            foreach (int samples in new[] { 3, 4 })
            {
                using Image<Rgba32> image = Image.Load<Rgba32>(CreateTiff(Rgb, bits, Enumerable.Repeat(Unsigned, samples).ToArray(), planar));

                VerifyPixels(image, samples);
            }
        }
    }

    // The entry has a value for each sample. Others have no sample to apply to.
    [Fact]
    public void Decode_UnsignedIntegerWithMoreSampleFormatsThanSamples_IgnoresTheOthers()
    {
        foreach (int bits in new[] { 16, 24 })
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(CreateTiff(Rgb, bits, new[] { Unsigned, Unsigned, Unsigned, Float }, false, samples: 3));

            VerifyPixels(image, 3);
        }
    }

    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.PackBits)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.Deflate)]
    public void Decode_DamagedPlanarFloat32_LoadsOrThrowsInvalidImageContentException(TiffCompression compression)
    {
        byte[] tiff = CreateTiff(Rgb, 32, new[] { Float, Float, Float }, true, compression: compression);
        for (int i = 0; i < 280; i++)
        {
            // The strips start at byte 8.
            byte[] damaged = (byte[])tiff.Clone();
            damaged.AsSpan(8 + (i % 40), i % 7).Fill((byte)i);
            try
            {
                Image.Load<Rgba32>(damaged).Dispose();
            }
            catch (InvalidImageContentException)
            {
            }
        }
    }

    private static void VerifyPixels(Image<Rgba32> image, int samples)
    {
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                byte[] expected = Bytes[(x + y) % 4];
                Assert.Equal(new Rgba32(expected[0], expected[1], expected[2], samples == 4 ? expected[3] : (byte)255), image[x, y]);
            }
        }
    }

    private static void VerifyNotSupported(byte[] tiff)
    {
        Assert.Throws<NotSupportedException>(() => Image.Load(tiff));
        Assert.Equal(new Size(Width, Height), Image.Identify(tiff).Size());
    }

    private static byte[] CreateTiff(
        TiffPhotometricInterpretation photometric,
        int bits,
        ushort[] sampleFormats,
        bool planar,
        bool bigEndian = false,
        TiffCompression compression = TiffCompression.None,
        TiffPredictor predictor = TiffPredictor.None,
        int rowsPerStrip = Height,
        int? samples = null,
        TiffExtraSampleType extraSample = TiffExtraSampleType.UnassociatedAlphaData)
    {
        int count = samples ?? sampleFormats.Length;
        var strips = new List<byte[]>();
        for (int plane = 0; plane < (planar ? count : 1); plane++)
        {
            for (int top = 0; top < Height; top += rowsPerStrip)
            {
                var strip = new List<byte>();
                for (int y = top; y < Math.Min(top + rowsPerStrip, Height); y++)
                {
                    ulong[] row = Enumerable.Range(0, Width)
                        .SelectMany(x => Enumerable.Range(planar ? plane : 0, planar ? 1 : count)
                            .Select(sample => ToBits(Samples[(x + y) % 4][sample], bits, sampleFormats[Math.Min(sample, sampleFormats.Length - 1)])))
                        .ToArray();
                    int distance = planar ? 1 : count;
                    for (int i = row.Length - 1; predictor == TiffPredictor.Horizontal && i >= distance; i--)
                    {
                        row[i] -= row[i - distance];
                    }

                    foreach (ulong value in row)
                    {
                        IEnumerable<byte> bytes = BitConverter.GetBytes(value).Take(bits / 8);
                        strip.AddRange(bigEndian ? bytes.Reverse() : bytes);
                    }
                }

                strips.Add(Encode(strip.ToArray(), compression));
            }
        }

        TiffTestFileBuilder builder = new TiffTestFileBuilder(bigEndian)
            .AddPage(strips.ToArray())
            .AddLong(ExifTagValue.ImageWidth, Width)
            .AddLong(ExifTagValue.ImageLength, Height)
            .AddShort(ExifTagValue.BitsPerSample, Enumerable.Repeat((ushort)bits, count).ToArray())
            .AddShort(ExifTagValue.Compression, (ushort)compression)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)photometric)
            .AddShort(ExifTagValue.SamplesPerPixel, (ushort)count)
            .AddLong(ExifTagValue.RowsPerStrip, (uint)rowsPerStrip)
            .AddShort(ExifTagValue.PlanarConfiguration, (ushort)(planar ? TiffPlanarConfiguration.Planar : TiffPlanarConfiguration.Chunky))
            .AddShort(ExifTagValue.Predictor, (ushort)predictor)
            .AddShort(ExifTagValue.SampleFormat, sampleFormats);

        return (count == 4 ? builder.AddShort(ExifTagValue.ExtraSamples, (ushort)extraSample) : builder).Build();
    }

    private static ulong ToBits(float value, int bits, ushort sampleFormat) => (sampleFormat, bits) switch
    {
        (Float, 16) => BitConverter.HalfToUInt16Bits((Half)value),

        // 1 sign bit, 7 exponent bits with a bias of 63 and 16 fraction bits.
        (Float, 24) => value == 0 ? 0 : (((BitConverter.SingleToUInt32Bits(value) >> 23) - 127 + 63) << 16) | ((BitConverter.SingleToUInt32Bits(value) >> 7) & 0xFFFF),
        (Float, 32) => BitConverter.SingleToUInt32Bits(value),
        (Float, 64) => BitConverter.DoubleToUInt64Bits(value),
        (_, 64) => value == 1 ? ulong.MaxValue : (ulong)(value * Math.Pow(2, 64)),
        _ => (ulong)((value * ((1UL << bits) - 1.0)) + 0.5),
    };

    private static byte[] Encode(byte[] data, TiffCompression compression)
    {
        using var stream = new MemoryStream();
        switch (compression)
        {
            case TiffCompression.PackBits:
                var packed = new byte[(data.Length * 2) + 2];
                return packed.AsSpan(0, PackBitsWriter.PackBits(data, packed)).ToArray();
            case TiffCompression.Lzw:
                using (var encoder = new TiffLzwEncoder(Configuration.Default.MemoryAllocator))
                {
                    encoder.Encode(data, stream);
                }

                return stream.ToArray();
            case TiffCompression.Deflate:
                using (var zlib = new ZLibStream(stream, CompressionLevel.Fastest, leaveOpen: true))
                {
                    zlib.Write(data);
                }

                return stream.ToArray();
            default:
                return data;
        }
    }
}
