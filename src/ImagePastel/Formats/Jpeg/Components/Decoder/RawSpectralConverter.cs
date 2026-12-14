// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.ColorConverters;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// Converts jpeg spectral data to interleaved 8-bit component samples: it runs the inverse DCT and the upsampling
/// of <see cref="SpectralConverter{TPixel}"/>, applies the YCbCr or YCCK transform, and stops before any conversion
/// from CMYK to RGB.
/// </summary>
internal sealed class RawSpectralConverter : SpectralConverter, IDisposable
{
    private const int MaxArrayLength = 0x7FFFFFC7;

    private readonly Configuration configuration;
    private readonly long maxSamples;
    private JpegComponentPostProcessor[] componentProcessors;
    private JpegColorConverterBase colorConverter;
    private JpegColorSpace colorSpace;
    private byte[] samples;
    private byte[] planeBuffer;
    private int width;
    private int height;
    private int componentCount;
    private int pixelRowsPerStep;
    private int pixelRowCounter;

    public RawSpectralConverter(Configuration configuration, long maxSamples)
    {
        this.configuration = configuration;
        this.maxSamples = maxSamples;
    }

    public int Width => this.width;

    public int Height => this.height;

    public int ComponentCount => this.componentCount;

    /// <summary>
    /// Gets the interleaved samples, converting the spectral data first when the scans did not convert it stride by stride.
    /// </summary>
    public byte[] GetSamples(CancellationToken cancellationToken)
    {
        if (!this.Converted)
        {
            int steps = (int)Math.Ceiling(this.height / (float)this.pixelRowsPerStep);
            for (int step = 0; step < steps; step++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                this.ConvertStride(step);
            }
        }

        return this.samples;
    }

    /// <inheritdoc/>
    public override void InjectFrameData(JpegFrame frame, IRawJpegData jpegData)
    {
        if (frame.Precision != 8)
        {
            JpegThrowHelper.ThrowNotSupportedException($"JpegRawDecoder reads 8-bit frames only, and this frame has {frame.Precision}-bit samples.");
        }

        this.width = frame.PixelWidth;
        this.height = frame.PixelHeight;
        this.componentCount = frame.Components.Length;

        long total = (long)this.width * this.height * this.componentCount;
        if (total > this.maxSamples)
        {
            throw new InvalidMemoryOperationException("The JPEG image holds more samples than JpegRawDecoderOptions.MaxSamples allows.");
        }

        if (total > MaxArrayLength)
        {
            throw new InvalidMemoryOperationException("The JPEG image is larger than an array can hold.");
        }

        MemoryAllocator allocator = this.configuration.MemoryAllocator;

        // The samples go to the caller in a plain array, which the allocator does not provide, so its limit is checked here.
        if (total > allocator.MemoryGroupAllocationLimitBytes)
        {
            throw new InvalidMemoryOperationException($"Attempted to allocate a buffer of length={total} that exceeded the limit {allocator.MemoryGroupAllocationLimitBytes}.");
        }

        int majorBlockWidth = frame.Components.Max((component) => component.SizeInBlocks.Width);
        int majorVerticalSamplingFactor = frame.Components.Max((component) => component.SamplingFactors.Height);

        const int blockPixelSize = 8;
        this.pixelRowsPerStep = majorVerticalSamplingFactor * blockPixelSize;

        var postProcessorBufferSize = new Size(majorBlockWidth * blockPixelSize, this.pixelRowsPerStep);
        this.componentProcessors = new JpegComponentPostProcessor[frame.Components.Length];
        for (int i = 0; i < this.componentProcessors.Length; i++)
        {
            this.componentProcessors[i] = new JpegComponentPostProcessor(allocator, frame, jpegData, postProcessorBufferSize, frame.Components[i]);
        }

        this.samples = new byte[total];
        this.planeBuffer = new byte[this.width * 3];
        this.colorSpace = jpegData.ColorSpace;

        // The ICC CMYK transform is not used: the samples stay CMYK. YCCK needs the YCbCr converter for its first three components.
        this.colorConverter = JpegColorConverterBase.GetConverter(
            this.colorSpace == JpegColorSpace.Ycck ? JpegColorSpace.YCbCr : this.colorSpace,
            frame.Precision);
    }

    /// <inheritdoc/>
    public override void ConvertStrideBaseline()
    {
        this.ConvertStride(spectralStep: 0);

        foreach (JpegComponentPostProcessor cpp in this.componentProcessors)
        {
            cpp.ClearSpectralBuffers();
        }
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
    }

    private void ConvertStride(int spectralStep)
    {
        int maxY = Math.Min(this.height, this.pixelRowCounter + this.pixelRowsPerStep);

        for (int i = 0; i < this.componentProcessors.Length; i++)
        {
            this.componentProcessors[i].CopyBlocksToColorBuffer(spectralStep);
        }

        int width = this.width;
        int count = this.componentCount;

        for (int yy = this.pixelRowCounter; yy < maxY; yy++)
        {
            int y = yy - this.pixelRowCounter;
            Span<byte> row = this.samples.AsSpan(yy * width * count, width * count);

            var values = new JpegColorConverterBase.ComponentValues(this.componentProcessors, y);

            switch (this.colorSpace)
            {
                case JpegColorSpace.Cmyk:
                    for (int k = 0; k < 4; k++)
                    {
                        WriteStored(GetPlane(values, k).Slice(0, width), row, k, count);
                    }

                    break;

                case JpegColorSpace.Ycck:
                    this.colorConverter.ConvertToRgbInplace(values);
                    for (int k = 0; k < 3; k++)
                    {
                        Span<byte> plane = this.planeBuffer.AsSpan(0, width);
                        SimdUtils.NormalizedFloatToByteSaturate(GetPlane(values, k).Slice(0, width), plane);
                        for (int x = 0; x < width; x++)
                        {
                            row[(x * count) + k] = (byte)(255 - plane[x]);
                        }
                    }

                    WriteStored(values.Component3.Slice(0, width), row, 3, count);
                    break;

                default:
                    // Grayscale, RGB and YCbCr: the converter leaves normalized floats, as in the normal decode.
                    this.colorConverter.ConvertToRgbInplace(values);
                    for (int k = 0; k < count; k++)
                    {
                        Span<byte> plane = this.planeBuffer.AsSpan(0, width);
                        SimdUtils.NormalizedFloatToByteSaturate(GetPlane(values, k).Slice(0, width), plane);
                        for (int x = 0; x < width; x++)
                        {
                            row[(x * count) + k] = plane[x];
                        }
                    }

                    break;
            }
        }

        this.pixelRowCounter += this.pixelRowsPerStep;
    }

    private static Span<float> GetPlane(in JpegColorConverterBase.ComponentValues values, int index)
        => index switch
        {
            0 => values.Component0,
            1 => values.Component1,
            2 => values.Component2,
            _ => values.Component3,
        };

    // The post-processor rounds each sample to an integer in [0, 255], so the cast does not truncate.
    private static void WriteStored(Span<float> plane, Span<byte> row, int component, int count)
    {
        for (int x = 0; x < plane.Length; x++)
        {
            row[(x * count) + component] = (byte)Math.Clamp(plane[x], 0F, 255F);
        }
    }
}
