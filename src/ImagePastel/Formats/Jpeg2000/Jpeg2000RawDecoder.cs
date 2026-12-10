// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Jp2;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Decodes JPEG 2000 to its components, stopping after the inverse wavelet and component transforms. It
/// applies no colour conversion and no palette, and reports the JP2 colour boxes without applying them. A PDF
/// renderer uses it for <c>/JPXDecode</c>, where the image dictionary's colour space overrides the file's. It
/// needs no <see cref="Configuration"/>.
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
        (int width, int height, Jpeg2000Component[] components) = Jpeg2000CodestreamDecoder.Decode(codestream, options, cancellationToken);
        (int originX, int originY) = ReadOrigin(codestream, options.DiscardLevels);
        return new Jpeg2000RawImage(width, height, components, Jpeg2000ColorMetadata.Empty, originX, originY);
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
        (int width, int height, Jpeg2000Component[] components) = Jpeg2000CodestreamDecoder.Decode(codestream, options, cancellationToken);
        (int originX, int originY) = ReadOrigin(codestream, options.DiscardLevels);
        return new Jpeg2000RawImage(width, height, components, jp2.ColorMetadata, originX, originY);
    }

    // The image area's top left corner (XOsiz, YOsiz) as SIZ gives it, scaled to the decoded resolution. SIZ
    // follows SOC at fixed offsets; the codestream decoder has already rejected a header that is not so.
    private static (int X, int Y) ReadOrigin(ReadOnlySpan<byte> codestream, int discardLevels)
    {
        if (codestream.Length < 24 || codestream[2] != 0xFF || codestream[3] != 0x51)
        {
            return (0, 0);
        }

        int shift = Math.Clamp(discardLevels, 0, 31);
        return (Reduce(BinaryPrimitives.ReadUInt32BigEndian(codestream.Slice(16)), shift), Reduce(BinaryPrimitives.ReadUInt32BigEndian(codestream.Slice(20)), shift));

        static int Reduce(uint origin, int shift) => (int)Math.Min(int.MaxValue, (origin + (1L << shift) - 1) >> shift);
    }
}
