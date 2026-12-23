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
    public JpegTiffCompression(
        Configuration configuration,
        MemoryAllocator memoryAllocator,
        int width,
        int bitsPerPixel,
        byte[] jpegTables,
        int samplesPerStrip,
        int bitsPerSample,
        TiffPhotometricInterpretation photometricInterpretation)
        : base(memoryAllocator, width, bitsPerPixel)
    {
        this.configuration = configuration;
        this.jpegTables = jpegTables;
        this.samplesPerStrip = samplesPerStrip;
        this.bitsPerSample = bitsPerSample;
        this.photometricInterpretation = photometricInterpretation;
    }

    private bool IsGray => this.photometricInterpretation is TiffPhotometricInterpretation.BlackIsZero or TiffPhotometricInterpretation.WhiteIsZero;

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        // Checked before the JPEG decoder runs, which reports a component count it does not handle as unsupported.
        if (ReadFrameComponentCount(stream, byteCount) is int components && components != this.samplesPerStrip)
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"TIFF JPEG strip has {components} components, but the image has {this.samplesPerStrip} samples per pixel.");
        }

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

    /// <summary>
    /// Reads the component count from the frame header of the JPEG stream in a strip, then returns to the start of
    /// the strip. Returns null when the stream has no frame header before its first scan.
    /// </summary>
    private static int? ReadFrameComponentCount(BufferedReadStream stream, int byteCount)
    {
        long start = stream.Position;
        long end = start + byteCount;
        byte[] header = new byte[8];
        try
        {
            if (stream.Read(header, 0, 2) != 2 || header[0] != 0xFF || header[1] != JpegConstants.Markers.SOI)
            {
                return null;
            }

            // ITU T.81 B.1.1.4: a marker, a 2-byte length that counts itself, then the segment. A fill byte before a
            // marker is rare, and stops the check.
            while (stream.Position + 4 <= end && stream.Read(header, 0, 4) == 4 && header[0] == 0xFF)
            {
                byte marker = header[1];
                int length = (header[2] << 8) | header[3];
                if (marker is 0xFF or JpegConstants.Markers.SOS or JpegConstants.Markers.EOI || length < 2)
                {
                    return null;
                }

                // SOF0 to SOF15, except DHT, JPG and DAC, which share the range.
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    // Precision, height and width come before the component count.
                    return stream.Position + 6 <= end && stream.Read(header, 0, 6) == 6 ? header[5] : null;
                }

                stream.Seek(length - 2, SeekOrigin.Current);
            }

            return null;
        }
        finally
        {
            stream.Position = start;
        }
    }

    private void DecompressJpeg(BufferedReadStream stream, int stripHeight, Span<byte> buffer)
    {
        // The samples in the strip give the output format. A plane of a color image holds one sample per pixel.
        switch (this.samplesPerStrip)
        {
            case 1 when this.jpegTables is null && this.IsGray:
            {
                // The strip is decoded as JPEG, not by format detection, which could decode a strip that points at a TIFF again.
                using Image<L8> image = new JpegDecoder().Decode<L8>(this.configuration, stream, CancellationToken.None);
                this.CopyImageBytesToBuffer(buffer, image.Frames.RootFrame.PixelBuffer);
                break;
            }

            case 3 when this.jpegTables is null:
            {
                using Image<Rgb24> image = new JpegDecoder().Decode<Rgb24>(this.configuration, stream, CancellationToken.None);
                this.CopyImageBytesToBuffer(buffer, image.Frames.RootFrame.PixelBuffer);
                break;
            }

            case 1:
            {
                using var converter = new GrayJpegSpectralConverter<L8>(this.configuration);
                this.DecompressUnconverted(stream, converter, stripHeight, buffer);
                break;
            }

            // The PhotometricInterpretation, not the JPEG stream, gives the color space of the JPEG data, so the components
            // are passed through unconverted. Such streams usually have neither an APP14 marker nor RGB componentId's.
            // YCbCr is converted to RGB later on by the TIFF color decoder.
            case 3:
            {
                using var converter = new RgbJpegSpectralConverter<Rgb24>(this.configuration);
                this.DecompressUnconverted(stream, converter, stripHeight, buffer);
                break;
            }

            default:
                TiffThrowHelper.ThrowNotSupported($"JPEG compressed TIFF strips with {this.samplesPerStrip} samples per pixel are not supported.");
                break;
        }
    }

    /// <summary>
    /// Decodes a strip with the JPEGTables, if there are any, and without a conversion of its components to another
    /// color space.
    /// </summary>
    private void DecompressUnconverted<TPixel>(BufferedReadStream stream, SpectralConverter<TPixel> converter, int stripHeight, Span<byte> buffer)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // TODO: Should we pass through the CancellationToken from the tiff decoder?
        long start = stream.Position;
        using var jpegDecoder = new JpegDecoderCore(this.configuration, new JpegDecoder());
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
    /// Checks that the frame gives the strip buffer all its samples, at the size that the color decoder reads.
    /// </summary>
    private void VerifyFrame(JpegFrame frame, int stripHeight)
    {
        if (frame.ComponentCount != this.samplesPerStrip)
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"TIFF JPEG strip has {frame.ComponentCount} components, but the image has {this.samplesPerStrip} samples per pixel.");
        }

        if (this.bitsPerSample != 8 || frame.Precision != 8)
        {
            TiffThrowHelper.ThrowNotSupported($"A TIFF image with {this.bitsPerSample} bits per sample and JPEG strips of {frame.Precision} bits is not supported.");
        }

        if (frame.PixelHeight < stripHeight)
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"TIFF JPEG strip is {frame.PixelHeight} pixels high, but needs {stripHeight} rows.");
        }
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
