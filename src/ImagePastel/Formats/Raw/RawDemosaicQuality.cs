// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// The demosaicing algorithm, named by intent.
/// </summary>
internal enum RawDemosaicQuality
{
    /// <summary>The cheap algorithm: Hamilton-Adams.</summary>
    Fast,

    /// <summary>The best algorithm: directional linear minimum mean square-error estimation (Zhang and Wu).</summary>
    Quality,
}
