// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Class to handle cases where TIFF image data is compressed using LZW compression.
/// </summary>
internal sealed class LzwTiffCompression : TiffBaseDecompressor
{
    private readonly bool isBigEndian;

    private readonly int bitsPerSample;

    private readonly int samplesPerStrip;

    private readonly TiffLzwDecoder decoder = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="LzwTiffCompression" /> class.
    /// </summary>
    /// <param name="memoryAllocator">The memoryAllocator to use for buffer allocations.</param>
    /// <param name="width">The number of sample groups in a row, which is the image width except for a predictor on subsampled YCbCr data.</param>
    /// <param name="bitsPerPixel">The bits used per pixel.</param>
    /// <param name="bitsPerSample">The number of bits per sample.</param>
    /// <param name="samplesPerStrip">The number of samples per pixel that a strip holds, which is 1 for planar data.</param>
    /// <param name="predictor">The tiff predictor used.</param>
    /// <param name="isBigEndian">if set to <c>true</c> decodes the pixel data as big endian, otherwise as little endian.</param>
    public LzwTiffCompression(MemoryAllocator memoryAllocator, int width, int bitsPerPixel, int bitsPerSample, int samplesPerStrip, TiffPredictor predictor, bool isBigEndian)
        : base(memoryAllocator, width, bitsPerPixel, predictor)
    {
        this.bitsPerSample = bitsPerSample;
        this.samplesPerStrip = samplesPerStrip;
        this.isBigEndian = isBigEndian;
    }

    /// <inheritdoc/>
    protected override void Decompress(BufferedReadStream stream, int byteCount, int stripHeight, Span<byte> buffer)
    {
        this.DecompressedByteCount = this.decoder.DecodePixels(stream, buffer);

        if (this.Predictor == TiffPredictor.Horizontal)
        {
            HorizontalPredictor.Undo(buffer, this.Width, this.bitsPerSample, this.samplesPerStrip, this.isBigEndian);
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
    }
}
