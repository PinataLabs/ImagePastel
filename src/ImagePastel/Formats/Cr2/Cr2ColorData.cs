// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;
using PinataLabs.ImagePastel.Formats.Canon;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// Reads how a CR2 sRAW or mRAW file stores its colours, from the ColorData of its MakerNote.
/// </summary>
internal static class Cr2ColorData
{
    private const float SRawLevelUnit = 1024;

    /// <summary>
    /// Reads how an sRAW or mRAW file stores its colours.
    /// </summary>
    /// <param name="makerNote">The MakerNote.</param>
    /// <param name="kind">The kind of image: sRAW or mRAW.</param>
    /// <returns>The layout and the levels.</returns>
    /// <exception cref="InvalidImageContentException">
    /// The ColorData's values do not lie inside the file, or the levels of a known layout are missing or zero.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The ColorData is missing or of a version without a <see cref="Cr2SRawLayout"/>. A guess at the layout can give
    /// a hazy or almost grey photo (build/cr2-sraw.md).
    /// </exception>
    public static Cr2SRawColor ReadSRawColor(CanonMakerNote makerNote, Cr2RawKind kind)
    {
        Span<ushort> values = stackalloc ushort[Cr2SRawLayout.MaxLevelsIndex + 4];
        if (!makerNote.TryReadShorts(CanonColorData.Tag, values, out int count) || count == 0)
        {
            throw UnknownLayout("has no ColorData, which names the layout of its colours");
        }

        int version = (short)values[0];
        if (!Cr2SRawLayout.TryGet(version, out Cr2SRawLayout layout))
        {
            throw UnknownLayout($"stores its colours in the layout of ColorData version {version}, which is not known");
        }

        int index = layout.LevelsIndex;
        if (count < index + 4 || values.Slice(index, 4).IndexOf((ushort)0) >= 0)
        {
            throw new InvalidImageContentException("CR2 sRAW or mRAW image has no valid levels for its colours in the ColorData.");
        }

        float green = (values[index + 1] + values[index + 2]) / 2f;
        Vector3 scale = new Vector3(values[index], green, values[index + 3]) / SRawLevelUnit;
        int chromaZero = Cr2SRawColor.ChromaMidpoint - (layout.ChromaZeroDropPerLumaRow * (kind == Cr2RawKind.MRaw ? 2 : 1));
        return new Cr2SRawColor(layout.LumaBlack, layout.UnclippedWhite, chromaZero, layout.Matrix, scale);
    }

    private static NotSupportedException UnknownLayout(string reason)
        => new($"This CR2 sRAW or mRAW file cannot be developed: it {reason}. Set Cr2Decoder.Target to Cr2DecodeTarget.EmbeddedPreview for the camera's JPEG.");
}
