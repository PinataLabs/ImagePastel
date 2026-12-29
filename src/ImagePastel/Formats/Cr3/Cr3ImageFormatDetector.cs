// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Detects Canon CR3 files: their first box is a file type box with the major brand "crx ".
/// </summary>
internal sealed class Cr3ImageFormatDetector : IImageFormatDetector
{
    /// <inheritdoc/>
    public int HeaderSize => 12;

    /// <inheritdoc/>
    public IImageFormat DetectFormat(ReadOnlySpan<byte> header)
        => header.Length >= this.HeaderSize
        && header[4] == (byte)'f' && header[5] == (byte)'t' && header[6] == (byte)'y' && header[7] == (byte)'p'
        && header.Slice(8, 4).SequenceEqual(Cr3Constants.MajorBrand)
        ? Cr3Format.Instance
        : null;
}
