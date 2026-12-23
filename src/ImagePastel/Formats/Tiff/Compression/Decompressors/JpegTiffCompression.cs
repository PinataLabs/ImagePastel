// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Formats.Tiff.PhotometricInterpretation;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Class to handle cases where TIFF image data is compressed as a jpeg stream.
/// </summary>
internal sealed class JpegTiffCompression : TiffBaseDecompressor
{
    private readonly Configuration configuration;

    private readonly byte[] jpegTables;

    private readonly int samplesPerStrip;

    private readonly int bitsPerSample;

    private readonly TiffPhotometricInterpretation photometricInterpretation;

    private readonly TiffColorType colorType;

    private readonly bool hasYCbCrSubSampling;

    /// <summary>
    /// Initializes a new instance of the <see cref="JpegTiffCompression"/> class.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="memoryAllocator">The memoryAllocator to use for buffer allocations.</param>
    /// <param name="width">The image width.</param>
    /// <param name="bitsPerPixel">The bits per pixel.</param>
    /// <param name="jpegTables">The JPEG tables containing the quantization and/or Huffman tables.</param>
    /// <param name="samplesPerStrip">The number of samples per pixel in a strip, which a JPEG frame holds as components.</param>
    /// <param name="bitsPerSample">The bits per sample of the image.</param>
    /// <param name="photometricInterpretation">The photometric interpretation.</param>
    /// <param name="colorType">The color type that the strip is decoded to, which is RGB when the JPEG decoder converts YCbCr.</param>
    /// <param name="hasYCbCrSubSampling">Whether the image has a YCbCrSubsampling entry that applies to the strip.</param>
    public JpegTiffCompression(
        Configuration configuration,
        MemoryAllocator memoryAllocator,
        int width,
        int bitsPerPixel,
        byte[] jpegTables,
        int samplesPerStrip,
        int bitsPerSample,
        TiffPhotometricInterpretation photometricInterpretation,
        TiffColorType colorType,
        bool hasYCbCrSubSampling)
        : base(memoryAllocator, width, bitsPerPixel)
    {
        this.configuration = configuration;
        this.jpegTables = jpegTables;
        this.samplesPerStrip = samplesPerStrip;
        this.bitsPerSample = bitsPerSample;
        this.photometricInterpretation = photometricInterpretation;
        this.colorType = colorType;
        this.hasYCbCrSubSampling = hasYCbCrSubSampling;
    }

    private bool IsGray => this.photometricInterpretation is TiffPhotometricInterpretation.BlackIsZero or TiffPhotometricInterpretation.WhiteIsZero;

    /// <summary>
    /// Gets a value indicating whether a strip holds a lossless JPEG frame (SOF3).
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="stream">The stream of the TIFF file.</param>
    /// <param name="stripOffset">The byte offset of the strip.</param>
    /// <returns>Whether the JPEG decoder finds a frame header, and it is that of a lossless frame.</returns>
    public static bool IsLosslessStrip(Configuration configuration, BufferedReadStream stream, ulong stripOffset)
    {
        stream.Position = (long)Math.Min(stripOffset, (ulong)stream.Length);
        using var decoder = new JpegDecoderCore(configuration, new JpegDecoder { IgnoreMetadata = true });
        try
        {
            decoder.ParseStream(stream, scanDecoder: null, CancellationToken.None);
        }
        catch (Exception ex) when (ex is ImageFormatException or NotSupportedException)
        {
            // The strip is parsed again when it is decoded, which reports the error.
        }

        return decoder.Frame is { Lossless: true };
    }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        try
        {
            this.DecompressJpeg(stream, stripHeight, buffer);
        }
        catch (ImageFormatException ex) when (ex is not InvalidImageContentException)
        {
            // The strip is data of this file, so a JPEG stream the JPEG decoder cannot parse is invalid content of
            // the TIFF. A NotSupportedException, such as for arithmetic coding, names a JPEG feature and passes through.
            throw new InvalidImageContentException("TIFF strip is not a JPEG stream that can be read.", ex);
        }
    }

    private void DecompressJpeg(BufferedReadStream stream, int stripHeight, Span<byte> buffer)
    {
        // The samples in the strip give the output format. A plane of a color image holds one sample per pixel.
        switch (this.samplesPerStrip)
        {
            case 1:
            {
                using var converter = new GrayJpegSpectralConverter<L8>(this.configuration);
                this.DecompressStrip(stream, converter, stripHeight, buffer);
                break;
            }

            // Without JPEGTables, the markers and component ids of a DCT strip give its color space, and it is converted to RGB here.
            case 3 when this.jpegTables is null && this.colorType != TiffColorType.YCbCr:
            {
                using var converter = new SpectralConverter<Rgb24>(this.configuration);
                this.DecompressStrip(stream, converter, stripHeight, buffer);
                break;
            }

            // The PhotometricInterpretation, not the JPEG stream, gives the color space of the JPEG data, so the components
            // are passed through unconverted. Such streams usually have neither an APP14 marker nor RGB componentId's.
            // YCbCr is converted to RGB later on by the TIFF color decoder. VerifyComponentCount refuses the counts other than 1 and 3.
            default:
            {
                using var converter = new RgbJpegSpectralConverter<Rgb24>(this.configuration);
                this.DecompressStrip(stream, converter, stripHeight, buffer);
                break;
            }
        }
    }

    /// <summary>
    /// Decodes a strip, with the JPEGTables if there are any. The converter gives the colors of a DCT strip. The components
    /// of a lossless strip are passed through unconverted.
    /// </summary>
    private void DecompressStrip<TPixel>(BufferedReadStream stream, SpectralConverter<TPixel> converter, int stripHeight, Span<byte> buffer)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // TODO: Should we pass through the CancellationToken from the tiff decoder?
        long start = stream.Position;
        using var jpegDecoder = new JpegDecoderCore(this.configuration, new JpegDecoder()) { ComponentCountRead = this.VerifyComponentCount };
        var scanDecoder = new HuffmanScanDecoder(stream, converter, CancellationToken.None);
        if (this.jpegTables is not null)
        {
            jpegDecoder.LoadTables(this.jpegTables, scanDecoder);
        }

        jpegDecoder.ParseStream(stream, scanDecoder, CancellationToken.None);

        JpegFrame frame = jpegDecoder.Frame;
        if (frame.Lossless || (this.samplesPerStrip == 1 && !this.IsGray))
        {
            this.VerifyFrame(frame, stripHeight);
        }

        if (frame.Lossless)
        {
            if (this.photometricInterpretation == TiffPhotometricInterpretation.YCbCr && this.colorType == TiffColorType.Rgb)
            {
                TiffThrowHelper.ThrowNotSupported("Lossless JPEG strips in a YCbCr TIFF image without JPEGTables are only supported when the first strip has a lossless frame header.");
            }

            // The parser stops at the first scan of a lossless frame, which has a scan decoder of its own.
            stream.Position = start;
            using LosslessJpegFrame samples = LosslessScanDecoder.DecodeFrame(this.configuration, stream, CancellationToken.None, this.jpegTables);
            using Buffer2D<TPixel> pixels = LosslessJpegConverter.ToPixels<TPixel>(this.configuration, samples, JpegColorSpace.RGB, CancellationToken.None);
            this.CopyImageBytesToBuffer(buffer, pixels);
            return;
        }

        using Buffer2D<TPixel> decompressedBuffer = converter.GetPixelBuffer(CancellationToken.None);
        this.CopyImageBytesToBuffer(buffer, decompressedBuffer);
    }

    /// <summary>
    /// Checks the component count of a frame before the JPEG decoder does, which reports a count it does not handle as unsupported.
    /// </summary>
    private void VerifyComponentCount(int components)
    {
        if (components != this.samplesPerStrip)
        {
            this.StripContradictsImage = true;
            TiffThrowHelper.ThrowInvalidImageContentException($"TIFF JPEG strip has {components} components, but the image has {this.samplesPerStrip} samples per pixel.");
        }

        if (components is not (1 or 3))
        {
            TiffThrowHelper.ThrowNotSupported($"JPEG compressed TIFF strips with {components} samples per pixel are not supported.");
        }
    }

    /// <summary>
    /// Checks that the frame gives the strip buffer all its samples, at the size that the color decoder reads.
    /// </summary>
    private void VerifyFrame(JpegFrame frame, int stripHeight)
    {
        if (this.bitsPerSample != 8 || frame.Precision != 8)
        {
            TiffThrowHelper.ThrowNotSupported($"A TIFF image with {this.bitsPerSample} bits per sample and JPEG strips of {frame.Precision} bits is not supported.");
        }

        if (frame.PixelWidth == this.Width && frame.PixelHeight >= stripHeight)
        {
            return;
        }

        // TIFF 6.0: YCbCrSubsampling defaults to 2,2. Without the entry, planes of the full size decode too.
        if (this.colorType == TiffColorType.YCbCrPlanar
            && !this.hasYCbCrSubSampling
            && frame.PixelWidth == Numerics.DivideCeil((uint)this.Width, 2)
            && frame.PixelHeight >= Numerics.DivideCeil((uint)stripHeight, 2))
        {
            TiffThrowHelper.ThrowNotSupported("JPEG compressed planar TIFF images with subsampled chroma are not supported.");
        }

        TiffThrowHelper.ThrowInvalidImageContentException($"TIFF JPEG strip is {frame.PixelWidth} pixels wide and {frame.PixelHeight} pixels high, but needs {this.Width} by {stripHeight} pixels.");
    }

    private void CopyImageBytesToBuffer<TPixel>(Span<byte> buffer, Buffer2D<TPixel> pixelBuffer)
        where TPixel : unmanaged
    {
        if (pixelBuffer.Width != this.Width)
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"TIFF JPEG strip is {pixelBuffer.Width} pixels wide, but the image is {this.Width} pixels wide.");
        }

        // Rows past the end of the strip are ignored, as LZW ignores data past the end of the strip.
        int offset = 0;
        for (int y = 0; y < pixelBuffer.Height; y++)
        {
            Span<byte> row = MemoryMarshal.AsBytes(pixelBuffer.DangerousGetRowSpan(y));
            if (row.Length > buffer.Length - offset)
            {
                break;
            }

            row.CopyTo(buffer.Slice(offset));
            offset += row.Length;
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
    }
}
