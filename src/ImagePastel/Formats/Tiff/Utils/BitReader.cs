// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Tiff.Utils;

/// <summary>
/// Utility class to read a sequence of bits from an array
/// </summary>
internal ref struct BitReader
{
    private readonly ReadOnlySpan<byte> array;
    private int offset;
    private int bitOffset;

    /// <summary>
    /// Initializes a new instance of the <see cref="BitReader" /> struct.
    /// </summary>
    /// <param name="array">The array to read data from.</param>
    public BitReader(ReadOnlySpan<byte> array)
    {
        this.array = array;
        this.offset = 0;
        this.bitOffset = 0;
    }

    /// <summary>
    /// Reads the specified number of bits from the array.
    /// </summary>
    /// <param name="bits">The number of bits to read.</param>
    /// <returns>The value read from the array.</returns>
    public int ReadBits(uint bits)
    {
        int value = 0;

        int remaining = (int)bits;
        while (remaining > 0)
        {
            int available = 8 - this.bitOffset;
            int count = Math.Min(available, remaining);
            int read = (this.array[this.offset] >> (available - count)) & ((1 << count) - 1);
            value = (value << count) | read;

            remaining -= count;
            this.bitOffset += count;

            if (this.bitOffset == 8)
            {
                this.bitOffset = 0;
                this.offset++;
            }
        }

        return value;
    }

    /// <summary>
    /// Moves the reader to the next row of byte-aligned data.
    /// </summary>
    public void NextRow()
    {
        if (this.bitOffset > 0)
        {
            this.bitOffset = 0;
            this.offset++;
        }
    }
}
