// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// A JPEG image as <see cref="JpegRawDecoder"/> returns it: the stored components at full resolution, and what the
/// Adobe APP14 marker said.
/// </summary>
public sealed class JpegRawImage
{
    internal JpegRawImage(int width, int height, int componentCount, byte[] samples, bool hasAdobeMarker, byte adobeTransform)
    {
        this.Width = width;
        this.Height = height;
        this.ComponentCount = componentCount;
        this.Samples = samples;
        this.HasAdobeMarker = hasAdobeMarker;
        this.AdobeTransform = adobeTransform;
    }

    /// <summary>Gets the width in samples.</summary>
    public int Width { get; }

    /// <summary>Gets the height in samples.</summary>
    public int Height { get; }

    /// <summary>
    /// Gets the number of components in each sample: 1 for grey, 3 for RGB, 4 for CMYK as stored. The
    /// <see cref="JpegRawDecoder"/> remarks say what each count holds.
    /// </summary>
    public int ComponentCount { get; }

    /// <summary>
    /// Gets the samples, 8 bits each, interleaved in the frame's component order, row by row without padding:
    /// <see cref="Width"/> * <see cref="Height"/> * <see cref="ComponentCount"/> bytes. Chroma is upsampled to full resolution.
    /// </summary>
    public ReadOnlyMemory<byte> Samples { get; }

    /// <summary>
    /// Gets a value indicating whether the file has an Adobe APP14 segment. The decoder reads only the last APP14
    /// segment, and a segment shorter than 12 bytes or without the <c>Adobe</c> identifier counts as absent.
    /// </summary>
    public bool HasAdobeMarker { get; }

    /// <summary>
    /// Gets the colour transform byte of the Adobe APP14 segment: 0 for none (RGB or CMYK), 1 for YCbCr, 2 for
    /// YCCK. It is the value stored in the file, so it is 0 when <see cref="HasAdobeMarker"/> is
    /// <see langword="false"/>, and a transform that does not fit the component count is reported as stored.
    /// </summary>
    public byte AdobeTransform { get; }
}
