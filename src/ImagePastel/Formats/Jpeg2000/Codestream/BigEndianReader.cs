// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>Reads big-endian fields from a span and rejects a read past its end.</summary>
internal ref struct BigEndianReader
{
    private readonly ReadOnlySpan<byte> data;

    public BigEndianReader(ReadOnlySpan<byte> data)
    {
        this.data = data;
        this.Position = 0;
    }

    public int Position { get; set; }

    public readonly int Length => this.data.Length;

    public readonly int Remaining => this.data.Length - this.Position;

    public readonly bool IsMarkerAt(int position, int marker)
        => position >= 0 && position + 2 <= this.data.Length && ((this.data[position] << 8) | this.data[position + 1]) == marker;

    public byte ReadByte()
    {
        this.Require(1);
        return this.data[this.Position++];
    }

    public int ReadUInt16()
    {
        this.Require(2);
        int value = (this.data[this.Position] << 8) | this.data[this.Position + 1];
        this.Position += 2;
        return value;
    }

    public uint ReadUInt32()
    {
        this.Require(4);
        uint value = ((uint)this.data[this.Position] << 24) | ((uint)this.data[this.Position + 1] << 16)
            | ((uint)this.data[this.Position + 2] << 8) | this.data[this.Position + 3];
        this.Position += 4;
        return value;
    }

    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        this.Require(count);
        ReadOnlySpan<byte> bytes = this.data.Slice(this.Position, count);
        this.Position += count;
        return bytes;
    }

    private readonly void Require(int count)
    {
        if (count < 0 || count > this.Remaining)
        {
            throw new InvalidImageContentException("The JPEG 2000 codestream ends inside a marker segment.");
        }
    }
}
