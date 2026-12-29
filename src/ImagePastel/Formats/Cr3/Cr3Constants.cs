// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Cr3;

internal static class Cr3Constants
{
    /// <summary>
    /// The most photosites a raw mosaic may have.
    /// </summary>
    public const long MaxMosaicPixels = 1L << 28;

    public static readonly IEnumerable<string> MimeTypes = new[] { "image/x-canon-cr3" };

    public static readonly IEnumerable<string> FileExtensions = new[] { "cr3" };

    /// <summary>
    /// Gets the major brand of the file type box (the CR3 samples; canon_cr3 readme, "ftyp").
    /// </summary>
    public static ReadOnlySpan<byte> MajorBrand => new[] { (byte)'c', (byte)'r', (byte)'x', (byte)' ' };

    /// <summary>
    /// Gets how the CNCV box of a Canon RAW movie starts.
    /// </summary>
    public static ReadOnlySpan<byte> MovieVersionPrefix => "CanonCRM"u8;

    /// <summary>
    /// Gets the CNCV value of a RAW burst roll (canon_cr3 readme, "CNCV").
    /// </summary>
    public static ReadOnlySpan<byte> BurstRollVersion => "CanonCR3_001/01.09.00/01.00.00"u8;
}
