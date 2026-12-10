// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// The colour boxes of a JP2 or JPX file's header, as found. The raw decoder applies none of them: the
/// components keep their codestream values, and palette indices stay indices.
/// </summary>
public sealed class Jpeg2000ColorMetadata
{
    internal Jpeg2000ColorMetadata(
        IReadOnlyList<Jpeg2000ColorSpecification> colorSpecifications,
        Jpeg2000Palette palette,
        IReadOnlyList<Jpeg2000ComponentMapping> componentMappings,
        IReadOnlyList<Jpeg2000ChannelDefinition> channelDefinitions)
    {
        this.ColorSpecifications = colorSpecifications;
        this.Palette = palette;
        this.ComponentMappings = componentMappings;
        this.ChannelDefinitions = channelDefinitions;
    }

    /// <summary>Gets the metadata of a raw codestream, which has no colour boxes.</summary>
    public static Jpeg2000ColorMetadata Empty { get; } = new([], null, [], []);

    /// <summary>
    /// Gets the colour specification (<c>colr</c>) boxes in file order. JP2 readers use the first one; a JPX
    /// file may list several, and readers pick by <see cref="Jpeg2000ColorSpecification.Precedence"/>.
    /// </summary>
    public IReadOnlyList<Jpeg2000ColorSpecification> ColorSpecifications { get; }

    /// <summary>Gets the palette (<c>pclr</c>) box, or <see langword="null"/> when the file has none.</summary>
    public Jpeg2000Palette Palette { get; }

    /// <summary>Gets the component mapping (<c>cmap</c>) box's entries, empty when the file has none.</summary>
    public IReadOnlyList<Jpeg2000ComponentMapping> ComponentMappings { get; }

    /// <summary>Gets the channel definition (<c>cdef</c>) box's entries, empty when the file has none.</summary>
    public IReadOnlyList<Jpeg2000ChannelDefinition> ChannelDefinitions { get; }
}
