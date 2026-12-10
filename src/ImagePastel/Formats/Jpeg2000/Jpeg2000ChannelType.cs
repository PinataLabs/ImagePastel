// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>The role of a channel in a channel definition (<c>cdef</c>) box.</summary>
public enum Jpeg2000ChannelType
{
    /// <summary>A colour channel.</summary>
    Color = 0,

    /// <summary>An opacity channel. The colour channels are not premultiplied by it.</summary>
    Opacity = 1,

    /// <summary>A premultiplied opacity channel. The colour channels are premultiplied by it.</summary>
    PremultipliedOpacity = 2,

    /// <summary>A channel whose role is not specified (65535 in the file).</summary>
    Unspecified = 65535,
}
