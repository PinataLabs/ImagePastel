// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Runtime.CompilerServices;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;

/// <summary>
/// One component of a <see cref="LosslessJpegFrame"/>.
/// </summary>
internal sealed class LosslessJpegComponent
{
    // For each sample position on a component line, the column that holds it in a row of
    // LosslessJpegFrame.Samples when the line is the first of its MCU. The table covers whole MCUs.
    private readonly int[] sampleColumns;

    public LosslessJpegComponent(byte id, int horizontalSamplingFactor, int verticalSamplingFactor, int width, int height, int[] sampleColumns)
    {
        this.Id = id;
        this.HorizontalSamplingFactor = horizontalSamplingFactor;
        this.VerticalSamplingFactor = verticalSamplingFactor;
        this.Width = width;
        this.Height = height;
        this.sampleColumns = sampleColumns;
    }

    /// <summary>
    /// Gets the component identifier from the frame header.
    /// </summary>
    public byte Id { get; }

    /// <summary>
    /// Gets the horizontal sampling factor: the number of samples per line the component has in each MCU.
    /// </summary>
    public int HorizontalSamplingFactor { get; }

    /// <summary>
    /// Gets the vertical sampling factor: the number of lines the component has in each MCU.
    /// </summary>
    public int VerticalSamplingFactor { get; }

    /// <summary>
    /// Gets the number of samples per line of the component.
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// Gets the number of lines of the component.
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// Gets the number of sample positions on a component line, counting the ones that only complete the last
    /// MCU of the line. It can be more than <see cref="Width"/>.
    /// </summary>
    public int PaddedWidth => this.sampleColumns.Length;

    /// <summary>
    /// Gets the row of <see cref="LosslessJpegFrame.Samples"/> that holds a line of the component.
    /// </summary>
    /// <param name="line">The line of the component.</param>
    /// <returns>The MCU row.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    public int McuRowOfLine(int line) => line / this.VerticalSamplingFactor;

    /// <summary>
    /// Gets the position of a component line within its MCU.
    /// </summary>
    /// <param name="line">The line of the component.</param>
    /// <returns>The line within the MCU, from 0 to <see cref="VerticalSamplingFactor"/> - 1.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    public int LineInMcu(int line) => line % this.VerticalSamplingFactor;

    /// <summary>
    /// Gets how far the samples of a line sit from the samples of the first line of the MCU, in columns of
    /// the MCU row.
    /// </summary>
    /// <param name="lineInMcu">The line within the MCU.</param>
    /// <returns>The column offset to pass to <see cref="SampleColumn"/>.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    public int ColumnOffsetOfLine(int lineInMcu) => lineInMcu * this.HorizontalSamplingFactor;

    /// <summary>
    /// Gets the column offset of the line above a line. The line above the first line of an MCU is the last
    /// line of the MCU row above.
    /// </summary>
    /// <param name="lineInMcu">The line within the MCU.</param>
    /// <returns>The column offset of the line above, within its own MCU row.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    public int ColumnOffsetOfLineAbove(int lineInMcu)
        => this.ColumnOffsetOfLine(lineInMcu > 0 ? lineInMcu - 1 : this.VerticalSamplingFactor - 1);

    /// <summary>
    /// Gets the column of an MCU row of <see cref="LosslessJpegFrame.Samples"/> that holds a sample.
    /// </summary>
    /// <param name="x">The sample position on the component line.</param>
    /// <param name="columnOffset">The column offset of the line, from <see cref="ColumnOffsetOfLine"/>.</param>
    /// <returns>The column.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    public int SampleColumn(int x, int columnOffset) => this.sampleColumns[x] + columnOffset;
}
