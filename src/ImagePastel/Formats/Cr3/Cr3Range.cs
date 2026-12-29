// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.IO;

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

    /// <summary>
    /// Reads all the bytes of the range.
    /// </summary>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="maxLength">The most bytes the range may have.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="InvalidImageContentException">The range is longer than that, or the file ends first.</exception>
    public byte[] ReadBytes(Stream stream, int maxLength)
    {
        if (this.Length > maxLength)
        {
            throw new InvalidImageContentException($"CR3 metadata of {this.Length} bytes is longer than {maxLength} bytes.");
        }

        byte[] bytes = new byte[(int)this.Length];
        Cr3BoxReader.Fill(stream, this.Offset, bytes);
        return bytes;
    }
}
