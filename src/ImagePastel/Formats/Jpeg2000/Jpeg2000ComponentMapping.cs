// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>One entry of the component mapping (<c>cmap</c>) box: where one channel's values come from.</summary>
public readonly struct Jpeg2000ComponentMapping
{
    internal Jpeg2000ComponentMapping(int component, bool isPaletteMapped, int paletteColumn)
    {
        this.Component = component;
        this.IsPaletteMapped = isPaletteMapped;
        this.PaletteColumn = paletteColumn;
    }

    /// <summary>Gets the codestream component the channel reads.</summary>
    public int Component { get; }

    /// <summary>Gets a value indicating whether the component's values are palette indices. When not, the channel is the component itself.</summary>
    public bool IsPaletteMapped { get; }

    /// <summary>Gets the palette column that gives the channel's values, when <see cref="IsPaletteMapped"/> is set.</summary>
    public int PaletteColumn { get; }
}
