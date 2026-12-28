// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;

namespace PinataLabs.ImagePastel.Formats.Canon;

/// <summary>
/// A read-only, seekable stream over memory that need not be backed by an array.
/// </summary>
internal sealed class ReadOnlyMemoryStream : Stream
{
    private readonly ReadOnlyMemory<byte> memory;
    private int position;

    public ReadOnlyMemoryStream(ReadOnlyMemory<byte> memory) => this.memory = memory;

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => this.memory.Length;

    public override long Position
    {
        get => this.position;
        set
        {
            if (value < 0 || value > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            this.position = (int)value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => this.Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int count = Math.Min(buffer.Length, this.memory.Length - this.position);
        if (count <= 0)
        {
            return 0;
        }

        this.memory.Span.Slice(this.position, count).CopyTo(buffer);
        this.position += count;
        return count;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => this.position + offset,
            SeekOrigin.End => this.memory.Length + offset,
            _ => throw new ArgumentException("Unknown seek origin.", nameof(origin)),
        };

        this.Position = target;
        return target;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
