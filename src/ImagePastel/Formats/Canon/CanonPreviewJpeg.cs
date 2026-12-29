// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Canon;

/// <summary>
/// Reads the preview JPEG that a Canon raw file embeds. A preview the JPEG decoder cannot read is broken content of
/// the raw file.
/// </summary>
internal static class CanonPreviewJpeg
{
    public static Image<TPixel> Decode<TPixel>(Configuration configuration, ReadOnlyMemory<byte> jpeg, string formatName, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        try
        {
            using var stream = new ReadOnlyMemoryStream(jpeg);
            return CreateDecoder().Decode<TPixel>(configuration, stream, cancellationToken);
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            throw Unreadable(formatName, ex);
        }
    }

    public static IImageInfo Identify(Configuration configuration, ReadOnlyMemory<byte> jpeg, string formatName, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new ReadOnlyMemoryStream(jpeg);
            return CreateDecoder().Identify(configuration, stream, cancellationToken);
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            throw Unreadable(formatName, ex);
        }
    }

    // The raw file's metadata replaces the preview's, and an Exif of any size would be parsed without a budget.
    private static JpegDecoder CreateDecoder() => new() { IgnoreMetadata = true };

    private static bool IsUnreadable(Exception ex)
        => ex is NotSupportedException or (ImageFormatException and not InvalidImageContentException);

    private static InvalidImageContentException Unreadable(string formatName, Exception inner)
        => new($"{formatName} embedded preview is not a JPEG that can be read.", inner);
}
