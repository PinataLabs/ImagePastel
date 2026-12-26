// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Class to handle cases where TIFF image data is compressed using PackBits compression.
/// </summary>
internal sealed class PackBitsTiffCompression : TiffBaseDecompressor
{
    /// <summary>
    /// A code is at most twice as long as its output.
    /// </summary>
    private const int MaxBytesPerRowByte = 2;

    /// <summary>
    /// The smallest buffer for a strip that is longer than its rows need.
    /// </summary>
    private const int MinBufferLength = 4096;

    /// <summary>
    /// The number of no-operation bytes that are skipped at a time.
    /// </summary>
    private const int NoOperationBlockLength = 64;

    /// <summary>
    /// The end of each long run of no-operation bytes, by the multiples of <see cref="MinBufferLength"/> in the run.
    /// Strips can share a run, and it is then read once.
    /// </summary>
    private readonly Dictionary<long, long> noOperationEnds = new();

    private readonly List<long> visitedPositions = new();

    /// <summary>
    /// The stream that <see cref="noOperationEnds"/> describes.
    /// </summary>
    private BufferedReadStream noOperationStream;

    private IMemoryOwner<byte> compressedDataMemory;

    /// <summary>
    /// The number of bytes of the strip after the ones that were read.
    /// </summary>
    private int unreadBytes;

    /// <summary>
    /// The number of no-operation bytes that were skipped without reading them.
    /// </summary>
    private long skippedBytes;

    /// <summary>
    /// Initializes a new instance of the <see cref="PackBitsTiffCompression" /> class.
    /// </summary>
    /// <param name="memoryAllocator">The memoryAllocator to use for buffer allocations.</param>
    /// <param name="width">The width of the image.</param>
    /// <param name="bitsPerPixel">The number of bits per pixel.</param>
    public PackBitsTiffCompression(MemoryAllocator memoryAllocator, int width, int bitsPerPixel)
            : base(memoryAllocator, width, bitsPerPixel)
    {
    }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        this.unreadBytes = byteCount;
        this.skippedBytes = 0;
        int left = 0;
        try
        {
            left = this.DecodeRows(stream, buffer);
        }
        finally
        {
            // The error of a strip that is cut by the end of the file is ignored, and then all its bytes are read.
            long bytesRead = byteCount - this.unreadBytes - this.skippedBytes - left;
            this.ExcessByteCount = Math.Max(0, bytesRead - (MaxBytesPerRowByte * (long)buffer.Length));
        }
    }

    /// <summary>
    /// Decodes the codes until the rows are full or the data ends.
    /// </summary>
    /// <returns>The number of bytes that were read ahead.</returns>
    private int DecodeRows(BufferedReadStream stream, Span<byte> buffer)
    {
        // This holds the whole strip, unless it has data past the end of its rows or many no-operation bytes. The rest of
        // such a strip is read only when it is needed.
        int byteCount = (int)Math.Min(this.unreadBytes, Math.Max(MaxBytesPerRowByte * (long)buffer.Length, MinBufferLength));
        this.unreadBytes -= byteCount;

        if (this.compressedDataMemory == null)
        {
            this.compressedDataMemory = this.Allocator.Allocate<byte>(byteCount);
        }
        else if (this.compressedDataMemory.Length() < byteCount)
        {
            this.compressedDataMemory.Dispose();
            this.compressedDataMemory = this.Allocator.Allocate<byte>(byteCount);
        }

        Span<byte> compressedData = this.compressedDataMemory.GetSpan();

        stream.Read(compressedData, 0, byteCount);
        int compressedOffset = 0;
        int decompressedOffset = 0;

        while (true)
        {
            DecodeCodes(compressedData.Slice(0, byteCount), buffer, ref compressedOffset, ref decompressedOffset);
            if (decompressedOffset >= buffer.Length)
            {
                break;
            }

            if (compressedOffset < byteCount && compressedData[compressedOffset] == 0x80)
            {
                compressedOffset += this.SkipNoOperationBytes(stream, compressedData, compressedOffset, byteCount);
                continue;
            }

            // The start of the next code, if any.
            int kept = byteCount - compressedOffset;
            if (this.unreadBytes == 0)
            {
                if (kept > 0)
                {
                    TiffThrowHelper.ThrowInvalidImageContentException("Tiff packbits compression error: not enough data.");
                }

                break;
            }

            compressedData.Slice(compressedOffset, kept).CopyTo(compressedData);
            int length = Math.Min(this.unreadBytes, byteCount - kept);
            stream.Read(compressedData, kept, length);
            this.unreadBytes -= length;
            byteCount = kept + length;
            compressedOffset = 0;
        }

        this.FilledTheBuffer = decompressedOffset >= buffer.Length;
        return Math.Max(0, byteCount - compressedOffset);
    }

    /// <summary>
    /// Decodes codes until the rows are full, the data does not hold the whole next code, or no-operation bytes follow each other.
    /// </summary>
    /// <param name="compressedData">The codes.</param>
    /// <param name="buffer">The rows.</param>
    /// <param name="compressedPosition">The offset of the first code. Receives the offset of the next one.</param>
    /// <param name="decompressedPosition">The offset in the rows. Receives the next one.</param>
    private static void DecodeCodes(ReadOnlySpan<byte> compressedData, Span<byte> buffer, ref int compressedPosition, ref int decompressedPosition)
    {
        // The loop takes up to 10% longer without copies of the offsets.
        int compressedOffset = compressedPosition;
        int decompressedOffset = decompressedPosition;

        // Output past the end of the strip is ignored, as LZW ignores data past the end of the strip.
        while (compressedOffset < compressedData.Length && decompressedOffset < buffer.Length)
        {
            byte headerByte = compressedData[compressedOffset];

            if (headerByte <= 127)
            {
                int literalOffset = compressedOffset + 1;
                int literalLength = headerByte + 1;

                if (literalLength > compressedData.Length - literalOffset)
                {
                    break;
                }

                int length = Math.Min(literalLength, buffer.Length - decompressedOffset);
                compressedData.Slice(literalOffset, length).CopyTo(buffer.Slice(decompressedOffset));

                compressedOffset += literalLength + 1;
                decompressedOffset += literalLength;
            }
            else if (headerByte == 0x80)
            {
                compressedOffset += 1;
                if (compressedOffset < compressedData.Length && compressedData[compressedOffset] == 0x80)
                {
                    break;
                }
            }
            else
            {
                if (compressedOffset + 1 >= compressedData.Length)
                {
                    break;
                }

                byte repeatData = compressedData[compressedOffset + 1];
                int repeatLength = Math.Min(257 - headerByte, buffer.Length - decompressedOffset);

                buffer.Slice(decompressedOffset, repeatLength).Fill(repeatData);

                compressedOffset += 2;
                decompressedOffset += repeatLength;
            }
        }

        compressedPosition = compressedOffset;
        decompressedPosition = decompressedOffset;
    }

    /// <summary>
    /// Skips the no-operation bytes at an offset of the buffer.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="compressedData">The buffer. If it holds nothing else after the offset, the bytes after it are skipped too.</param>
    /// <param name="compressedOffset">The offset of the first no-operation byte.</param>
    /// <param name="byteCount">The number of bytes in the buffer.</param>
    /// <returns>The number of bytes skipped in the buffer.</returns>
    private int SkipNoOperationBytes(BufferedReadStream stream, Span<byte> compressedData, int compressedOffset, int byteCount)
    {
        Span<byte> data = compressedData.Slice(compressedOffset, byteCount - compressedOffset);
        int offset = 1;
        while (data.Length - offset >= NoOperationBlockLength && TiffUtils.IsFilledWith(data.Slice(offset, NoOperationBlockLength), 0x80))
        {
            offset += NoOperationBlockLength;
        }

        if (this.unreadBytes > 0 && (offset == data.Length || TiffUtils.IsFilledWith(data.Slice(offset), 0x80)))
        {
            // The buffer is not in use until the next refill.
            int skipped = this.SkipNoOperationBytes(stream, compressedData.Slice(0, MinBufferLength), this.unreadBytes);
            this.unreadBytes -= skipped;
            offset = data.Length;
        }

        return offset;
    }

    /// <summary>
    /// Moves the stream past the no-operation bytes at its position.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="block">A buffer to read into.</param>
    /// <param name="length">The number of bytes left in the strip.</param>
    /// <returns>The number of bytes skipped.</returns>
    private int SkipNoOperationBytes(BufferedReadStream stream, Span<byte> block, int length)
    {
        long start = stream.Position;
        long end = start + length;
        long position = start;
        this.visitedPositions.Clear();
        if (this.noOperationStream != stream)
        {
            this.noOperationEnds.Clear();
            this.noOperationStream = stream;
        }

        while (position < end)
        {
            int blockOffset = (int)(position % MinBufferLength);
            if (blockOffset == 0)
            {
                this.visitedPositions.Add(position);
                if (this.noOperationEnds.TryGetValue(position, out long runEnd))
                {
                    runEnd = Math.Min(runEnd, end);
                    this.skippedBytes += runEnd - position;
                    position = runEnd;
                    stream.Position = position;
                    continue;
                }
            }

            Span<byte> bytes = block.Slice(0, (int)Math.Min(MinBufferLength - blockOffset, end - position));
            stream.Read(bytes);
            if (!TiffUtils.IsFilledWith(bytes, 0x80))
            {
                while (bytes[0] == 0x80)
                {
                    bytes = bytes.Slice(1);
                    position++;
                }

                stream.Position = position;
                break;
            }

            position += bytes.Length;
        }

        foreach (long visited in this.visitedPositions)
        {
            // A strip can end before the run does.
            if (position > visited && (!this.noOperationEnds.TryGetValue(visited, out long runEnd) || position > runEnd))
            {
                this.noOperationEnds[visited] = position;
            }
        }

        return (int)(position - start);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing) => this.compressedDataMemory?.Dispose();
}
