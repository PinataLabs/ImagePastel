// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// One decoded component of a JPEG 2000 image: its samples after the inverse wavelet and component
/// transforms, with no colour conversion and no palette applied.
/// </summary>
public sealed class Jpeg2000Component
{
    internal Jpeg2000Component(int width, int height, int horizontalSeparation, int verticalSeparation, int bitDepth, bool isSigned, int[] samples)
    {
        this.Width = width;
        this.Height = height;
        this.HorizontalSeparation = horizontalSeparation;
        this.VerticalSeparation = verticalSeparation;
        this.BitDepth = bitDepth;
        this.IsSigned = isSigned;
        this.Samples = samples;
    }

    /// <summary>Gets the width in samples, at the decoded resolution.</summary>
    public int Width { get; }

    /// <summary>Gets the height in samples, at the decoded resolution.</summary>
    public int Height { get; }

    /// <summary>Gets the horizontal separation (<c>XRsiz</c>): one sample per this many reference grid columns.</summary>
    public int HorizontalSeparation { get; }

    /// <summary>Gets the vertical separation (<c>YRsiz</c>): one sample per this many reference grid rows.</summary>
    public int VerticalSeparation { get; }

    /// <summary>Gets the bit depth, from 1 to 16.</summary>
    public int BitDepth { get; }

    /// <summary>
    /// Gets a value indicating whether the samples are signed. Unsigned samples run from 0 to
    /// 2^<see cref="BitDepth"/> - 1, signed ones from -2^(<see cref="BitDepth"/> - 1) to 2^(<see cref="BitDepth"/> - 1) - 1.
    /// </summary>
    public bool IsSigned { get; }

    /// <summary>Gets the samples, <see cref="Width"/> per row, top row first.</summary>
    public ReadOnlyMemory<int> Samples { get; }
}
