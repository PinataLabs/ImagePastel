// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using PinataLabs.ImagePastel.Tests.TestUtilities.ReferenceCodecs;
using Xunit;
using static PinataLabs.ImagePastel.Formats.Tiff.Constants.TiffPhotometricInterpretation;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <summary>
/// Saves images with each bit depth, photometric interpretation, compression and predictor, from the metadata of a loaded
/// file and from the encoder options. The saved file must give the pixels of the source in two decoders.
/// </summary>
[Trait("Format", "Tiff")]
public class TiffEncoderPredictorTests
{
    private static readonly TiffCompression[] Compressions = { TiffCompression.None, TiffCompression.PackBits, TiffCompression.Lzw, TiffCompression.Deflate };

    // The bits per pixel a loaded file can have are not limited to the values of the enum.
    private static readonly TiffBitsPerPixel?[] BitDepths = Enum.GetValues<TiffBitsPerPixel>()
        .Concat(new[] { 2, 3, 32, 40, 64, 72, 96, 128 }.Select(b => (TiffBitsPerPixel)b))
        .Select(b => (TiffBitsPerPixel?)b)
        .Append(null)
        .ToArray();

    public static TheoryData<TiffPhotometricInterpretation?> Photometrics
    {
        get
        {
            var data = new TheoryData<TiffPhotometricInterpretation?> { null };
            foreach (TiffPhotometricInterpretation photometric in Enum.GetValues<TiffPhotometricInterpretation>())
            {
                data.Add(photometric);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(TiffDecoderPredictorTests.Layouts), MemberType = typeof(TiffDecoderPredictorTests))]
    public void Save_LoadedTiffWithPredictor_KeepsThePixels(TiffPhotometricInterpretation photometric, int samples, int bits, ushort extraSample)
    {
        foreach (TiffCompression compression in new[] { TiffCompression.Lzw, TiffCompression.Deflate })
        {
            foreach (bool planar in new[] { false, true })
            {
                var layout = new TiffDecoderPredictorTests.Layout(photometric, samples, bits) { Compression = compression, Planar = planar, ExtraSample = extraSample };
                VerifySave(TiffDecoderPredictorTests.CreateTiff(layout, TiffPredictor.None));
                VerifySave(TiffDecoderPredictorTests.CreateTiff(layout, TiffPredictor.Horizontal));
            }
        }
    }

    [Theory]
    [InlineData(BlackIsZero, 1)]
    [InlineData(Rgb, 3)]
    [InlineData(Rgb, 4)]
    public void Save_LoadedFloatTiffWithPredictor_KeepsThePixels(TiffPhotometricInterpretation photometric, int samples)
    {
        var layout = new TiffDecoderPredictorTests.Layout(photometric, samples, 32) { Float = true };
        VerifySave(TiffDecoderPredictorTests.CreateTiff(layout, TiffPredictor.Horizontal));
    }

    [Theory]
    [InlineData(Rgb, 4, 8)]
    [InlineData(Rgb, 4, 16)]
    [InlineData(Separated, 4, 8)]
    public void Save_LoadedTiffWithDepthTheEncoderCannotWrite_WritesPredicted24Bit(TiffPhotometricInterpretation photometric, int samples, int bits)
    {
        var layout = new TiffDecoderPredictorTests.Layout(photometric, samples, bits);
        using var source = Image.Load<Rgb24>(TiffDecoderPredictorTests.CreateTiff(layout, TiffPredictor.Horizontal));

        using var saved = Image.Load<Rgb24>(Save(source, new TiffEncoder()));

        TiffFrameMetadata metadata = saved.Frames.RootFrame.Metadata.GetTiffMetadata();
        Assert.Equal(TiffBitsPerPixel.Bit24, metadata.BitsPerPixel);
        Assert.Equal(Rgb, metadata.PhotometricInterpretation);
        Assert.Equal(TiffCompression.Lzw, metadata.Compression);
        Assert.Equal(TiffPredictor.Horizontal, metadata.Predictor);
    }

    // The options of all pages come from the first page.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_LoadedPagesWithDifferentDepthAndPredictor_KeepsThePixels(bool grayFirst)
    {
        // If the first page is gray, all pages are saved as gray, so the other pages are gray too.
        var rgba = new TiffDecoderPredictorTests.Layout(Rgb, 4, 8);
        var gray = new TiffDecoderPredictorTests.Layout(BlackIsZero, 1, grayFirst ? 8 : 16) { Compression = TiffCompression.Deflate };
        using var first = Image.Load<Rgb24>(TiffDecoderPredictorTests.CreateTiff(grayFirst ? gray : rgba, TiffPredictor.Horizontal));
        using var second = Image.Load<Rgb24>(TiffDecoderPredictorTests.CreateTiff(grayFirst ? gray with { Bits = 32 } : gray, TiffPredictor.None));
        using var third = Image.Load<Rgb24>(TiffDecoderPredictorTests.CreateTiff(gray with { Bits = 32 }, TiffPredictor.Horizontal));
        first.Frames.AddFrame(second.Frames.RootFrame);
        first.Frames.AddFrame(third.Frames.RootFrame);

        VerifyPixels(first, Save(first, new TiffEncoder()));
    }

    [Theory]
    [MemberData(nameof(Photometrics))]
    public void Save_WithOptions_KeepsThePixels(TiffPhotometricInterpretation? photometric)
    {
        using Image<Rgb24> source = CreateBlackAndWhiteImage();
        VerifyEachDepthCompressionAndPredictor(source, (depth, compression, predictor) => Save(source, new TiffEncoder
        {
            BitsPerPixel = depth,
            PhotometricInterpretation = photometric,
            Compression = compression,
            HorizontalPredictor = predictor
        }));
    }

    [Theory]
    [MemberData(nameof(Photometrics))]
    public void Save_WithMetadata_KeepsThePixels(TiffPhotometricInterpretation? photometric)
    {
        using Image<Rgb24> source = CreateBlackAndWhiteImage();
        TiffFrameMetadata metadata = source.Frames.RootFrame.Metadata.GetTiffMetadata();
        VerifyEachDepthCompressionAndPredictor(source, (depth, compression, predictor) =>
        {
            metadata.BitsPerPixel = depth;
            metadata.PhotometricInterpretation = photometric;
            metadata.Compression = compression;
            metadata.Predictor = predictor;
            return Save(source, new TiffEncoder());
        });
    }

    private static void VerifyEachDepthCompressionAndPredictor(Image<Rgb24> source, Func<TiffBitsPerPixel?, TiffCompression, TiffPredictor?, byte[]> save)
    {
        // Many combinations give the same file.
        var verified = new HashSet<string>();
        foreach (TiffBitsPerPixel? depth in BitDepths)
        {
            foreach (TiffCompression compression in Compressions)
            {
                foreach (TiffPredictor? predictor in new TiffPredictor?[] { null, TiffPredictor.None, TiffPredictor.Horizontal, TiffPredictor.FloatingPoint })
                {
                    byte[] tiff = save(depth, compression, predictor);
                    if (verified.Add(Convert.ToBase64String(tiff)))
                    {
                        VerifyPixels(source, tiff);
                    }
                }
            }
        }
    }

    private static void VerifySave(byte[] tiff)
    {
        using var source = Image.Load<Rgb24>(tiff);
        VerifyPixels(source, Save(source, new TiffEncoder()));
    }

    private static void VerifyPixels(Image<Rgb24> source, byte[] tiff)
    {
        using var actual = Image.Load<Rgb24>(tiff);
        ImageComparer.Exact.VerifySimilarity(source, actual);

        using var reference = Image.Load<Rgb24>(tiff, MagickReferenceDecoder.Instance);
        ImageComparer.Exact.VerifySimilarity(source, reference);
    }

    private static byte[] Save(Image<Rgb24> image, TiffEncoder encoder)
    {
        using var stream = new MemoryStream();
        image.Save(stream, encoder);
        return stream.ToArray();
    }

    // Each depth and photometric interpretation can hold black and white without loss.
    private static Image<Rgb24> CreateBlackAndWhiteImage()
    {
        var random = new Random(507);
        var image = new Image<Rgb24>(19, 5);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                foreach (ref Rgb24 pixel in accessor.GetRowSpan(y))
                {
                    pixel = random.Next(2) == 0 ? new Rgb24(0, 0, 0) : new Rgb24(255, 255, 255);
                }
            }
        });

        return image;
    }
}
