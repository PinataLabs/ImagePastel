// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Reads a Canon CR2 file into its raw mosaic.
/// </summary>
internal sealed class Cr2DecoderCore : IImageDecoderInternals
{
    // The raw mosaic is one 16-bit value per photosite.
    private const int MosaicBitsPerPixel = 16;

    public Cr2DecoderCore(Configuration configuration)
        => this.Configuration = configuration ?? Configuration.Default;

    /// <inheritdoc/>
    public Configuration Configuration { get; }

    /// <inheritdoc/>
    public Size Dimensions { get; private set; }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using RawMosaic mosaic = this.DecodeMosaic(stream, cancellationToken);

        Buffer2D<ushort> samples = mosaic.Samples;
        var image = new Image<TPixel>(this.Configuration, samples.Width, samples.Height, new ImageMetadata());
        Buffer2D<TPixel> pixels = image.GetRootFramePixelBuffer();
        PixelOperations<TPixel> operations = PixelOperations<TPixel>.Instance;
        for (int y = 0; y < samples.Height; y++)
        {
            ReadOnlySpan<L16> row = MemoryMarshal.Cast<ushort, L16>(samples.DangerousGetRowSpan(y));
            operations.FromL16(this.Configuration, row, pixels.DangerousGetRowSpan(y));
        }

        return image;
    }

    /// <inheritdoc/>
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        Cr2Container container = Cr2Container.Read(stream, this.Configuration.MemoryAllocator);
        Rectangle activeArea = container.SensorInfo.ActiveArea;
        this.Dimensions = activeArea.Size;

        return new ImageInfo(new PixelTypeInfo(MosaicBitsPerPixel), activeArea.Width, activeArea.Height, new ImageMetadata());
    }

    /// <summary>
    /// Reads the raw mosaic of a CR2 file.
    /// </summary>
    /// <param name="stream">The stream, whose start is the start of the file.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The raw mosaic. The caller disposes it.</returns>
    /// <exception cref="InvalidImageContentException">The file is not a valid CR2 file.</exception>
    /// <exception cref="InvalidMemoryOperationException">The sensor has more than 2^28 photosites.</exception>
    /// <exception cref="NotSupportedException">The file is an sRAW or mRAW file.</exception>
    public RawMosaic DecodeMosaic(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        Cr2Container container = Cr2Container.Read(stream, this.Configuration.MemoryAllocator);
        Size sensor = container.SensorInfo.SensorSize;
        this.Dimensions = sensor;

        long photosites = (long)sensor.Width * sensor.Height;
        if (photosites > Cr2Constants.MaxMosaicPixels)
        {
            throw new InvalidMemoryOperationException(
                $"The CR2 sensor of {sensor.Width}x{sensor.Height} exceeds {Cr2Constants.MaxMosaicPixels} photosites.");
        }

        using LosslessJpegFrame frame = DecodeRawStrip(this.Configuration, stream, container, cancellationToken);
        CheckFrame(frame, container.Slices, sensor);

        Buffer2D<ushort> samples = this.Configuration.MemoryAllocator.Allocate2D<ushort>(sensor.Width, sensor.Height);
        try
        {
            Unslice(frame.Samples, container.Slices, samples, cancellationToken);
            DropLeadingSamples(samples, container.LeadingSampleCount);

            Rectangle activeArea = container.SensorInfo.ActiveArea;
            CfaBlackLevel blackLevel = Cr2BlackLevel.Measure(samples, container.SensorInfo);

            // The lossless JPEG's precision is the most the file says about the white level: no sample
            // can be higher.
            int whiteLevel = (1 << frame.Precision) - 1;

            return new RawMosaic(samples, activeArea, container.CfaPattern, blackLevel, whiteLevel);
        }
        catch
        {
            samples.Dispose();
            throw;
        }
    }

    private static LosslessJpegFrame DecodeRawStrip(Configuration configuration, BufferedReadStream stream, Cr2Container container, CancellationToken cancellationToken)
    {
        stream.Position = container.RawStripOffset;
        LosslessJpegFrame frame;
        try
        {
            frame = LosslessScanDecoder.DecodeFrame(configuration, stream, cancellationToken);
        }
        catch (NotSupportedException ex)
        {
            throw new InvalidImageContentException("CR2 raw strip is not a Huffman-coded lossless JPEG (SOF3).", ex);
        }

        // A mosaic padded with zeros would develop into a plausible but wrong image, so a short strip is an
        // error. The decoder stops reading at the end-of-image marker, so reading past the strip means the
        // strip ended first.
        if (frame is null || !frame.IsComplete || stream.Position > container.RawStripOffset + container.RawStripLength)
        {
            frame?.Dispose();
            throw new InvalidImageContentException("CR2 raw strip ends before its lossless JPEG does.");
        }

        return frame;
    }

    private static void CheckFrame(LosslessJpegFrame frame, Cr2Slices slices, Size sensor)
    {
        // sRAW and mRAW files code three YCbCr components with subsampled chroma, where a raw mosaic has
        // two or four components of the same size (tests/Images/Input/Cr2/README.md, the samples table).
        if (frame.Components.Length == 3)
        {
            throw new NotSupportedException("CR2 sRAW and mRAW files are not supported yet.");
        }

        if (frame.SamplesPerMcu != frame.Components.Length)
        {
            throw new InvalidImageContentException("CR2 raw mosaic has subsampled lossless JPEG components.");
        }

        // The 5D Mark IV samples settle what must agree: their frame is 13760 samples wide and 2272 lines
        // high for a 6880x4544 sensor, with two slices of 3440. So the frame holds as many samples as the
        // sensor has photosites, in any shape, and the slices tile the sensor's width.
        if ((long)frame.Samples.Width * frame.Samples.Height != (long)sensor.Width * sensor.Height)
        {
            throw new InvalidImageContentException(
                $"CR2 lossless JPEG frame of {frame.Width}x{frame.Height} with {frame.Components.Length} components does not hold the photosites of the {sensor.Width}x{sensor.Height} sensor.");
        }

        if (slices.LastWidth == 0 || (slices.LeadingCount > 0 && slices.LeadingWidth == 0) || slices.TotalWidth != sensor.Width)
        {
            throw new InvalidImageContentException(
                $"CR2 slices ({slices.LeadingCount} of {slices.LeadingWidth}, then {slices.LastWidth}) do not tile the sensor width of {sensor.Width}.");
        }
    }

    /// <summary>
    /// Moves the decoded samples to their places on the sensor. The lossless JPEG is one run of samples:
    /// every row of the first slice, then every row of the next slice to its right.
    /// </summary>
    private static void Unslice(Buffer2D<ushort> decoded, Cr2Slices slices, Buffer2D<ushort> sensor, CancellationToken cancellationToken)
    {
        int decodedRow = 0;
        int decodedColumn = 0;
        int left = 0;
        for (int slice = 0; slice < slices.Count; slice++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int width = slices.WidthOf(slice);
            for (int y = 0; y < sensor.Height; y++)
            {
                Span<ushort> destination = sensor.DangerousGetRowSpan(y).Slice(left, width);
                while (!destination.IsEmpty)
                {
                    ReadOnlySpan<ushort> source = decoded.DangerousGetRowSpan(decodedRow).Slice(decodedColumn);
                    int count = Math.Min(source.Length, destination.Length);
                    source.Slice(0, count).CopyTo(destination);
                    destination = destination.Slice(count);

                    decodedColumn += count;
                    if (decodedColumn == decoded.Width)
                    {
                        decodedColumn = 0;
                        decodedRow++;
                    }
                }
            }

            left += width;
        }
    }

    /// <summary>
    /// Moves every sample back by <paramref name="count"/> places in row order, so that the sample after
    /// the leading ones is the sensor's first photosite. The places left at the end are zero.
    /// </summary>
    private static void DropLeadingSamples(Buffer2D<ushort> sensor, int count)
    {
        if (count == 0)
        {
            return;
        }

        for (int y = 0; y < sensor.Height; y++)
        {
            Span<ushort> row = sensor.DangerousGetRowSpan(y);
            row.Slice(count).CopyTo(row);

            Span<ushort> end = row.Slice(row.Length - count);
            if (y + 1 < sensor.Height)
            {
                sensor.DangerousGetRowSpan(y + 1).Slice(0, count).CopyTo(end);
            }
            else
            {
                end.Clear();
            }
        }
    }
}
