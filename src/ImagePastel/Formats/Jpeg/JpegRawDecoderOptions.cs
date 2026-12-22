// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// Limits and the configuration for <see cref="JpegRawDecoder"/>.
/// </summary>
public sealed class JpegRawDecoderOptions
{
    /// <summary>
    /// Gets or sets the configuration whose <see cref="Configuration.MemoryAllocator"/> provides the decoder's working
    /// memory, and whose allocation limit applies to that memory and to the returned samples. Its
    /// <see cref="Configuration.ReadOrigin"/> and <see cref="Configuration.StreamProcessingBufferSize"/> apply to a
    /// stream. <see langword="null"/>, the default, uses <see cref="Configuration.Default"/>.
    /// </summary>
    public Configuration Configuration { get; set; }

    /// <summary>
    /// Gets or sets the most samples the decoded image may hold, which is width * height * components. Defaults to
    /// 2^28. The decoder checks it against the frame header before it allocates.
    /// </summary>
    public long MaxSamples { get; set; } = 1L << 28;

    /// <summary>
    /// Gets or sets a value indicating whether a component stored at half the width, half the height or both is
    /// interpolated with a triangle filter instead of repeated, as <see cref="JpegDecoder.SmoothUpsampling"/>
    /// describes. Defaults to <see langword="false"/>.
    /// </summary>
    public bool SmoothUpsampling { get; set; }
}
