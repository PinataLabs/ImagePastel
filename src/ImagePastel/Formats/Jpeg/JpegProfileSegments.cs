// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// The parts of a profile that a JPEG splits over several marker segments. The parts are joined once,
/// when the profile is read, so a file of many small segments costs time and memory linear in its size (#455).
/// </summary>
internal sealed class JpegProfileSegments
{
    // The largest byte array .NET allocates (Array.MaxLength, which netstandard2.1 lacks).
    private const int MaxLength = 0x7FFFFFC7;

    private readonly List<byte[]> segments = new();

    private int length;

    /// <summary>
    /// Adds the data of the next segment. Data past the largest array is dropped.
    /// </summary>
    /// <param name="segment">The data.</param>
    public void Add(byte[] segment)
    {
        if (segment.Length > MaxLength - this.length)
        {
            return;
        }

        this.segments.Add(segment);
        this.length += segment.Length;
    }

    /// <summary>
    /// Returns the joined data. The same array is returned until another segment is added.
    /// </summary>
    /// <returns>The data.</returns>
    public byte[] ToArray()
    {
        if (this.segments.Count == 1)
        {
            return this.segments[0];
        }

        byte[] joined = new byte[this.length];
        int offset = 0;
        foreach (byte[] segment in this.segments)
        {
            Buffer.BlockCopy(segment, 0, joined, offset, segment.Length);
            offset += segment.Length;
        }

        this.segments.Clear();
        this.segments.Add(joined);
        return joined;
    }
}
