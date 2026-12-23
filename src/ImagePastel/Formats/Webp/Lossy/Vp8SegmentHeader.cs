// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Webp.Lossy;

/// <summary>
/// Segment features.
/// </summary>
internal class Vp8SegmentHeader
{
    private const int NumMbSegments = 4;

    /// <summary>
    /// Initializes a new instance of the <see cref="Vp8SegmentHeader"/> class.
    /// </summary>
    public Vp8SegmentHeader()
    {
        this.Quantizer = new int[NumMbSegments];
        this.FilterStrength = new int[NumMbSegments];
    }

    public bool UseSegment { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to update the segment map or not.
    /// </summary>
    public bool UpdateMap { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="Quantizer"/> and <see cref="FilterStrength"/> are absolute.
    /// If this value is false, they are signed differences from the values of the frame.
    /// </summary>
    /// <remarks>
    /// RFC 6386 gives no mode for a header without segment data. libwebp then uses the absolute value 0.
    /// </remarks>
    public bool AbsoluteValues { get; set; } = true;

    /// <summary>
    /// Gets the quantizers of the segments.
    /// </summary>
    public int[] Quantizer { get; }

    /// <summary>
    /// Gets the filter strength for segments.
    /// </summary>
    public int[] FilterStrength { get; }
}
