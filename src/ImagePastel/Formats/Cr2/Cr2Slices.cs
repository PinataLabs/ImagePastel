// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The vertical slices the raw image is stored in. The lossless JPEG codes the first slice top to bottom,
/// then the next one to its right, and so on (libopenraw, "Canon CR2" format page: "top -> bottom then
/// left -> right").
/// </summary>
internal readonly struct Cr2Slices
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Cr2Slices"/> struct from the three values of the raw
    /// IFD's 0xC640 tag (ExifTool EXIF tags, RawImageSegmentation: the number of segments minus one, the
    /// width of the segments except the last, the width of the last segment).
    /// </summary>
    /// <param name="leadingCount">The number of slices before the last one.</param>
    /// <param name="leadingWidth">The width of each of those slices.</param>
    /// <param name="lastWidth">The width of the last slice.</param>
    public Cr2Slices(int leadingCount, int leadingWidth, int lastWidth)
    {
        this.LeadingCount = leadingCount;
        this.LeadingWidth = leadingWidth;
        this.LastWidth = lastWidth;
    }

    public int LeadingCount { get; }

    public int LeadingWidth { get; }

    public int LastWidth { get; }

    public int Count => this.LeadingCount + 1;

    public long TotalWidth => ((long)this.LeadingCount * this.LeadingWidth) + this.LastWidth;

    /// <summary>
    /// Gets the slices of a raw image that has no 0xC640 tag: one slice as wide as the sensor (the 20D sample).
    /// </summary>
    /// <param name="sensorWidth">The width of the sensor.</param>
    /// <returns>The single slice.</returns>
    public static Cr2Slices Single(int sensorWidth) => new(0, 0, sensorWidth);

    public int WidthOf(int slice) => slice < this.LeadingCount ? this.LeadingWidth : this.LastWidth;
}
