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
    // only when a sample settles it: 2 (1D Mark III), 3 (40D), 5 (450D, 1000D), 6 (50D), 7 (7D), 9 (60D),
    // 10 (5D Mark III), 11 (7D Mark II), 12 (5DS), 13 (5D Mark IV), 15 (800D) and -3 (PowerShot G12) all hold
    // the levels ExifTool reports at the index given here.
    private const int AsShotIndex = 0x3F;
    private const int AsShotIndexOfVersionMinus3 = 0x47;

    private const float SRawLevelUnit = 1024;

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
    /// Reads how an sRAW or mRAW file stores its colours.
    /// </summary>
    /// <param name="makerNote">The MakerNote.</param>
    /// <param name="kind">The kind of image: sRAW or mRAW.</param>
    /// <returns>
    /// The layout and the levels, or <see cref="Cr2SRawColor.Unknown"/> when the ColorData is missing or of
    /// a version without a <see cref="Cr2SRawLayout"/>. Known layouts whose levels are zero have no camera scale.
    /// </returns>
    /// <exception cref="InvalidImageContentException">The ColorData's values do not lie inside the file.</exception>
    public static Cr2SRawColor ReadSRawColor(CanonMakerNote makerNote, Cr2RawKind kind)
    {
        Span<ushort> values = stackalloc ushort[Cr2SRawLayout.MaxLevelsIndex + 4];
        if (!makerNote.TryReadShorts(Tag, values, out int count) || count == 0
            || !Cr2SRawLayout.TryGet((short)values[0], out Cr2SRawLayout layout))
        {
            return Cr2SRawColor.Unknown;
        }

        int index = layout.LevelsIndex;
        Vector3? scale = null;
        if (count >= index + 4 && values[index] != 0 && values[index + 1] != 0 && values[index + 2] != 0 && values[index + 3] != 0)
        {
            float green = (values[index + 1] + values[index + 2]) / 2f;
            scale = new Vector3(values[index], green, values[index + 3]) / SRawLevelUnit;
        }

        int chromaZero = Cr2SRawColor.ChromaMidpoint - (layout.ChromaZeroDropPerLumaRow * (kind == Cr2RawKind.MRaw ? 2 : 1));
        return new Cr2SRawColor(layout.LumaBlack, layout.UnclippedWhite, chromaZero, layout.Matrix, scale);
    }

    private static int GetAsShotIndex(short firstValue, int count)
    {
        int index = firstValue switch
        {
            2 or 3 or (>= 5 and <= 7) or (>= 9 and <= 13) or 15 => AsShotIndex,
            -3 => AsShotIndexOfVersionMinus3,
            _ => -1,
        };

        return index < 0 && count == UnversionedCount ? UnversionedAsShotIndex : index;
    }
}
