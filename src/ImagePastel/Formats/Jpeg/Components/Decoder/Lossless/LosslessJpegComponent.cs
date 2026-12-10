// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;

/// <summary>
/// One component of a <see cref="LosslessJpegFrame"/>.
/// </summary>
internal sealed class LosslessJpegComponent
{
    public LosslessJpegComponent(byte id, int horizontalSamplingFactor, int verticalSamplingFactor, int width, int height, int[] sampleColumns)
    {
        this.Id = id;
        this.HorizontalSamplingFactor = horizontalSamplingFactor;
        this.VerticalSamplingFactor = verticalSamplingFactor;
        this.Width = width;
        this.Height = height;
        this.SampleColumns = sampleColumns;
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
    /// Gets, for each sample position on a component line, the column that holds it in a row of
    /// <see cref="LosslessJpegFrame.Samples"/> when the line is the first of its MCU. Each later line of
    /// the MCU sits <see cref="HorizontalSamplingFactor"/> columns further on. The table covers whole MCUs,
    /// so it can be longer than <see cref="Width"/>.
    /// </summary>
    public int[] SampleColumns { get; }
}
