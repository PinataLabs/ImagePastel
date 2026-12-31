// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Buffers;
using System.IO;
using PinataLabs.ImagePastel.Memory;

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

    /// <summary>
    /// Reads all the bytes of the range, which holds image data, into an allocated buffer.
    /// </summary>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="allocator">The allocator for the buffer.</param>
    /// <returns>The bytes. The caller disposes them.</returns>
    /// <exception cref="InvalidImageContentException">The range is too long to read, or the file ends first.</exception>
    /// <exception cref="InvalidMemoryOperationException">The range exceeds the allocation limit.</exception>
    public IMemoryOwner<byte> ReadBytes(Stream stream, MemoryAllocator allocator)
    {
        if (this.Length > int.MaxValue)
        {
            throw new InvalidImageContentException($"CR3 image data of {this.Length} bytes is too long.");
        }

        IMemoryOwner<byte> owner = allocator.Allocate<byte>((int)this.Length);
        try
        {
            Cr3BoxReader.Fill(stream, this.Offset, owner.Memory.Span);
            return owner;
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }
}
