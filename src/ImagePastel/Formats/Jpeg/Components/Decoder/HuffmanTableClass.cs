// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// The class of a Huffman table in a DHT marker (ITU T.81 B.2.4.2).
/// </summary>
internal enum HuffmanTableClass
{
    /// <summary>
    /// A DC table. A lossless scan uses these tables for its difference categories.
    /// </summary>
    Dc = 0,

    /// <summary>
    /// An AC table.
    /// </summary>
    Ac = 1,
}
