// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Class to handle cases where TIFF image data is compressed using CCITT T4 compression.
/// </summary>
internal sealed class T4TiffCompression : TiffBaseDecompressor
{
    private readonly FaxCompressionOptions faxCompressionOptions;

    private readonly int width;

    /// <summary>
    /// Initializes a new instance of the <see cref="T4TiffCompression" /> class.
    /// </summary>
    /// <param name="allocator">The memory allocator.</param>
    /// <param name="fillOrder">The logical order of bits within a byte.</param>
    /// <param name="width">The image width.</param>
    /// <param name="bitsPerPixel">The number of bits per pixel.</param>
    /// <param name="faxOptions">Fax compression options.</param>
    public T4TiffCompression(
        MemoryAllocator allocator,
        TiffFillOrder fillOrder,
        int width,
        int bitsPerPixel,
        FaxCompressionOptions faxOptions)
        : base(allocator, width, bitsPerPixel)
    {
        this.faxCompressionOptions = faxOptions;
        this.FillOrder = fillOrder;
        this.width = width;
    }

    /// <summary>
    /// Gets the logical order of bits within a byte.
    /// </summary>
    private TiffFillOrder FillOrder { get; }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        if (this.faxCompressionOptions.HasFlag(FaxCompressionOptions.TwoDimensionalCoding))
        {
            TiffThrowHelper.ThrowNotSupported("TIFF CCITT 2D compression is not yet supported");
        }

        bool eolPadding = this.faxCompressionOptions.HasFlag(FaxCompressionOptions.EolPadding);
        using var bitReader = new T4BitReader(stream, this.FillOrder, byteCount, this.Allocator, eolPadding);
        try
        {
            this.DecodeRows(bitReader, buffer);
        }
        finally
        {
            // The error of a strip that is cut by the end of the file is ignored.
            this.ExcessByteCount = bitReader.CountExcessBytes(stripHeight, buffer.Length);
        }
    }

    private void DecodeRows(T4BitReader bitReader, Span<byte> buffer)
    {
        uint bitsWritten = 0;
        uint pixelWritten = 0;
        while (bitReader.HasMoreData)
        {
            long start = bitReader.BitPosition;
            bitReader.ReadNextRun();

            if (bitReader.RunLength > 0)
            {
                ModifiedHuffmanTiffCompression.CheckRun(buffer, bitsWritten, pixelWritten, bitReader.RunLength, this.width);
                ModifiedHuffmanTiffCompression.WriteRun(buffer, bitsWritten, bitReader);

                bitsWritten += bitReader.RunLength;
                pixelWritten += bitReader.RunLength;

                // The byte count of a strip can be larger than its data.
                if (pixelWritten == this.width && bitsWritten > (buffer.Length - 1) * 8L)
                {
                    return;
                }
            }
            else
            {
                bitReader.EmptyBits += bitReader.BitPosition - start;
            }

            if (bitReader.IsEndOfScanLine)
            {
                // Each row starts on a byte boundary.
                bitsWritten = (bitsWritten + 7) & ~7u;
                pixelWritten = 0;
            }
        }

        // Edge case for when we are at the last byte, but there are still some unwritten pixels left.
        if (pixelWritten > 0 && pixelWritten < this.width)
        {
            bitReader.ReadNextRun();
            ModifiedHuffmanTiffCompression.CheckRun(buffer, bitsWritten, pixelWritten, bitReader.RunLength, this.width);
            ModifiedHuffmanTiffCompression.WriteRun(buffer, bitsWritten, bitReader);

            bitsWritten += bitReader.RunLength;
            pixelWritten += bitReader.RunLength;
        }

        ModifiedHuffmanTiffCompression.DecodeLastByte(buffer, bitsWritten, pixelWritten, bitReader, this.width);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
    }
}
