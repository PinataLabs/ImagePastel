// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.CompilerServices;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Processing.Processors.Transforms;

/// <summary>
/// Provides methods that allow the rotating of images.
/// </summary>
/// <typeparam name="TPixel">The pixel format.</typeparam>
internal class RotateProcessor<TPixel> : AffineTransformProcessor<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    private readonly float degrees;

    /// <summary>
    /// Initializes a new instance of the <see cref="RotateProcessor{TPixel}"/> class.
    /// </summary>
    /// <param name="configuration">The configuration which allows altering default behaviour or extending the library.</param>
    /// <param name="definition">The <see cref="RotateProcessor"/> defining the processor parameters.</param>
    /// <param name="source">The source <see cref="Image{TPixel}"/> for the current processor instance.</param>
    /// <param name="sourceRectangle">The source area to process for the current processor instance.</param>
    public RotateProcessor(Configuration configuration, RotateProcessor definition, Image<TPixel> source, Rectangle sourceRectangle)
        : base(configuration, definition, source, sourceRectangle)
        => this.degrees = definition.Degrees;

    /// <inheritdoc/>
    protected override void OnFrameApply(ImageFrame<TPixel> source, ImageFrame<TPixel> destination)
    {
        if (this.OptimizedApply(source, destination, this.Configuration))
        {
            return;
        }

        base.OnFrameApply(source, destination);
    }

    /// <inheritdoc/>
    protected override void AfterImageApply(Image<TPixel> destination)
    {
        if (RotateProcessor.IsRightAngle(this.degrees, 0))
        {
            // No need to do anything so return.
            return;
        }

        destination.Metadata.ExifProfile?.RemoveValue(ExifTag.Orientation);
        RemoveFrameOrientation(destination);

        base.AfterImageApply(destination);
    }

    /// <inheritdoc/>
    private protected override void AfterExecute()
    {
        if (!RotateProcessor.IsRightAngle(this.degrees, 0))
        {
            RemoveFrameOrientation(this.Source);
        }
    }

    private static void RemoveFrameOrientation(Image<TPixel> image)
    {
        foreach (ImageFrame<TPixel> frame in image.Frames)
        {
            frame.Metadata.ExifProfile?.RemoveValue(ExifTag.Orientation);
        }
    }

    /// <summary>
    /// Rotates the images with an optimized method when the angle is 90, 180 or 270 degrees.
    /// </summary>
    /// <param name="source">The source image.</param>
    /// <param name="destination">The destination image.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>
    /// The <see cref="bool" />
    /// </returns>
    private bool OptimizedApply(
        ImageFrame<TPixel> source,
        ImageFrame<TPixel> destination,
        Configuration configuration)
    {
        if (RotateProcessor.IsRightAngle(this.degrees, 0))
        {
            // The destination will be blank here so copy all the pixel data over
            source.GetPixelMemoryGroup().CopyTo(destination.GetPixelMemoryGroup());
            return true;
        }

        if (RotateProcessor.IsRightAngle(this.degrees, 90))
        {
            this.Rotate90(source, destination, configuration);
            return true;
        }

        if (RotateProcessor.IsRightAngle(this.degrees, 180))
        {
            this.Rotate180(source, destination, configuration);
            return true;
        }

        if (RotateProcessor.IsRightAngle(this.degrees, 270))
        {
            this.Rotate270(source, destination, configuration);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Rotates the image 180 degrees clockwise at the centre point.
    /// </summary>
    /// <param name="source">The source image.</param>
    /// <param name="destination">The destination image.</param>
    /// <param name="configuration">The configuration.</param>
    private void Rotate180(ImageFrame<TPixel> source, ImageFrame<TPixel> destination, Configuration configuration)
    {
        var operation = new Rotate180RowOperation(source.Width, source.Height, source.PixelBuffer, destination.PixelBuffer);
        ParallelRowIterator.IterateRows(
            configuration,
            source.Bounds(),
            in operation);
    }

    /// <summary>
    /// Rotates the image 270 degrees clockwise at the centre point.
    /// </summary>
    /// <param name="source">The source image.</param>
    /// <param name="destination">The destination image.</param>
    /// <param name="configuration">The configuration.</param>
    private void Rotate270(ImageFrame<TPixel> source, ImageFrame<TPixel> destination, Configuration configuration)
    {
        var operation = new Rotate270RowIntervalOperation(destination.Bounds(), source.Width, source.Height, source.PixelBuffer, destination.PixelBuffer);
        ParallelRowIterator.IterateRowIntervals(
            configuration,
            source.Bounds(),
            in operation);
    }

    /// <summary>
    /// Rotates the image 90 degrees clockwise at the centre point.
    /// </summary>
    /// <param name="source">The source image.</param>
    /// <param name="destination">The destination image.</param>
    /// <param name="configuration">The configuration.</param>
    private void Rotate90(ImageFrame<TPixel> source, ImageFrame<TPixel> destination, Configuration configuration)
    {
        var operation = new Rotate90RowOperation(destination.Bounds(), source.Width, source.Height, source.PixelBuffer, destination.PixelBuffer);
        ParallelRowIterator.IterateRows(
            configuration,
            source.Bounds(),
            in operation);
    }

    private readonly struct Rotate180RowOperation : IRowOperation
    {
        private readonly int width;
        private readonly int height;
        private readonly Buffer2D<TPixel> source;
        private readonly Buffer2D<TPixel> destination;

        [MethodImpl(InliningOptions.ShortMethod)]
        public Rotate180RowOperation(
            int width,
            int height,
            Buffer2D<TPixel> source,
            Buffer2D<TPixel> destination)
        {
            this.width = width;
            this.height = height;
            this.source = source;
            this.destination = destination;
        }

        [MethodImpl(InliningOptions.ShortMethod)]
        public void Invoke(int y)
        {
            Span<TPixel> sourceRow = this.source.DangerousGetRowSpan(y);
            Span<TPixel> targetRow = this.destination.DangerousGetRowSpan(this.height - y - 1);

            for (int x = 0; x < this.width; x++)
            {
                targetRow[this.width - x - 1] = sourceRow[x];
            }
        }
    }

    private readonly struct Rotate270RowIntervalOperation : IRowIntervalOperation
    {
        private readonly Rectangle bounds;
        private readonly int width;
        private readonly int height;
        private readonly Buffer2D<TPixel> source;
        private readonly Buffer2D<TPixel> destination;

        [MethodImpl(InliningOptions.ShortMethod)]
        public Rotate270RowIntervalOperation(
            Rectangle bounds,
            int width,
            int height,
            Buffer2D<TPixel> source,
            Buffer2D<TPixel> destination)
        {
            this.bounds = bounds;
            this.width = width;
            this.height = height;
            this.source = source;
            this.destination = destination;
        }

        [MethodImpl(InliningOptions.ShortMethod)]
        public void Invoke(in RowInterval rows)
        {
            for (int y = rows.Min; y < rows.Max; y++)
            {
                Span<TPixel> sourceRow = this.source.DangerousGetRowSpan(y);
                for (int x = 0; x < this.width; x++)
                {
                    int newX = this.height - y - 1;
                    newX = this.height - newX - 1;
                    int newY = this.width - x - 1;

                    if (this.bounds.Contains(newX, newY))
                    {
                        this.destination[newX, newY] = sourceRow[x];
                    }
                }
            }
        }
    }

    private readonly struct Rotate90RowOperation : IRowOperation
    {
        private readonly Rectangle bounds;
        private readonly int width;
        private readonly int height;
        private readonly Buffer2D<TPixel> source;
        private readonly Buffer2D<TPixel> destination;

        [MethodImpl(InliningOptions.ShortMethod)]
        public Rotate90RowOperation(
            Rectangle bounds,
            int width,
            int height,
            Buffer2D<TPixel> source,
            Buffer2D<TPixel> destination)
        {
            this.bounds = bounds;
            this.width = width;
            this.height = height;
            this.source = source;
            this.destination = destination;
        }

        [MethodImpl(InliningOptions.ShortMethod)]
        public void Invoke(int y)
        {
            Span<TPixel> sourceRow = this.source.DangerousGetRowSpan(y);
            int newX = this.height - y - 1;
            for (int x = 0; x < this.width; x++)
            {
                if (this.bounds.Contains(newX, x))
                {
                    this.destination[newX, x] = sourceRow[x];
                }
            }
        }
    }
}
