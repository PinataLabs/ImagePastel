// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// The quantizer steps of a C-RAW image.
/// </summary>
/// <remarks>
/// The numbers in the comments are the entries of docs/cr3/crx.md, which give the source of each rule and value.
/// </remarks>
internal static class CrxQuantizer
{
    /// <summary>
    /// The smallest quantizer parameter that is decoded, which has the step 1 (entry 51).
    /// </summary>
    public const int MinParameter = 4;

    /// <summary>
    /// The largest quantizer parameter whose step was measured (entry 50).
    /// </summary>
    public const int MaxParameter = 79;

    /// <summary>
    /// The largest size of a coefficient after it is multiplied by its step (entry 66).
    /// </summary>
    public const int MaxCoefficient = 1 << 22;

    /// <summary>
    /// Gets the step of a parameter from <see cref="MinParameter"/> to <see cref="MaxParameter"/> (entry 50).
    /// </summary>
    /// <param name="parameter">The quantizer parameter.</param>
    public static int GetStep(int parameter)
    {
        ReadOnlySpan<byte> steps = new byte[] { 40, 45, 51, 57, 64, 72 };
        return (steps[parameter % 6] << (parameter / 6)) >> 6;
    }

    /// <summary>
    /// Limits a step to at least 1 (entry 60), and to a number that fits. A step above <see cref="MaxCoefficient"/>
    /// makes every coefficient but 0 too large, so the upper limit changes no result.
    /// </summary>
    /// <param name="step">The step.</param>
    public static int LimitStep(long step) => (int)Math.Min(Math.Max(step, 1), MaxCoefficient + 1);
}
