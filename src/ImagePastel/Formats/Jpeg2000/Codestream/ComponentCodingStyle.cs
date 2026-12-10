// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>The <c>SPcod</c> or <c>SPcoc</c> parameters of one tile-component (T.800 Table A.15).</summary>
internal sealed class ComponentCodingStyle
{
    private const int MaxDecompositionLevels = 32;

    // Bits 6 and 7 select the High-Throughput block coder of T.814.
    private const int HighThroughputStyleBits = 0xC0;

    private readonly byte[] precinctSizes;

    private ComponentCodingStyle(int decompositionLevels, int codeBlockWidthExponent, int codeBlockHeightExponent, CodeBlockStyle codeBlockStyle, WaveletFilter wavelet, byte[] precinctSizes)
    {
        this.DecompositionLevels = decompositionLevels;
        this.CodeBlockWidthExponent = codeBlockWidthExponent;
        this.CodeBlockHeightExponent = codeBlockHeightExponent;
        this.CodeBlockStyle = codeBlockStyle;
        this.Wavelet = wavelet;
        this.precinctSizes = precinctSizes;
    }

    public int DecompositionLevels { get; }

    public int CodeBlockWidthExponent { get; }

    public int CodeBlockHeightExponent { get; }

    public CodeBlockStyle CodeBlockStyle { get; }

    public WaveletFilter Wavelet { get; }

    /// <summary>Reads the parameters. <paramref name="definesPrecincts"/> is bit 0 of <c>Scod</c> or <c>Scoc</c>.</summary>
    public static ComponentCodingStyle Read(ref BigEndianReader reader, bool definesPrecincts)
    {
        int decompositionLevels = reader.ReadByte();
        int widthExponent = reader.ReadByte() + 2;
        int heightExponent = reader.ReadByte() + 2;
        int style = reader.ReadByte();
        int wavelet = reader.ReadByte();

        if (decompositionLevels > MaxDecompositionLevels || widthExponent > 10 || heightExponent > 10 || widthExponent + heightExponent > 12)
        {
            throw new InvalidImageContentException("The JPEG 2000 coding style declares invalid decomposition levels or code-block size.");
        }

        if ((style & HighThroughputStyleBits) != 0)
        {
            throw new NotSupportedException("High-Throughput JPEG 2000 code-blocks (ITU-T T.814) are not supported.");
        }

        if (wavelet > 1)
        {
            throw new NotSupportedException("JPEG 2000 Part 2 wavelet filters are not supported.");
        }

        byte[] precinctSizes = null;
        if (definesPrecincts)
        {
            precinctSizes = reader.ReadBytes(decompositionLevels + 1).ToArray();
            for (int resolution = 1; resolution < precinctSizes.Length; resolution++)
            {
                // T.800 B.6: above resolution 0 a precinct spans half its size in each sub-band, so it cannot be 1 wide.
                if ((precinctSizes[resolution] & 0x0F) == 0 || (precinctSizes[resolution] >> 4) == 0)
                {
                    throw new InvalidImageContentException("The JPEG 2000 coding style declares a precinct size of 1 above the lowest resolution.");
                }
            }
        }

        return new ComponentCodingStyle(decompositionLevels, widthExponent, heightExponent, (CodeBlockStyle)style, (WaveletFilter)wavelet, precinctSizes);
    }

    public int PrecinctWidthExponent(int resolution) => this.precinctSizes is null ? 15 : this.precinctSizes[resolution] & 0x0F;

    public int PrecinctHeightExponent(int resolution) => this.precinctSizes is null ? 15 : this.precinctSizes[resolution] >> 4;
}
