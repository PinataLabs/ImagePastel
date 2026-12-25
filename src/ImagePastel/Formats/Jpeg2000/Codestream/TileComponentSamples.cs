// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// The coefficients of one tile-component, which the inverse transforms turn into its samples in place. A
/// reversible tile-component holds integers and an irreversible one holds reals. A tile-component with no coded
/// block holds neither: its coefficients are all zero, and so are its samples.
/// </summary>
internal sealed class TileComponentSamples
{
    public TileComponentSamples(int[] integers, float[] reals)
    {
        this.Integers = integers;
        this.Reals = reals;
    }

    /// <summary>Gets the coefficients of a reversible tile-component, or <see langword="null"/>.</summary>
    public int[] Integers { get; }

    /// <summary>Gets the coefficients of an irreversible tile-component, or <see langword="null"/>.</summary>
    public float[] Reals { get; }

    /// <summary>Gets a value indicating whether every sample is zero and no array holds them.</summary>
    public bool IsZero => this.Integers is null && this.Reals is null;

    /// <summary>
    /// Undoes the region of interest shift (T.800 H.1) and the quantization (T.800 E.1) of a decoded code-block,
    /// and stores it at its sub-band's place.
    /// </summary>
    /// <param name="coefficients">The code-block's coefficients from tier-1: each is twice its signed magnitude.</param>
    /// <param name="block">The code-block.</param>
    /// <param name="band">The code-block's sub-band.</param>
    /// <param name="regionOfInterestShift">The Maxshift value of the component, or 0.</param>
    /// <param name="stride">The width of the tile-component at the decoded resolution.</param>
    public void Dequantize(ReadOnlySpan<int> coefficients, CodeBlock block, Subband band, int regionOfInterestShift, int stride)
    {
        int width = block.Bounds.Width;
        int start = ((band.BufferY + block.Bounds.Y0 - band.Bounds.Y0) * stride) + band.BufferX + block.Bounds.X0 - band.Bounds.X0;
        float halfStep = band.StepSize * 0.5f;
        for (int y = 0; y < block.Bounds.Height; y++)
        {
            ReadOnlySpan<int> row = coefficients.Slice(y * width, width);
            int destination = start + (y * stride);
            for (int x = 0; x < width; x++)
            {
                int magnitude = Math.Abs(row[x]);

                // A coefficient in the region of interest was scaled up past every background coefficient:
                // its magnitude reaches 2^shift. The magnitudes here are doubled, so the threshold is too.
                if (regionOfInterestShift > 0 && (magnitude >> regionOfInterestShift) >= 2)
                {
                    magnitude >>= regionOfInterestShift;
                }

                int signed = row[x] < 0 ? -magnitude : magnitude;
                if (this.Integers is not null)
                {
                    this.Integers[destination + x] = DoubledMagnitude.ToInteger(signed);
                }
                else
                {
                    this.Reals[destination + x] = signed * halfStep;
                }
            }
        }
    }

    /// <summary>Applies the DC level shift (T.800 G.1.2), clamps to the component's range, and stores the samples in the image's component.</summary>
    /// <param name="destination">The component's sample array.</param>
    /// <param name="target">The component's area at the decoded resolution, which <paramref name="destination"/> covers.</param>
    /// <param name="component">The tile-component.</param>
    public void CopyTo(int[] destination, GridRectangle target, TileComponent component)
    {
        GridRectangle bounds = component.DecodedBounds;
        int depth = component.Size.BitDepth;
        int shift = component.Size.DcLevel;
        int min = component.Size.IsSigned ? -(1 << (depth - 1)) : 0;
        int max = min + (1 << depth) - 1;
        for (int y = 0; y < bounds.Height; y++)
        {
            int source = y * bounds.Width;
            Span<int> row = destination.AsSpan(((bounds.Y0 - target.Y0 + y) * target.Width) + bounds.X0 - target.X0, bounds.Width);
            if (this.IsZero)
            {
                row.Fill(Math.Clamp(shift, min, max));
                continue;
            }

            for (int x = 0; x < row.Length; x++)
            {
                if (this.Integers is not null)
                {
                    row[x] = (int)Math.Clamp((long)this.Integers[source + x] + shift, min, max);
                }
                else
                {
                    float real = MathF.Round(this.Reals[source + x]) + shift;
                    row[x] = NanSafeClamp(real, min, max);
                }
            }
        }
    }

    /// <summary>Clamps a real to an integer range. NaN, which no comparison with it holds for, maps to <paramref name="min"/>.</summary>
    private static int NanSafeClamp(float value, int min, int max) => !(value > min) ? min : value >= max ? max : (int)value;
}
