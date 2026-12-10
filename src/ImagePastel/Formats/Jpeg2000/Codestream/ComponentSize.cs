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

    /// <summary>Gets the DC level shift (T.800 G.1.2): what the decoder adds to the transform output, which is half the range for an unsigned component and 0 for a signed one.</summary>
    public int DcLevel => this.IsSigned ? 0 : 1 << (this.BitDepth - 1);
}
