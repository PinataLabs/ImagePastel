// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Processing.Processors.Normalization;

/// <summary>
/// The base class for the adaptive histogram equalizations. It limits them to the source rectangle.
/// </summary>
/// <typeparam name="TPixel">The pixel format.</typeparam>
internal abstract class AdaptiveHistogramEqualizationProcessorBase<TPixel> : HistogramEqualizationProcessor<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AdaptiveHistogramEqualizationProcessorBase{TPixel}"/> class.
    /// </summary>
    /// <param name="configuration">The configuration which allows altering default behaviour or extending the library.</param>
    /// <param name="luminanceLevels">The number of different luminance levels. Typical values are 256 for 8-bit grayscale images
    /// or 65536 for 16-bit grayscale images.</param>
    /// <param name="clipHistogram">Indicating whether to clip the histogram bins at a specific value.</param>
    /// <param name="clipLimit">The histogram clip limit. Histogram bins which exceed this limit, will be capped at this value.</param>
    /// <param name="source">The source <see cref="Image{TPixel}"/> for the current processor instance.</param>
    /// <param name="sourceRectangle">The source area to process for the current processor instance.</param>
    protected AdaptiveHistogramEqualizationProcessorBase(
        Configuration configuration,
        int luminanceLevels,
        bool clipHistogram,
        int clipLimit,
        Image<TPixel> source,
        Rectangle sourceRectangle)
        : base(configuration, luminanceLevels, clipHistogram, clipLimit, source, sourceRectangle)
    {
    }

    /// <inheritdoc/>
    protected sealed override void OnFrameApply(ImageFrame<TPixel> source)
    {
        var interest = Rectangle.Intersect(this.SourceRectangle, source.Bounds());
        if (interest == source.Bounds())
        {
            this.EqualizeFrame(source);
            return;
        }

        using var crop = new ImageFrame<TPixel>(this.Configuration, interest.Width, interest.Height);
        Buffer2DRegion<TPixel> region = source.PixelBuffer.GetRegion(interest);
        for (int y = 0; y < region.Height; y++)
        {
            region.DangerousGetRowSpan(y).CopyTo(crop.PixelBuffer.DangerousGetRowSpan(y));
        }

        this.EqualizeFrame(crop);

        for (int y = 0; y < region.Height; y++)
        {
            crop.PixelBuffer.DangerousGetRowSpan(y).CopyTo(region.DangerousGetRowSpan(y));
        }
    }

    /// <summary>
    /// Equalizes all pixels of a frame.
    /// </summary>
    /// <param name="source">The frame to equalize.</param>
    protected abstract void EqualizeFrame(ImageFrame<TPixel> source);
}
