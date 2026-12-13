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
    private readonly byte whiteValue;

    private readonly byte blackValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="ModifiedHuffmanTiffCompression" /> class.
    /// </summary>
    /// <param name="allocator">The memory allocator.</param>
    /// <param name="fillOrder">The logical order of bits within a byte.</param>
    /// <param name="width">The image width.</param>
    /// <param name="bitsPerPixel">The number of bits per pixel.</param>
    /// <param name="photometricInterpretation">The photometric interpretation.</param>
    public ModifiedHuffmanTiffCompression(MemoryAllocator allocator, TiffFillOrder fillOrder, int width, int bitsPerPixel, TiffPhotometricInterpretation photometricInterpretation)
        : base(allocator, width, bitsPerPixel)
    {
        this.FillOrder = fillOrder;
        bool isWhiteZero = photometricInterpretation == TiffPhotometricInterpretation.WhiteIsZero;
        this.whiteValue = (byte)(isWhiteZero ? 0 : 1);
        this.blackValue = (byte)(isWhiteZero ? 1 : 0);
    }

    /// <summary>
    /// Gets the logical order of bits within a byte.
    /// </summary>
    private TiffFillOrder FillOrder { get; }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        using var bitReader = new ModifiedHuffmanBitReader(stream, this.FillOrder, byteCount, this.Allocator);

        buffer.Clear();
        uint bitsWritten = 0;
        uint pixelsWritten = 0;
        while (bitReader.HasMoreData)
        {
            bitReader.ReadNextRun();

            if (bitReader.RunLength > 0)
            {
                CheckRun(buffer, bitsWritten, pixelsWritten, bitReader.RunLength, this.Width);
                if (bitReader.IsWhiteRun)
                {
                    BitWriterUtils.WriteBits(buffer, (int)bitsWritten, bitReader.RunLength, this.whiteValue);
                }
                else
                {
                    BitWriterUtils.WriteBits(buffer, (int)bitsWritten, bitReader.RunLength, this.blackValue);
                }

                bitsWritten += bitReader.RunLength;
                pixelsWritten += bitReader.RunLength;
            }

            if (pixelsWritten == this.Width)
            {
                bitReader.StartNewRow();
                pixelsWritten = 0;

                // Write padding bits, if necessary.
                uint pad = 8 - (bitsWritten % 8);
                if (pad != 8)
                {
                    BitWriterUtils.WriteBits(buffer, (int)bitsWritten, pad, 0);
                    bitsWritten += pad;
                }
            }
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
