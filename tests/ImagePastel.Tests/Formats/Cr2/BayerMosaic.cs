// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>A single-channel Bayer mosaic with 16-bit samples.</summary>
internal sealed record BayerMosaic(int Width, int Height, BayerPhase Phase, ushort[] Samples)
{
    /// <summary>Keeps one channel of each pixel of <paramref name="source"/>, as the phase's colour filter would.</summary>
    public static BayerMosaic FromRgb(RgbRaster source, BayerPhase phase)
    {
        var samples = new ushort[source.Width * source.Height];
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                samples[(y * source.Width) + x] = source[y, x, phase.ChannelAt(y, x)];
            }
        }

        return new BayerMosaic(source.Width, source.Height, phase, samples);
    }

    /// <summary>
    /// Bilinear demosaic, for test baselines only. A channel missing at a pixel is the mean of the pixels
    /// in its 3x3 neighbourhood that carry that channel, which is the textbook bilinear kernel. A sampled
    /// channel is kept as it is, since green sites also have green diagonal neighbours.
    /// </summary>
    public RgbRaster DemosaicBilinear()
    {
        var output = new RgbRaster(this.Width, this.Height, new ushort[this.Width * this.Height * 3]);
        for (int y = 0; y < this.Height; y++)
        {
            for (int x = 0; x < this.Width; x++)
            {
                foreach (RgbChannel channel in Enum.GetValues<RgbChannel>())
                {
                    output[y, x, channel] = this.Interpolate(y, x, channel);
                }
            }
        }

        return output;
    }

    private ushort Interpolate(int row, int column, RgbChannel channel)
    {
        if (this.Phase.ChannelAt(row, column) == channel)
        {
            return this.Samples[(row * this.Width) + column];
        }

        int sum = 0;
        int count = 0;
        for (int y = Math.Max(0, row - 1); y <= Math.Min(this.Height - 1, row + 1); y++)
        {
            for (int x = Math.Max(0, column - 1); x <= Math.Min(this.Width - 1, column + 1); x++)
            {
                if (this.Phase.ChannelAt(y, x) == channel)
                {
                    sum += this.Samples[(y * this.Width) + x];
                    count++;
                }
            }
        }

        return (ushort)((sum + (count / 2)) / count);
    }
}
