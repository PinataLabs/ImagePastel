// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Class to handle cases where TIFF image data is compressed using Modified Huffman Compression.
/// </summary>
internal sealed class ModifiedHuffmanTiffCompression : TiffBaseDecompressor
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ModifiedHuffmanTiffCompression" /> class.
    /// </summary>
    /// <param name="allocator">The memory allocator.</param>
    /// <param name="fillOrder">The logical order of bits within a byte.</param>
    /// <param name="width">The image width.</param>
    /// <param name="bitsPerPixel">The number of bits per pixel.</param>
    public ModifiedHuffmanTiffCompression(MemoryAllocator allocator, TiffFillOrder fillOrder, int width, int bitsPerPixel)
        : base(allocator, width, bitsPerPixel)
    {
        this.FillOrder = fillOrder;
    }

    /// <summary>
    /// Gets the logical order of bits within a byte.
    /// </summary>
    private TiffFillOrder FillOrder { get; }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        using var bitReader = new ModifiedHuffmanBitReader(stream, this.FillOrder, byteCount, this.Allocator);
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

    private void DecodeRows(ModifiedHuffmanBitReader bitReader, Span<byte> buffer)
    {
        uint bitsWritten = 0;
        uint pixelsWritten = 0;
        while (bitReader.HasMoreData)
        {
            long start = bitReader.BitPosition;
            bitReader.ReadNextRun();

            if (bitReader.RunLength > 0)
            {
                CheckRun(buffer, bitsWritten, pixelsWritten, bitReader.RunLength, this.Width);
                WriteRun(buffer, bitsWritten, bitReader.RunLength, bitReader.IsWhiteRun);

                bitsWritten += bitReader.RunLength;
                pixelsWritten += bitReader.RunLength;
            }
            else
            {
                bitReader.EmptyBits += bitReader.BitPosition - start;
            }

            if (pixelsWritten == this.Width)
            {
                bitReader.StartNewRow();
                pixelsWritten = 0;

                // Each row starts on a byte boundary.
                bitsWritten = (bitsWritten + 7) & ~7u;

                // The byte count of a strip can be larger than its data.
                if (bitsWritten == buffer.Length * 8L)
                {
                    return;
                }
            }
        }

        DecodeLastByte(buffer, bitsWritten, pixelsWritten, bitReader, this.Width);
    }

    /// <summary>
    /// Writes a run to the strip buffer: 0 bits for white and 1 bits for black, whatever the
    /// PhotometricInterpretation is. The color decoder applies the interpretation.
    /// </summary>
    /// <param name="buffer">The strip buffer, which must be 0 before the first run.</param>
    /// <param name="bitsWritten">The bits written to the strip buffer so far.</param>
    /// <param name="runLength">The length of the run.</param>
    /// <param name="isWhiteRun">True, if the pixels of the run are white.</param>
    internal static void WriteRun(Span<byte> buffer, uint bitsWritten, uint runLength, bool isWhiteRun)
    {
        if (!isWhiteRun)
        {
            BitWriterUtils.WriteBits(buffer, (int)bitsWritten, runLength, 1);
        }
    }

    /// <summary>
    /// Decodes the runs that are left in the last byte of the strip, which can hold several runs or a whole narrow row.
    /// The byte can also hold only fill bits, so this stops without an exception at the first run that is cut or too long.
    /// </summary>
    /// <param name="buffer">The strip buffer.</param>
    /// <param name="bitsWritten">The bits written to the strip buffer so far.</param>
    /// <param name="pixelsWritten">The pixels written to the current row so far.</param>
    /// <param name="bitReader">The bit reader.</param>
    /// <param name="width">The image width.</param>
    internal static void DecodeLastByte(Span<byte> buffer, uint bitsWritten, uint pixelsWritten, T4BitReader bitReader, int width)
    {
        while (pixelsWritten < width
            && bitReader.TryReadNextRunInLastByte()
            && bitReader.RunLength <= Math.Min((uint)width - pixelsWritten, ((ulong)buffer.Length * 8) - bitsWritten))
        {
            WriteRun(buffer, bitsWritten, bitReader.RunLength, bitReader.IsWhiteRun);
            bitsWritten += bitReader.RunLength;
            pixelsWritten += bitReader.RunLength;
        }
    }

    /// <summary>
    /// Checks that a run of pixels ends within its row and within the strip.
    /// </summary>
    /// <param name="buffer">The strip buffer.</param>
    /// <param name="bitsWritten">The bits written to the strip buffer so far.</param>
    /// <param name="pixelsWritten">The pixels written to the current row so far.</param>
    /// <param name="runLength">The length of the run.</param>
    /// <param name="width">The image width.</param>
    internal static void CheckRun(Span<byte> buffer, uint bitsWritten, uint pixelsWritten, uint runLength, int width)
    {
        if (runLength > (uint)width - pixelsWritten)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error, decoded more pixels then image width");
        }

        if (runLength > ((ulong)buffer.Length * 8) - bitsWritten)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error, decoded more rows than the strip holds");
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
    }
}
