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

        using var bitReader = new T4BitReader(stream, this.FillOrder, byteCount, this.Allocator);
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

        // Each row starts on a byte boundary.
        uint bitsPerRow = ((uint)this.width + 7) & ~7u;

        // T.4 has an EOL before each row, and then only an EOL ends a row. In a strip that does not start with one, a row
        // ends when it is full, and the EOL that can follow it belongs to it.
        bool rowsEndAtEol = false;
        bool isAfterFullRow = false;
        while (true)
        {
            long start = bitReader.BitPosition;
            bool isFirstCode = start == 0;
            bool isLastByte = !isFirstCode && !bitReader.HasMoreData;
            if (!isLastByte)
            {
                bitReader.ReadNextRun();
            }
            else if (!bitReader.TryReadNextRunInLastByte())
            {
                // The rest of the last byte can be padding, or a code that is cut.
                return;
            }

            // A row that is too long is cut at the width, and the next one starts after the next EOL.
            uint runLength = bitReader.RunLength;
            uint pixelsLeft = (uint)this.width - pixelWritten;
            if (isLastByte && runLength > pixelsLeft)
            {
                // The padding can be 1 bits, which read as a run.
                return;
            }

            bool isRowTooLong = rowsEndAtEol && runLength > pixelsLeft;
            if (isRowTooLong)
            {
                runLength = pixelsLeft;
            }

            // Fill bits can also follow a makeup code, so these runs can have pixels.
            if (bitReader.RunLength == 0 || isRowTooLong || bitReader.IsEndOfScanLine || bitReader.IsEndOfData)
            {
                bitReader.EmptyBits += bitReader.BitPosition - start;
            }

            if (bitReader.IsEndOfData)
            {
                bool isInsideRow = bitReader.RunLength > 0 || (pixelWritten > 0 && pixelWritten < this.width);
                if (isFirstCode || isInsideRow)
                {
                    TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error, the data ends before the first row or inside a row");
                }

                return;
            }

            bool isEolWithoutRow = bitReader.IsEndOfScanLine && bitReader.RunLength == 0 && (isFirstCode || isAfterFullRow);
            isAfterFullRow = false;
            if (isEolWithoutRow)
            {
                rowsEndAtEol |= isFirstCode;
                continue;
            }

            if (bitReader.RunLength > 0)
            {
                ModifiedHuffmanTiffCompression.CheckRun(buffer, bitsWritten, pixelWritten, runLength, this.width);
                ModifiedHuffmanTiffCompression.WriteRun(buffer, bitsWritten, runLength, bitReader.IsWhiteRun);

                bitsWritten += runLength;
                pixelWritten += runLength;

                // The byte count of a strip can be larger than its data.
                if (pixelWritten == this.width && bitsWritten > (buffer.Length - 1) * 8L)
                {
                    return;
                }
            }

            // The row can have too few pixels, or none. The six EOLs at the end of a page count as rows, but like the rows
            // that are missing there they stay white.
            bool isEndOfRow = bitReader.IsEndOfScanLine;
            if (!isEndOfRow && isRowTooLong)
            {
                if (!bitReader.TrySkipToEndOfLine())
                {
                    TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error, no EOL after a row with more pixels than the image width");
                }

                isEndOfRow = true;
            }
            else if (!isEndOfRow && !rowsEndAtEol && pixelWritten == this.width)
            {
                bitReader.StartNewRow();
                isAfterFullRow = true;
                isEndOfRow = true;
            }

            if (isEndOfRow)
            {
                bitsWritten += bitsPerRow - pixelWritten;
                pixelWritten = 0;
                if (bitsWritten >= buffer.Length * 8L)
                {
                    return;
                }
            }
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
    }
}
