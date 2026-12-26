// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Tiff.Utils;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Decodes hand-built TIFF files with 32-bit float RGBA samples and each type of alpha.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffDecoderFloatAlphaTests
{
    private const int Width = 2;

    private const int Height = 2;

    // Four pixels: half transparent, opaque, transparent with a color, and transparent black.
    private static readonly float[] Samples =
    {
        0.25F, 0.125F, 0.5F, 0.5F,
        0.25F, 0.5F, 1F, 1F,
        0.25F, 0F, 1F, 0F,
        0F, 0F, 0F, 0F,
    };

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Decode_AssociatedAlpha_DividesTheColorsByAlpha(bool planar, bool bigEndian)
    {
        byte[] tiff = CreateTiff(TiffExtraSampleType.AssociatedAlphaData, planar, bigEndian);

        using Image<Rgba32> image = Image.Load<Rgba32>(tiff);
        using Image<RgbaVector> vectors = Image.Load<RgbaVector>(tiff);

        // ImageMagick gives the same first pixel.
        Assert.Equal(new[] { new Rgba32(128, 64, 255, 128), new Rgba32(64, 128, 255, 255), new Rgba32(255, 0, 255, 0), default }, Pixels(image));
        Assert.Equal(new RgbaVector(0.5F, 0.25F, 1F, 0.5F), vectors[0, 0]);
        Assert.Equal(default, vectors[1, 1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_OtherAlpha_KeepsTheColors(bool bigEndian)
    {
        // Without an ExtraSamples entry, the fourth sample is alpha too.
        foreach (TiffExtraSampleType? extraSample in new TiffExtraSampleType?[] { TiffExtraSampleType.UnassociatedAlphaData, null })
        {
            foreach (bool planar in new[] { false, true })
            {
                using Image<Rgba32> image = Image.Load<Rgba32>(CreateTiff(extraSample, planar, bigEndian));

                Assert.Equal(new[] { new Rgba32(64, 32, 128, 128), new Rgba32(64, 128, 255, 255), new Rgba32(64, 0, 255, 0), default }, Pixels(image));
            }
        }
    }

    [Fact]
    public void Decode_UnspecifiedExtraSample_ThrowsNotSupportedException()
    {
        Assert.Throws<NotSupportedException>(() => Image.Load(CreateTiff(TiffExtraSampleType.UnspecifiedData, planar: false, bigEndian: false)));
        Assert.Throws<NotSupportedException>(() => Image.Load(CreateTiff(TiffExtraSampleType.UnspecifiedData, planar: true, bigEndian: false)));
    }

    [Fact]
    public void Decode_CutOrDamagedFile_LoadsOrThrowsInvalidImageContentException()
    {
        byte[] tiff = CreateTiff(TiffExtraSampleType.AssociatedAlphaData, planar: false, bigEndian: false);
        for (int i = 0; i < tiff.Length; i++)
        {
            Load(tiff.AsSpan(0, i).ToArray());

            // Only the samples are damaged. They start at byte 8.
            byte[] damaged = (byte[])tiff.Clone();
            damaged[8 + (i % (Samples.Length * 4))] ^= 0xFF;
            Load(damaged);
        }

        // The strip has one pixel less than the page needs.
        Load(CreateTiff(TiffExtraSampleType.AssociatedAlphaData, planar: false, bigEndian: false, sampleCount: Samples.Length - 4));
    }

    private static void Load(byte[] tiff)
    {
        try
        {
            Image.Load<RgbaVector>(tiff).Dispose();
        }
        catch (Exception e) when (e is InvalidImageContentException or UnknownImageFormatException)
        {
        }
    }

    private static Rgba32[] Pixels(Image<Rgba32> image) => new[] { image[0, 0], image[1, 0], image[0, 1], image[1, 1] };

    private static byte[] CreateTiff(TiffExtraSampleType? extraSample, bool planar, bool bigEndian, int? sampleCount = null)
    {
        IEnumerable<float> samples = Samples.Take(sampleCount ?? Samples.Length);
        byte[][] strips = planar
            ? Enumerable.Range(0, 4).Select(plane => ToBytes(samples.Where((_, i) => i % 4 == plane), bigEndian)).ToArray()
            : new[] { ToBytes(samples, bigEndian) };

        TiffTestFileBuilder builder = new TiffTestFileBuilder(bigEndian)
            .AddPage(strips)
            .AddLong(ExifTagValue.ImageWidth, Width)
            .AddLong(ExifTagValue.ImageLength, Height)
            .AddShort(ExifTagValue.BitsPerSample, 32, 32, 32, 32)
            .AddShort(ExifTagValue.Compression, (ushort)TiffCompression.None)
            .AddShort(ExifTagValue.PhotometricInterpretation, (ushort)TiffPhotometricInterpretation.Rgb)
            .AddShort(ExifTagValue.SamplesPerPixel, 4)
            .AddLong(ExifTagValue.RowsPerStrip, Height)
            .AddShort(ExifTagValue.PlanarConfiguration, (ushort)(planar ? TiffPlanarConfiguration.Planar : TiffPlanarConfiguration.Chunky))
            .AddShort(ExifTagValue.SampleFormat, Enumerable.Repeat((ushort)TiffSampleFormat.Float, 4).ToArray());

        return (extraSample.HasValue ? builder.AddShort(ExifTagValue.ExtraSamples, (ushort)extraSample.Value) : builder).Build();
    }

    private static byte[] ToBytes(IEnumerable<float> samples, bool bigEndian)
        => samples.SelectMany(v => bigEndian ? BitConverter.GetBytes(v).Reverse() : BitConverter.GetBytes(v)).ToArray();
}
