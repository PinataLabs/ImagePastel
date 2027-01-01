// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// The coded data of one band of a plane, and how its quantizer step follows from the quantizer map.
/// </summary>
internal readonly struct CrxSubband
{
    public CrxSubband(long offset, int length, int stepScale = 0, int stepOffset = 1)
    {
        this.Offset = offset;
        this.Length = length;
        this.StepScale = stepScale;
        this.StepOffset = stepOffset;
    }

    /// <summary>
    /// Gets the offset of the coded band from the end of the image's headers.
    /// </summary>
    public long Offset { get; }

    /// <summary>
    /// Gets the length of the coded band in bytes, without the padding after it.
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// Gets the factor of the map's step, in eighths. It is 0 if the whole band has the step <see cref="StepOffset"/>.
    /// </summary>
    public int StepScale { get; }

    /// <summary>
    /// Gets the number that is added to the scaled step.
    /// </summary>
    public int StepOffset { get; }
}
