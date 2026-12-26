// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PinataLabs.ImagePastel.Formats.Tiff.Utils;

/// <summary>
/// A read-only view of a seekable stream with the bits of each byte in reverse order. A TIFF with FillOrder 2 stores its
/// strips so. The bits are reversed as they are read, so strips can be read in parts, and can share data.
/// </summary>
internal sealed class BitReversedStream : Stream
{
    private readonly Stream stream;

    /// <summary>
    /// Initializes a new instance of the <see cref="BitReversedStream"/> class.
    /// </summary>
    /// <param name="stream">The seekable stream. It stays open when this one is disposed.</param>
    public BitReversedStream(Stream stream) => this.stream = stream;

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => true;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => this.stream.Length;

    /// <inheritdoc/>
    public override long Position
    {
        get => this.stream.Position;
        set => this.stream.Position = value;
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => this.Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        int read = this.stream.Read(buffer);
        ReverseBits(buffer.Slice(0, read));
        return read;
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => this.stream.Seek(offset, origin);

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private static void ReverseBits(Span<byte> bytes)
    {
        Span<ulong> blocks = MemoryMarshal.Cast<byte, ulong>(bytes);
        for (int i = 0; i < blocks.Length; i++)
        {
            blocks[i] = ReverseBits(blocks[i]);
        }

        for (int i = blocks.Length * sizeof(ulong); i < bytes.Length; i++)
        {
            bytes[i] = (byte)ReverseBits(bytes[i]);
        }
    }

    /// <summary>
    /// Reverses the bits of each of the eight bytes, which keep their places.
    /// </summary>
    private static ulong ReverseBits(ulong bytes)
    {
        bytes = ((bytes >> 1) & 0x5555555555555555) | ((bytes & 0x5555555555555555) << 1);
        bytes = ((bytes >> 2) & 0x3333333333333333) | ((bytes & 0x3333333333333333) << 2);
        return ((bytes >> 4) & 0x0F0F0F0F0F0F0F0F) | ((bytes & 0x0F0F0F0F0F0F0F0F) << 4);
    }
}
