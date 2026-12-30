// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jpeg.Components;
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
    /// <summary>
    /// The size of the headers and tables that a frame needs. They take about 600 bytes for a color frame.
    /// </summary>
    private const int HeaderLength = 1024;

    /// <summary>
    /// The number of bytes of <see cref="HeaderLength"/> that count as one, so that small strips can share their data. A
    /// strip takes about 15 microseconds and has some 300 bytes of headers, so they take less time than other excess bytes.
    /// </summary>
    private const int HeaderBytesPerExcessByte = 4;

    private readonly Configuration configuration;

    /// <summary>
    /// The tables that the strips share, read when the first strip needs them. Many strips can use tables that take
    /// longer to read than a strip. An error is kept too, and thrown for each strip.
    /// </summary>
    private readonly Lazy<JpegTables> jpegTables;

    private readonly int samplesPerStrip;

    private readonly int bitsPerSample;

    private readonly TiffPhotometricInterpretation? photometricInterpretation;

    private readonly TiffColorType colorType;

    private readonly bool hasYCbCrSubSampling;

    /// <summary>
    /// What was read of the last strip.
    /// </summary>
    private JpegReadCounts readCounts;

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
    /// <param name="photometricInterpretation">The photometric interpretation, or null if the image does not have the entry.</param>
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
        TiffPhotometricInterpretation? photometricInterpretation,
        TiffColorType colorType,
        bool hasYCbCrSubSampling)
        : base(memoryAllocator, width, bitsPerPixel)
    {
        this.configuration = configuration;
        this.jpegTables = jpegTables is null ? null : new Lazy<JpegTables>(() => new JpegTables(configuration, jpegTables));
        this.samplesPerStrip = samplesPerStrip;
        this.bitsPerSample = bitsPerSample;
        this.photometricInterpretation = photometricInterpretation;
        this.colorType = colorType;
        this.hasYCbCrSubSampling = hasYCbCrSubSampling;
    }

    /// <summary>
    /// Gets the size (in bytes) of a row of the strip buffer.
    /// </summary>
    private long StripBytesPerRow => (((long)this.Width * this.samplesPerStrip * this.bitsPerSample) + 7) / 8;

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

    /// <summary>
    /// Gets a value indicating whether a strip has quantization and Huffman tables of its own, so that it does not need
    /// those of the JPEGTables entry.
    /// </summary>
    /// <param name="stream">The stream of the TIFF file.</param>
    /// <param name="stripOffset">The byte offset of the strip.</param>
    /// <returns>Whether both kinds of table are in front of the first scan.</returns>
    public static bool HasTables(BufferedReadStream stream, ulong stripOffset)
    {
        // The start of image marker has no length.
        stream.Position = (long)Math.Min(stripOffset, (ulong)stream.Length);
        stream.Skip(2);

        bool hasQuantizationTable = false;
        bool hasHuffmanTable = false;
        Span<byte> segment = stackalloc byte[4];
        while (stream.Read(segment) == segment.Length && segment[0] == JpegConstants.Markers.XFF && segment[1] != JpegConstants.Markers.SOS)
        {
            hasQuantizationTable |= segment[1] == JpegConstants.Markers.DQT;
            hasHuffmanTable |= segment[1] == JpegConstants.Markers.DHT;
            stream.Skip(Math.Max(0, BinaryPrimitives.ReadUInt16BigEndian(segment.Slice(2)) - 2));
        }

        return hasQuantizationTable && hasHuffmanTable;
    }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        long start = stream.Position;
        this.readCounts = default;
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
        finally
        {
            // The error of a strip that is cut by the end of the file is ignored.
            this.ExcessByteCount = this.CountExcessBytes(stream.Position - start);
        }
    }

    /// <summary>
    /// The entropy-coded data gives the samples. The rest that is read is headers, tables, and data that belongs to no scan.
    /// A scan without data has a header, so many of them count too.
    /// </summary>
    private long CountExcessBytes(long bytesRead)
    {
        long headerBytes = Math.Max(0, bytesRead - this.readCounts.SkippedBytes - this.readCounts.SampleBytes);
        return (Math.Min(headerBytes, HeaderLength) / HeaderBytesPerExcessByte) + Math.Max(0, headerBytes - HeaderLength);
    }

    private void DecompressJpeg(BufferedReadStream stream, int stripHeight, Span<byte> buffer)
    {
        // The samples in the strip give the output format. A plane of a color image holds one sample per pixel.
        // VerifyComponentCount refuses the counts other than 1 and 3.
        switch (this.samplesPerStrip)
        {
            case 1 when this.bitsPerSample == 12:
                this.DecompressStrip<L16>(stream, stripHeight, buffer);
                break;
            case 1:
                this.DecompressStrip<L8>(stream, stripHeight, buffer);
                break;
            case 3 when this.bitsPerSample == 12:
                this.DecompressStrip<Rgb48>(stream, stripHeight, buffer);
                break;
            default:
                this.DecompressStrip<Rgb24>(stream, stripHeight, buffer);
                break;
        }
    }

    /// <summary>
    /// Creates the converter for the colors of a DCT strip. The PhotometricInterpretation, not the JPEG stream, gives its
    /// color space. YCbCr is converted here if the color type is RGB, and otherwise later on by the TIFF color decoder.
    /// </summary>
    private TiffJpegSpectralConverter<TPixel> CreateConverter<TPixel>()
        where TPixel : unmanaged, IPixel<TPixel>
    {
        JpegColorSpace colorSpace = this.samplesPerStrip == 1
            ? JpegColorSpace.Grayscale
            : this.colorType == TiffColorType.Rgb ? JpegColorSpace.YCbCr : JpegColorSpace.RGB;

        // Without JPEGTables, a strip is a complete JPEG file, whose markers tell the color space if the image does not.
        // Subsampled components are not RGB, whatever the PhotometricInterpretation says.
        bool isCompleteFile = this.samplesPerStrip == 3 && this.jpegTables is null;
        bool useMarkers = isCompleteFile && this.photometricInterpretation is null;
        bool useMarkersWhenSubsampled = isCompleteFile && this.photometricInterpretation == TiffPhotometricInterpretation.Rgb;
        return new TiffJpegSpectralConverter<TPixel>(this.configuration, colorSpace, useMarkers, useMarkersWhenSubsampled);
    }

    /// <summary>
    /// Decodes a strip, with the JPEGTables if there are any. The components of a lossless strip are passed through unconverted.
    /// </summary>
    private void DecompressStrip<TPixel>(BufferedReadStream stream, int stripHeight, Span<byte> buffer)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // TODO: Should we pass through the CancellationToken from the tiff decoder?
        long start = stream.Position;
        int maxRows = Math.Max((int)(buffer.Length / this.StripBytesPerRow), stripHeight);
        int SelectRows(JpegFrame header) => this.SelectRows(header, stripHeight, maxRows);

        using TiffJpegSpectralConverter<TPixel> converter = this.CreateConverter<TPixel>();
        using var jpegDecoder = new JpegDecoderCore(this.configuration, new JpegDecoder { IgnoreMetadata = true })
        {
            ComponentCountRead = this.VerifyComponentCount,
            SelectRows = SelectRows
        };
        var scanDecoder = new HuffmanScanDecoder(stream, converter, CancellationToken.None);
        this.jpegTables?.Value.CopyTo(jpegDecoder, scanDecoder);

        try
        {
            jpegDecoder.ParseStream(stream, scanDecoder, CancellationToken.None);
        }
        finally
        {
            this.readCounts = jpegDecoder.ReadCounts;
        }

        JpegFrame frame = jpegDecoder.Frame;
        if (this.MustFillTheStrip(frame))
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
            using LosslessJpegFrame samples = LosslessScanDecoder.DecodeFrame(this.configuration, stream, CancellationToken.None, this.jpegTables?.Value.LosslessTables, SelectRows);
            this.readCounts = samples.ReadCounts;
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
    /// Checks the precision and the width of a frame, and selects the rows to decode. Rows past the end of the
    /// strip are ignored, but the frame header can claim 65,535 of them.
    /// </summary>
    private int SelectRows(JpegFrame header, int stripHeight, int maxRows)
    {
        // The samples of a 12-bit frame can be rounded to the 8 bits of the image.
        if (header.Precision != this.bitsPerSample && !(header.Precision == 12 && this.bitsPerSample == 8))
        {
            this.ThrowUnsupportedPrecision(header);
        }

        if (header.PixelWidth != this.Width)
        {
            if (this.MustFillTheStrip(header))
            {
                this.VerifyFrame(header, stripHeight);
            }

            TiffThrowHelper.ThrowInvalidImageContentException($"TIFF JPEG strip is {header.PixelWidth} pixels wide, but the image is {this.Width} pixels wide.");
        }

        return maxRows;
    }

    /// <summary>
    /// Gets a value indicating whether a frame is checked by <see cref="VerifyFrame"/>.
    /// </summary>
    private bool MustFillTheStrip(JpegFrame frame) => frame.Lossless || (this.samplesPerStrip == 1 && !this.IsGray);

    /// <summary>
    /// Checks that the frame gives the strip buffer all its samples, at the size that the color decoder reads.
    /// </summary>
    private void VerifyFrame(JpegFrame frame, int stripHeight)
    {
        if (this.bitsPerSample != 8 || frame.Precision != 8)
        {
            this.ThrowUnsupportedPrecision(frame);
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

    private void ThrowUnsupportedPrecision(JpegFrame frame)
        => TiffThrowHelper.ThrowNotSupported($"A TIFF image with {this.bitsPerSample} bits per sample and JPEG strips of {frame.Precision} bits is not supported.");

    private void CopyImageBytesToBuffer<TPixel>(Span<byte> buffer, Buffer2D<TPixel> pixelBuffer)
        where TPixel : unmanaged
    {
        // Rows past the end of the strip are ignored, as LZW ignores data past the end of the strip.
        int rows = (int)Math.Min(pixelBuffer.Height, buffer.Length / this.StripBytesPerRow);
        for (int y = 0; y < rows; y++)
        {
            Span<TPixel> row = pixelBuffer.DangerousGetRowSpan(y);
            Span<byte> destination = buffer.Slice((int)(y * this.StripBytesPerRow));
            if (this.bitsPerSample == 12)
            {
                Pack12BitSamples(MemoryMarshal.Cast<TPixel, ushort>(row), destination);
            }
            else
            {
                MemoryMarshal.AsBytes(row).CopyTo(destination);
            }
        }
    }

    /// <summary>
    /// Writes samples of 16 bits as samples of 12 bits, two in three bytes. This gives back the 12-bit samples that the
    /// JPEG decoder scaled to 16 bits.
    /// </summary>
    private static void Pack12BitSamples(ReadOnlySpan<ushort> samples, Span<byte> destination)
    {
        int offset = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            uint sample = ((samples[i] * 4095U) + 32767) / 65535;
            if (i % 2 == 0)
            {
                destination[offset++] = (byte)(sample >> 4);
                destination[offset] = (byte)(sample << 4);
            }
            else
            {
                destination[offset++] |= (byte)(sample >> 8);
                destination[offset++] = (byte)sample;
            }
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
    }

    /// <summary>
    /// The quantization tables, the Huffman tables and the restart interval of the JPEGTables entry.
    /// </summary>
    private sealed class JpegTables
    {
        private readonly HuffmanScanDecoder scanDecoder = new(null, null, CancellationToken.None);

        private readonly Block8x8F[] quantizationTables;

        private readonly Lazy<LosslessScanDecoder> losslessTables;

        public JpegTables(Configuration configuration, byte[] tables)
        {
            using var decoder = new JpegDecoderCore(configuration, new JpegDecoder());
            decoder.LoadTables(tables, this.scanDecoder);
            this.quantizationTables = decoder.QuantizationTables;
            this.losslessTables = new Lazy<LosslessScanDecoder>(() => LosslessScanDecoder.LoadTables(configuration, tables));
        }

        /// <summary>
        /// Gets the tables for lossless strips.
        /// </summary>
        public LosslessScanDecoder LosslessTables => this.losslessTables.Value;

        /// <summary>
        /// Gives the tables to the decoders of a strip, which can replace them for itself.
        /// </summary>
        public void CopyTo(JpegDecoderCore decoder, HuffmanScanDecoder stripScanDecoder)
        {
            decoder.SetQuantizationTables(this.quantizationTables);
            stripScanDecoder.CopyTablesFrom(this.scanDecoder);
        }
    }
}
