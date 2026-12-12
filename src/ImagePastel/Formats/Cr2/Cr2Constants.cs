// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Cr2;

internal static class Cr2Constants
{
    /// <summary>
    /// The length of the CR2 file header: the 8-byte TIFF header, then "CR", the major and minor version
    /// and the offset of the raw IFD (libopenraw, "Canon CR2" format page, header table).
    /// </summary>
    public const int HeaderSize = 16;

    /// <summary>
    /// The most photosites a raw mosaic may have.
    /// </summary>
    public const long MaxMosaicPixels = 1L << 28;

    public static readonly IEnumerable<string> MimeTypes = new[] { "image/x-canon-cr2" };

    public static readonly IEnumerable<string> FileExtensions = new[] { "cr2" };
}
