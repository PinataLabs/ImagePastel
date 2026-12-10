// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Constants for the JPEG 2000 format.
/// </summary>
internal static class Jpeg2000Constants
{
    /// <summary>
    /// The file extensions that equate to JPEG 2000.
    /// </summary>
    public static readonly IEnumerable<string> FileExtensions = new[] { "jp2", "jpx", "jpf", "j2k", "j2c", "jpc" };

    /// <summary>
    /// The mime types that equate to JPEG 2000.
    /// </summary>
    public static readonly IEnumerable<string> MimeTypes = new[] { "image/jp2", "image/jpx", "image/j2k" };

    /// <summary>
    /// The signature box of a JP2 or JPX file: a 12-byte <c>jP  </c> box.
    /// </summary>
    public static readonly byte[] FileSignature = { 0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A };

    /// <summary>
    /// The start of a bare codestream: the SOC and SIZ markers.
    /// </summary>
    public static readonly byte[] CodestreamSignature = { 0xFF, 0x4F, 0xFF, 0x51 };
}
