// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Reads the as-shot white balance from the Canon MakerNote's ColorData (tag 0x4001).
/// </summary>
internal static class Cr2ColorData
{
    private const ushort Tag = 0x4001;

    // The most values any layout below reads: the levels of the highest index.
    private const int ValuesNeeded = 0x47 + 4;

    // ExifTool Canon tags, the ColorData table of 582 values: it has no version, and
    // WB_RGGBLevelsAsShot starts at index 0x19. The 20D and 350D samples have 582 values, and the four
    // levels at index 25 equal ExifTool's WB_RGGBLevelsAsShot for both. Their first value is 1164 (the table's
    // size in bytes), which names no version below, so a known version decides first and 582 values are
    // the unversioned layout only when it does not.
    private const int UnversionedCount = 582;
    private const int UnversionedAsShotIndex = 0x19;

    // ExifTool Canon tags, the ColorData tables: the first value is ColorDataVersion, and WB_RGGBLevelsAsShot
    // starts at index 0x3F, except that version -3 (first value 0xFFFD) has it at 0x47. A version is listed
    // only when a sample settles it: 2 (1D Mark III), 3 (40D), 5 (450D, 1000D), 6 (50D),
    // 10 (5D Mark III), 11 (7D Mark II), 13 (5D Mark IV), 15 (800D) and -3 (PowerShot G12) all hold the
    // levels ExifTool reports at the index given here.
    private const int AsShotIndex = 0x3F;
    private const int AsShotIndexOfVersionMinus3 = 0x47;

    // Four values that ExifTool 13.67 does not name: red, green, green and blue levels, with 1170 for green in
    // every sample. Level / 1024 is the factor from a channel of the stored sRAW image to the counts above black
    // of the camera's raw mosaic. Two things settle the index and the divisor (build/cr2-sraw.md): LibRaw 0.22.3's
    // output is the stored image times these levels, and a raw file of the same scene at the same exposure has
    // the same channel statistics as the sRAW file read this way. Versions 3 and 6 hold them at 0x4E (the 40D
    // and 50D samples), version 10 at 0x7B (the 5D Mark III sample).
    private const int SRawLevelsIndex = 0x4E;
    private const int SRawLevelsIndexOfVersion10 = 0x7B;
    private const int SRawValuesNeeded = SRawLevelsIndexOfVersion10 + 4;
    private const float SRawLevelUnit = 1024;

    // The luma of the 40D sample has black at 512: its darkest pixels and LibRaw's output both put it there.
    // The 50D and 5D Mark III samples have black at 0.
    private const int LumaBlackOfVersion3 = 512;

    // Where the camera clips luma, for a file with too few clipped pixels to show it. Each value is the lowest clip
    // of the samples (build/cr2-sraw.md), because a pixel at a clip below white would keep a tint. The 50D
    // clips at 12930 to 12932. The 5D Mark III clips at 13450 and the EOS 6D, also version 10, at 13354 to 13359.
    // The 40D sample has no clipped highlight, so version 3 has LibRaw's white.
    private const int UnclippedWhiteOfVersion6 = 12930;
    private const int UnclippedWhiteOfVersion10 = 13354;

    // The 50D samples have a colour difference of zero below the midpoint: by 2 in the sRAW sample and by 4 in
    // the mRAW sample. LibRaw's output fits these to within 0.04, and with the midpoint the shadows of both
    // samples come out green against the raw file of the same scene.
    private const int ChromaZeroDropOfVersion6PerLumaRow = 2;

    /// <summary>
    /// Reads the as-shot white balance.
    /// </summary>
    /// <param name="makerNote">The MakerNote.</param>
    /// <param name="multipliers">The red, green and blue multipliers, with green as 1.</param>
    /// <returns>
    /// False when the MakerNote has no ColorData, the ColorData is of a version this reader does not know, or
    /// its levels are zero: the white balance then counts as missing.
    /// </returns>
    /// <exception cref="InvalidImageContentException">The ColorData's values do not lie inside the file.</exception>
    public static bool TryReadAsShot(CanonMakerNote makerNote, out Vector3 multipliers)
    {
        multipliers = Vector3.One;
        Span<ushort> values = stackalloc ushort[ValuesNeeded];
        if (!makerNote.TryReadShorts(Tag, values, out int count) || count == 0)
        {
            return false;
        }

        int index = GetAsShotIndex((short)values[0], count);
        if (index < 0 || count < index + 4)
        {
            return false;
        }

        float red = values[index];
        float green = (values[index + 1] + values[index + 2]) / 2f;
        float blue = values[index + 3];
        if (red == 0 || green == 0 || blue == 0)
        {
            return false;
        }

        multipliers = new Vector3(red / green, 1, blue / green);
        return true;
    }

    /// <summary>
    /// Reads how an sRAW or mRAW file stores its colours. Only the ColorData versions of the sample files
    /// are known: 3 (40D), 6 (50D) and 10 (5D Mark III).
    /// </summary>
    /// <param name="makerNote">The MakerNote.</param>
    /// <param name="kind">The kind of image: sRAW or mRAW.</param>
    /// <returns>
    /// The layout and the levels, or <see cref="Cr2SRawColor.Unknown"/> when the ColorData is missing or of
    /// another version. Known layouts whose levels are zero have no camera scale.
    /// </returns>
    /// <exception cref="InvalidImageContentException">The ColorData's values do not lie inside the file.</exception>
    public static Cr2SRawColor ReadSRawColor(CanonMakerNote makerNote, Cr2RawKind kind)
    {
        Span<ushort> values = stackalloc ushort[SRawValuesNeeded];
        if (!makerNote.TryReadShorts(Tag, values, out int count) || count == 0)
        {
            return Cr2SRawColor.Unknown;
        }

        int lumaRows = kind == Cr2RawKind.MRaw ? 2 : 1;
        (int index, int lumaBlack, int unclippedWhite, int chromaZeroDrop, Cr2SRawMatrix matrix) = (short)values[0] switch
        {
            3 => (SRawLevelsIndex, LumaBlackOfVersion3, LumaBlackOfVersion3 + Cr2SRawColor.ReferenceWhite, 0, Cr2SRawMatrix.FullDifference),
            6 => (SRawLevelsIndex, 0, UnclippedWhiteOfVersion6, ChromaZeroDropOfVersion6PerLumaRow * lumaRows, Cr2SRawMatrix.QuarterDifference),
            10 => (SRawLevelsIndexOfVersion10, 0, UnclippedWhiteOfVersion10, 0, Cr2SRawMatrix.FullDifference),
            _ => (-1, 0, 0, 0, default),
        };

        if (index < 0)
        {
            return Cr2SRawColor.Unknown;
        }

        Vector3? scale = null;
        if (count >= index + 4 && values[index] != 0 && values[index + 1] != 0 && values[index + 2] != 0 && values[index + 3] != 0)
        {
            float green = (values[index + 1] + values[index + 2]) / 2f;
            scale = new Vector3(values[index], green, values[index + 3]) / SRawLevelUnit;
        }

        return new Cr2SRawColor(lumaBlack, unclippedWhite, Cr2SRawColor.ChromaMidpoint - chromaZeroDrop, matrix, scale);
    }

    private static int GetAsShotIndex(short firstValue, int count)
    {
        int index = firstValue switch
        {
            2 or 3 or 5 or 6 or 10 or 11 or 13 or 15 => AsShotIndex,
            -3 => AsShotIndexOfVersionMinus3,
            _ => -1,
        };

        return index < 0 && count == UnversionedCount ? UnversionedAsShotIndex : index;
    }
}
