// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Linq;
using System.Numerics;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.ColorConverters;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <inheritdoc/>
/// <remarks>
/// Color decoding scheme:
/// <list type = "number" >
/// <listheader>
///     <item>Decode spectral data to Jpeg color space</item>
///     <item>Convert from Jpeg color space to RGB</item>
///     <item>Convert from RGB to target pixel space</item>
/// </listheader>
/// </list>
/// </remarks>
internal class SpectralConverter<TPixel> : SpectralConverter, IDisposable
    where TPixel : unmanaged, IPixel<TPixel>
{
    /// <summary>
    /// <see cref="Configuration"/> instance associated with current
    /// decoding routine.
    /// </summary>
    private readonly Configuration configuration;

    /// <summary>
    /// Whether a component stored at half resolution is interpolated, not repeated.
    /// </summary>
    private readonly bool smoothUpsampling;

    /// <summary>
    /// Jpeg component converters from decompressed spectral to color data.
    /// </summary>
    private JpegComponentPostProcessor[] componentProcessors;

    /// <summary>
    /// Color converter from jpeg color space to target pixel color space.
    /// </summary>
    private JpegColorConverterBase colorConverter;

    /// <summary>
    /// Intermediate buffer of RGB components used in color conversion. It is null when the frame has more than
    /// 8 bits per sample.
    /// </summary>
    private IMemoryOwner<byte> rgbBuffer;

    /// <summary>
    /// Intermediate row of scaled RGBA vectors, which keep the precision that bytes would drop. It is null when the
    /// frame has 8 bits per sample.
    /// </summary>
    private IMemoryOwner<Vector4> vectorBuffer;

    /// <summary>
    /// Proxy buffer used in packing from RGB to target TPixel pixels.
    /// </summary>
    private IMemoryOwner<TPixel> paddedProxyPixelRow;

    /// <summary>
    /// Resulting 2D pixel buffer.
    /// </summary>
    private Buffer2D<TPixel> pixelBuffer;

    /// <summary>
    /// How many pixel rows are processed in one 'stride'.
    /// </summary>
    private int pixelRowsPerStep;

    /// <summary>
    /// How many pixel rows were processed.
    /// </summary>
    private int pixelRowCounter;

    /// <summary>
    /// How many pixel rows the conversion runs behind the strides, see <see cref="JpegComponentPostProcessor.GetRowDelay"/>.
    /// </summary>
    private int rowDelay;

    /// <summary>
    /// Whether the last row of the last stride still waits for the stride after it.
    /// </summary>
    private bool rowPending;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpectralConverter{TPixel}" /> class.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="smoothUpsampling">Whether a component stored at half resolution is interpolated, not repeated.</param>
    public SpectralConverter(Configuration configuration, bool smoothUpsampling = false)
    {
        this.configuration = configuration;
        this.smoothUpsampling = smoothUpsampling;
    }

    /// <summary>
    /// Gets converted pixel buffer.
    /// </summary>
    /// <remarks>
    /// For non-baseline interleaved jpeg this method does a 'lazy' spectral
    /// conversion from spectral to color.
    /// </remarks>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Pixel buffer.</returns>
    public Buffer2D<TPixel> GetPixelBuffer(CancellationToken cancellationToken)
    {
        if (!this.Converted)
        {
            int steps = (int)Math.Ceiling(this.pixelBuffer.Height / (float)this.pixelRowsPerStep);

            for (int step = 0; step < steps; step++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                this.ConvertStride(step);
            }
        }

        if (this.rowPending)
        {
            // No stride follows, so the row keeps its own samples, as the last row of an image does.
            this.rowPending = false;
            this.ConvertRow(this.pixelRowCounter - 1, this.pixelRowsPerStep - 1, nextRowFollows: false);
        }

        var buffer = this.pixelBuffer;
        this.pixelBuffer = null;
        return buffer;
    }

    /// <inheritdoc/>
    public override void InjectFrameData(JpegFrame frame, IRawJpegData jpegData)
    {
        MemoryAllocator allocator = this.configuration.MemoryAllocator;

        // iteration data
        int majorBlockWidth = frame.Components.Max((component) => component.SizeInBlocks.Width);
        int majorVerticalSamplingFactor = frame.Components.Max((component) => component.SamplingFactors.Height);

        const int blockPixelHeight = 8;
        this.pixelRowsPerStep = majorVerticalSamplingFactor * blockPixelHeight;
        this.rowDelay = JpegComponentPostProcessor.GetRowDelay(frame, this.smoothUpsampling);

        // pixel buffer for resulting image
        this.pixelBuffer = allocator.Allocate2D<TPixel>(
            frame.PixelWidth,
            frame.PixelHeight,
            this.configuration.PreferContiguousImageBuffers,
            AllocationOptions.Clean);

        // component processors from spectral to Rgba32
        const int blockPixelWidth = 8;
        var postProcessorBufferSize = new Size(majorBlockWidth * blockPixelWidth, this.pixelRowsPerStep);
        this.componentProcessors = new JpegComponentPostProcessor[frame.Components.Length];
        for (int i = 0; i < this.componentProcessors.Length; i++)
        {
            this.componentProcessors[i] = new JpegComponentPostProcessor(allocator, frame, jpegData, postProcessorBufferSize, frame.Components[i], this.smoothUpsampling);
        }

        // single 'stride' buffer for conversion between spectral and TPixel
        if (frame.Precision > 8)
        {
            this.vectorBuffer = allocator.Allocate<Vector4>(frame.PixelWidth);
        }
        else
        {
            this.rgbBuffer = allocator.Allocate<byte>(frame.PixelWidth * 3);
            this.paddedProxyPixelRow = allocator.Allocate<TPixel>(frame.PixelWidth + 3);
        }

        // color converter from Rgba32 to TPixel
        this.colorConverter = this.GetColorConverter(frame, jpegData);
    }

    /// <inheritdoc/>
    public override void ConvertStrideBaseline()
    {
        // Convert next pixel stride using single spectral `stride'
        // Note that zero passing eliminates the need of virtual call
        // from JpegComponentPostProcessor
        this.ConvertStride(spectralStep: 0);

        foreach (JpegComponentPostProcessor cpp in this.componentProcessors)
        {
            cpp.ClearSpectralBuffers();
        }
    }

    /// <summary>
    /// Converts single spectral jpeg stride to color stride.
    /// </summary>
    /// <param name="spectralStep">Spectral stride index.</param>
    private void ConvertStride(int spectralStep)
    {
        for (int i = 0; i < this.componentProcessors.Length; i++)
        {
            this.componentProcessors[i].CopyBlocksToColorBuffer(spectralStep, this.pixelRowCounter);
        }

        // With a row delay, the stride starts at the last row of the stride before, which is row -1 of the color
        // buffers, and its own last row waits for the next stride.
        int minY = Math.Max(0, this.pixelRowCounter - this.rowDelay);
        int strideEnd = this.pixelRowCounter + this.pixelRowsPerStep - this.rowDelay;
        int maxY = Math.Min(this.pixelBuffer.Height, strideEnd);

        for (int yy = minY; yy < maxY; yy++)
        {
            this.ConvertRow(yy, yy - this.pixelRowCounter, nextRowFollows: yy + 1 < maxY);
        }

        this.rowPending = strideEnd < this.pixelBuffer.Height && this.rowDelay > 0;
        this.pixelRowCounter += this.pixelRowsPerStep;
    }

    /// <summary>
    /// Converts one row of the color buffers to a row of pixels.
    /// </summary>
    /// <param name="yy">The pixel row.</param>
    /// <param name="colorBufferRow">The row of the color buffers.</param>
    /// <param name="nextRowFollows">Whether the caller converts the next pixel row after this one.</param>
    private void ConvertRow(int yy, int colorBufferRow, bool nextRowFollows)
    {
        int width = this.pixelBuffer.Width;

        var values = new JpegColorConverterBase.ComponentValues(this.componentProcessors, colorBufferRow);

        this.colorConverter.ConvertToRgbInplace(values);
        values = values.Slice(0, width); // slice away Jpeg padding

        if (this.vectorBuffer != null)
        {
            this.PackFromVectors(values, this.pixelBuffer.DangerousGetRowSpan(yy));
            return;
        }

        Span<byte> r = this.rgbBuffer.Slice(0, width);
        Span<byte> g = this.rgbBuffer.Slice(width, width);
        Span<byte> b = this.rgbBuffer.Slice(width * 2, width);

        SimdUtils.NormalizedFloatToByteSaturate(values.Component0, r);
        SimdUtils.NormalizedFloatToByteSaturate(values.Component1, g);
        SimdUtils.NormalizedFloatToByteSaturate(values.Component2, b);

        // PackFromRgbPlanes expects the destination to be padded, so try to get padded span containing extra elements from the next row.
        // The padding is overwritten with junk, so use it only when the next row is converted too: a scan that
        // ends early leaves the rows after its last stride unconverted (#430). In an image narrower than the padding,
        // the padding reaches past the next row.
        // Otherwise pack pixels to a temporary, padded proxy buffer, then copy the relevant values to the destination row.
        if (nextRowFollows && width >= 3 && this.pixelBuffer.DangerousTryGetPaddedRowSpan(yy, 3, out Span<TPixel> destRow))
        {
            PixelOperations<TPixel>.Instance.PackFromRgbPlanes(this.configuration, r, g, b, destRow);
        }
        else
        {
            Span<TPixel> proxyRow = this.paddedProxyPixelRow.GetSpan();
            PixelOperations<TPixel>.Instance.PackFromRgbPlanes(this.configuration, r, g, b, proxyRow);
            proxyRow.Slice(0, width).CopyTo(this.pixelBuffer.DangerousGetRowSpan(yy));
        }
    }

    /// <summary>
    /// Packs normalized RGB values to pixels without rounding them to bytes first.
    /// </summary>
    private void PackFromVectors(in JpegColorConverterBase.ComponentValues values, Span<TPixel> destination)
    {
        Span<Vector4> vectors = this.vectorBuffer.GetSpan();
        Span<float> r = values.Component0;
        Span<float> g = values.Component1;
        Span<float> b = values.Component2;

        for (int x = 0; x < vectors.Length; x++)
        {
            // Not every pixel format clamps, and the YCbCr transform can leave the range.
            vectors[x] = Numerics.Clamp(new Vector4(r[x], g[x], b[x], 1F), Vector4.Zero, Vector4.One);
        }

        PixelOperations<TPixel>.Instance.FromVector4Destructive(this.configuration, vectors, destination, PixelConversionModifiers.Scale);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (this.componentProcessors != null)
        {
            // A slot is null when an allocation failed while the processors were being created.
            foreach (JpegComponentPostProcessor cpp in this.componentProcessors)
            {
                cpp?.Dispose();
            }
        }

        this.rgbBuffer?.Dispose();
        this.vectorBuffer?.Dispose();
        this.paddedProxyPixelRow?.Dispose();
        this.pixelBuffer?.Dispose();
    }
}
