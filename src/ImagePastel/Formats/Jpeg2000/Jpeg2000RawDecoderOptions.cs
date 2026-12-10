// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Limits and the resolution for <see cref="Jpeg2000RawDecoder"/>.
/// </summary>
public sealed class Jpeg2000RawDecoderOptions
{
    /// <summary>
    /// Gets or sets the number of highest resolution levels to discard. Each level halves the width and height,
    /// rounding up. 0, the default, decodes at full resolution. A value above the number of decomposition
    /// levels in a tile-component throws <see cref="InvalidImageContentException"/>, and a negative value
    /// throws <see cref="System.ArgumentOutOfRangeException"/>.
    /// </summary>
    public int DiscardLevels { get; set; }

    /// <summary>
    /// Gets or sets the most samples the decoded components may hold in total, over all components, at the decoded
    /// resolution. Defaults to 2^28. The decoder checks it against the size header before it allocates.
    /// </summary>
    public long MaxSamples { get; set; } = 1L << 28;

    /// <summary>
    /// Gets or sets the most bytes the decoder may allocate for the output, its working buffers, and the tile,
    /// precinct and code-block structures. Defaults to 2^31. Each allocation is charged before it is made. A tile's
    /// working buffers are returned to the budget when the tile is done, but its structures are not, so a
    /// codestream with many tiles cannot spend unbounded time building them.
    /// </summary>
    public long MaxMemoryBytes { get; set; } = 1L << 31;
}
