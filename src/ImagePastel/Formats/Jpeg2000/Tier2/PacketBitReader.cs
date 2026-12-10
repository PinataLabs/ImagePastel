// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;

/// <summary>
/// Reads the bits of a packet header (T.800 B.10.1). After a byte of 0xFF the encoder stuffs a 0 bit, so the
/// next byte carries 7 bits.
/// </summary>
internal ref struct PacketBitReader
{
    private readonly ReadOnlySpan<byte> data;
    private int position;
    private int current;
    private int bitsLeft;

    public PacketBitReader(ReadOnlySpan<byte> data)
    {
        this.data = data;
        this.position = 0;
        this.current = 0;
        this.bitsLeft = 0;
        this.IsExhausted = false;
    }

    /// <summary>Gets a value indicating whether a read went past the end of the data. Such a read returns 0.</summary>
    public bool IsExhausted { get; private set; }

    /// <summary>Gets the number of bytes read so far.</summary>
    public readonly int Position => this.position;

    public int ReadBit()
    {
        if (this.bitsLeft == 0)
        {
            if (this.position >= this.data.Length)
            {
                this.IsExhausted = true;
                return 0;
            }

            this.bitsLeft = this.current == 0xFF ? 7 : 8;
            this.current = this.data[this.position++];
        }

        this.bitsLeft--;
        return (this.current >> this.bitsLeft) & 1;
    }

    public int ReadBits(int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++)
        {
            value = (value << 1) | this.ReadBit();
        }

        return value;
    }

    /// <summary>Ends the header at a byte boundary. A last byte of 0xFF is followed by a stuffed byte, which is skipped.</summary>
    public void Align()
    {
        if (this.current == 0xFF && this.position < this.data.Length)
        {
            this.position++;
        }

        this.current = 0;
        this.bitsLeft = 0;
    }
}
