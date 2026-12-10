// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Detects JPEG 2000 images: a JP2 or JPX file by its 12-byte signature box, and a bare codestream by its
/// <c>FF 4F FF 51</c> start (the SOC and SIZ markers).
/// </summary>
public sealed class Jpeg2000ImageFormatDetector : IImageFormatDetector
{
    /// <inheritdoc />
    public int HeaderSize => Jpeg2000Constants.FileSignature.Length;

    /// <inheritdoc />
    public IImageFormat DetectFormat(ReadOnlySpan<byte> header)
        => header.StartsWith(Jpeg2000Constants.FileSignature) || header.StartsWith(Jpeg2000Constants.CodestreamSignature) ? Jpeg2000Format.Instance : null;
}
