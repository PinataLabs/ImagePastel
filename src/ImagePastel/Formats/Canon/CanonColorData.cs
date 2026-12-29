// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;

namespace PinataLabs.ImagePastel.Formats.Canon;

/// <summary>
/// What the Canon ColorData (tag 0x4001) says about the raw image: the as-shot white balance and, in the CR3
/// layouts, the black and white levels. A value is null when the tag is missing, is of a version this reader
/// does not know or is too short for the value. A white balance or white level of zero is null too.
/// </summary>
internal readonly struct CanonColorData
{
    public const ushort Tag = 0x4001;

    // The most values any layout below reads: the specular white level of versions 32 and 33.
    private const int ValuesNeeded = 811 + 1;

    // ExifTool Canon tags, the ColorData table of 582 values: it has no version, and
    // WB_RGGBLevelsAsShot starts at index 0x19. The 20D and 350D samples have 582 values, and the four
    // levels at index 25 equal ExifTool's WB_RGGBLevelsAsShot for both. Their first value is 1164 (the table's
    // size in bytes), which names no version below, so a known version decides first and 582 values are
    // the unversioned layout only when it does not.
    private const int UnversionedCount = 582;
    private const int UnversionedAsShotIndex = 0x19;

    private CanonColorData(Vector3? asShotWhiteBalance, Vector4? blackLevels, int? normalWhiteLevel, int? specularWhiteLevel)
    {
        this.AsShotWhiteBalance = asShotWhiteBalance;
        this.BlackLevels = blackLevels;
        this.NormalWhiteLevel = normalWhiteLevel;
        this.SpecularWhiteLevel = specularWhiteLevel;
    }

    /// <summary>
    /// Gets the as-shot white balance as red, green and blue multipliers, with green as 1.
    /// </summary>
    public Vector3? AsShotWhiteBalance { get; }

    /// <summary>
    /// Gets the four black levels in raw counts, in the order stored. They are read as red, green of the red
    /// rows, green of the blue rows, blue. Sample files support the places of red and of the green of the blue
    /// rows; that the second value is that green and the fourth blue, not the reverse, is assumed.
    /// </summary>
    public Vector4? BlackLevels { get; }

    public int? NormalWhiteLevel { get; }

    public int? SpecularWhiteLevel { get; }

    /// <summary>
    /// Reads the ColorData of a MakerNote.
    /// </summary>
    /// <param name="makerNote">The MakerNote.</param>
    /// <returns>The values.</returns>
    /// <exception cref="InvalidImageContentException">The ColorData's values do not lie inside the data that holds them.</exception>
    public static CanonColorData Read(CanonMakerNote makerNote)
    {
        Span<ushort> values = stackalloc ushort[ValuesNeeded];
        if (!makerNote.TryReadShorts(Tag, values, out int count) || count == 0)
        {
            return default;
        }

        Layout layout = GetLayout((short)values[0], count);
        count = Math.Min(count, values.Length);

        Vector3? whiteBalance = null;
        if (layout.AsShot > 0 && count >= layout.AsShot + 4)
        {
            float red = values[layout.AsShot];
            float green = (values[layout.AsShot + 1] + values[layout.AsShot + 2]) / 2f;
            float blue = values[layout.AsShot + 3];
            if (red != 0 && green != 0 && blue != 0)
            {
                whiteBalance = new Vector3(red / green, 1, blue / green);
            }
        }

        Vector4? black = null;
        if (layout.Black > 0 && count >= layout.Black + 4)
        {
            int i = layout.Black;
            black = new Vector4(values[i], values[i + 1], values[i + 2], values[i + 3]);
        }

        ReadOnlySpan<ushort> present = values.Slice(0, count);
        return new CanonColorData(
            whiteBalance,
            black,
            ReadLevel(present, layout.White),
            ReadLevel(present, layout.White > 0 ? layout.White + 1 : 0));
    }

    private static int? ReadLevel(ReadOnlySpan<ushort> values, int index)
        => index > 0 && index < values.Length && values[index] != 0 ? values[index] : null;

    // ExifTool Canon tags, the ColorData tables: the first value is ColorDataVersion, and the indexes count
    // 16-bit values.
    //
    // CR2: WB_RGGBLevelsAsShot starts at index 0x3F, except that version -3 (first value 0xFFFD) has it at
    // 0x47. A version is listed only when a sample settles it: 2 (1D Mark III), 3 (40D), 5 (450D, 1000D),
    // 6 (50D), 7 (7D), 9 (60D), 10 (5D Mark III), 11 (7D Mark II), 12 (5DS), 13 (5D Mark IV), 15 (800D) and
    // -3 (PowerShot G12) all hold the levels ExifTool reports at the index given here.
    //
    // CR3 (tables ColorData9 to ColorData12): the values at these indexes equal what ExifTool reports for
    // versions 16, 17, 18, 32, 33, 48, 64 and 65 on the CR3 samples, and for 19 (EOS M200), 34 (EOS R3) and
    // 66 (EOS R6 Mark III) on raw.pixls.us files 8470, 5051 and 8964. No file has confirmed version 67: its
    // indexes come from the ColorData12 table alone.
    private static Layout GetLayout(short version, int count) => version switch
    {
        2 or 3 or (>= 5 and <= 7) or (>= 9 and <= 13) or 15 => new Layout(0x3F),
        -3 => new Layout(0x47),
        >= 16 and <= 19 => new Layout(71, 329, 796),
        32 or 33 => new Layout(85, 343, 810),
        34 or 48 => new Layout(105, 363, 640),
        >= 64 and <= 67 => new Layout(105, 383, 660),
        _ => count == UnversionedCount ? new Layout(UnversionedAsShotIndex) : default,
    };

    // An index of 0, which holds the version, means that the layout's value is not read. White is the index of
    // the normal white level, which the specular one follows.
    private readonly struct Layout
    {
        public Layout(int asShot, int black = 0, int white = 0)
        {
            this.AsShot = asShot;
            this.Black = black;
            this.White = white;
        }

        public int AsShot { get; }

        public int Black { get; }

        public int White { get; }
    }
}
