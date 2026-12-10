// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Jp2;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Decodes JPEG 2000 to its components, stopping after the inverse wavelet and component transforms. It
/// applies no colour conversion and no palette, and reports the JP2 colour boxes without applying them. A PDF
/// renderer uses it for <c>/JPXDecode</c>, where the image dictionary's colour space overrides the file's.
/// Opacity channels are returned as stored: when a channel definition marks one as premultiplied, the colour
/// channels stay premultiplied and the caller divides them out if it needs to. It needs no
/// <see cref="Configuration"/>.
/// </summary>
/// <remarks>
/// Every method throws <see cref="InvalidImageContentException"/> for malformed input,
/// <see cref="NotSupportedException"/> for a valid feature this decoder does not support, such as a
/// High-Throughput (Part 15) codestream, <see cref="Memory.InvalidMemoryOperationException"/> when a limit in
/// <see cref="Jpeg2000RawDecoderOptions"/> would be passed, and <see cref="OperationCanceledException"/> when
/// the token is cancelled.
/// </remarks>
public static class Jpeg2000RawDecoder
{
    /// <summary>Decodes a raw codestream, which starts with the SOC marker <c>FF 4F</c>.</summary>
    /// <param name="codestream">The codestream.</param>
    /// <param name="options">The options, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">The token to cancel the decode.</param>
    /// <returns>The decoded image.</returns>
    public static Jpeg2000RawImage DecodeCodestream(ReadOnlySpan<byte> codestream, Jpeg2000RawDecoderOptions options = null, CancellationToken cancellationToken = default)
    {
        options ??= new Jpeg2000RawDecoderOptions();
        (GridRectangle area, Jpeg2000Component[] components) = Jpeg2000CodestreamDecoder.Decode(codestream, options, cancellationToken);
        return new Jpeg2000RawImage(area.Width, area.Height, components, Jpeg2000ColorMetadata.Empty, area.X0, area.Y0);
    }

    /// <summary>Decodes a JP2 or JPX file, which starts with the signature box. A JPX file's first codestream is decoded.</summary>
    /// <param name="file">The file.</param>
    /// <param name="options">The options, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">The token to cancel the decode.</param>
    /// <returns>The decoded image, with the file's colour metadata.</returns>
    public static Jpeg2000RawImage DecodeJp2(ReadOnlySpan<byte> file, Jpeg2000RawDecoderOptions options = null, CancellationToken cancellationToken = default)
    {
        Jp2File jp2 = Jp2FileReader.Read(file);
        ReadOnlySpan<byte> codestream = file.Slice(jp2.CodestreamOffset, jp2.CodestreamLength);
        options ??= new Jpeg2000RawDecoderOptions();
        (GridRectangle area, Jpeg2000Component[] components) = Jpeg2000CodestreamDecoder.Decode(codestream, options, cancellationToken);
        return new Jpeg2000RawImage(area.Width, area.Height, components, jp2.ColorMetadata, area.X0, area.Y0);
    }
}
