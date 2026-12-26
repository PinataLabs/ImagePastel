// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.IO;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;

/// <summary>
/// Bit reader for reading CCITT T6 compressed fax data.
/// See: Facsimile Coding Schemes and Coding Control Functions for Group 4 Facsimile Apparatus, itu-t recommendation t.6
/// </summary>
internal sealed class T6BitReader : T4BitReader
{
    /// <summary>
    /// The number of bits in an EOL.
    /// </summary>
    private const int EndOfLineLength = 12;

    private static readonly CcittTwoDimensionalCode None = new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.None, 0);

    private static readonly Dictionary<uint, CcittTwoDimensionalCode> Len1Codes = new Dictionary<uint, CcittTwoDimensionalCode>()
    {
        { 0b1, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.Vertical0, 1) }
    };

    private static readonly Dictionary<uint, CcittTwoDimensionalCode> Len3Codes = new Dictionary<uint, CcittTwoDimensionalCode>()
    {
        { 0b001, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.Horizontal, 3) },
        { 0b010, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.VerticalL1, 3) },
        { 0b011, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.VerticalR1, 3) }
    };

    private static readonly Dictionary<uint, CcittTwoDimensionalCode> Len4Codes = new Dictionary<uint, CcittTwoDimensionalCode>()
    {
        { 0b0001, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.Pass, 4) }
    };

    private static readonly Dictionary<uint, CcittTwoDimensionalCode> Len6Codes = new Dictionary<uint, CcittTwoDimensionalCode>()
    {
        { 0b000011, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.VerticalR2, 6) },
        { 0b000010, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.VerticalL2, 6) }
    };

    private static readonly Dictionary<uint, CcittTwoDimensionalCode> Len7Codes = new Dictionary<uint, CcittTwoDimensionalCode>()
    {
        { 0b0000011, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.VerticalR3, 7) },
        { 0b0000010, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.VerticalL3, 7) },
        { 0b0000001, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.Extensions2D, 7) },
        { 0b0000000, new CcittTwoDimensionalCode(CcittTwoDimensionalCodeType.Extensions1D, 7) }
    };

    /// <summary>
    /// Initializes a new instance of the <see cref="T6BitReader"/> class.
    /// </summary>
    /// <param name="input">The compressed input stream.</param>
    /// <param name="fillOrder">The logical order of bits within a byte.</param>
    /// <param name="bytesToRead">The number of bytes to read from the stream.</param>
    /// <param name="allocator">The memory allocator.</param>
    public T6BitReader(Stream input, TiffFillOrder fillOrder, int bytesToRead, MemoryAllocator allocator)
        : base(input, fillOrder, bytesToRead, allocator)
    {
    }

    /// <inheritdoc/>
    public override bool HasMoreData => this.Position < (ulong)this.DataLength - 1 || ((uint)(this.BitsRead - 1) < (7 - 1));

    /// <summary>
    /// Gets or sets the two dimensional code.
    /// </summary>
    public CcittTwoDimensionalCode Code { get; internal set; }

    private bool HasMoreBits => this.BitPosition < this.DataLength * 8L;

    /// <summary>
    /// Reads the next code word. Its type is <see cref="CcittTwoDimensionalCodeType.None"/>, if the strip has no bits left,
    /// or only 0 bits that are too few for a code word.
    /// </summary>
    public void ReadNextCodeWord()
    {
        this.Code = None;
        this.Reset();
        uint value = 0;

        // The codes of up to 7 bits include all values of 7 bits.
        while (value != 0 || this.HasMoreBits)
        {
            value = (value << 1) | this.ReadValue(1);

            switch (this.CurValueBitsRead)
            {
                case 1:
                    if (Len1Codes.ContainsKey(value))
                    {
                        this.Code = Len1Codes[value];
                        return;
                    }

                    break;

                case 3:
                    if (Len3Codes.ContainsKey(value))
                    {
                        this.Code = Len3Codes[value];
                        return;
                    }

                    break;

                case 4:
                    if (Len4Codes.ContainsKey(value))
                    {
                        this.Code = Len4Codes[value];
                        return;
                    }

                    break;

                case 6:
                    if (Len6Codes.ContainsKey(value))
                    {
                        this.Code = Len6Codes[value];
                        return;
                    }

                    break;

                case 7:
                    if (Len7Codes.ContainsKey(value))
                    {
                        this.Code = Len7Codes[value];
                        return;
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Reads on after a code word at the start of a row, to find out if the data ends there. It does at an EOL, which starts
    /// EOFB, and where the strip holds nothing but 0 bits. No code word starts with as many 0 bits as an EOL.
    /// </summary>
    /// <param name="start">The position of the first bit of the code word.</param>
    /// <param name="needsEndOfLine">True, if only an EOL counts as the end.</param>
    /// <returns>True, if the data ends.</returns>
    public bool TryReadEndOfData(long start, bool needsEndOfLine)
    {
        if (this.Code.Type is not (CcittTwoDimensionalCodeType.None or CcittTwoDimensionalCodeType.Extensions1D))
        {
            return false;
        }

        uint bit = 0;
        while (bit == 0 && this.HasMoreBits)
        {
            bit = this.ReadValue(1);
        }

        long length = this.BitPosition - start;
        this.EmptyBits += length;
        return bit == 1 ? length >= EndOfLineLength : !needsEndOfLine;
    }

    /// <summary>
    /// No EOL is expected at the start of a run.
    /// </summary>
    protected override void ReadEolBeforeFirstData()
    {
        // Nothing to do here.
    }

    /// <summary>
    /// Swaps the white run to black run an vise versa.
    /// </summary>
    public void SwapColor() => this.IsWhiteRun = !this.IsWhiteRun;
}
