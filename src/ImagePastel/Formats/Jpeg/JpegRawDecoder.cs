// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using PinataLabs.ImagePastel.IO;

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// Decodes a JPEG to its stored components, after the YCbCr or YCCK transform and before any conversion to RGB
/// or from CMYK. A PDF renderer uses it for <c>/DCTDecode</c>, where the image dictionary's colour space,
/// <c>/Decode</c> array, colour key and ICC profile apply to the stored inks. It uses the same Huffman decoder,
/// inverse DCT, chroma upsampling and colour converters as <see cref="JpegDecoder"/>, so for each file the
/// samples are the ones the normal decode converts to pixels.
/// </summary>
/// <remarks>
/// <para>
/// What the samples hold depends on the frame's component count and on the colour space the decoder deduces. The
/// deduction is the one <see cref="JpegDecoder"/> makes: an Adobe APP14 segment decides first, then a JFIF
/// segment, then the component ids, and an all-zero Adobe segment counts as absent.
/// </para>
/// <list type="bullet">
/// <item><description>One component: the grey samples.</description></item>
/// <item><description>Three components: RGB. A frame the decoder reads as YCbCr, which is the usual case, goes
/// through the same YCbCr to RGB conversion as the normal decode and is returned as R, G and B. A frame it reads as
/// RGB (Adobe transform 0, or the component ids <c>R</c>, <c>G</c>, <c>B</c>) is returned as stored.</description></item>
/// <item><description>Four components: C, M, Y and K as stored in a CMYK file. A frame the decoder reads as CMYK
/// (no Adobe segment, or Adobe transform 0) is returned as stored. A frame it reads as YCCK (Adobe transform 2) has
/// its first three components converted from YCC to RGB and inverted, <c>C = 255 - R</c> and likewise for M and Y, which
/// is what the transform implies, and K is returned as stored. Both come out in the same convention. No further
/// inversion is made: Adobe writes inverted CMYK, where 255 means no ink, and that is what the samples
/// hold. A caller that wants ink coverage computes <c>255 - sample</c> itself.</description></item>
/// </list>
/// <para>
/// The samples at the frame's own width and height are returned: no Exif orientation, ICC profile or
/// <see cref="JpegDecoder.ColorProfileConversion"/> is applied. Chroma and other subsampled components are
/// upsampled to full resolution as the normal decode does: by replication, or by interpolation when
/// <see cref="JpegRawDecoderOptions.SmoothUpsampling"/> is set. Baseline, extended sequential and
/// progressive frames, restart intervals and multiple scans all decode. Reading Exif, ICC or other metadata is
/// skipped.
/// </para>
/// <para>
/// 12-bit frames, lossless frames (SOF3) and arithmetic-coded frames throw <see cref="NotSupportedException"/>,
/// as does a frame whose component count or colour transform the normal decoder rejects. The result is 8-bit only;
/// the decoder does not scale 12-bit samples, because a caller that wants the stored values cannot tell what was lost.
/// </para>
/// <para>
/// Every method throws <see cref="InvalidImageContentException"/> for malformed input,
/// <see cref="Memory.InvalidMemoryOperationException"/> when <see cref="JpegRawDecoderOptions.MaxSamples"/> or the
/// allocation limit of the configuration's <see cref="Configuration.MemoryAllocator"/> would be passed, and
/// <see cref="OperationCanceledException"/> when the token is cancelled. The allocation limit applies to each working
/// buffer and to the returned samples.
/// </para>
/// </remarks>
public static class JpegRawDecoder
{
    /// <summary>Decodes a JPEG file.</summary>
    /// <param name="data">The file.</param>
    /// <param name="options">The options, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">The token to cancel the decode.</param>
    /// <returns>The decoded image.</returns>
    public static JpegRawImage Decode(ReadOnlySpan<byte> data, JpegRawDecoderOptions options = null, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream(data.ToArray(), writable: false);
        return Decode(stream, options, cancellationToken);
    }

    /// <summary>Decodes a JPEG file from a stream.</summary>
    /// <remarks>
    /// The stream is read as <see cref="Image.Load(Stream)"/> reads it. A seekable stream is read from its current
    /// position, or from the start when the configuration's <see cref="Configuration.ReadOrigin"/> is
    /// <see cref="ReadOrigin.Begin"/>, and after a decode it is left just past the end of image marker, or at its end
    /// when the file has none. After an exception its position is undefined. A stream that cannot seek is first copied
    /// to memory to its end, so it is left at its end.
    /// </remarks>
    /// <param name="stream">The stream.</param>
    /// <param name="options">The options, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">The token to cancel the decode.</param>
    /// <returns>The decoded image.</returns>
    /// <exception cref="NotSupportedException">The stream cannot be read.</exception>
    public static JpegRawImage Decode(Stream stream, JpegRawDecoderOptions options = null, CancellationToken cancellationToken = default)
    {
        Guard.NotNull(stream, nameof(stream));
        options ??= new JpegRawDecoderOptions();
        Configuration configuration = options.Configuration ?? Configuration.Default;

        return Image.WithSeekableStream(configuration, stream, seekable =>
        {
            using var decoder = new JpegDecoderCore(configuration, new JpegDecoder { IgnoreMetadata = true, SmoothUpsampling = options.SmoothUpsampling });
            using var buffered = new BufferedReadStream(configuration, seekable);
            return decoder.DecodeRaw(buffered, options.MaxSamples, cancellationToken);
        });
    }
}
