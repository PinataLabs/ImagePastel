// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier1;

/// <summary>
/// The tier-1 decoder (T.800 Annex D): rebuilds the quantized coefficients of one code-block from its coding
/// passes, most significant bit-plane first.
/// </summary>
/// <remarks>
/// A coefficient is held as twice its magnitude, so that bit 0 can stand for half a unit of the lowest
/// bit-plane. A coefficient whose lower bit-planes were not decoded then sits at the midpoint of the interval
/// it is known to lie in, which is the reconstruction that T.800 E.1.1.2 suggests and OpenJPEG uses.
/// </remarks>
internal sealed class CodeBlockDecoder
{
    private const byte Significant = 1;
    private const byte Negative = 2;
    private const byte Refined = 4;

    // Set on a coefficient that the significance propagation pass of the current bit-plane coded.
    private const byte Visited = 8;

    private const int FirstSignContext = 9;
    private const int FirstRefinementContext = 14;

    // T.800 Table D.1, indexed by the counts of significant horizontal, vertical and diagonal neighbours.
    private static readonly byte[] LowPassZeroContexts = CreateZeroContexts(SubbandOrientation.LL);
    private static readonly byte[] HorizontalHighPassZeroContexts = CreateZeroContexts(SubbandOrientation.HL);
    private static readonly byte[] DiagonalZeroContexts = CreateZeroContexts(SubbandOrientation.HH);

    // T.800 Table D.3, indexed by the horizontal and vertical sign contributions, each from -1 to 1.
    private static readonly byte[] SignContexts = [13, 12, 11, 10, 9, 10, 11, 12, 13];
    private static readonly byte[] SignFlips = [1, 1, 1, 1, 0, 0, 0, 0, 0];

    private readonly MqDecoder arithmetic = new();

    // One flag byte per coefficient, with a border of one on every side so that a neighbour always exists.
    private byte[] flags = [];
    private int[] coefficients = [];
    private byte[] zeroContexts;
    private int width;
    private int height;
    private int stride;
    private bool verticallyCausal;

    private byte[] rawData;
    private int rawPosition;
    private int rawEnd;
    private int rawCurrent;
    private int rawBitsLeft;

    /// <summary>Gets the decoded coefficients, <c>width</c> per row: each is twice its signed magnitude.</summary>
    public ReadOnlySpan<int> Coefficients => this.coefficients.AsSpan(0, this.width * this.height);

    /// <summary>Decodes a code-block.</summary>
    /// <param name="data">The buffer that holds the block's coded bytes.</param>
    /// <param name="segments">The block's codeword segments, in coding pass order.</param>
    /// <param name="width">The block's width.</param>
    /// <param name="height">The block's height.</param>
    /// <param name="orientation">The orientation of the block's sub-band.</param>
    /// <param name="style">The code-block style.</param>
    /// <param name="bitPlanes">The number of bit-planes from the first coded one down to the lowest.</param>
    public void Decode(byte[] data, List<CodewordSegment> segments, int width, int height, SubbandOrientation orientation, CodeBlockStyle style, int bitPlanes)
    {
        this.Prepare(width, height, orientation, style);
        this.arithmetic.ResetContexts();

        int pass = 0;
        foreach (CodewordSegment segment in segments)
        {
            bool raw = CodingPasses.IsRaw(pass, style);
            if (raw)
            {
                this.StartRaw(data, segment.Offset, segment.Length);
            }
            else
            {
                this.arithmetic.Start(data, segment.Offset, segment.Length);
            }

            for (int i = 0; i < segment.PassCount; i++, pass++)
            {
                int bitPlane = bitPlanes - 1 - CodingPasses.BitPlaneOffset(pass);
                if (bitPlane < 0)
                {
                    throw new InvalidImageContentException("A JPEG 2000 code-block has more coding passes than bit-planes.");
                }

                switch (CodingPasses.Kind(pass))
                {
                    case CodingPassKind.SignificancePropagation:
                        this.SignificancePropagationPass(bitPlane, raw);
                        break;
                    case CodingPassKind.MagnitudeRefinement:
                        this.MagnitudeRefinementPass(bitPlane, raw);
                        break;
                    default:
                        this.CleanupPass(bitPlane, (style & CodeBlockStyle.SegmentationSymbols) != 0);
                        break;
                }

                if ((style & CodeBlockStyle.ResetContexts) != 0)
                {
                    this.arithmetic.ResetContexts();
                }
            }
        }

        this.ApplySigns();
    }

    private static byte[] CreateZeroContexts(SubbandOrientation orientation)
    {
        byte[] contexts = new byte[45];
        for (int h = 0; h <= 2; h++)
        {
            for (int v = 0; v <= 2; v++)
            {
                for (int d = 0; d <= 4; d++)
                {
                    contexts[(((h * 3) + v) * 5) + d] = orientation switch
                    {
                        SubbandOrientation.HH => (byte)DiagonalZeroContext(h + v, d),
                        SubbandOrientation.HL => (byte)StraightZeroContext(v, h, d),
                        _ => (byte)StraightZeroContext(h, v, d),
                    };
                }
            }
        }

        return contexts;
    }

    /// <summary>The LL and LH column of T.800 Table D.1. The HL column is the same with the two counts swapped.</summary>
    private static int StraightZeroContext(int along, int across, int diagonal)
        => along switch
        {
            2 => 8,
            1 => across >= 1 ? 7 : diagonal >= 1 ? 6 : 5,
            _ => across switch
            {
                2 => 4,
                1 => 3,
                _ => Math.Min(diagonal, 2),
            },
        };

    /// <summary>The HH column of T.800 Table D.1.</summary>
    private static int DiagonalZeroContext(int straight, int diagonal)
        => diagonal switch
        {
            >= 3 => 8,
            2 => straight >= 1 ? 7 : 6,
            1 => 3 + Math.Min(straight, 2),
            _ => Math.Min(straight, 2),
        };

    private static int SignContribution(byte flag)
        => (flag & Significant) == 0 ? 0 : (flag & Negative) != 0 ? -1 : 1;

    private void Prepare(int width, int height, SubbandOrientation orientation, CodeBlockStyle style)
    {
        this.width = width;
        this.height = height;
        this.stride = width + 2;
        int flagCount = this.stride * (height + 2);
        if (this.flags.Length < flagCount)
        {
            this.flags = new byte[flagCount];
        }

        if (this.coefficients.Length < width * height)
        {
            this.coefficients = new int[width * height];
        }

        Array.Clear(this.flags, 0, flagCount);
        Array.Clear(this.coefficients, 0, width * height);
        this.verticallyCausal = (style & CodeBlockStyle.VerticallyCausal) != 0;
        this.zeroContexts = orientation switch
        {
            SubbandOrientation.HH => DiagonalZeroContexts,
            SubbandOrientation.HL => HorizontalHighPassZeroContexts,
            _ => LowPassZeroContexts,
        };
    }

    // T.800 D.7: with vertically causal contexts, a coefficient in the last row of a stripe does not see the stripe below.
    private bool SeesRowBelow(int y) => !this.verticallyCausal || (y & 3) != 3;

    private int FlagIndex(int x, int y) => ((y + 1) * this.stride) + x + 1;

    /// <summary>Gets the context of a significance decision (T.800 D.3.1). It is 0 when no neighbour is significant.</summary>
    private int ZeroContext(int flag, bool seesRowBelow)
    {
        byte[] f = this.flags;
        int above = flag - this.stride;
        int horizontal = (f[flag - 1] & Significant) + (f[flag + 1] & Significant);
        int vertical = f[above] & Significant;
        int diagonal = (f[above - 1] & Significant) + (f[above + 1] & Significant);
        if (seesRowBelow)
        {
            int below = flag + this.stride;
            vertical += f[below] & Significant;
            diagonal += (f[below - 1] & Significant) + (f[below + 1] & Significant);
        }

        return this.zeroContexts[(((horizontal * 3) + vertical) * 5) + diagonal];
    }

    /// <summary>Decodes the sign of a coefficient that just became significant (T.800 D.3.2).</summary>
    private bool DecodeSign(int flag, bool seesRowBelow)
    {
        byte[] f = this.flags;
        int horizontal = SignContribution(f[flag - 1]) + SignContribution(f[flag + 1]);
        int vertical = SignContribution(f[flag - this.stride]) + (seesRowBelow ? SignContribution(f[flag + this.stride]) : 0);
        int index = ((Math.Clamp(horizontal, -1, 1) + 1) * 3) + Math.Clamp(vertical, -1, 1) + 1;
        return (this.arithmetic.Decode(SignContexts[index]) ^ SignFlips[index]) != 0;
    }

    private void MakeSignificant(int x, int y, int flag, int bitPlane, bool negative, byte extraFlags)
    {
        this.flags[flag] |= (byte)(Significant | extraFlags | (negative ? Negative : 0));

        // The bit of this bit-plane, and half of it for the bit-planes below that are not decoded yet.
        this.coefficients[(y * this.width) + x] = 3 << bitPlane;
    }

    private void SignificancePropagationPass(int bitPlane, bool raw)
    {
        for (int stripe = 0; stripe < this.height; stripe += 4)
        {
            int stripeEnd = Math.Min(stripe + 4, this.height);
            for (int x = 0; x < this.width; x++)
            {
                for (int y = stripe; y < stripeEnd; y++)
                {
                    int flag = this.FlagIndex(x, y);
                    if ((this.flags[flag] & Significant) != 0)
                    {
                        continue;
                    }

                    bool seesRowBelow = this.SeesRowBelow(y);
                    int context = this.ZeroContext(flag, seesRowBelow);
                    if (context == 0)
                    {
                        continue;
                    }

                    if ((raw ? this.ReadRawBit() : this.arithmetic.Decode(context)) == 0)
                    {
                        this.flags[flag] |= Visited;
                        continue;
                    }

                    bool negative = raw ? this.ReadRawBit() != 0 : this.DecodeSign(flag, seesRowBelow);
                    this.MakeSignificant(x, y, flag, bitPlane, negative, Visited);
                }
            }
        }
    }

    private void MagnitudeRefinementPass(int bitPlane, bool raw)
    {
        int half = 1 << bitPlane;
        for (int stripe = 0; stripe < this.height; stripe += 4)
        {
            int stripeEnd = Math.Min(stripe + 4, this.height);
            for (int x = 0; x < this.width; x++)
            {
                for (int y = stripe; y < stripeEnd; y++)
                {
                    int flag = this.FlagIndex(x, y);
                    byte state = this.flags[flag];
                    if ((state & (Significant | Visited)) != Significant)
                    {
                        continue;
                    }

                    int bit;
                    if (raw)
                    {
                        bit = this.ReadRawBit();
                    }
                    else
                    {
                        // T.800 Table D.4.
                        int context = (state & Refined) != 0 ? 2 : this.ZeroContext(flag, this.SeesRowBelow(y)) != 0 ? 1 : 0;
                        bit = this.arithmetic.Decode(FirstRefinementContext + context);
                    }

                    this.coefficients[(y * this.width) + x] += bit != 0 ? half : -half;
                    this.flags[flag] = (byte)(state | Refined);
                }
            }
        }
    }

    private void CleanupPass(int bitPlane, bool hasSegmentationSymbol)
    {
        for (int stripe = 0; stripe < this.height; stripe += 4)
        {
            int stripeEnd = Math.Min(stripe + 4, this.height);
            for (int x = 0; x < this.width; x++)
            {
                int y = stripe;
                if (stripeEnd - stripe == 4 && this.IsRunLengthColumn(x, stripe))
                {
                    // T.800 D.3.4: one decision says whether all four stay insignificant. If not, two more
                    // give the row of the first one that becomes significant.
                    if (this.arithmetic.Decode(MqDecoder.RunLengthContext) == 0)
                    {
                        continue;
                    }

                    y += (this.arithmetic.Decode(MqDecoder.UniformContext) << 1) | this.arithmetic.Decode(MqDecoder.UniformContext);
                    int first = this.FlagIndex(x, y);
                    this.MakeSignificant(x, y, first, bitPlane, this.DecodeSign(first, this.SeesRowBelow(y)), 0);
                    y++;
                }

                for (; y < stripeEnd; y++)
                {
                    int flag = this.FlagIndex(x, y);
                    byte state = this.flags[flag];
                    if ((state & (Significant | Visited)) != 0)
                    {
                        this.flags[flag] = (byte)(state & ~Visited);
                        continue;
                    }

                    bool seesRowBelow = this.SeesRowBelow(y);
                    if (this.arithmetic.Decode(this.ZeroContext(flag, seesRowBelow)) != 0)
                    {
                        this.MakeSignificant(x, y, flag, bitPlane, this.DecodeSign(flag, seesRowBelow), 0);
                    }
                }
            }
        }

        if (hasSegmentationSymbol)
        {
            // T.800 D.5: the symbol 1010 ends the pass. A wrong value means corrupt data, which is decoded as it is.
            for (int i = 0; i < 4; i++)
            {
                this.arithmetic.Decode(MqDecoder.UniformContext);
            }
        }
    }

    /// <summary>Tells whether the four coefficients of a stripe column are all still to be coded and have no significant neighbour.</summary>
    private bool IsRunLengthColumn(int x, int stripe)
    {
        for (int y = stripe; y < stripe + 4; y++)
        {
            int flag = this.FlagIndex(x, y);
            if ((this.flags[flag] & (Significant | Visited)) != 0 || this.ZeroContext(flag, this.SeesRowBelow(y)) != 0)
            {
                return false;
            }
        }

        return true;
    }

    private void ApplySigns()
    {
        for (int y = 0; y < this.height; y++)
        {
            int flag = this.FlagIndex(0, y);
            int row = y * this.width;
            for (int x = 0; x < this.width; x++)
            {
                if ((this.flags[flag + x] & Negative) != 0)
                {
                    this.coefficients[row + x] = -this.coefficients[row + x];
                }
            }
        }
    }

    private void StartRaw(byte[] data, int offset, int length)
    {
        this.rawData = data;
        this.rawPosition = offset;
        this.rawEnd = offset + length;
        this.rawCurrent = 0;
        this.rawBitsLeft = 0;
    }

    /// <summary>Reads a bit of a bypass segment (T.800 D.6). After a byte of 0xFF the next byte carries 7 bits.</summary>
    private int ReadRawBit()
    {
        if (this.rawBitsLeft == 0)
        {
            this.rawBitsLeft = this.rawCurrent == 0xFF ? 7 : 8;
            this.rawCurrent = this.rawPosition < this.rawEnd ? this.rawData[this.rawPosition++] : 0xFF;
        }

        this.rawBitsLeft--;
        return (this.rawCurrent >> this.rawBitsLeft) & 1;
    }
}
