// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Detects Canon CR2 files from their first bytes.
/// </summary>
public sealed class Cr2ImageFormatDetector : IImageFormatDetector
{
    /// <inheritdoc/>
    public int HeaderSize => 12;

    /// <inheritdoc/>
    public IImageFormat DetectFormat(ReadOnlySpan<byte> header)
        => IsCr2(header) ? Cr2Format.Instance : null;

    /// <summary>
    /// Tells whether a file header is a CR2 header: a little-endian TIFF header, then "CR" at bytes 8 and 9
    /// and the major version 2 at byte 10 (libopenraw, "Canon CR2" format page, header table).
    /// </summary>
    /// <param name="header">The first bytes of the file.</param>
    /// <returns>True for a CR2 header.</returns>
    internal static bool IsCr2(ReadOnlySpan<byte> header)
        => header.Length >= 12
        && header[0] == (byte)'I' && header[1] == (byte)'I' && header[2] == 0x2A && header[3] == 0
        && header[8] == (byte)'C' && header[9] == (byte)'R' && header[10] == 2;
}
