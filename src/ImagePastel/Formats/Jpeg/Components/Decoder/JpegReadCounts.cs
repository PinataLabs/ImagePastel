// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// What the decoder has read of a JPEG stream so far.
/// </summary>
internal readonly struct JpegReadCounts
{
    /// <summary>
    /// Initializes a new instance of the <see cref="JpegReadCounts"/> struct.
    /// </summary>
    /// <param name="sampleBytes">The number of bytes of entropy-coded data, up to the most that the samples can need.</param>
    /// <param name="skippedBytes">The number of bytes in segments that are skipped without reading them.</param>
    public JpegReadCounts(long sampleBytes, long skippedBytes)
    {
        this.SampleBytes = sampleBytes;
        this.SkippedBytes = skippedBytes;
    }

    /// <summary>
    /// Gets the number of bytes of entropy-coded data, up to the most that the samples of the frame can need.
    /// </summary>
    public long SampleBytes { get; }

    /// <summary>
    /// Gets the number of bytes in segments that are skipped without reading them.
    /// </summary>
    public long SkippedBytes { get; }
}
