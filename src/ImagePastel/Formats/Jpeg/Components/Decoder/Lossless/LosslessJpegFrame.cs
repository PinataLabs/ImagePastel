// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;

/// <summary>
/// A decoded lossless JPEG frame (ITU T.81 process 14, SOF3): the frame header and the samples as the scans
/// coded them, with no scaling and no colour handling.
/// </summary>
internal sealed class LosslessJpegFrame : IDisposable
{
    /// <summary>
    /// The largest sample buffer a frame header may ask for.
    /// </summary>
    public const long MaxSamples = 1L << 28;

    /// <summary>
    /// Initializes a new instance of the <see cref="LosslessJpegFrame"/> class and allocates its samples.
    /// </summary>
    /// <param name="allocator">The allocator of the sample buffer.</param>
    /// <param name="frame">The parsed frame header.</param>
    /// <param name="prediction">Which samples of a component with more than one line in an MCU predict from each other.</param>
    /// <exception cref="InvalidMemoryOperationException">The frame needs more than <see cref="MaxSamples"/> samples.</exception>
    public LosslessJpegFrame(MemoryAllocator allocator, JpegFrame frame, LosslessPrediction prediction = LosslessPrediction.ComponentLines)
    {
        this.Width = frame.PixelWidth;
        this.Height = frame.PixelHeight;
        this.Precision = frame.Precision;

        int maxH = 1;
        int maxV = 1;
        int samplesPerMcu = 0;
        foreach (JpegComponent component in frame.Components)
        {
            maxH = Math.Max(maxH, component.HorizontalSamplingFactor);
            maxV = Math.Max(maxV, component.VerticalSamplingFactor);
            samplesPerMcu += component.HorizontalSamplingFactor * component.VerticalSamplingFactor;
        }

        // ITU T.81 A.2.3: an MCU holds Hi x Vi data units of each component, and in a lossless frame
        // the data unit is one sample (H.1.1).
        this.SamplesPerMcu = samplesPerMcu;
        this.McusPerLine = DivideCeil(this.Width, maxH);
        this.McusPerColumn = DivideCeil(this.Height, maxV);

        if ((long)this.McusPerLine * samplesPerMcu * this.McusPerColumn > MaxSamples)
        {
            throw new InvalidMemoryOperationException(
                $"Lossless JPEG frame of {this.Width}x{this.Height} with {frame.ComponentCount} components exceeds {MaxSamples} samples.");
        }

        this.Components = new LosslessJpegComponent[frame.ComponentCount];
        int mcuOffset = 0;
        for (int i = 0; i < this.Components.Length; i++)
        {
            JpegComponent component = frame.Components[i];
            int h = component.HorizontalSamplingFactor;
            int v = component.VerticalSamplingFactor;

            // ITU T.81 A.1.1: component dimensions are ceil(X * Hi / Hmax) by ceil(Y * Vi / Vmax).
            int width = DivideCeil(this.Width * h, maxH);
            int height = DivideCeil(this.Height * v, maxV);
            if (prediction == LosslessPrediction.CodedOrder)
            {
                // The samples of an MCU keep their places in the buffer, so only their neighbours change.
                h *= v;
                v = 1;
                width = this.McusPerLine * h;
                height = this.McusPerColumn;
            }

            int[] sampleColumns = new int[this.McusPerLine * h];
            for (int x = 0; x < sampleColumns.Length; x++)
            {
                sampleColumns[x] = ((x / h) * samplesPerMcu) + mcuOffset + (x % h);
            }

            this.Components[i] = new LosslessJpegComponent(component.Id, h, v, width, height, sampleColumns);

            mcuOffset += h * v;
        }

        this.Samples = allocator.Allocate2D<ushort>(this.McusPerLine * samplesPerMcu, this.McusPerColumn, AllocationOptions.Clean);
    }

    /// <summary>
    /// Gets or sets what was read of the stream that holds the frame.
    /// </summary>
    public JpegReadCounts ReadCounts { get; set; }

    /// <summary>
    /// Gets the number of samples per line of the frame.
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// Gets the number of lines of the frame.
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// Gets the sample precision in bits, from 2 to 16.
    /// </summary>
    public int Precision { get; }

    /// <summary>
    /// Gets the components in frame header order.
    /// </summary>
    public LosslessJpegComponent[] Components { get; }

    /// <summary>
    /// Gets the number of MCUs in each row of <see cref="Samples"/>.
    /// </summary>
    public int McusPerLine { get; }

    /// <summary>
    /// Gets the number of MCU rows, which is the height of <see cref="Samples"/>.
    /// </summary>
    public int McusPerColumn { get; }

    /// <summary>
    /// Gets the number of samples in one MCU, over all components.
    /// </summary>
    public int SamplesPerMcu { get; }

    /// <summary>
    /// Gets the samples in MCU order: each row is one MCU row, and each MCU holds every component in frame
    /// order, a component's samples line by line. When every component has sampling factors of 1x1, a row is
    /// one image line with the components interleaved. A scan of a single component fills that component's
    /// places in the same layout. The values are the decoder output of ITU T.81 H.2.2, not scaled up from
    /// <see cref="Precision"/> bits. Samples that only complete an MCU past a component's edge are undefined.
    /// </summary>
    public Buffer2D<ushort> Samples { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the scans coded every sample of every component. When it is
    /// false, the entropy-coded data ended early or a component has no scan, and the samples that were not
    /// coded are zero.
    /// </summary>
    public bool IsComplete { get; internal set; }

    /// <summary>
    /// Copies one line of a component out of <see cref="Samples"/>.
    /// </summary>
    /// <param name="componentIndex">The index of the component in <see cref="Components"/>.</param>
    /// <param name="y">The line of the component.</param>
    /// <param name="destination">Receives the line. Its length is at least the component's width.</param>
    public void CopyComponentRow(int componentIndex, int y, Span<ushort> destination)
    {
        LosslessJpegComponent component = this.Components[componentIndex];
        Span<ushort> mcuRow = this.GetMcuRow(component.McuRowOfLine(y));
        int columnOffset = component.ColumnOffsetOfLine(component.LineInMcu(y));
        for (int x = 0; x < component.Width; x++)
        {
            destination[x] = mcuRow[component.SampleColumn(x, columnOffset)];
        }
    }

    /// <summary>
    /// Gets one MCU row of <see cref="Samples"/>.
    /// </summary>
    /// <param name="row">The MCU row, from 0 to <see cref="McusPerColumn"/> - 1.</param>
    /// <returns>The row.</returns>
    public Span<ushort> GetMcuRow(int row) => this.Samples.DangerousGetRowSpan(row);

    /// <summary>
    /// Gets the MCU row above a row of <see cref="Samples"/>.
    /// </summary>
    /// <param name="row">The MCU row.</param>
    /// <returns>The row above, or an empty span for the first row.</returns>
    public Span<ushort> GetMcuRowAbove(int row) => row > 0 ? this.Samples.DangerousGetRowSpan(row - 1) : default;

    /// <inheritdoc/>
    public void Dispose() => this.Samples.Dispose();

    private static int DivideCeil(int value, int divisor) => (value + divisor - 1) / divisor;
}
