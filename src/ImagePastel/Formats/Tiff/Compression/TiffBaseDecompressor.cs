// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression;

/// <summary>
/// The base tiff decompressor class.
/// </summary>
internal abstract class TiffBaseDecompressor : TiffBaseCompression
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TiffBaseDecompressor"/> class.
    /// </summary>
    /// <param name="memoryAllocator">The memory allocator.</param>
    /// <param name="width">The width of the image.</param>
    /// <param name="bitsPerPixel">The bits per pixel.</param>
    /// <param name="predictor">The predictor.</param>
    protected TiffBaseDecompressor(MemoryAllocator memoryAllocator, int width, int bitsPerPixel, TiffPredictor predictor = TiffPredictor.None)
     : base(memoryAllocator, width, bitsPerPixel, predictor)
    {
    }

    /// <summary>
    /// Gets or sets the number of bytes that the last strip read and that do not explain the time to decode it. It is 0 when
    /// the time is in proportion to the rows, however many bytes the strip has.
    /// </summary>
    public long ExcessByteCount { get; protected set; }

    /// <summary>
    /// Gets or sets a value indicating whether the last strip held all the bytes of the output buffer. Only PackBits, LZW and
    /// Deflate report it.
    /// </summary>
    public bool FilledTheBuffer { get; protected set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="ExcessByteCount"/> must be exact. Otherwise, it can be up to the
    /// byte count of the strip.
    /// </summary>
    public bool MeasureExactly { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the last strip was refused because it contradicts the entries of the image.
    /// Missing data at the end of the file does not cause that, so the exception is thrown for a strip cut there too.
    /// </summary>
    protected bool StripContradictsImage { get; set; }

    /// <summary>
    /// Gets a value indicating whether the decompressor itself sets the samples that the strip does not hold to 0.
    /// The buffer is not cleared for it then, which is measurable only where the samples are just copied.
    /// </summary>
    protected virtual bool ClearsMissingSamples => false;

    /// <summary>
    /// Decompresses image data into the supplied buffer.
    /// </summary>
    /// <param name="stream">The <see cref="Stream" /> to read image data from.</param>
    /// <param name="stripOffset">The strip offset of stream.</param>
    /// <param name="stripByteCount">The number of bytes to read from the input stream.</param>
    /// <param name="stripHeight">The height of the strip.</param>
    /// <param name="buffer">The output buffer for uncompressed data.</param>
    public void Decompress(BufferedReadStream stream, ulong stripOffset, ulong stripByteCount, int stripHeight, Span<byte> buffer)
    {
        if (stripByteCount > int.MaxValue)
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF strip byte count of {stripByteCount} bytes is too large.");
        }

        // The decompressors read the byte count into pooled buffers, so a strip that runs past the end of
        // the file is cut there. Otherwise the bytes the file does not hold are whatever the pool held (#430).
        ulong streamLength = (ulong)stream.Length;
        ulong stripStart = Math.Min(stripOffset, streamLength);
        int byteCount = (int)Math.Min(stripByteCount, streamLength - stripStart);

        this.ExcessByteCount = 0;
        this.FilledTheBuffer = false;

        // The strips of an image share the buffer. Rows that this strip does not hold must be 0, not rows of the strip before.
        if (!this.ClearsMissingSamples)
        {
            buffer.Clear();
        }

        stream.Seek((long)stripStart, SeekOrigin.Begin);
        if (byteCount == (long)stripByteCount)
        {
            this.Decompress(stream, byteCount, stripHeight, buffer);
        }
        else
        {
            // A strip cut by the end of the file keeps what was decoded before its data ran out, and the rest of
            // the buffer stays 0. LZW and Deflate stop at the end of their data; PackBits and CCITT find
            // a code cut in two and throw, so every codec decodes a truncated file the same way.
            try
            {
                this.Decompress(stream, byteCount, stripHeight, buffer);
            }
            catch (InvalidImageContentException) when (!this.StripContradictsImage)
            {
            }
        }

        if ((long)stripStart + byteCount < stream.Position)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("Out of range when reading a strip.");
        }
    }

    /// <summary>
    /// Decompresses image data into the supplied buffer.
    /// </summary>
    /// <param name="stream">The <see cref="Stream" /> to read image data from.</param>
    /// <param name="byteCount">The number of bytes to read from the input stream.</param>
    /// <param name="stripHeight">The height of the strip.</param>
    /// <param name="buffer">The output buffer for uncompressed data.</param>
    protected abstract void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer);
}
