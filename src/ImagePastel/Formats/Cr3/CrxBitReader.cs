// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Reads the bits of one coded part of a CRX image, the highest bit of each byte first. It never reads outside its data: the bits
/// after the end are zeros, and <see cref="IsPastEnd"/> tells that some were used.
/// </summary>
internal ref struct CrxBitReader
{
    // docs/cr3/crx.md, entries 10 and 11.
    private const int EscapePrefix = 41;
    private const int EscapeBits = 21;

    // Entry 54.
    private const int MapEscapePrefix = 23;
    private const int MapEscapeBits = 8;

    private readonly ReadOnlySpan<byte> data;

    // The next bits of the data, from the top. At least the top bitCount of them are valid.
    private ulong bits;

    private int bitCount;

    private int position;

    public CrxBitReader(ReadOnlySpan<byte> data)
    {
        this.data = data;
        this.bits = 0;
        this.bitCount = 0;
        this.position = 0;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CrxBitReader"/> struct that goes on where another one stopped.
    /// </summary>
    /// <param name="data">The data of the other reader.</param>
    /// <param name="position">Its <see cref="Position"/>.</param>
    public CrxBitReader(ReadOnlySpan<byte> data, State position)
    {
        this.data = data;
        this.bits = position.Bits;
        this.bitCount = position.BitCount;
        this.position = position.Offset;
    }

    public readonly State Position => new(this.bits, this.bitCount, this.position);

    public readonly bool IsPastEnd => this.BitsRead > this.data.Length * 8L;

    /// <summary>
    /// Gets a value indicating whether the last bit read lies in the last byte.
    /// </summary>
    public readonly bool IsInLastByte => (this.BitsRead + 7) / 8 == this.data.Length;

    private readonly long BitsRead => (this.position * 8L) - this.bitCount;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ReadBit() => this.ReadBits(1) != 0;

    /// <summary>
    /// Reads a number of up to <see cref="EscapeBits"/> bits.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadBits(int count)
    {
        if (this.bitCount < count)
        {
            this.Refill();
        }

        // In two steps, because a shift by 64 is a shift by 0.
        int value = (int)(this.bits >> 1 >> (63 - count));
        this.Skip(count);
        return value;
    }

    /// <summary>
    /// Reads a Golomb-Rice code: entry 9, and entries 10 and 11 for the escape.
    /// </summary>
    /// <param name="k">The Golomb-Rice parameter, at most 15.</param>
    /// <returns>The symbol, which is not negative.</returns>
    /// <exception cref="InvalidImageContentException">The code has more zeros than an escape.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadSymbol(int k) => this.ReadSymbol(k, EscapePrefix, EscapeBits);

    /// <summary>
    /// Reads a Golomb-Rice code of the quantizer map, whose escape is another one: entry 54.
    /// </summary>
    /// <param name="k">The Golomb-Rice parameter, at most 15.</param>
    /// <returns>The symbol, which is not negative.</returns>
    /// <exception cref="InvalidImageContentException">The code has more zeros than an escape.</exception>
    public int ReadMapSymbol(int k) => this.ReadSymbol(k, MapEscapePrefix, MapEscapeBits);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ReadSymbol(int k, int escapePrefix, int escapeBits)
    {
        // After this there are 56 bits, and the longest code that is not an escape has 40 + 1 + 15.
        this.Refill();
        int zeros = CountLeadingZeros(this.bits);
        if (zeros >= escapePrefix)
        {
            return this.ReadEscape(zeros, escapePrefix, escapeBits);
        }

        this.Skip(zeros + 1);
        int low = (int)(this.bits >> 1 >> (63 - k));
        this.Skip(k);
        return (zeros << k) | low;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CountLeadingZeros(ulong value)
    {
        uint high = (uint)(value >> 32);
        return high != 0 ? 31 - Numerics.Log2(high) : value != 0 ? 63 - Numerics.Log2((uint)value) : 64;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ReadEscape(int zeros, int escapePrefix, int escapeBits)
    {
        if (zeros > escapePrefix)
        {
            throw new InvalidImageContentException("CR3 raw plane has a code with too many zeros.");
        }

        this.Skip(escapePrefix + 1);
        return this.ReadBits(escapeBits);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Skip(int count)
    {
        this.bits <<= count;
        this.bitCount -= count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Refill()
    {
        if (this.data.Length - this.position >= sizeof(ulong))
        {
            this.bits |= BinaryPrimitives.ReadUInt64BigEndian(this.data.Slice(this.position)) >> this.bitCount;
            int added = (63 - this.bitCount) >> 3;
            this.position += added;
            this.bitCount += added * 8;
            return;
        }

        this.RefillAtEnd();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RefillAtEnd()
    {
        while (this.bitCount <= 56)
        {
            ulong next = this.position < this.data.Length ? this.data[this.position] : 0UL;
            this.bits |= next << (56 - this.bitCount);
            this.position++;
            this.bitCount += 8;
        }
    }

    /// <summary>
    /// The place of a reader in its data.
    /// </summary>
    internal readonly struct State
    {
        public State(ulong bits, int bitCount, int offset)
        {
            this.Bits = bits;
            this.BitCount = bitCount;
            this.Offset = offset;
        }

        public ulong Bits { get; }

        public int BitCount { get; }

        public int Offset { get; }
    }
}
