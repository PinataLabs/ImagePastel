// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.IO.Compression;
using PinataLabs.ImagePastel.Compression.Zlib;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Formats.Tiff.PhotometricInterpretation;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Class to handle cases where TIFF image data is compressed using Deflate compression.
/// </summary>
/// <remarks>
/// Note that the 'OldDeflate' compression type is identical to the 'Deflate' compression type.
/// </remarks>
internal sealed class DeflateTiffCompression : TiffBaseDecompressor
{
    private readonly bool isBigEndian;

    private readonly TiffColorType colorType;

    /// <summary>
    /// Initializes a new instance of the <see cref="DeflateTiffCompression" /> class.
    /// </summary>
    /// <param name="memoryAllocator">The memoryAllocator to use for buffer allocations.</param>
    /// <param name="width">The image width.</param>
    /// <param name="bitsPerPixel">The bits used per pixel.</param>
    /// <param name="colorType">The color type of the pixel data.</param>
    /// <param name="predictor">The tiff predictor used.</param>
    /// <param name="isBigEndian">if set to <c>true</c> decodes the pixel data as big endian, otherwise as little endian.</param>
    public DeflateTiffCompression(MemoryAllocator memoryAllocator, int width, int bitsPerPixel, TiffColorType colorType, TiffPredictor predictor, bool isBigEndian)
        : base(memoryAllocator, width, bitsPerPixel, predictor)
    {
        this.colorType = colorType;
        this.isBigEndian = isBigEndian;
    }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        try
        {
            Inflate(stream, byteCount, buffer);
        }
        catch (InvalidDataException ex)
        {
            // Only inflating tells whether deflate data is valid. DeflateStream reports bad data so.
            throw new InvalidImageContentException("TIFF strip holds invalid deflate data.", ex);
        }
        catch (ImageFormatException ex) when (ex is not InvalidImageContentException)
        {
            // ZlibInflateStream, shared with PNG, reports a bad zlib header so.
            throw new InvalidImageContentException("TIFF strip holds an invalid zlib header.", ex);
        }

        if (this.Predictor == TiffPredictor.Horizontal)
        {
            HorizontalPredictor.Undo(buffer, this.Width, this.colorType, this.isBigEndian);
        }
    }

    private static void Inflate(BufferedReadStream stream, int byteCount, Span<byte> buffer)
    {
        long pos = stream.Position;
        using var deframeStream = new ZlibInflateStream(
            stream,
            () =>
            {
                int left = (int)(byteCount - (stream.Position - pos));
                return left > 0 ? left : 0;
            });

        deframeStream.AllocateNewBytes(byteCount, true);
        DeflateStream dataStream = deframeStream.CompressedStream;

        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int bytesRead = dataStream.Read(buffer, totalRead, buffer.Length - totalRead);
            if (bytesRead <= 0)
            {
                break;
            }

            totalRead += bytesRead;
        }

        // At the end of the data, DeflateStream can leave a few bytes in the buffer after the ones that it reports.
        buffer.Slice(totalRead).Clear();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
    }
}
