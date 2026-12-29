// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// A run of bytes of a CR3 file. <see cref="Cr3BoxReader"/> only hands out ranges that lie inside the file.
/// </summary>
internal readonly struct Cr3Range
{
    public Cr3Range(long offset, long length)
    {
        this.Offset = offset;
        this.Length = length;
    }

    /// <summary>
    /// Gets the offset from the start of the file.
    /// </summary>
    public long Offset { get; }

    public long Length { get; }
}
