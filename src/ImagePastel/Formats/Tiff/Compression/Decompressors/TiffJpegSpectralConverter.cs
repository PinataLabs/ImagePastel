// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.ColorConverters;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Spectral converter for TIFF's which use the JPEG compression. The TIFF entries give the color space of the JPEG data,
/// not its markers or component ids.
/// </summary>
/// <typeparam name="TPixel">The type of the pixel.</typeparam>
internal sealed class TiffJpegSpectralConverter<TPixel> : SpectralConverter<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    private readonly JpegColorSpace colorSpace;

    private readonly bool useMarkers;

    private readonly bool useMarkersWhenSubsampled;

    /// <summary>
    /// Initializes a new instance of the <see cref="TiffJpegSpectralConverter{TPixel}"/> class.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="colorSpace">The color space to convert from. RGB passes the components through.</param>
    /// <param name="useMarkers">Whether the JPEG markers give the color space of every frame.</param>
    /// <param name="useMarkersWhenSubsampled">Whether the JPEG markers give the color space of a frame with subsampled components.</param>
    public TiffJpegSpectralConverter(Configuration configuration, JpegColorSpace colorSpace, bool useMarkers, bool useMarkersWhenSubsampled)
        : base(configuration)
    {
        this.colorSpace = colorSpace;
        this.useMarkers = useMarkers;
        this.useMarkersWhenSubsampled = useMarkersWhenSubsampled;
    }

    /// <inheritdoc/>
    protected override JpegColorConverterBase GetColorConverter(JpegFrame frame, IRawJpegData jpegData)
    {
        bool followMarkers = this.useMarkers
            || (this.useMarkersWhenSubsampled && Array.Exists(frame.Components, c => c.SamplingFactors != frame.Components[0].SamplingFactors));
        return JpegColorConverterBase.GetConverter(followMarkers ? jpegData.ColorSpace : this.colorSpace, frame.Precision);
    }
}
