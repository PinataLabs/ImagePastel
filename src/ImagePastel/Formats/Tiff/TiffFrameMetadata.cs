// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// Provides Tiff specific metadata information for the frame.
/// </summary>
public class TiffFrameMetadata : IDeepCloneable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TiffFrameMetadata"/> class.
    /// </summary>
    public TiffFrameMetadata()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TiffFrameMetadata"/> class.
    /// </summary>
    /// <param name="other">The other tiff frame metadata.</param>
    private TiffFrameMetadata(TiffFrameMetadata other)
    {
        this.BitsPerPixel = other.BitsPerPixel;
        this.Compression = other.Compression;
        this.PhotometricInterpretation = other.PhotometricInterpretation;
        this.Predictor = other.Predictor;
        this.EmbeddedIccProfile = other.EmbeddedIccProfile?.DeepClone();
    }

    /// <summary>
    /// Gets or sets the bits per pixel.
    /// </summary>
    public TiffBitsPerPixel? BitsPerPixel { get; set; }

    /// <summary>
    /// Gets or sets number of bits per component.
    /// </summary>
    public TiffBitsPerSample? BitsPerSample { get; set; }

    /// <summary>
    /// Gets or sets the compression scheme used on the image data.
    /// </summary>
    public TiffCompression? Compression { get; set; }

    /// <summary>
    /// Gets or sets the color space of the image data.
    /// </summary>
    public TiffPhotometricInterpretation? PhotometricInterpretation { get; set; }

    /// <summary>
    /// Gets or sets a mathematical operator that is applied to the image data before an encoding scheme is applied.
    /// </summary>
    public TiffPredictor? Predictor { get; set; }

    /// <summary>
    /// Gets or sets the embedded ICC profile of this frame, exactly as the file stores it, or
    /// <see langword="null"/> when there is none or metadata is ignored. It is not always the pixel
    /// profile (<c>ImageFrameMetadata.IccProfile</c>): a CMYK profile describes the file's CMYK
    /// samples, not the decoded RGB pixels, so a CMYK frame keeps it only here, and a converted frame
    /// has the target profile (or none) as its pixel profile.
    /// </summary>
    public IccProfile EmbeddedIccProfile { get; set; }

    /// <summary>
    /// Returns a new <see cref="TiffFrameMetadata"/> instance parsed from the given Exif profile.
    /// </summary>
    /// <param name="profile">The Exif profile containing tiff frame directory tags to parse.
    /// If null, a new instance is created and parsed instead.</param>
    /// <returns>The <see cref="TiffFrameMetadata"/>.</returns>
    internal static TiffFrameMetadata Parse(ExifProfile profile)
    {
        var meta = new TiffFrameMetadata();
        Parse(meta, profile);
        return meta;
    }

    /// <summary>
    /// Parses the given Exif profile to populate the properties of the tiff frame meta data.
    /// </summary>
    /// <param name="meta">The tiff frame meta data.</param>
    /// <param name="profile">The Exif profile containing tiff frame directory tags.</param>
    internal static void Parse(TiffFrameMetadata meta, ExifProfile profile)
    {
        if (profile != null)
        {
            // A sample of 0 bits holds no data, so such an entry is invalid and leaves BitsPerSample unset.
            IExifValue<ushort[]> bitsPerSampleValue = profile.GetValue(ExifTag.BitsPerSample);
            if (bitsPerSampleValue?.Value?.Contains((ushort)0) != true
                && TiffBitsPerSample.TryParse(bitsPerSampleValue?.Value, out TiffBitsPerSample bitsPerSample))
            {
                meta.BitsPerSample = bitsPerSample;
            }
            else if (bitsPerSampleValue == null)
            {
                // TIFF 6.0 defines a default of 1 bit for each sample. Fax and scanner files often omit the entry.
                ushort samplesPerPixel = profile.GetValue(ExifTag.SamplesPerPixel)?.Value ?? 1;
                meta.BitsPerSample = new TiffBitsPerSample(
                    1,
                    (ushort)(samplesPerPixel > 1 ? 1 : 0),
                    (ushort)(samplesPerPixel > 2 ? 1 : 0),
                    (ushort)(samplesPerPixel > 3 ? 1 : 0));
            }

            meta.BitsPerPixel = meta.BitsPerSample?.BitsPerPixel();
            meta.Compression = (TiffCompression?)profile.GetValue(ExifTag.Compression)?.Value;
            meta.PhotometricInterpretation = (TiffPhotometricInterpretation?)profile.GetValue(ExifTag.PhotometricInterpretation)?.Value;
            meta.Predictor = (TiffPredictor?)profile.GetValue(ExifTag.Predictor)?.Value;

            profile.RemoveValue(ExifTag.BitsPerSample);
            profile.RemoveValue(ExifTag.Compression);
            profile.RemoveValue(ExifTag.PhotometricInterpretation);
            profile.RemoveValue(ExifTag.Predictor);
        }
    }

    /// <inheritdoc/>
    public IDeepCloneable DeepClone() => new TiffFrameMetadata(this);
}
