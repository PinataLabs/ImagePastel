// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>One entry of the channel definition (<c>cdef</c>) box.</summary>
public readonly struct Jpeg2000ChannelDefinition
{
    internal Jpeg2000ChannelDefinition(int channel, Jpeg2000ChannelType type, int association)
    {
        this.Channel = channel;
        this.Type = type;
        this.Association = association;
    }

    /// <summary>Gets the channel index: a component, or a <c>cmap</c> entry when the file has a palette.</summary>
    public int Channel { get; }

    /// <summary>Gets the channel's role.</summary>
    public Jpeg2000ChannelType Type { get; }

    /// <summary>
    /// Gets the colour the channel belongs to: 0 for the whole image, 1 to n for the colour space's nth colour
    /// (R, G, B for sRGB), or 65535 for none.
    /// </summary>
    public int Association { get; }
}
