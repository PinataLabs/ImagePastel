// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// How an sRAW or mRAW file scales its two colour differences against its luma. Each value names the
/// coefficients that <see cref="Cr2SRawConverter"/> fitted for it.
/// </summary>
internal enum Cr2SRawMatrix
{
    /// <summary>
    /// The colour differences are blue minus luma and red minus luma at full size (the EOS 40D and
    /// EOS 5D Mark III samples).
    /// </summary>
    FullDifference,

    /// <summary>
    /// The colour differences are about a quarter of the size JFIF gives them (the EOS 50D samples).
    /// </summary>
    QuarterDifference,
}
