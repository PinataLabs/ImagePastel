// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// A raw mosaic as a container read it: the whole sensor, and what development needs to know about its
/// photosites. It names no file format.
/// </summary>
internal sealed class RawMosaic : IDisposable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RawMosaic"/> class, which takes ownership of the samples.
    /// </summary>
    /// <param name="samples">The whole sensor, masked borders included.</param>
    /// <param name="activeArea">The active area. It lies inside the sensor and is at least 2x2.</param>
    /// <param name="pattern">The CFA pattern, named from the active area's top-left photosite.</param>
    /// <param name="blackLevel">The black level at each place of the CFA block.</param>
    /// <param name="whiteLevel">The white level: where the sensor clips. It is at most <paramref name="sampleMaximum"/>.</param>
    /// <param name="sampleMaximum">The highest count the encoding allows, <c>2^bits - 1</c>. Development scales by it, not by the white level.</param>
    public RawMosaic(Buffer2D<ushort> samples, Rectangle activeArea, CfaPattern pattern, CfaBlackLevel blackLevel, int whiteLevel, int sampleMaximum)
    {
        Guard.NotNull(samples, nameof(samples));
        Guard.IsTrue(
            activeArea.X >= 0 && activeArea.Y >= 0 && activeArea.Width >= 2 && activeArea.Height >= 2
            && activeArea.Right <= samples.Width && activeArea.Bottom <= samples.Height,
            nameof(activeArea),
            "The active area must lie inside the sensor and be at least 2x2.");

        this.Samples = samples;
        this.ActiveArea = activeArea;
        this.Pattern = pattern;
        this.BlackLevel = blackLevel;
        this.WhiteLevel = whiteLevel;
        this.SampleMaximum = sampleMaximum;
    }

    /// <summary>
    /// Gets the raw counts of the whole sensor, masked borders included: unscaled, black level not subtracted.
    /// </summary>
    public Buffer2D<ushort> Samples { get; }

    /// <summary>
    /// Gets the active area, in photosites of <see cref="Samples"/>.
    /// </summary>
    public Rectangle ActiveArea { get; }

    /// <summary>
    /// Gets the CFA pattern, named from the top-left photosite of <see cref="ActiveArea"/>.
    /// </summary>
    public CfaPattern Pattern { get; }

    /// <summary>
    /// Gets the black level at each place of the CFA block, placed like <see cref="Pattern"/>.
    /// </summary>
    public CfaBlackLevel BlackLevel { get; }

    /// <summary>
    /// Gets the white level, in raw counts.
    /// </summary>
    public int WhiteLevel { get; }

    /// <summary>
    /// Gets the highest count the encoding allows, in raw counts: the bit depth's limit. Development scales by
    /// the range from black to it, so a clipped frame is as bright as an unclipped one.
    /// </summary>
    public int SampleMaximum { get; }

    /// <inheritdoc/>
    public void Dispose() => this.Samples.Dispose();
}
