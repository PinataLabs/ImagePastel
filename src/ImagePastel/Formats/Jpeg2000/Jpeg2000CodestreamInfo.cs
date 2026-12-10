// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>What the SIZ marker says about the image, at full resolution.</summary>
internal readonly struct Jpeg2000CodestreamInfo
{
    public Jpeg2000CodestreamInfo(int width, int height, int componentCount, int maxBitDepth)
    {
        this.Width = width;
        this.Height = height;
        this.ComponentCount = componentCount;
        this.MaxBitDepth = maxBitDepth;
    }

    /// <summary>Gets the image area's width on the reference grid: <c>Xsiz - XOsiz</c>.</summary>
    public int Width { get; }

    /// <summary>Gets the image area's height on the reference grid: <c>Ysiz - YOsiz</c>.</summary>
    public int Height { get; }

    /// <summary>Gets the number of components.</summary>
    public int ComponentCount { get; }

    /// <summary>Gets the largest component bit depth.</summary>
    public int MaxBitDepth { get; }
}
