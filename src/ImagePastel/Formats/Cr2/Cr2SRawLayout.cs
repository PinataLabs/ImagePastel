// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// How the cameras of one ColorData version store the colours of an sRAW or mRAW file. ExifTool names the version
/// (Canon tags, ColorDataVersion) but none of these facts: they are fits on sample files (build/cr2-sraw.md).
/// </summary>
internal readonly struct Cr2SRawLayout
{
    /// <summary>
    /// The highest <see cref="LevelsIndex"/> of any version.
    /// </summary>
    public const int MaxLevelsIndex = 0x80;

    // The white of a version whose samples show no usable clip is where LibRaw 0.22.3 puts it on all of them.
    private const int LibRawWhite = Cr2SRawColor.ReferenceWhite;

    private static readonly Cr2SRawLayout[] Layouts =
    {
        // eos-40d-sraw2.
        new(3, 0x4E, 512, 512 + LibRawWhite, 0, Cr2SRawMatrix.FullDifference),

        // eos-50d-sraw2 and eos-50d-mraw, which clip at 12930 to 12932.
        new(6, 0x4E, 0, 12930, 2, Cr2SRawMatrix.QuarterDifference),

        // eos-7d-sraw2. Its highlights clip at 11098 with a colour, so that value is not where a white one clips.
        new(7, 0x4E, 0, LibRawWhite, 1, Cr2SRawMatrix.QuarterDifference),

        // eos-60d-sraw2.
        new(9, 0x4E, 0, LibRawWhite, 1, Cr2SRawMatrix.QuarterDifference),

        // eos-5d-mark-iii-sraw2, which clips at 13450. An EOS 6D file clips at 13354.
        new(10, 0x7B, 0, 13354, 0, Cr2SRawMatrix.FullDifference),

        // eos-7d-mark-ii-mraw.
        new(11, 0x7B, 0, LibRawWhite, 0, Cr2SRawMatrix.FullDifference),

        // eos-5ds-sraw2, which clips at 13408.
        new(12, 0x80, 0, 13408, 0, Cr2SRawMatrix.FullDifference),

        // eos-5d-mark-iv-mraw, which clips at 14708. An EOS-1D X Mark II file clips at 13920.
        new(13, 0x80, 0, 13920, 0, Cr2SRawMatrix.FullDifference),

        // eos-6d-mark-ii-sraw2.
        new(15, 0x80, 0, LibRawWhite, 0, Cr2SRawMatrix.FullDifference),
    };

    private Cr2SRawLayout(int version, int levelsIndex, int lumaBlack, int unclippedWhite, int chromaZeroDropPerLumaRow, Cr2SRawMatrix matrix)
    {
        this.Version = version;
        this.LevelsIndex = levelsIndex;
        this.LumaBlack = lumaBlack;
        this.UnclippedWhite = unclippedWhite;
        this.ChromaZeroDropPerLumaRow = chromaZeroDropPerLumaRow;
        this.Matrix = matrix;
    }

    /// <summary>
    /// Gets the ColorData version: the first value of MakerNote tag 0x4001.
    /// </summary>
    public int Version { get; }

    /// <summary>
    /// Gets the index in the ColorData of four values: red, green, green and blue levels, with 1170 for green in every
    /// sample. Level / 1024 is the factor from a channel of the stored image to the counts above black of the
    /// camera's raw mosaic.
    /// </summary>
    public int LevelsIndex { get; }

    /// <summary>
    /// Gets the luma value of black.
    /// </summary>
    public int LumaBlack { get; }

    /// <summary>
    /// Gets the luma of white for a file with too few clipped pixels to show it: the lowest clip of the files of the
    /// version that were measured, because a pixel at a clip below white would keep a tint.
    /// </summary>
    public int UnclippedWhite { get; }

    /// <summary>
    /// Gets how far a colour difference of zero lies below <see cref="Cr2SRawColor.ChromaMidpoint"/>, for each line of
    /// luma in an MCU: once in an sRAW file, twice in an mRAW file.
    /// </summary>
    public int ChromaZeroDropPerLumaRow { get; }

    public Cr2SRawMatrix Matrix { get; }

    /// <summary>
    /// Finds the layout of a ColorData version.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="layout">The layout.</param>
    /// <returns>False when no sample file has shown the layout of the version.</returns>
    public static bool TryGet(int version, out Cr2SRawLayout layout)
    {
        foreach (Cr2SRawLayout candidate in Layouts)
        {
            if (candidate.Version == version)
            {
                layout = candidate;
                return true;
            }
        }

        layout = default;
        return false;
    }
}
