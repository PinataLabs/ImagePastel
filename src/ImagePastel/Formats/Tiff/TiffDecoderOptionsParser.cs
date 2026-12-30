// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Compression;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Formats.Tiff.PhotometricInterpretation;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// The decoder options parser.
/// </summary>
internal static class TiffDecoderOptionsParser
{
    private const TiffPlanarConfiguration DefaultPlanarConfiguration = TiffPlanarConfiguration.Chunky;

    /// <summary>
    /// The InkSet value for CMYK inks, the default (TIFF 6.0, section 16).
    /// </summary>
    private const ushort InkSetCmyk = 1;

    /// <summary>
    /// The entries that decide the pixels of every image. Some other entries do so only for one compression or
    /// PhotometricInterpretation.
    /// </summary>
    private static readonly ExifTag[] PixelTags =
    {
        ExifTag.ImageWidth,
        ExifTag.ImageLength,
        ExifTag.BitsPerSample,
        ExifTag.Compression,
        ExifTag.PhotometricInterpretation,
        ExifTag.FillOrder,
        ExifTag.StripOffsets,
        ExifTag.SamplesPerPixel,
        ExifTag.RowsPerStrip,
        ExifTag.StripByteCounts,
        ExifTag.PlanarConfiguration,
        ExifTag.Predictor,
        ExifTag.TileOffsets,
        ExifTag.TileByteCounts,
        ExifTag.ExtraSamples,
        ExifTag.StripRowCounts,
    };

    /// <summary>
    /// Checks that the entries describing the pixel layout can be read and agree with each other. Run before
    /// <see cref="TiffFrameMetadata.Parse(ExifProfile)"/>, which removes BitsPerSample from the profile. A single
    /// BitsPerSample value for several samples is copied to each sample.
    /// </summary>
    /// <param name="exifProfile">The exif profile of the frame.</param>
    public static void VerifyLayout(ExifProfile exifProfile)
    {
        VerifyPixelTags(exifProfile);

        ushort[] bitsPerSample = exifProfile.GetValue(ExifTag.BitsPerSample)?.Value;
        ushort? samplesPerPixel = exifProfile.GetValue(ExifTag.SamplesPerPixel)?.Value;
        if (samplesPerPixel == 0)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF SamplesPerPixel value must be greater than zero.");
        }

        int samples = samplesPerPixel ?? bitsPerSample?.Length ?? 1;
        if (bitsPerSample is not null && bitsPerSample.Length != samples)
        {
            if (bitsPerSample.Length != 1)
            {
                TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF BitsPerSample entry has {bitsPerSample.Length} values for {samples} samples per pixel.");
            }

            exifProfile.SetValue(ExifTag.BitsPerSample, Enumerable.Repeat(bitsPerSample[0], samples).ToArray());
        }

        // TIFF 6.0 defines extra samples 0, 1 and 2. Each one follows the color samples.
        ushort[] extraSamples = exifProfile.GetValue(ExifTag.ExtraSamples)?.Value;
        if (extraSamples is not null)
        {
            foreach (ushort extraSample in extraSamples)
            {
                if (extraSample > (ushort)TiffExtraSampleType.UnassociatedAlphaData)
                {
                    TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF ExtraSamples value {extraSample} is not valid.");
                }
            }
        }

        var photometric = (TiffPhotometricInterpretation?)exifProfile.GetValue(ExifTag.PhotometricInterpretation)?.Value;
        if (GetColorSamples(photometric, exifProfile) is int color)
        {
            // ExtraSamples values beyond the samples after the color samples describe nothing and are ignored.
            // RGB with a fourth sample and no ExtraSamples entry is read as RGBA, as it always was.
            bool fits = extraSamples is not null
                ? samples >= color && extraSamples.Length >= samples - color
                : samples == color || (photometric == TiffPhotometricInterpretation.Rgb && samples == 4);
            if (!fits)
            {
                TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF image has {samples} samples per pixel, which does not fit its PhotometricInterpretation and ExtraSamples.");
            }
        }
    }

    /// <summary>
    /// Checks that each entry which decides the pixels can be read. The decoder would take one that cannot for a
    /// missing entry, and use the TIFF default without an error.
    /// </summary>
    private static void VerifyPixelTags(ExifProfile exifProfile)
    {
        VerifyReadable(exifProfile, PixelTags);

        switch ((TiffCompression?)exifProfile.GetValue(ExifTag.Compression)?.Value)
        {
            case TiffCompression.CcittGroup3Fax:
                VerifyReadable(exifProfile, ExifTag.T4Options);
                break;
            case TiffCompression.CcittGroup4Fax:
                VerifyReadable(exifProfile, ExifTag.T6Options);
                break;
            case TiffCompression.Jpeg:
                VerifyReadable(exifProfile, ExifTag.JPEGTables);
                break;
        }

        switch ((TiffPhotometricInterpretation?)exifProfile.GetValue(ExifTag.PhotometricInterpretation)?.Value)
        {
            case TiffPhotometricInterpretation.PaletteColor:
                VerifyReadable(exifProfile, ExifTag.ColorMap);
                break;
            case TiffPhotometricInterpretation.Separated:
                VerifyReadable(exifProfile, ExifTag.InkSet, ExifTag.NumberOfInks);
                break;
            case TiffPhotometricInterpretation.YCbCr:
                VerifyReadable(exifProfile, ExifTag.YCbCrSubsampling);
                VerifyReadableOrPastEndOfFile(exifProfile, ExifTag.YCbCrCoefficients);
                VerifyReadableOrPastEndOfFile(exifProfile, ExifTag.ReferenceBlackWhite);
                break;
        }

        // 32-bit samples are float or unsigned by their SampleFormat, so the default cannot stand for a lost one.
        if (exifProfile.GetValue(ExifTag.BitsPerSample)?.Value.Contains((ushort)32) == true)
        {
            VerifyReadable(exifProfile, ExifTag.SampleFormat);
        }
        else
        {
            VerifyReadableOrPastEndOfFile(exifProfile, ExifTag.SampleFormat);
        }
    }

    private static void VerifyReadable(ExifProfile exifProfile, params ExifTag[] tags)
    {
        foreach (ExifTag tag in tags)
        {
            if (IsLost(exifProfile, tag))
            {
                TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF {tag} entry cannot be read.");
            }
        }
    }

    /// <summary>
    /// Checks an entry that nearly always holds its default. A file cut short in front of the value still loads
    /// with that default.
    /// </summary>
    private static void VerifyReadableOrPastEndOfFile(ExifProfile exifProfile, ExifTag tag)
    {
        if (!exifProfile.TagsPastEndOfFile.Contains(tag))
        {
            VerifyReadable(exifProfile, tag);
        }
    }

    /// <summary>
    /// Checks that no sample has more bits than the decoder handles. Run before
    /// <see cref="TiffFrameMetadata.Parse(TiffFrameMetadata, ExifProfile)"/>, because <see cref="TiffBitsPerSample"/>
    /// limits a larger number to 32.
    /// </summary>
    /// <param name="exifProfile">The exif profile of the frame.</param>
    public static void VerifySampleSize(ExifProfile exifProfile)
    {
        if (exifProfile.GetValue(ExifTag.BitsPerSample)?.Value.Any(bits => bits > 32) == true)
        {
            TiffThrowHelper.ThrowNotSupported("Bits per sample is not supported.");
        }
    }

    /// <summary>
    /// Gets a value indicating whether the directory has the entry, but its value could not be read.
    /// </summary>
    /// <remarks>
    /// The invalid tags of the profile are no use here, because they include those of the Exif and GPS sub-directories.
    /// </remarks>
    private static bool IsLost(ExifProfile exifProfile, ExifTag tag)
        => exifProfile.UnresolvedTags.Contains(tag) && exifProfile.GetValueInternal(tag) is null;

    /// <summary>
    /// Gets the number of color samples that the PhotometricInterpretation defines, or null where it is unknown.
    /// </summary>
    private static int? GetColorSamples(TiffPhotometricInterpretation? photometric, ExifProfile exifProfile)
    {
        switch (photometric)
        {
            case TiffPhotometricInterpretation.WhiteIsZero:
            case TiffPhotometricInterpretation.BlackIsZero:
            case TiffPhotometricInterpretation.PaletteColor:
            case TiffPhotometricInterpretation.TransparencyMask:
                return 1;
            case TiffPhotometricInterpretation.Rgb:
            case TiffPhotometricInterpretation.YCbCr:
            case TiffPhotometricInterpretation.CieLab:
            case TiffPhotometricInterpretation.IccLab:
            case TiffPhotometricInterpretation.ItuLab:
                return 3;
            case TiffPhotometricInterpretation.Separated:
                return exifProfile.GetValue(ExifTag.NumberOfInks)?.Value ?? 4;
            default:
                return null;
        }
    }

    /// <summary>
    /// Determines the TIFF compression and color types, and reads any associated parameters.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="exifProfile">The exif profile of the frame to decode.</param>
    /// <param name="frameMetadata">The IFD entries container to read the image format information for current frame.</param>
    public static void VerifyAndParse(this TiffDecoderCore options, ExifProfile exifProfile, TiffFrameMetadata frameMetadata)
    {
        if (exifProfile.GetValueInternal(ExifTag.TileOffsets) is not null || exifProfile.GetValueInternal(ExifTag.TileByteCounts) is not null)
        {
            TiffThrowHelper.ThrowNotSupported("Tiled images are not supported.");
        }

        options.ExtraSamplesType = null;
        IExifValue extraSamplesExifValue = exifProfile.GetValueInternal(ExifTag.ExtraSamples);
        if (extraSamplesExifValue is not null)
        {
            short[] extraSamples = (short[])extraSamplesExifValue.GetValue();
            if (extraSamples.Length != 1)
            {
                TiffThrowHelper.ThrowNotSupported("ExtraSamples is only supported with one extra sample for alpha data.");
            }

            var extraSamplesType = (TiffExtraSampleType)extraSamples[0];
            options.ExtraSamplesType = extraSamplesType;
            if (extraSamplesType is not (TiffExtraSampleType.UnassociatedAlphaData or TiffExtraSampleType.AssociatedAlphaData))
            {
                TiffThrowHelper.ThrowNotSupported("Decoding Tiff images with ExtraSamples is not supported with UnspecifiedData.");
            }
        }

        TiffFillOrder fillOrder = (TiffFillOrder?)exifProfile.GetValue(ExifTag.FillOrder)?.Value ?? TiffFillOrder.MostSignificantBitFirst;
        if (fillOrder is not (TiffFillOrder.MostSignificantBitFirst or TiffFillOrder.LeastSignificantBitFirst))
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF FillOrder {(int)fillOrder} is not a valid value.");
        }

        if (fillOrder == TiffFillOrder.LeastSignificantBitFirst && frameMetadata.BitsPerPixel != TiffBitsPerPixel.Bit1)
        {
            TiffThrowHelper.ThrowNotSupported("The lower-order bits of the byte FillOrder is only supported in combination with 1bit per pixel bicolor tiff's.");
        }

        TiffSampleFormat[] sampleFormats = exifProfile.GetValue(ExifTag.SampleFormat)?.Value?.Select(a => (TiffSampleFormat)a).ToArray();
        TiffSampleFormat? sampleFormat = null;
        if (sampleFormats != null)
        {
            sampleFormat = sampleFormats[0];
            foreach (TiffSampleFormat format in sampleFormats)
            {
                // TIFF 6.0 defines SampleFormat 1 to 4.
                if ((ushort)format is 0 or > 4)
                {
                    TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF SampleFormat {(int)format} is not a valid value.");
                }

                if (format is not TiffSampleFormat.UnsignedInteger and not TiffSampleFormat.Float)
                {
                    TiffThrowHelper.ThrowNotSupported("ImageSharp only supports the UnsignedInteger and Float SampleFormat.");
                }
            }
        }

        ushort[] ycbcrSubSampling = exifProfile.GetValue(ExifTag.YCbCrSubsampling)?.Value;
        if (ycbcrSubSampling != null && ycbcrSubSampling.Length != 2)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("Invalid YCbCrSubsampling, expected 2 values.");
        }

        if (ycbcrSubSampling != null && !(IsYCbCrSubsampling(ycbcrSubSampling[0]) && IsYCbCrSubsampling(ycbcrSubSampling[1])))
        {
            TiffThrowHelper.ThrowInvalidImageContentException("Invalid YCbCrSubsampling, each value must be 1, 2 or 4.");
        }

        if (ycbcrSubSampling != null && ycbcrSubSampling[1] > ycbcrSubSampling[0])
        {
            TiffThrowHelper.ThrowInvalidImageContentException("ChromaSubsampleVert shall always be less than or equal to ChromaSubsampleHoriz.");
        }

        if (exifProfile.GetValue(ExifTag.StripRowCounts)?.Value != null)
        {
            TiffThrowHelper.ThrowNotSupported("Variable-sized strips are not supported.");
        }

        VerifyRequiredFieldsArePresent(exifProfile, frameMetadata);

        options.PlanarConfiguration = (TiffPlanarConfiguration?)exifProfile.GetValue(ExifTag.PlanarConfiguration)?.Value ?? DefaultPlanarConfiguration;
        if (options.PlanarConfiguration is not (TiffPlanarConfiguration.Chunky or TiffPlanarConfiguration.Planar))
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF PlanarConfiguration {(int)options.PlanarConfiguration} is not a valid value.");
        }

        options.Predictor = frameMetadata.Predictor ?? TiffPredictor.None;
        options.PhotometricInterpretation = frameMetadata.PhotometricInterpretation ?? TiffPhotometricInterpretation.Rgb;
        options.HasPhotometricInterpretation = frameMetadata.PhotometricInterpretation is not null;
        options.SampleFormat = sampleFormat ?? TiffSampleFormat.UnsignedInteger;
        options.BitsPerPixel = frameMetadata.BitsPerPixel != null ? (int)frameMetadata.BitsPerPixel.Value : (int)TiffBitsPerPixel.Bit24;
        options.BitsPerSample = frameMetadata.BitsPerSample ?? new TiffBitsPerSample(0, 0, 0);

        // TIFF 6.0: with one sample per pixel the PlanarConfiguration is irrelevant, and both layouts are the same.
        if (options.BitsPerSample.Channels == 1)
        {
            options.PlanarConfiguration = TiffPlanarConfiguration.Chunky;
        }

        options.ReferenceBlackAndWhite = exifProfile.GetValue(ExifTag.ReferenceBlackWhite)?.Value;
        options.YcbcrCoefficients = exifProfile.GetValue(ExifTag.YCbCrCoefficients)?.Value;
        options.YcbcrSubSampling = exifProfile.GetValue(ExifTag.YCbCrSubsampling)?.Value;
        options.ColorMap = null;
        options.FillOrder = fillOrder;
        options.JpegTables = exifProfile.GetValue(ExifTag.JPEGTables)?.Value;

        VerifySampleFormat(sampleFormats, options.BitsPerSample);
        options.ParseColorType(exifProfile);
        options.ParseCompression(frameMetadata.Compression, exifProfile);

        // TIFF 6.0 defines the Predictor only for LZW, and the Deflate specification adds it for Deflate.
        // Other compressions ignore it.
        if (options.CompressionType is not (TiffDecoderCompressionType.Lzw or TiffDecoderCompressionType.Deflate))
        {
            options.Predictor = TiffPredictor.None;
        }

        if (options.Predictor is not (TiffPredictor.None or TiffPredictor.Horizontal or TiffPredictor.FloatingPoint))
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF Predictor {(int)options.Predictor} is not a valid value.");
        }

        if (options.Predictor == TiffPredictor.FloatingPoint)
        {
            // TIFF Technical Note 3 defines this predictor for floating point data only.
            if (options.SampleFormat != TiffSampleFormat.Float)
            {
                TiffThrowHelper.ThrowInvalidImageContentException("The TIFF FloatingPoint predictor needs floating point samples.");
            }

            TiffThrowHelper.ThrowNotSupported("TIFF images with FloatingPoint horizontal predictor are not supported.");
        }
    }

    /// <summary>
    /// Checks that there is a color decoder for floating point samples. Those for integers would give wrong pixels.
    /// </summary>
    private static void VerifySampleFormat(TiffSampleFormat[] sampleFormats, TiffBitsPerSample bitsPerSample)
    {
        // Floating point samples have at least 16 bits. A file with fewer holds integers, whatever its SampleFormat is.
        TiffSampleFormat[] formats = sampleFormats?.Take(bitsPerSample.Channels).ToArray();
        if (bitsPerSample.Channel0 < 16 || formats?.Contains(TiffSampleFormat.Float) != true)
        {
            return;
        }

        if (bitsPerSample.Channel0 != 32)
        {
            TiffThrowHelper.ThrowNotSupported($"Floating point samples with {bitsPerSample.Channel0} bits are not supported.");
        }

        if (formats.Distinct().Count() > 1)
        {
            TiffThrowHelper.ThrowNotSupported("Integer and floating point samples in one image are not supported.");
        }
    }

    private static bool IsYCbCrSubsampling(ushort value) => value is 1 or 2 or 4;

    private static FaxCompressionOptions GetFaxOptions(ExifProfile exifProfile, ExifTag<uint> tag, FaxCompressionOptions defined)
    {
        var options = (FaxCompressionOptions)(exifProfile.GetValue(tag)?.Value ?? 0);
        if ((options & ~defined) != 0)
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF {tag} value {(uint)options} sets bits that are not defined.");
        }

        return options;
    }

    private static void VerifyRequiredFieldsArePresent(ExifProfile exifProfile, TiffFrameMetadata frameMetadata)
    {
        if (exifProfile.GetValueInternal(ExifTag.StripOffsets)?.GetValue() is not Array)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("StripOffsets are missing and are required for decoding the TIFF image!");
        }

        if (exifProfile.GetValueInternal(ExifTag.StripByteCounts)?.GetValue() is not Array)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("StripByteCounts are missing and are required for decoding the TIFF image!");
        }

        // A missing entry defaults to 1 bit per sample, so no BitsPerSample means an invalid entry.
        if (frameMetadata.BitsPerPixel == null)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF BitsPerSample entry is invalid.");
        }
    }

    private static void ParseColorType(this TiffDecoderCore options, ExifProfile exifProfile)
    {
        switch (options.PhotometricInterpretation)
        {
            case TiffPhotometricInterpretation.WhiteIsZero:
            {
                if (options.BitsPerSample.Channels != 1)
                {
                    TiffThrowHelper.ThrowNotSupported("The number of samples in the TIFF BitsPerSample entry is not supported.");
                }

                ushort bitsPerChannel = options.BitsPerSample.Channel0;
                if (bitsPerChannel > 32)
                {
                    TiffThrowHelper.ThrowNotSupported("Bits per sample is not supported.");
                }

                switch (bitsPerChannel)
                {
                    case 32:
                    {
                        if (options.SampleFormat == TiffSampleFormat.Float)
                        {
                            options.ColorType = TiffColorType.WhiteIsZero32Float;
                            return;
                        }

                        options.ColorType = TiffColorType.WhiteIsZero32;
                        break;
                    }

                    case 24:
                    {
                        options.ColorType = TiffColorType.WhiteIsZero24;
                        break;
                    }

                    case 16:
                    {
                        options.ColorType = TiffColorType.WhiteIsZero16;
                        break;
                    }

                    case 8:
                    {
                        options.ColorType = TiffColorType.WhiteIsZero8;
                        break;
                    }

                    case 4:
                    {
                        options.ColorType = TiffColorType.WhiteIsZero4;
                        break;
                    }

                    case 1:
                    {
                        options.ColorType = TiffColorType.WhiteIsZero1;
                        break;
                    }

                    default:
                    {
                        options.ColorType = TiffColorType.WhiteIsZero;
                        break;
                    }
                }

                break;
            }

            case TiffPhotometricInterpretation.BlackIsZero:
            {
                if (options.BitsPerSample.Channels != 1)
                {
                    TiffThrowHelper.ThrowNotSupported("The number of samples in the TIFF BitsPerSample entry is not supported.");
                }

                ushort bitsPerChannel = options.BitsPerSample.Channel0;
                if (bitsPerChannel > 32)
                {
                    TiffThrowHelper.ThrowNotSupported("Bits per sample is not supported.");
                }

                switch (bitsPerChannel)
                {
                    case 32:
                    {
                        if (options.SampleFormat == TiffSampleFormat.Float)
                        {
                            options.ColorType = TiffColorType.BlackIsZero32Float;
                            return;
                        }

                        options.ColorType = TiffColorType.BlackIsZero32;
                        break;
                    }

                    case 24:
                    {
                        options.ColorType = TiffColorType.BlackIsZero24;
                        break;
                    }

                    case 16:
                    {
                        options.ColorType = TiffColorType.BlackIsZero16;
                        break;
                    }

                    case 8:
                    {
                        options.ColorType = TiffColorType.BlackIsZero8;
                        break;
                    }

                    case 4:
                    {
                        options.ColorType = TiffColorType.BlackIsZero4;
                        break;
                    }

                    case 1:
                    {
                        options.ColorType = TiffColorType.BlackIsZero1;
                        break;
                    }

                    default:
                    {
                        options.ColorType = TiffColorType.BlackIsZero;
                        break;
                    }
                }

                break;
            }

            case TiffPhotometricInterpretation.Rgb:
            {
                TiffBitsPerSample bitsPerSample = options.BitsPerSample;
                if (bitsPerSample.Channels is not (3 or 4))
                {
                    TiffThrowHelper.ThrowNotSupported("The number of samples in the TIFF BitsPerSample entry is not supported.");
                }

                if ((bitsPerSample.Channels == 3 && !(bitsPerSample.Channel0 == bitsPerSample.Channel1 && bitsPerSample.Channel1 == bitsPerSample.Channel2)) ||
                    (bitsPerSample.Channels == 4 && !(bitsPerSample.Channel0 == bitsPerSample.Channel1 && bitsPerSample.Channel1 == bitsPerSample.Channel2 && bitsPerSample.Channel2 == bitsPerSample.Channel3)))
                {
                    TiffThrowHelper.ThrowNotSupported("Only BitsPerSample with equal bits per channel are supported.");
                }

                if (options.PlanarConfiguration == TiffPlanarConfiguration.Chunky)
                {
                    ushort bitsPerChannel = options.BitsPerSample.Channel0;
                    switch (bitsPerChannel)
                    {
                        case 32:
                            if (options.SampleFormat == TiffSampleFormat.Float)
                            {
                                options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.RgbFloat323232 : TiffColorType.RgbaFloat32323232;
                                return;
                            }

                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb323232 : TiffColorType.Rgba32323232;
                            break;

                        case 24:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb242424 : TiffColorType.Rgba24242424;
                            break;

                        case 16:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb161616 : TiffColorType.Rgba16161616;
                            break;

                        case 14:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb141414 : TiffColorType.Rgba14141414;
                            break;

                        case 12:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb121212 : TiffColorType.Rgba12121212;
                            break;

                        case 10:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb101010 : TiffColorType.Rgba10101010;
                            break;

                        case 8:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb888 : TiffColorType.Rgba8888;
                            break;
                        case 6:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb666 : TiffColorType.Rgba6666;
                            break;
                        case 5:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb555 : TiffColorType.Rgba5555;
                            break;
                        case 4:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb444 : TiffColorType.Rgba4444;
                            break;
                        case 3:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb333 : TiffColorType.Rgba3333;
                            break;
                        case 2:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb222 : TiffColorType.Rgba2222;
                            break;
                        default:
                            TiffThrowHelper.ThrowNotSupported("Bits per sample is not supported.");
                            break;
                    }
                }
                else
                {
                    ushort bitsPerChannel = options.BitsPerSample.Channel0;
                    switch (bitsPerChannel)
                    {
                        case 32:
                            if (options.SampleFormat == TiffSampleFormat.Float)
                            {
                                options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.RgbFloat323232Planar : TiffColorType.RgbaFloat32323232Planar;
                                return;
                            }

                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb323232Planar : TiffColorType.Rgba32323232Planar;
                            break;
                        case 24:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb242424Planar : TiffColorType.Rgba24242424Planar;
                            break;
                        case 16:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb161616Planar : TiffColorType.Rgba16161616Planar;
                            break;
                        default:
                            options.ColorType = options.BitsPerSample.Channels is 3 ? TiffColorType.Rgb888Planar : TiffColorType.Rgba8888Planar;
                            break;
                    }
                }

                break;
            }

            case TiffPhotometricInterpretation.PaletteColor:
            {
                options.ColorMap = exifProfile.GetValue(ExifTag.ColorMap)?.Value;
                if (options.ColorMap != null)
                {
                    if (options.BitsPerSample.Channels != 1)
                    {
                        TiffThrowHelper.ThrowNotSupported("The number of samples in the TIFF BitsPerSample entry is not supported.");
                    }

                    if (options.BitsPerSample.Channel0 > 16)
                    {
                        TiffThrowHelper.ThrowNotSupported("Bits per sample is not supported.");
                    }

                    // TIFF 6.0 requires a red, a green and a blue table of 2^BitsPerSample entries each.
                    int colorCount = 1 << options.BitsPerSample.Channel0;
                    if (options.ColorMap.Length < colorCount * 3)
                    {
                        TiffThrowHelper.ThrowInvalidImageContentException($"Invalid ColorMap, expected {colorCount * 3} values but found {options.ColorMap.Length}.");
                    }

                    options.ColorType = TiffColorType.PaletteColor;
                }
                else
                {
                    TiffThrowHelper.ThrowInvalidImageContentException("The TIFF ColorMap entry is missing for a palette color image.");
                }

                break;
            }

            case TiffPhotometricInterpretation.YCbCr:
            {
                options.ColorMap = exifProfile.GetValue(ExifTag.ColorMap)?.Value;
                if (options.BitsPerSample.Channels != 3)
                {
                    TiffThrowHelper.ThrowNotSupported("The number of samples in the TIFF BitsPerSample entry is not supported.");
                }

                TiffBitsPerSample bits = options.BitsPerSample;
                if (bits.Channel0 != 8 || bits.Channel1 != 8 || bits.Channel2 != 8)
                {
                    TiffThrowHelper.ThrowNotSupported("Only 8 bits per channel is supported for YCbCr images.");
                }

                options.ColorType = options.PlanarConfiguration == TiffPlanarConfiguration.Chunky ? TiffColorType.YCbCr : TiffColorType.YCbCrPlanar;

                break;
            }

            case TiffPhotometricInterpretation.Separated:
            {
                options.ParseSeparatedColorType(exifProfile);
                break;
            }

            default:
            {
                TiffThrowHelper.ThrowNotSupported($"The specified TIFF photometric interpretation is not supported: {options.PhotometricInterpretation}");
            }

            break;
        }
    }

    private static void ParseSeparatedColorType(this TiffDecoderCore options, ExifProfile exifProfile)
    {
        // Other ink sets name their inks with InkNames, and have no fixed conversion to RGB.
        ushort inkSet = exifProfile.GetValue(ExifTag.InkSet)?.Value ?? InkSetCmyk;
        if (inkSet != InkSetCmyk)
        {
            TiffThrowHelper.ThrowNotSupported("Only the CMYK InkSet is supported for Separated TIFF images.");
        }

        TiffBitsPerSample bitsPerSample = options.BitsPerSample;
        ushort numberOfInks = exifProfile.GetValue(ExifTag.NumberOfInks)?.Value ?? 4;
        if (bitsPerSample.Channels != 4 || numberOfInks != 4)
        {
            TiffThrowHelper.ThrowNotSupported("Separated TIFF images are only supported with four inks and no extra samples.");
        }

        if (!(bitsPerSample.Channel0 == bitsPerSample.Channel1 && bitsPerSample.Channel1 == bitsPerSample.Channel2 && bitsPerSample.Channel2 == bitsPerSample.Channel3))
        {
            TiffThrowHelper.ThrowNotSupported("Only BitsPerSample with equal bits per channel are supported.");
        }

        if (options.SampleFormat == TiffSampleFormat.Float)
        {
            TiffThrowHelper.ThrowNotSupported("Separated TIFF images with float samples are not supported.");
        }

        bool planar = options.PlanarConfiguration == TiffPlanarConfiguration.Planar;
        switch (bitsPerSample.Channel0)
        {
            case 8:
                options.ColorType = planar ? TiffColorType.Cmyk8888Planar : TiffColorType.Cmyk8888;
                break;
            case 16:
                options.ColorType = planar ? TiffColorType.Cmyk16161616Planar : TiffColorType.Cmyk16161616;
                break;
            default:
                TiffThrowHelper.ThrowNotSupported("Only 8 and 16 bits per sample are supported for Separated TIFF images.");
                break;
        }
    }

    private static void ParseCompression(this TiffDecoderCore options, TiffCompression? compression, ExifProfile exifProfile)
    {
        // Default 1 (No compression) https://www.awaresystems.be/imaging/tiff/tifftags/compression.html
        switch (compression ?? TiffCompression.None)
        {
            case TiffCompression.Invalid:
            {
                TiffThrowHelper.ThrowInvalidImageContentException("The TIFF Compression value 0 is not valid.");
                break;
            }

            case TiffCompression.None:
            {
                options.CompressionType = TiffDecoderCompressionType.None;
                break;
            }

            case TiffCompression.PackBits:
            {
                options.CompressionType = TiffDecoderCompressionType.PackBits;
                break;
            }

            case TiffCompression.Deflate:
            case TiffCompression.OldDeflate:
            {
                options.CompressionType = TiffDecoderCompressionType.Deflate;
                break;
            }

            case TiffCompression.Lzw:
            {
                options.CompressionType = TiffDecoderCompressionType.Lzw;
                break;
            }

            case TiffCompression.CcittGroup3Fax:
            {
                options.CompressionType = TiffDecoderCompressionType.T4;

                // TIFF 6.0 defines T4Options bits 0 to 2: 2D coding, uncompressed mode and fill bits.
                options.FaxCompressionOptions = GetFaxOptions(exifProfile, ExifTag.T4Options, FaxCompressionOptions.TwoDimensionalCoding | FaxCompressionOptions.UncompressedMode | FaxCompressionOptions.EolPadding);

                break;
            }

            case TiffCompression.CcittGroup4Fax:
            {
                options.CompressionType = TiffDecoderCompressionType.T6;

                // TIFF 6.0 defines T6Options bit 1 only: uncompressed mode, the same bit as in T4Options.
                options.FaxCompressionOptions = GetFaxOptions(exifProfile, ExifTag.T6Options, FaxCompressionOptions.UncompressedMode);

                break;
            }

            case TiffCompression.Ccitt1D:
            {
                options.CompressionType = TiffDecoderCompressionType.HuffmanRle;
                break;
            }

            case TiffCompression.Jpeg:
            {
                if (options.PhotometricInterpretation is TiffPhotometricInterpretation.Separated)
                {
                    TiffThrowHelper.ThrowNotSupported("JPEG compressed Separated TIFF images are not supported.");
                }

                options.CompressionType = TiffDecoderCompressionType.Jpeg;

                if (options.ColorType == TiffColorType.YCbCrPlanar)
                {
                    // The JPEG decoder sees one plane at a time, so it does not upsample the chroma.
                    if (options.YcbcrSubSampling is { } subsampling && (subsampling[0] != 1 || subsampling[1] != 1))
                    {
                        TiffThrowHelper.ThrowNotSupported("JPEG compressed planar TIFF images with subsampled chroma are not supported.");
                    }
                }
                else
                {
                    // The jpeg decoder upsamples the chroma components itself, so the YCbCr data it returns is never subsampled.
                    options.YcbcrSubSampling = null;
                }

                break;
            }

            default:
            {
                TiffThrowHelper.ThrowNotSupported($"The specified TIFF compression format '{compression}' is not supported");
                break;
            }
        }
    }
}
