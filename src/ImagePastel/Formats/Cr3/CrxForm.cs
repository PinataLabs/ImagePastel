// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// The forms of a CRX image that the samples have (docs/cr3/crx.md, entries 4 and 32).
/// </summary>
internal enum CrxForm
{
    /// <summary>
    /// The fields of CMP1 have values that no sample has together.
    /// </summary>
    Unknown,

    /// <summary>
    /// Codec version 0x100 without a wavelet.
    /// </summary>
    Lossless,

    /// <summary>
    /// C-RAW of codec version 0x100: each band has one quantizer.
    /// </summary>
    FixedQuantizer,

    /// <summary>
    /// C-RAW of codec version 0x200: a coded map gives the quantizer of each small block of the image.
    /// </summary>
    QuantizerMap,
}
