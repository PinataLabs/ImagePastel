// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Class to handle cases where TIFF image data is compressed using CCITT T6 compression.
/// </summary>
internal sealed class T6TiffCompression : TiffBaseDecompressor
{
    /// <summary>
    /// The value of the pixels of a white run in a scan line. The pixels of a black run are 255.
    /// </summary>
    private const byte White = 0;

    private readonly int width;

    private readonly bool uncompressedMode;

    /// <summary>
    /// Initializes a new instance of the <see cref="T6TiffCompression" /> class.
    /// </summary>
    /// <param name="allocator">The memory allocator.</param>
    /// <param name="fillOrder">The logical order of bits within a byte.</param>
    /// <param name="width">The image width.</param>
    /// <param name="bitsPerPixel">The number of bits per pixel.</param>
    /// <param name="faxOptions">The T6Options, which may allow uncompressed mode.</param>
    public T6TiffCompression(
        MemoryAllocator allocator,
        TiffFillOrder fillOrder,
        int width,
        int bitsPerPixel,
        FaxCompressionOptions faxOptions)
        : base(allocator, width, bitsPerPixel)
    {
        this.FillOrder = fillOrder;
        this.width = width;
        this.uncompressedMode = faxOptions.HasFlag(FaxCompressionOptions.UncompressedMode);
    }

    /// <summary>
    /// Gets the logical order of bits within a byte.
    /// </summary>
    private TiffFillOrder FillOrder { get; }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        using var bitReader = new T6BitReader(stream, this.FillOrder, byteCount, this.Allocator);
        try
        {
            this.DecodeRows(bitReader, stripHeight, buffer);
        }
        finally
        {
            // The error of a strip that is cut by the end of the file is ignored.
            this.ExcessByteCount = bitReader.CountExcessBytes(stripHeight, buffer.Length);
        }
    }

    private void DecodeRows(T6BitReader bitReader, int height, Span<byte> buffer)
    {
        using System.Buffers.IMemoryOwner<byte> scanLineBuffer = this.Allocator.Allocate<byte>(this.width * 2);
        Span<byte> scanLine = scanLineBuffer.GetSpan().Slice(0, this.width);
        Span<byte> referenceScanLineSpan = scanLineBuffer.GetSpan().Slice(this.width, this.width);

        var referenceScanLine = new CcittReferenceScanline(this.width);
        uint bitsWritten = 0;
        for (int y = 0; y < height; y++)
        {
            scanLine.Clear();
            if (!TryDecode2DScanline(bitReader, this.uncompressedMode, y == 0, referenceScanLine, scanLine))
            {
                // The missing rows are white, as TIFF 6.0 says for an EOFB before the expected number of lines.
                // The buffer is already 0 there.
                return;
            }

            bitsWritten = WriteScanLine(buffer, scanLine, bitsWritten);

            scanLine.CopyTo(referenceScanLineSpan);
            referenceScanLine = new CcittReferenceScanline(referenceScanLineSpan);
        }
    }

    private static uint WriteScanLine(Span<byte> buffer, Span<byte> scanLine, uint bitsWritten)
    {
        // White runs are 0 bits and black runs are 1 bits, whatever the PhotometricInterpretation is.
        // The color decoder applies the interpretation.
        while (!scanLine.IsEmpty)
        {
            // The samples are 0 or 255.
            byte sample = scanLine[0];
            int runLength = scanLine.IndexOf((byte)~sample);
            if (runLength < 0)
            {
                runLength = scanLine.Length;
            }

            BitWriterUtils.WriteBits(buffer, (int)bitsWritten, (uint)runLength, (byte)(sample == White ? 0 : 1));
            bitsWritten += (uint)runLength;
            scanLine = scanLine.Slice(runLength);
        }

        // Write padding bytes, if necessary.
        uint remainder = bitsWritten % 8;
        if (remainder != 0)
        {
            uint padding = 8 - remainder;
            BitWriterUtils.WriteBits(buffer, (int)bitsWritten, padding, 0);
            bitsWritten += padding;
        }

        return bitsWritten;
    }

    /// <summary>
    /// Decodes a row, unless the data ends before it. Data that ends inside a row is an error. So is a strip with no row,
    /// unless it has an EOFB.
    /// </summary>
    /// <returns>False, if the data ends before the row.</returns>
    private static bool TryDecode2DScanline(T6BitReader bitReader, bool uncompressedMode, bool isFirstRow, CcittReferenceScanline referenceScanline, Span<byte> scanline)
    {
        int width = scanline.Length;
        bitReader.StartNewRow();

        // 2D Encoding variables.
        int a0 = -1;
        byte fillByte = White;

        // Process every code word in this scanline.
        int unpacked = 0;
        bool isStartOfRow = true;
        while (true)
        {
            long start = bitReader.BitPosition;
            int previous = unpacked;

            // Read next code word and advance pass it.
            bitReader.ReadNextCodeWord();
            if (isStartOfRow && bitReader.TryReadEndOfData(start, isFirstRow))
            {
                return false;
            }

            isStartOfRow = false;

            // A horizontal code does not use b1. The search for it can pass over the whole row, and a row can hold many
            // horizontal codes that do not move a0.
            int b1 = bitReader.Code.Type == CcittTwoDimensionalCodeType.Horizontal ? 0 : referenceScanline.FindB1(a0, fillByte);

            // Switch on the code word.
            int a1;
            switch (bitReader.Code.Type)
            {
                case CcittTwoDimensionalCodeType.None:
                    TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error, could not read a valid code word.");
                    break;

                case CcittTwoDimensionalCodeType.Pass:
                    int b2 = referenceScanline.FindB2(b1);
                    FillTo(scanline, unpacked, b2, fillByte);
                    unpacked = b2;
                    a0 = b2;
                    break;
                case CcittTwoDimensionalCodeType.Horizontal:
                    // Decode M(a0a1)
                    bitReader.ReadNextRun();
                    int runLength = (int)bitReader.RunLength;
                    if (runLength > (uint)(scanline.Length - unpacked))
                    {
                        TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error");
                    }

                    scanline.Slice(unpacked, runLength).Fill(fillByte);
                    unpacked += runLength;
                    fillByte = (byte)~fillByte;

                    // Decode M(a1a2)
                    bitReader.ReadNextRun();
                    runLength = (int)bitReader.RunLength;
                    if (runLength > (uint)(scanline.Length - unpacked))
                    {
                        TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error");
                    }

                    scanline.Slice(unpacked, runLength).Fill(fillByte);
                    unpacked += runLength;
                    fillByte = (byte)~fillByte;

                    // Prepare next a0
                    a0 = unpacked;
                    break;

                case CcittTwoDimensionalCodeType.Vertical0:
                    a1 = b1;
                    FillTo(scanline, unpacked, a1, fillByte);
                    unpacked = a1;
                    a0 = a1;
                    fillByte = (byte)~fillByte;
                    bitReader.SwapColor();
                    break;

                case CcittTwoDimensionalCodeType.VerticalR1:
                    a1 = b1 + 1;
                    FillTo(scanline, unpacked, a1, fillByte);
                    unpacked = a1;
                    a0 = a1;
                    fillByte = (byte)~fillByte;
                    bitReader.SwapColor();
                    break;

                case CcittTwoDimensionalCodeType.VerticalR2:
                    a1 = b1 + 2;
                    FillTo(scanline, unpacked, a1, fillByte);
                    unpacked = a1;
                    a0 = a1;
                    fillByte = (byte)~fillByte;
                    bitReader.SwapColor();
                    break;

                case CcittTwoDimensionalCodeType.VerticalR3:
                    a1 = b1 + 3;
                    FillTo(scanline, unpacked, a1, fillByte);
                    unpacked = a1;
                    a0 = a1;
                    fillByte = (byte)~fillByte;
                    bitReader.SwapColor();
                    break;

                case CcittTwoDimensionalCodeType.VerticalL1:
                    a1 = b1 - 1;
                    FillTo(scanline, unpacked, a1, fillByte);
                    unpacked = a1;
                    a0 = a1;
                    fillByte = (byte)~fillByte;
                    bitReader.SwapColor();
                    break;

                case CcittTwoDimensionalCodeType.VerticalL2:
                    a1 = b1 - 2;
                    FillTo(scanline, unpacked, a1, fillByte);
                    unpacked = a1;
                    a0 = a1;
                    fillByte = (byte)~fillByte;
                    bitReader.SwapColor();
                    break;

                case CcittTwoDimensionalCodeType.VerticalL3:
                    a1 = b1 - 3;
                    FillTo(scanline, unpacked, a1, fillByte);
                    unpacked = a1;
                    a0 = a1;
                    fillByte = (byte)~fillByte;
                    bitReader.SwapColor();
                    break;

                default:
                    // An extension code switches to uncompressed mode. T6Options says whether the file may use it.
                    if (uncompressedMode)
                    {
                        TiffThrowHelper.ThrowNotSupported("TIFF CCITT T6 uncompressed mode is not supported.");
                    }

                    TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error, an extension code where T6Options does not allow uncompressed mode.");
                    break;
            }

            if (unpacked == previous)
            {
                bitReader.EmptyBits += bitReader.BitPosition - start;
            }

            // This line is fully unpacked. Should exit and process next line.
            if (unpacked == width)
            {
                return true;
            }

            if (unpacked > width)
            {
                TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error, unpacked data > width");
            }
        }
    }

    private static void FillTo(Span<byte> scanline, int unpacked, int end, byte fillByte)
    {
        if (end < unpacked || end > scanline.Length)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("ccitt compression parsing error, a code word points outside the row.");
        }

        scanline.Slice(unpacked, end - unpacked).Fill(fillByte);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
    }
}
