// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// The image an sRAW or mRAW file stores, the size of its sensor: luma for every pixel, and two colour
/// differences for every second pixel of every line (sRAW) or of every second line (mRAW). The values are
/// the file's own, with no level subtracted.
/// </summary>
internal sealed class Cr2YccImage : IDisposable
{
    private const int RowBand = 32;

    /// <summary>
    /// Initializes a new instance of the <see cref="Cr2YccImage"/> class, which owns the planes.
    /// </summary>
    /// <param name="luma">The luma plane.</param>
    /// <param name="cb">The blue difference, half as wide as <paramref name="luma"/>.</param>
    /// <param name="cr">The red difference, the size of <paramref name="cb"/>.</param>
    public Cr2YccImage(Buffer2D<ushort> luma, Buffer2D<ushort> cb, Buffer2D<ushort> cr)
    {
        this.Luma = luma;
        this.Cb = cb;
        this.Cr = cr;
        this.ChromaRowStep = luma.Height / cb.Height;
    }

    public Buffer2D<ushort> Luma { get; }

    public Buffer2D<ushort> Cb { get; }

    public Buffer2D<ushort> Cr { get; }

    /// <summary>
    /// Gets the number of luma lines for each line of the colour differences: 1 for sRAW, 2 for mRAW.
    /// </summary>
    public int ChromaRowStep { get; }

    /// <summary>
    /// Takes the planes out of a decoded lossless JPEG frame.
    /// </summary>
    /// <remarks>
    /// The frame is one run of MCUs, each holding its luma samples and then the two colour differences. The
    /// slices cut that run as they cut a mosaic: every MCU row of the first slice, then every MCU row of
    /// the next slice to its right, with the slice widths counted in samples. The four sRAW and mRAW
    /// samples settle it: read this way, every sample equals what LibRaw 0.22.3's
    /// <c>dcraw_emu -dsrawrgb2</c> writes (build/cr2-sraw.py).
    /// </remarks>
    /// <param name="frame">The frame of the raw strip.</param>
    /// <param name="slices">The slices.</param>
    /// <param name="sensor">The size of the sensor, which the caller has checked against the pixel cap.</param>
    /// <param name="kind">The kind of image the frame header names: sRAW or mRAW.</param>
    /// <param name="allocator">The allocator of the planes.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The image. The caller disposes it.</returns>
    /// <exception cref="InvalidImageContentException">The frame or the slices do not fit the sensor.</exception>
    public static Cr2YccImage Read(
        LosslessJpegFrame frame,
        Cr2Slices slices,
        Size sensor,
        Cr2RawKind kind,
        MemoryAllocator allocator,
        CancellationToken cancellationToken)
    {
        const int lumaColumns = 2;
        int lumaRows = kind == Cr2RawKind.MRaw ? 2 : 1;
        int lumaSamples = lumaColumns * lumaRows;
        int mcuSamples = lumaSamples + 2;

        // The strip is parsed twice, once for its header alone, so the decoded frame is checked on its own.
        LosslessJpegComponent[] components = frame.Components;
        if (components.Length != 3
            || components[0].HorizontalSamplingFactor * components[0].VerticalSamplingFactor != lumaSamples
            || components[1].HorizontalSamplingFactor * components[1].VerticalSamplingFactor != 1
            || components[2].HorizontalSamplingFactor * components[2].VerticalSamplingFactor != 1)
        {
            throw new InvalidImageContentException("CR2 sRAW or mRAW image is not luma with two colour differences at half its width.");
        }

        // On all four samples the frame is the size of the sensor. A sensor of odd width, or of odd height
        // in an mRAW file, cannot be: an MCU covers two pixels, or two by two.
        if (frame.Width != sensor.Width || frame.Height != sensor.Height
            || frame.McusPerLine * lumaColumns != sensor.Width || frame.McusPerColumn * lumaRows != sensor.Height)
        {
            throw new InvalidImageContentException(
                $"CR2 lossless JPEG frame of {frame.Width}x{frame.Height} does not hold whole pixel groups of the {sensor.Width}x{sensor.Height} sensor.");
        }

        Buffer2D<ushort> decoded = frame.Samples;
        if (slices.LastWidth == 0 || (slices.LeadingCount > 0 && slices.LeadingWidth == 0) || slices.TotalWidth != decoded.Width
            || (slices.LeadingCount > 0 && slices.LeadingWidth % mcuSamples != 0) || slices.LastWidth % mcuSamples != 0)
        {
            throw new InvalidImageContentException(
                $"CR2 slices ({slices.LeadingCount} of {slices.LeadingWidth}, then {slices.LastWidth}) do not tile the {decoded.Width} samples of a row in whole groups of {mcuSamples}.");
        }

        Buffer2D<ushort> luma = null;
        Buffer2D<ushort> cb = null;
        Buffer2D<ushort> cr = null;
        try
        {
            luma = allocator.Allocate2D<ushort>(sensor.Width, sensor.Height);
            cb = allocator.Allocate2D<ushort>(frame.McusPerLine, frame.McusPerColumn);
            cr = allocator.Allocate2D<ushort>(frame.McusPerLine, frame.McusPerColumn);

            int decodedRow = 0;
            int decodedColumn = 0;
            ReadOnlySpan<ushort> source = decoded.DangerousGetRowSpan(0);
            int left = 0;
            for (int slice = 0; slice < slices.Count; slice++)
            {
                int mcus = slices.WidthOf(slice) / mcuSamples;
                for (int row = 0; row < frame.McusPerColumn; row++)
                {
                    if (row % RowBand == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    Span<ushort> first = luma.DangerousGetRowSpan(row * lumaRows).Slice(left * lumaColumns, mcus * lumaColumns);
                    Span<ushort> second = lumaRows == 2 ? luma.DangerousGetRowSpan((row * lumaRows) + 1).Slice(left * lumaColumns, mcus * lumaColumns) : default;
                    Span<ushort> cbRow = cb.DangerousGetRowSpan(row).Slice(left, mcus);
                    Span<ushort> crRow = cr.DangerousGetRowSpan(row).Slice(left, mcus);
                    for (int mcu = 0; mcu < mcus; mcu++)
                    {
                        ReadOnlySpan<ushort> samples = source.Slice(decodedColumn, mcuSamples);
                        first[mcu * lumaColumns] = samples[0];
                        first[(mcu * lumaColumns) + 1] = samples[1];
                        if (lumaRows == 2)
                        {
                            second[mcu * lumaColumns] = samples[2];
                            second[(mcu * lumaColumns) + 1] = samples[3];
                        }

                        cbRow[mcu] = samples[lumaSamples];
                        crRow[mcu] = samples[lumaSamples + 1];

                        decodedColumn += mcuSamples;
                        if (decodedColumn == decoded.Width && ++decodedRow < decoded.Height)
                        {
                            decodedColumn = 0;
                            source = decoded.DangerousGetRowSpan(decodedRow);
                        }
                    }
                }

                left += mcus;
            }

            return new Cr2YccImage(luma, cb, cr);
        }
        catch
        {
            luma?.Dispose();
            cb?.Dispose();
            cr?.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Luma.Dispose();
        this.Cb.Dispose();
        this.Cr.Dispose();
    }
}
