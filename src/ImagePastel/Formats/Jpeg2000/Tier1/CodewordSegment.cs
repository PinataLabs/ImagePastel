// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier1;

/// <summary>A terminated run of coded bytes in a code-block's data, and the coding passes it holds.</summary>
internal readonly struct CodewordSegment
{
    public CodewordSegment(int offset, int length, int passCount)
    {
        this.Offset = offset;
        this.Length = length;
        this.PassCount = passCount;
    }

    public int Offset { get; }

    public int Length { get; }

    public int PassCount { get; }
}
