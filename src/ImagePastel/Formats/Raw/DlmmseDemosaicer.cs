// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Threading;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// Demosaicing by directional linear minimum mean square-error estimation. The difference between green and red
/// (or blue) is smooth, so the green missing at a red or blue photosite is estimated from that difference along
/// the row and along the column. A noise-aware filter cleans each estimate, and the two are fused by their error
/// variances. Red and blue then follow as differences from the finished green.
/// </summary>
/// <remarks>
/// Implemented from L. Zhang and X. Wu, "Color demosaicking via directional linear minimum mean square-error
/// estimation", IEEE Transactions on Image Processing 14(12), 2005. Equation numbers in comments are the paper's.
/// Pixels outside the planes are read as a mirror image about the edge pixel, which keeps the colour of every
/// photosite.
/// </remarks>
internal sealed class DlmmseDemosaicer : IRawDemosaicer
{
    private const int RowBand = 32;
    private const int Red = 0;
    private const int Green = 1;
    private const int Blue = 2;

    // The paper sets L to 4 (equations 3-6 and 3-9) and the Gaussian's standard deviation to about 2 (3-5). It does
    // not say where the kernel is cut off, so it is cut at the window's own half-width. Cutting at 6 or 8 moves the
    // Kodak mean by under 0.05 dB.
    private const int L = 4;
    private const float Sigma = 2;

    private static readonly float[] Kernel = CreateKernel();

    public static DlmmseDemosaicer Instance { get; } = new();

    /// <inheritdoc/>
    public void Demosaic(RawRgbPlanes planes, CfaPattern pattern, MemoryAllocator allocator, CancellationToken cancellationToken)
    {
        RawEdge.RequireBayerBlock(planes);

        EstimateGreen(planes, pattern, allocator, cancellationToken);
        InterpolateChromaAtChroma(planes, pattern, cancellationToken);
        InterpolateChromaAtGreen(planes, pattern, cancellationToken);
    }

    // Section III and IV: the green at every red or blue photosite, from the primary difference signal.
    // The horizontal pass leaves its estimate and the variance of its error in two scratch planes at the red and
    // blue photosites. The vertical pass fuses its own with them and writes the green.
    private static void EstimateGreen(RawRgbPlanes planes, CfaPattern pattern, MemoryAllocator allocator, CancellationToken cancellationToken)
    {
        int width = planes.Width;
        int height = planes.Height;
        Buffer2D<float> green = planes.Plane(Green);

        using Buffer2D<float> horizontalEstimates = allocator.Allocate2D<float>(width, height);
        using Buffer2D<float> horizontalVariances = allocator.Allocate2D<float>(width, height);
        using IMemoryOwner<float> memory = allocator.Allocate<float>(Line.Floats * Math.Max(width, height));
        var line = new Line(memory.Memory.Span, Math.Max(width, height));

        for (int y = 0; y < height; y++)
        {
            ThrowIfCancelled(y, cancellationToken);

            int first = pattern.ColorAt(y, 0) == CfaColor.Green ? 1 : 0;
            ReadOnlySpan<float> greenRow = green.DangerousGetRowSpan(y);
            ReadOnlySpan<float> chromaRow = planes.Plane(ChromaPlane(pattern.ColorAt(y, first))).DangerousGetRowSpan(y);
            Span<float> samples = line.Samples(width);
            for (int x = 0; x < width; x++)
            {
                samples[x] = (x & 1) == first ? chromaRow[x] : greenRow[x];
            }

            line.Estimate(width, first);
            Span<float> estimateRow = horizontalEstimates.DangerousGetRowSpan(y);
            Span<float> varianceRow = horizontalVariances.DangerousGetRowSpan(y);
            for (int x = first; x < width; x += 2)
            {
                estimateRow[x] = line.Estimates[x];
                varianceRow[x] = line.Variances[x];
            }
        }

        for (int x = 0; x < width; x++)
        {
            ThrowIfCancelled(x, cancellationToken);

            int first = pattern.ColorAt(0, x) == CfaColor.Green ? 1 : 0;
            Buffer2D<float> chroma = planes.Plane(ChromaPlane(pattern.ColorAt(first, x)));
            Span<float> samples = line.Samples(height);
            for (int y = 0; y < height; y++)
            {
                samples[y] = (y & 1) == first ? chroma.DangerousGetRowSpan(y)[x] : green.DangerousGetRowSpan(y)[x];
            }

            line.Estimate(height, first);
            for (int y = first; y < height; y += 2)
            {
                // Equations 4-7 and 4-2. With no noise on either side the two estimates count equally.
                float verticalVariance = line.Variances[y];
                float horizontalVariance = horizontalVariances.DangerousGetRowSpan(y)[x];
                float total = horizontalVariance + verticalVariance;
                float horizontalWeight = total > 0 ? verticalVariance / total : 0.5F;
                float difference = (horizontalWeight * horizontalEstimates.DangerousGetRowSpan(y)[x]) + ((1 - horizontalWeight) * line.Estimates[y]);

                // Equation 4-9, with the difference taken as green minus red or blue.
                green.DangerousGetRowSpan(y)[x] = samples[y] + difference;
            }
        }
    }

    // Section V.A: red at a blue photosite and blue at a red one. The primary difference signal at the four diagonal
    // neighbours, which all measured the wanted colour, is averaged (equation 5-1), and the missing value is the
    // green minus it (5-2).
    private static void InterpolateChromaAtChroma(RawRgbPlanes planes, CfaPattern pattern, CancellationToken cancellationToken)
    {
        int width = planes.Width;
        int height = planes.Height;
        Buffer2D<float> green = planes.Plane(Green);
        for (int y = 0; y < height; y++)
        {
            ThrowIfCancelled(y, cancellationToken);

            int first = pattern.ColorAt(y, 0) == CfaColor.Green ? 1 : 0;
            CfaColor here = pattern.ColorAt(y, first);
            Buffer2D<float> wantedPlane = planes.Plane(here == CfaColor.Red ? Blue : Red);
            Span<float> wanted = wantedPlane.DangerousGetRowSpan(y);

            int above = RawEdge.Mirror(y - 1, height);
            int below = RawEdge.Mirror(y + 1, height);
            ReadOnlySpan<float> g = green.DangerousGetRowSpan(y);
            ReadOnlySpan<float> gAbove = green.DangerousGetRowSpan(above);
            ReadOnlySpan<float> gBelow = green.DangerousGetRowSpan(below);
            ReadOnlySpan<float> aboveRow = wantedPlane.DangerousGetRowSpan(above);
            ReadOnlySpan<float> belowRow = wantedPlane.DangerousGetRowSpan(below);

            for (int x = first; x < width; x += 2)
            {
                int left = RawEdge.Mirror(x - 1, width);
                int right = RawEdge.Mirror(x + 1, width);
                float difference = (gAbove[left] - aboveRow[left])
                    + (gAbove[right] - aboveRow[right])
                    + (gBelow[left] - belowRow[left])
                    + (gBelow[right] - belowRow[right]);
                wanted[x] = g[x] - (difference / 4);
            }
        }
    }

    // Section V.B: red and blue at a green photosite. Its four nearest neighbours are red or blue photosites, each
    // now with both colours, and the average of their green-minus-red (or blue) differences gives equation 5-3.
    private static void InterpolateChromaAtGreen(RawRgbPlanes planes, CfaPattern pattern, CancellationToken cancellationToken)
    {
        int width = planes.Width;
        int height = planes.Height;
        Buffer2D<float> green = planes.Plane(Green);
        for (int y = 0; y < height; y++)
        {
            ThrowIfCancelled(y, cancellationToken);

            int first = pattern.ColorAt(y, 0) == CfaColor.Green ? 0 : 1;
            int above = RawEdge.Mirror(y - 1, height);
            int below = RawEdge.Mirror(y + 1, height);
            ReadOnlySpan<float> g = green.DangerousGetRowSpan(y);
            ReadOnlySpan<float> gAbove = green.DangerousGetRowSpan(above);
            ReadOnlySpan<float> gBelow = green.DangerousGetRowSpan(below);

            for (int channel = Red; channel <= Blue; channel += Blue - Red)
            {
                Buffer2D<float> plane = planes.Plane(channel);
                Span<float> row = plane.DangerousGetRowSpan(y);
                ReadOnlySpan<float> rowAbove = plane.DangerousGetRowSpan(above);
                ReadOnlySpan<float> rowBelow = plane.DangerousGetRowSpan(below);

                for (int x = first; x < width; x += 2)
                {
                    int left = RawEdge.Mirror(x - 1, width);
                    int right = RawEdge.Mirror(x + 1, width);
                    float difference = (gAbove[x] - rowAbove[x])
                        + (gBelow[x] - rowBelow[x])
                        + (g[left] - row[left])
                        + (g[right] - row[right]);
                    row[x] = g[x] - (difference / 4);
                }
            }
        }
    }

    private static int ChromaPlane(CfaColor color) => color == CfaColor.Red ? Red : Blue;

    private static float[] CreateKernel()
    {
        // Equation 3-5, normalised so that a constant signal passes unchanged.
        var kernel = new float[(2 * L) + 1];
        float sum = 0;
        for (int k = -L; k <= L; k++)
        {
            kernel[k + L] = MathF.Exp(-(k * k) / (2 * Sigma * Sigma));
            sum += kernel[k + L];
        }

        for (int i = 0; i < kernel.Length; i++)
        {
            kernel[i] /= sum;
        }

        return kernel;
    }

    private static void ThrowIfCancelled(int index, CancellationToken cancellationToken)
    {
        if (index % RowBand == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    // One row or column of the mosaic, cut to the photosites it holds. Red or blue photosites sit at every other
    // place, starting at the chroma parity; the rest are green.
    private readonly ref struct Line
    {
        public const int Floats = 5;

        private readonly Span<float> samples;
        private readonly Span<float> differences;
        private readonly Span<float> smoothed;
        private readonly Span<float> estimates;
        private readonly Span<float> variances;

        public Line(Span<float> memory, int capacity)
        {
            this.samples = memory.Slice(0, capacity);
            this.differences = memory.Slice(capacity, capacity);
            this.smoothed = memory.Slice(2 * capacity, capacity);
            this.estimates = memory.Slice(3 * capacity, capacity);
            this.variances = memory.Slice(4 * capacity, capacity);
        }

        public ReadOnlySpan<float> Estimates => this.estimates;

        public ReadOnlySpan<float> Variances => this.variances;

        public Span<float> Samples(int length) => this.samples.Slice(0, length);

        /// <summary>
        /// Estimates the primary difference signal, green minus red or blue, at each red or blue photosite of the
        /// line, and the variance of the estimate's error.
        /// </summary>
        public void Estimate(int length, int chromaParity)
        {
            ReadOnlySpan<float> s = this.samples;

            // Equations 2-2 to 2-5: the second-order Laplacian interpolation of the colour that is missing at i,
            // from its two neighbours along the line, is the same expression for green and for red or blue.
            // Equation 2-6 turns it into an observation y of the difference.
            for (int i = 0; i < length; i++)
            {
                float interpolated = ((s[RawEdge.Mirror(i - 1, length)] + s[RawEdge.Mirror(i + 1, length)]) / 2)
                    + (((2 * s[i]) - s[RawEdge.Mirror(i - 2, length)] - s[RawEdge.Mirror(i + 2, length)]) / 4);
                this.differences[i] = (i & 1) == chromaParity ? interpolated - s[i] : s[i] - interpolated;
            }

            // Equation 3-4: the low-pass output y_s.
            for (int i = 0; i < length; i++)
            {
                float sum = 0;
                for (int k = -L; k <= L; k++)
                {
                    sum += Kernel[k + L] * this.differences[RawEdge.Mirror(i + k, length)];
                }

                this.smoothed[i] = sum;
            }

            for (int i = chromaParity; i < length; i += 2)
            {
                // Equations 3-7, 3-8 and 3-10 over the window of 2L + 1 places centred on i.
                float mean = 0;
                for (int k = -L; k <= L; k++)
                {
                    mean += this.smoothed[RawEdge.Mirror(i + k, length)];
                }

                mean /= (2 * L) + 1;

                float signal = 0;
                float noise = 0;
                for (int k = -L; k <= L; k++)
                {
                    int index = RawEdge.Mirror(i + k, length);
                    float deviation = this.smoothed[index] - mean;
                    float residual = this.differences[index] - this.smoothed[index];
                    signal += deviation * deviation;
                    noise += residual * residual;
                }

                signal /= (2 * L) + 1;
                noise /= (2 * L) + 1;

                // Equation 2-12, and the variance of its error from equation 3-11. The authors' copy of the paper prints
                // 3-11 without the square on the signal variance in the numerator, which is a misprint: the error of 2-12
                // is signal - signal^2 / (signal + noise). Without noise or without signal the estimate is the local mean.
                float total = signal + noise;
                float gain = total > 0 ? signal / total : 0;
                this.estimates[i] = mean + (gain * (this.differences[i] - mean));
                this.variances[i] = total > 0 ? signal * noise / total : 0;
            }
        }
    }
}
