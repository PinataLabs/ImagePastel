// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Follows the codes of deflate data (RFC 1951) without the output, to measure how much of the data is code tables.
/// <see cref="System.IO.Compression.DeflateStream"/> does not tell: small tables with a little output each give about as
/// many bytes as noise does, and take 20 times as long.
/// </summary>
internal sealed class DeflateBlockReader
{
    private const int EndOfBlock = 256;

    private const int MaxLiteralCodes = 286;

    private const int MaxDistanceCodes = 30;

    /// <summary>
    /// The most bits for a length and a distance: codes of 15 bits, with 5 and 13 bits after them.
    /// </summary>
    private const int MaxBitsPerCopy = 48;

    private static readonly byte[] CodeLengthOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

    /// <summary>
    /// The codes of blocks without tables, see RFC 1951 section 3.2.6.
    /// </summary>
    private static readonly HuffmanCode FixedLiterals = CreateFixedCode((144, 8), (112, 9), (24, 7), (8, 8));

    private static readonly HuffmanCode FixedDistances = CreateFixedCode((32, 5));

    /// <summary>
    /// The part of the data from <see cref="windowStart"/> on. The bytes after the end of the data do not matter.
    /// It is a small part of the buffer of the stream, which is filled again when it does not hold the whole window.
    /// </summary>
    private readonly byte[] window = new byte[1024];

    private readonly byte[] lengths = new byte[MaxLiteralCodes + MaxDistanceCodes];

    private readonly HuffmanCode codeLengthCode = new();

    private readonly HuffmanCode literals = new();

    private readonly HuffmanCode distances = new();

    private Stream stream;

    private long streamStart;

    private long dataLength;

    private long windowStart;

    /// <summary>
    /// Gets the number of bits of the data that were read.
    /// </summary>
    public long BitsRead { get; private set; }

    /// <summary>
    /// Gets the number of bits in the code tables that were read.
    /// </summary>
    public long TableBits { get; private set; }

    /// <summary>
    /// Gets the number of bytes that the data gives. The last code can give more than the inflater was asked for.
    /// </summary>
    public long OutputLength { get; private set; }

    /// <summary>
    /// Reads data up to where the inflater stops: the end of the last block, an error, the end of the data, or the first
    /// code that gives output after there is enough.
    /// </summary>
    /// <param name="input">The stream, at the first byte after the zlib header.</param>
    /// <param name="length">The number of bytes of data. The position of the stream does not pass them.</param>
    /// <param name="maxOutputLength">The number of bytes that the inflater was asked for.</param>
    public void Read(Stream input, long length, long maxOutputLength)
    {
        this.BitsRead = 0;
        this.TableBits = 0;
        this.OutputLength = 0;
        this.stream = input;
        this.streamStart = input.Position;
        this.dataLength = length;
        this.MoveWindow(0);
        long end = 8 * length;
        bool isLast = false;
        while (!isLast && this.BitsRead < end)
        {
            isLast = this.ReadBits(1) != 0;
            if (!this.ReadBlock(end, maxOutputLength))
            {
                break;
            }
        }

        this.BitsRead = Math.Min(this.BitsRead, end);
    }

    private static HuffmanCode CreateFixedCode(params (int Count, byte Length)[] runs)
    {
        Span<byte> codeLengths = stackalloc byte[HuffmanCode.MaxSymbols];
        int count = 0;
        foreach ((int runCount, byte length) in runs)
        {
            codeLengths.Slice(count, runCount).Fill(length);
            count += runCount;
        }

        HuffmanCode code = new();
        code.TrySet(codeLengths.Slice(0, count), false);
        return code;
    }

    /// <summary>
    /// Gets the bits at a position, 57 or more of them.
    /// </summary>
    private ulong Peek(long position)
    {
        long offset = (position >> 3) - this.windowStart;
        if (offset > this.window.Length - sizeof(ulong))
        {
            this.MoveWindow(position >> 3);
            offset = 0;
        }

        return BinaryPrimitives.ReadUInt64LittleEndian(this.window.AsSpan((int)offset)) >> (int)(position & 7);
    }

    private void MoveWindow(long start)
    {
        this.windowStart = start;
        int count = (int)Math.Min(this.window.Length, this.dataLength - start);
        if (count > 0)
        {
            this.stream.Position = this.streamStart + start;
            this.stream.Read(this.window, 0, count);
        }
    }

    private int ReadBits(int count)
    {
        int value = (int)this.Peek(this.BitsRead) & ((1 << count) - 1);
        this.BitsRead += count;
        return value;
    }

    /// <summary>
    /// Reads a block after its first bit.
    /// </summary>
    /// <returns>Whether the block ends, so that the next one can be read.</returns>
    private bool ReadBlock(long end, long maxOutputLength)
    {
        switch (this.ReadBits(2))
        {
            case 0:
                return this.SkipStoredBlock(end, maxOutputLength);
            case 1:
                return this.SkipCodes(FixedLiterals, FixedDistances, end, maxOutputLength);
            case 2:
                long start = this.BitsRead;
                bool isValid = this.ReadTables(end);
                this.TableBits += Math.Min(this.BitsRead, end) - start;
                return isValid && this.SkipCodes(this.literals, this.distances, end, maxOutputLength);
            default:
                return false;
        }
    }

    private bool SkipStoredBlock(long end, long maxOutputLength)
    {
        this.BitsRead = (this.BitsRead + 7) & ~7L;
        if (end - this.BitsRead < 32)
        {
            this.BitsRead = end;
            return false;
        }

        int length = this.ReadBits(16);
        if ((length ^ this.ReadBits(16)) != 0xFFFF || (length > 0 && this.OutputLength >= maxOutputLength))
        {
            return false;
        }

        long available = Math.Min(length, (end - this.BitsRead) / 8);
        this.BitsRead += 8 * available;
        this.OutputLength += available;
        return available == length;
    }

    private bool ReadTables(long end)
    {
        int counts = this.ReadBits(14);
        int literalCount = (counts & 31) + 257;
        int distanceCount = ((counts >> 5) & 31) + 1;
        int codeLengthCount = (counts >> 10) + 4;
        if (literalCount > MaxLiteralCodes || distanceCount > MaxDistanceCodes || this.BitsRead + (3 * codeLengthCount) > end)
        {
            return false;
        }

        Span<byte> codeLengths = this.lengths.AsSpan(0, CodeLengthOrder.Length);
        codeLengths.Clear();
        for (int i = 0; i < codeLengthCount; i++)
        {
            codeLengths[CodeLengthOrder[i]] = (byte)this.ReadBits(3);
        }

        if (!this.codeLengthCode.TrySet(codeLengths, false))
        {
            return false;
        }

        codeLengths = this.lengths.AsSpan(0, literalCount + distanceCount);
        int index = 0;
        while (index < codeLengths.Length)
        {
            ulong bits = this.Peek(this.BitsRead);
            int entry = this.codeLengthCode.Find(bits);
            int length = entry & 15;
            int symbol = entry >> 4;
            (int extraBits, int repeat) = symbol switch { < 16 => (0, 1), 16 => (2, 3), 17 => (3, 3), _ => (7, 11) };
            this.BitsRead += length + extraBits;
            repeat += (int)(bits >> length) & ((1 << extraBits) - 1);
            if (entry == 0 || this.BitsRead > end || (symbol == 16 && index == 0) || repeat > codeLengths.Length - index)
            {
                return false;
            }

            codeLengths.Slice(index, repeat).Fill(symbol switch { < 16 => (byte)symbol, 16 => codeLengths[index - 1], _ => 0 });
            index += repeat;
        }

        return codeLengths[EndOfBlock] != 0
            && this.literals.TrySet(codeLengths.Slice(0, literalCount), true)
            && this.distances.TrySet(codeLengths.Slice(literalCount), true);
    }

    /// <summary>
    /// Reads the codes of a block.
    /// </summary>
    /// <returns>Whether the block ends, so that the next one can be read.</returns>
    private bool SkipCodes(HuffmanCode literalCode, HuffmanCode distanceCode, long end, long maxOutputLength)
    {
        long position = this.BitsRead;
        long outputLength = this.OutputLength;
        bool isBlockEnd = false;
        ulong bits = 0;
        int bitCount = 0;
        while (position < end)
        {
            if (bitCount < MaxBitsPerCopy)
            {
                bits = this.Peek(position);
                bitCount = 57;
            }

            int entry = literalCode.Find(bits);
            int symbol = entry >> 4;
            int used = entry & 15;
            int length = 1;
            if (symbol > EndOfBlock)
            {
                length = ReadCopy(distanceCode, bits, symbol - EndOfBlock - 1, outputLength, ref used);
            }

            if (entry == 0 || length == 0 || position + used > end)
            {
                break;
            }

            position += used;
            if (symbol == EndOfBlock)
            {
                isBlockEnd = true;
                break;
            }

            if (outputLength >= maxOutputLength)
            {
                break;
            }

            outputLength += length;
            bits >>= used;
            bitCount -= used;
        }

        this.BitsRead = position;
        this.OutputLength = outputLength;
        return isBlockEnd;
    }

    /// <summary>
    /// Reads what follows the code of a length.
    /// </summary>
    /// <param name="distanceCode">The codes of the distances.</param>
    /// <param name="bits">The bits, from the start of the code of the length.</param>
    /// <param name="symbol">The symbol of the length, from 0.</param>
    /// <param name="outputLength">The number of bytes before the copy.</param>
    /// <param name="used">The number of bits in the code of the length. Receives the number for the copy.</param>
    /// <returns>The length of the copy, or 0 if it is not valid.</returns>
    private static int ReadCopy(HuffmanCode distanceCode, ulong bits, int symbol, long outputLength, ref int used)
    {
        int extraBits = symbol is < 8 or 28 ? 0 : (symbol >> 2) - 1;
        int length = symbol < 8 ? symbol + 3 : symbol == 28 ? 258 : ((4 + (symbol & 3)) << extraBits) + 3;
        length += (int)(bits >> used) & ((1 << extraBits) - 1);
        used += extraBits;

        int entry = distanceCode.Find(bits >> used);
        used += entry & 15;
        int distanceSymbol = entry >> 4;
        extraBits = distanceSymbol < 4 ? 0 : (distanceSymbol >> 1) - 1;
        int distance = distanceSymbol < 4 ? distanceSymbol + 1 : ((2 + (distanceSymbol & 1)) << extraBits) + 1;
        distance += (int)(bits >> used) & ((1 << extraBits) - 1);
        used += extraBits;

        bool isValid = symbol <= 28 && entry != 0 && distanceSymbol < MaxDistanceCodes && distance <= outputLength;
        return isValid ? length : 0;
    }

    private sealed class HuffmanCode
    {
        public const int MaxSymbols = 288;

        private const int MaxCodeLength = 15;

        private const int LookupBits = 9;

        /// <summary>
        /// The entry of the code that starts with the bits of the index. It is 0 for a longer or unknown code.
        /// </summary>
        private readonly ushort[] lookup = new ushort[1 << LookupBits];

        private readonly ushort[] counts = new ushort[MaxCodeLength + 1];

        /// <summary>
        /// The symbols in the order of their codes.
        /// </summary>
        private readonly ushort[] symbols = new ushort[MaxSymbols];

        /// <summary>
        /// Sets the lengths of the codes, by symbol.
        /// </summary>
        /// <param name="codeLengths">The lengths.</param>
        /// <param name="canBeSingle">Whether the symbols can have one code of one bit, or none. Otherwise they must use all codes.</param>
        /// <returns>Whether the inflater accepts the lengths.</returns>
        public bool TrySet(ReadOnlySpan<byte> codeLengths, bool canBeSingle)
        {
            Array.Clear(this.counts, 0, this.counts.Length);
            foreach (byte length in codeLengths)
            {
                this.counts[length]++;
            }

            int used = codeLengths.Length - this.counts[0];
            this.counts[0] = 0;
            Span<ushort> offsets = stackalloc ushort[MaxCodeLength + 2];
            int free = 1;
            for (int length = 1; length <= MaxCodeLength; length++)
            {
                free = (free << 1) - this.counts[length];
                if (free < 0)
                {
                    return false;
                }

                offsets[length + 1] = (ushort)(offsets[length] + this.counts[length]);
            }

            if (free > 0 && !(canBeSingle && used == this.counts[1]))
            {
                return false;
            }

            for (int symbol = 0; symbol < codeLengths.Length; symbol++)
            {
                if (codeLengths[symbol] != 0)
                {
                    this.symbols[offsets[codeLengths[symbol]]++] = (ushort)symbol;
                }
            }

            Array.Clear(this.lookup, 0, this.lookup.Length);
            int code = 0;
            int index = 0;
            for (int length = 1; length <= LookupBits; length++, code <<= 1)
            {
                for (int i = 0; i < this.counts[length]; i++, code++)
                {
                    ushort entry = (ushort)((this.symbols[index++] << 4) | length);
                    for (int j = Reverse(code, length); j < this.lookup.Length; j += 1 << length)
                    {
                        this.lookup[j] = entry;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Finds the code that some bits start with.
        /// </summary>
        /// <returns>The symbol and the length of the code, as (symbol &lt;&lt; 4) | length, or 0 for an unknown code.</returns>
        public int Find(ulong bits)
        {
            int entry = this.lookup[(int)bits & (this.lookup.Length - 1)];
            return entry != 0 ? entry : this.FindLongCode(bits);
        }

        private static int Reverse(int code, int length)
        {
            int reversed = 0;
            for (; length > 0; length--, code >>= 1)
            {
                reversed = (reversed << 1) | (code & 1);
            }

            return reversed;
        }

        private int FindLongCode(ulong bits)
        {
            int code = 0;
            int index = 0;
            for (int length = 1; length <= MaxCodeLength; length++, bits >>= 1)
            {
                // The offset of the code from the first one of this length.
                code = (code << 1) | (int)(bits & 1);
                if (code < this.counts[length])
                {
                    return (this.symbols[index + code] << 4) | length;
                }

                code -= this.counts[length];
                index += this.counts[length];
            }

            return 0;
        }
    }
}
