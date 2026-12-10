// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>What the tile-parts of one tile hold: the tile's own coding parameters and where its packets are.</summary>
internal sealed class TileParts
{
    /// <summary>Gets the parameters set in the tile's tile-part headers.</summary>
    public CodingParameters Parameters { get; } = new();

    /// <summary>Gets the range in the codestream of each tile-part's data, in codestream order.</summary>
    public List<(int Offset, int Length)> Bodies { get; } = [];

    /// <summary>
    /// Gets the packet headers that PPM or PPT moved out of the tile-part data, in tile-part order, or
    /// <see langword="null"/> when the headers are in <see cref="Bodies"/>.
    /// </summary>
    public List<ArraySegment<byte>> PackedHeaders { get; private set; }

    public void AddPackedHeaders(ArraySegment<byte> headers) => (this.PackedHeaders ??= []).Add(headers);
}
