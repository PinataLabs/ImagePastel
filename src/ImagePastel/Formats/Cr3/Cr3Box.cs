// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// One box of a CR3 file: a box of the ISO base media file format (ISO/IEC 14496-12, "Object Structure").
/// </summary>
internal readonly struct Cr3Box
{
    public Cr3Box(uint type, Cr3Range payload, int depth)
    {
        this.Type = type;
        this.Payload = payload;
        this.Depth = depth;
    }

    /// <summary>
    /// Gets the four-character type, the first character in the highest byte.
    /// </summary>
    public uint Type { get; }

    /// <summary>
    /// Gets the bytes after the box's size and type.
    /// </summary>
    public Cr3Range Payload { get; }

    /// <summary>
    /// Gets the number of boxes around this one, plus one. The file itself has depth 0.
    /// </summary>
    public int Depth { get; }
}
