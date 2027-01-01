// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using PinataLabs.ImagePastel.Common.Helpers;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;

namespace PinataLabs.ImagePastel.Formats.Tiff;

internal class TiffEncoderEntriesCollector
{
    private const string SoftwareValue = "ImageSharp";

    private readonly Dictionary<ExifTag, IExifValue> entries = new();

    /// <summary>
    /// Gets a copy of the entries, one for each tag.
    /// </summary>
    /// <returns>The entries.</returns>
    public List<IExifValue> GetEntries() => new(this.entries.Values);

    public void ProcessMetadata(ImageFrame frame, ImageMetadata imageMetadata)
        => new MetadataProcessor(this).Process(frame, imageMetadata);

    public void ProcessFrameInfo(ImageFrame frame, ImageMetadata imageMetadata)
        => new FrameInfoProcessor(this).Process(frame, imageMetadata);

    public void ProcessImageFormat(TiffEncoderCore encoder)
        => new ImageFormatProcessor(this).Process(encoder);

    public void AddOrReplace(IExifValue entry) => this.entries[entry.Tag] = entry;

    private bool Contains(ExifTag tag) => this.entries.ContainsKey(tag);

    private abstract class BaseProcessor
    {
        public BaseProcessor(TiffEncoderEntriesCollector collector) => this.Collector = collector;

        protected TiffEncoderEntriesCollector Collector { get; }
    }

    private class MetadataProcessor : BaseProcessor
    {
        public MetadataProcessor(TiffEncoderEntriesCollector collector)
            : base(collector)
        {
        }

        public void Process(ImageFrame frame, ImageMetadata imageMetadata)
        {
            ImageFrameMetadata frameMetadata = frame.Metadata;

            // The frame's own profiles take precedence over those of the image.
            // This keeps edits to a decoded frame's profiles even after a clone, which copies the frame and image profiles separately.
            // The image's Exif is copied, because reading its values changes what ToByteArray returns, and saving must not change the caller's metadata.
            ExifProfile exifProfile = frameMetadata.ExifProfile ?? imageMetadata?.ExifProfile?.DeepClone() ?? new ExifProfile();
            XmpProfile xmpProfile = frameMetadata.XmpProfile ?? imageMetadata?.XmpProfile;
            IccProfile iccProfile = frameMetadata.IccProfile ?? imageMetadata?.IccProfile;
            IptcProfile iptcProfile = frameMetadata.IptcProfile ?? imageMetadata?.IptcProfile;

            this.ProcessProfiles(exifProfile, xmpProfile, iccProfile, iptcProfile);
            this.ProcessMetadata(exifProfile);

            if (!this.Collector.Contains(ExifTag.Software))
            {
                this.Collector.AddOrReplace(new ExifString(ExifTagValue.Software)
                {
                    Value = SoftwareValue
                });
            }
        }

        private static bool IsPureMetadata(ExifTag tag)
        {
            switch ((ExifTagValue)(ushort)tag)
            {
                case ExifTagValue.DocumentName:
                case ExifTagValue.ImageDescription:
                case ExifTagValue.Make:
                case ExifTagValue.Model:
                case ExifTagValue.Software:
                case ExifTagValue.DateTime:
                case ExifTagValue.Artist:
                case ExifTagValue.HostComputer:
                case ExifTagValue.TargetPrinter:
                case ExifTagValue.Rating:
                case ExifTagValue.RatingPercent:
                case ExifTagValue.ImageID:
                case ExifTagValue.Copyright:
                case ExifTagValue.MDLabName:
                case ExifTagValue.MDSampleInfo:
                case ExifTagValue.MDPrepDate:
                case ExifTagValue.MDPrepTime:
                case ExifTagValue.MDFileUnits:
                case ExifTagValue.SEMInfo:
                case ExifTagValue.XPTitle:
                case ExifTagValue.XPComment:
                case ExifTagValue.XPAuthor:
                case ExifTagValue.XPKeywords:
                case ExifTagValue.XPSubject:
                    return true;
                default:
                    return false;
            }
        }

        private void ProcessMetadata(ExifProfile exifProfile)
        {
            foreach (IExifValue entry in ExifWriter.GetWritableValues(exifProfile.Values))
            {
                if (!TiffExifTags.CanCopy(entry))
                {
                    continue;
                }

                ExifParts entryPart = ExifTags.GetPart(entry.Tag);

                // A tag that belongs to no known part is written only with all parts.
                if (!exifProfile.Parts.HasFlag(entryPart == ExifParts.None ? ExifParts.All : entryPart))
                {
                    continue;
                }

                switch (entryPart)
                {
                    case ExifParts.ExifTags:
                    case ExifParts.GpsTags:
                        break;

                    case ExifParts.IfdTags:
                        if (!IsPureMetadata(entry.Tag))
                        {
                            continue;
                        }

                        break;
                }

                if (!this.Collector.Contains(entry.Tag))
                {
                    this.Collector.AddOrReplace(entry.DeepClone());
                }
            }
        }

        private void ProcessProfiles(ExifProfile exifProfile, XmpProfile xmpProfile, IccProfile iccProfile, IptcProfile iptcProfile)
        {
            if (exifProfile != null && exifProfile.Parts != ExifParts.None)
            {
                foreach (IExifValue entry in ExifWriter.GetWritableValues(exifProfile.Values))
                {
                    if (!TiffExifTags.CanCopy(entry))
                    {
                        continue;
                    }

                    if (!this.Collector.Contains(entry.Tag))
                    {
                        ExifParts entryPart = ExifTags.GetPart(entry.Tag);
                        if (entryPart != ExifParts.None && exifProfile.Parts.HasFlag(entryPart))
                        {
                            this.Collector.AddOrReplace(entry.DeepClone());
                        }
                    }
                }
            }

            byte[] iptcData = iptcProfile?.ToByteArray();
            if (iptcData?.Length > 0)
            {
                var iptc = new ExifByteArray(ExifTagValue.IPTC, ExifDataType.Byte)
                {
                    Value = iptcData
                };

                this.Collector.AddOrReplace(iptc);
            }

            byte[] iccData = iccProfile?.ToByteArray();
            if (iccData?.Length > 0)
            {
                var icc = new ExifByteArray(ExifTagValue.IccProfile, ExifDataType.Undefined)
                {
                    Value = iccData
                };

                this.Collector.AddOrReplace(icc);
            }

            if (xmpProfile?.Data?.Length > 0)
            {
                var xmp = new ExifByteArray(ExifTagValue.XMP, ExifDataType.Byte)
                {
                    Value = xmpProfile.Data
                };

                this.Collector.AddOrReplace(xmp);
            }
        }
    }

    private class FrameInfoProcessor : BaseProcessor
    {
        public FrameInfoProcessor(TiffEncoderEntriesCollector collector)
            : base(collector)
        {
        }

        public void Process(ImageFrame frame, ImageMetadata imageMetadata)
        {
            this.Collector.AddOrReplace(new ExifLong(ExifTagValue.ImageWidth)
            {
                Value = (uint)frame.Width
            });

            this.Collector.AddOrReplace(new ExifLong(ExifTagValue.ImageLength)
            {
                Value = (uint)frame.Height
            });

            this.ProcessResolution(imageMetadata);
        }

        private void ProcessResolution(ImageMetadata imageMetadata)
        {
            ExifResolutionValues resolution = UnitConverter.GetExifResolutionValues(
                imageMetadata.ResolutionUnits,
                imageMetadata.HorizontalResolution,
                imageMetadata.VerticalResolution);

            this.Collector.AddOrReplace(new ExifShort(ExifTagValue.ResolutionUnit)
            {
                Value = resolution.ResolutionUnit
            });

            if (resolution.VerticalResolution.HasValue && resolution.HorizontalResolution.HasValue)
            {
                this.Collector.AddOrReplace(new ExifRational(ExifTagValue.XResolution)
                {
                    Value = new Rational(resolution.HorizontalResolution.Value)
                });

                this.Collector.AddOrReplace(new ExifRational(ExifTagValue.YResolution)
                {
                    Value = new Rational(resolution.VerticalResolution.Value)
                });
            }
        }
    }

    private class ImageFormatProcessor : BaseProcessor
    {
        public ImageFormatProcessor(TiffEncoderEntriesCollector collector)
            : base(collector)
        {
        }

        public void Process(TiffEncoderCore encoder)
        {
            var planarConfig = new ExifShort(ExifTagValue.PlanarConfiguration)
            {
                Value = (ushort)TiffPlanarConfiguration.Chunky
            };

            var samplesPerPixel = new ExifShort(ExifTagValue.SamplesPerPixel)
            {
                Value = GetSamplesPerPixel(encoder)
            };

            ushort[] bitsPerSampleValue = GetBitsPerSampleValue(encoder);
            var bitPerSample = new ExifShortArray(ExifTagValue.BitsPerSample)
            {
                Value = bitsPerSampleValue
            };

            ushort compressionType = GetCompressionType(encoder);
            var compression = new ExifShort(ExifTagValue.Compression)
            {
                Value = compressionType
            };

            var photometricInterpretation = new ExifShort(ExifTagValue.PhotometricInterpretation)
            {
                Value = (ushort)encoder.PhotometricInterpretation
            };

            this.Collector.AddOrReplace(planarConfig);
            this.Collector.AddOrReplace(samplesPerPixel);
            this.Collector.AddOrReplace(bitPerSample);
            this.Collector.AddOrReplace(compression);
            this.Collector.AddOrReplace(photometricInterpretation);

            if (encoder.HorizontalPredictor == TiffPredictor.Horizontal)
            {
                if (encoder.PhotometricInterpretation == TiffPhotometricInterpretation.Rgb ||
                    encoder.PhotometricInterpretation == TiffPhotometricInterpretation.PaletteColor ||
                    encoder.PhotometricInterpretation == TiffPhotometricInterpretation.BlackIsZero ||
                    encoder.PhotometricInterpretation == TiffPhotometricInterpretation.WhiteIsZero)
                {
                    var predictor = new ExifShort(ExifTagValue.Predictor) { Value = (ushort)TiffPredictor.Horizontal };

                    this.Collector.AddOrReplace(predictor);
                }
            }
        }

        private static ushort GetSamplesPerPixel(TiffEncoderCore encoder)
        {
            switch (encoder.PhotometricInterpretation)
            {
                case TiffPhotometricInterpretation.PaletteColor:
                case TiffPhotometricInterpretation.BlackIsZero:
                case TiffPhotometricInterpretation.WhiteIsZero:
                    return 1;
                case TiffPhotometricInterpretation.Rgb:
                default:
                    return 3;
            }
        }

        private static ushort[] GetBitsPerSampleValue(TiffEncoderCore encoder)
        {
            switch (encoder.PhotometricInterpretation)
            {
                case TiffPhotometricInterpretation.PaletteColor:
                    if (encoder.BitsPerPixel == TiffBitsPerPixel.Bit4)
                    {
                        return TiffConstants.BitsPerSample4Bit.ToArray();
                    }
                    else
                    {
                        return TiffConstants.BitsPerSample8Bit.ToArray();
                    }

                case TiffPhotometricInterpretation.Rgb:
                    return TiffConstants.BitsPerSampleRgb8Bit.ToArray();

                case TiffPhotometricInterpretation.WhiteIsZero:
                    if (encoder.BitsPerPixel == TiffBitsPerPixel.Bit1)
                    {
                        return TiffConstants.BitsPerSample1Bit.ToArray();
                    }

                    return TiffConstants.BitsPerSample8Bit.ToArray();

                case TiffPhotometricInterpretation.BlackIsZero:
                    if (encoder.BitsPerPixel == TiffBitsPerPixel.Bit1)
                    {
                        return TiffConstants.BitsPerSample1Bit.ToArray();
                    }

                    return TiffConstants.BitsPerSample8Bit.ToArray();

                default:
                    return TiffConstants.BitsPerSampleRgb8Bit.ToArray();
            }
        }

        private static ushort GetCompressionType(TiffEncoderCore encoder)
        {
            switch (encoder.CompressionType)
            {
                case TiffCompression.Deflate:
                    // Deflate is allowed for all modes.
                    return (ushort)TiffCompression.Deflate;
                case TiffCompression.PackBits:
                    // PackBits is allowed for all modes.
                    return (ushort)TiffCompression.PackBits;
                case TiffCompression.Lzw:
                    if (encoder.PhotometricInterpretation == TiffPhotometricInterpretation.Rgb ||
                        encoder.PhotometricInterpretation == TiffPhotometricInterpretation.PaletteColor ||
                        encoder.PhotometricInterpretation == TiffPhotometricInterpretation.BlackIsZero ||
                        encoder.PhotometricInterpretation == TiffPhotometricInterpretation.WhiteIsZero)
                    {
                        return (ushort)TiffCompression.Lzw;
                    }

                    break;

                case TiffCompression.CcittGroup3Fax:
                    return (ushort)TiffCompression.CcittGroup3Fax;

                case TiffCompression.CcittGroup4Fax:
                    return (ushort)TiffCompression.CcittGroup4Fax;

                case TiffCompression.Ccitt1D:
                    return (ushort)TiffCompression.Ccitt1D;

                case TiffCompression.Jpeg:
                    return (ushort)TiffCompression.Jpeg;
            }

            return (ushort)TiffCompression.None;
        }
    }
}
