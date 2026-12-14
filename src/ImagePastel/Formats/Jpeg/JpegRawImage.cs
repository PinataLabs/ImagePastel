// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// A JPEG image as <see cref="JpegRawDecoder"/> returns it: the stored components at full resolution, what the
/// Adobe APP14 marker said, and the colour transform the decoder undid.
/// </summary>
public sealed class JpegRawImage
{
    internal JpegRawImage(int width, int height, int componentCount, byte[] samples, bool hasAdobeMarker, byte adobeTransform, byte colorTransform)
    {
        this.Width = width;
        this.Height = height;
        this.ComponentCount = componentCount;
        this.Samples = samples;
        this.HasAdobeMarker = hasAdobeMarker;
        this.AdobeTransform = adobeTransform;
        this.ColorTransform = colorTransform;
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
    /// Gets a value indicating whether the file has an Adobe APP14 segment that the decoder takes into account. The last
    /// APP14 segment of at least 12 bytes decides: if it starts with the <c>Adobe</c> identifier it is the segment, and if
    /// not, there is none. APP14 segments shorter than 12 bytes are skipped, so they leave an earlier segment in effect. A
    /// segment whose version, flags and transform are all zero is ignored by the decoder and reported as absent. The
    /// segment decides the colour space of a three- or four-component frame only; a grey frame reports it but is not
    /// affected by it. <see cref="ColorTransform"/> gives the transform the decoder applied.
    /// </summary>
    public bool HasAdobeMarker { get; }

    /// <summary>
    /// Gets the colour transform byte of the Adobe APP14 segment: 0 for none (RGB or CMYK), 1 for YCbCr, 2 for
    /// YCCK. It is the value stored in the file, so it is 0 when <see cref="HasAdobeMarker"/> is
    /// <see langword="false"/>, and a transform that does not fit the component count is reported as stored.
    /// </summary>
    public byte AdobeTransform { get; }

    /// <summary>
    /// Gets the colour transform the decoder undid to produce <see cref="Samples"/>, in the codes of
    /// <see cref="AdobeTransform"/>: 0 for none, the samples are as stored; 1 for YCbCr, converted to RGB; 2 for YCCK,
    /// converted to CMYK. It can differ from <see cref="AdobeTransform"/>: without an Adobe segment the decoder chooses
    /// from a JFIF segment and the component ids, and a grey frame is never transformed. The
    /// <see cref="JpegRawDecoder"/> remarks give the rule.
    /// </summary>
    public byte ColorTransform { get; }
}
