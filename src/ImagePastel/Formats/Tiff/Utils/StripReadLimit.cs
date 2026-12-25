// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Tiff.Utils;

/// <summary>
/// Limits the bytes of compressed strips that do not explain the time to decode them, over all pages of a file. In a file
/// whose strips have data of their own, these bytes are at most the file, but strips can also share their data, and a
/// small file then takes minutes to decode.
/// </summary>
/// <remarks>
/// A strip can share its data with any number of others, and its byte count can be larger than its data. Neither counts:
/// the time to decode such strips is in proportion to their pixels. What counts are the bytes that give no pixels, such as
/// codes for runs of no pixels, tables, and scans that hold no samples. Each decompressor measures them, see
/// <see cref="Compression.TiffBaseDecompressor.ExcessByteCount"/>.
/// </remarks>
internal sealed class StripReadLimit
{
    /// <summary>
    /// The number of bytes that the strips can count for each byte of the file.
    /// </summary>
    private const int FileLengthFactor = 16;

    /// <summary>
    /// The number of bytes that the strips of any file can count in addition. The slowest codec, CCITT, reads it in under 1 s.
    /// </summary>
    private const int Allowance = 4 * 1024 * 1024;

    private readonly long fileLength;

    private readonly long maxTotal;

    private long total;

    /// <summary>
    /// Initializes a new instance of the <see cref="StripReadLimit"/> class.
    /// </summary>
    /// <param name="fileLength">The length of the file.</param>
    public StripReadLimit(long fileLength)
    {
        this.fileLength = fileLength;
        this.maxTotal = (Math.Min(fileLength, (long.MaxValue - Allowance) / FileLengthFactor) * FileLengthFactor) + Allowance;
    }

    /// <summary>
    /// Gets a value indicating whether the strips count more than the length of the file. The count of a strip can be too
    /// large up to there. After that it must be exact.
    /// </summary>
    public bool CountsMoreThanTheFile => this.total > this.fileLength;

    /// <summary>
    /// Counts the bytes of a strip.
    /// </summary>
    /// <param name="excessByteCount">The number of bytes that do not explain the time to decode the strip.</param>
    /// <exception cref="InvalidImageContentException">The number of bytes is above the limit.</exception>
    public void Add(long excessByteCount)
    {
        if (excessByteCount > this.maxTotal - this.total)
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"The TIFF strips hold more than {this.maxTotal} bytes that give no pixels, the limit for a file of {this.fileLength} bytes.");
        }

        this.total += excessByteCount;
    }
}
