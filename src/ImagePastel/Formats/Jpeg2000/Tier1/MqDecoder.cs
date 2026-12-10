// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier1;

/// <summary>
/// The MQ arithmetic decoder (T.800 Annex C). It decodes one binary decision at a time, each under a context
/// that adapts its probability estimate to the decisions it has seen.
/// </summary>
internal sealed class MqDecoder
{
    public const int ContextCount = 19;

    /// <summary>The context of the run-length decision of the cleanup pass (T.800 Table D.6).</summary>
    public const int RunLengthContext = 17;

    /// <summary>The context with a fixed, uniform probability (T.800 Table D.7).</summary>
    public const int UniformContext = 18;

    // T.800 Table C.2: the probability estimate of the less probable symbol in each state.
    private static readonly ushort[] Estimates =
    [
        0x5601, 0x3401, 0x1801, 0x0AC1, 0x0521, 0x0221, 0x5601, 0x5401, 0x4801, 0x3801, 0x3001, 0x2401,
        0x1C01, 0x1601, 0x5601, 0x5401, 0x5101, 0x4801, 0x3801, 0x3401, 0x3001, 0x2801, 0x2401, 0x2201,
        0x1C01, 0x1801, 0x1601, 0x1401, 0x1201, 0x1101, 0x0AC1, 0x09C1, 0x08A1, 0x0521, 0x0441, 0x02A1,
        0x0221, 0x0141, 0x0111, 0x0085, 0x0049, 0x0025, 0x0015, 0x0009, 0x0005, 0x0001, 0x5601,
    ];

    // The next state after the more probable symbol.
    private static readonly byte[] NextAfterMoreProbable =
    [
        1, 2, 3, 4, 5, 38, 7, 8, 9, 10, 11, 12, 13, 29, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24,
        25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 45, 46,
    ];

    // The next state after the less probable symbol.
    private static readonly byte[] NextAfterLessProbable =
    [
        1, 6, 9, 12, 29, 33, 6, 14, 14, 14, 17, 18, 20, 21, 14, 14, 15, 16, 17, 18, 19, 19, 20, 21,
        22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 46,
    ];

    // The states in which a less probable symbol swaps the sense of the more probable symbol.
    private static readonly bool[] SwitchesSense = CreateSwitches();

    private readonly byte[] states = new byte[ContextCount];
    private readonly byte[] moreProbableSymbols = new byte[ContextCount];

    private byte[] data = [];
    private int position;
    private int end;
    private uint interval;
    private uint code;
    private int shiftsLeft;

    /// <summary>Sets every context to its initial state (T.800 Table D.7).</summary>
    public void ResetContexts()
    {
        Array.Clear(this.states, 0, this.states.Length);
        Array.Clear(this.moreProbableSymbols, 0, this.moreProbableSymbols.Length);
        this.states[0] = 4;
        this.states[RunLengthContext] = 3;
        this.states[UniformContext] = 46;
    }

    /// <summary>Starts decoding a codeword segment (T.800 C.3.5, INITDEC). The contexts keep their states.</summary>
    public void Start(byte[] data, int offset, int length)
    {
        this.data = data;
        this.position = offset;
        this.end = offset + length;
        this.code = (uint)this.ByteAt(this.position) << 16;
        this.ReadByte();
        this.code <<= 7;
        this.shiftsLeft -= 7;
        this.interval = 0x8000;
    }

    /// <summary>Decodes one decision under a context (T.800 C.3.2, DECODE).</summary>
    public int Decode(int context)
    {
        int state = this.states[context];
        uint estimate = Estimates[state];
        int symbol = this.moreProbableSymbols[context];
        this.interval -= estimate;
        if ((this.code >> 16) < estimate)
        {
            // The less probable sub-interval. If it is the larger one, the symbols' senses are exchanged.
            if (this.interval < estimate)
            {
                this.states[context] = NextAfterMoreProbable[state];
            }
            else
            {
                symbol ^= 1;
                this.AdaptToLessProbable(context, state);
            }

            this.interval = estimate;
            this.Renormalize();
            return symbol;
        }

        this.code -= estimate << 16;
        if ((this.interval & 0x8000) != 0)
        {
            return symbol;
        }

        if (this.interval < estimate)
        {
            symbol ^= 1;
            this.AdaptToLessProbable(context, state);
        }
        else
        {
            this.states[context] = NextAfterMoreProbable[state];
        }

        this.Renormalize();
        return symbol;
    }

    private static bool[] CreateSwitches()
    {
        bool[] switches = new bool[47];
        switches[0] = switches[6] = switches[14] = true;
        return switches;
    }

    private void AdaptToLessProbable(int context, int state)
    {
        if (SwitchesSense[state])
        {
            this.moreProbableSymbols[context] ^= 1;
        }

        this.states[context] = NextAfterLessProbable[state];
    }

    private void Renormalize()
    {
        do
        {
            if (this.shiftsLeft == 0)
            {
                this.ReadByte();
            }

            this.interval <<= 1;
            this.code <<= 1;
            this.shiftsLeft--;
        }
        while ((this.interval & 0x8000) == 0);
    }

    // T.800 C.3.4: the decoder may read past the end of a segment, and then reads bytes of 0xFF.
    private int ByteAt(int index) => index < this.end ? this.data[index] : 0xFF;

    /// <summary>Feeds the next byte of the segment (T.800 C.3.4, BYTEIN). A byte after 0xFF carries 7 bits, or is a marker that ends the data.</summary>
    private void ReadByte()
    {
        if (this.ByteAt(this.position) == 0xFF)
        {
            int next = this.ByteAt(this.position + 1);
            if (next > 0x8F)
            {
                this.code += 0xFF00;
                this.shiftsLeft = 8;
            }
            else
            {
                this.position++;
                this.code += (uint)next << 9;
                this.shiftsLeft = 7;
            }
        }
        else
        {
            this.position++;
            this.code += (uint)this.ByteAt(this.position) << 8;
            this.shiftsLeft = 8;
        }
    }
}
