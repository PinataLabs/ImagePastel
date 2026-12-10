// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>One component's entry in SIZ: its sample format and its separation on the reference grid.</summary>
internal readonly struct ComponentSize
{
    public ComponentSize(int bitDepth, bool isSigned, int horizontalSeparation, int verticalSeparation)
    {
        this.BitDepth = bitDepth;
        this.IsSigned = isSigned;
        this.HorizontalSeparation = horizontalSeparation;
        this.VerticalSeparation = verticalSeparation;
    }

    public int BitDepth { get; }

    public bool IsSigned { get; }

    public int HorizontalSeparation { get; }

    public int VerticalSeparation { get; }
}
