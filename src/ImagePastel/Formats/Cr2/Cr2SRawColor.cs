// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Numerics;

namespace PinataLabs.ImagePastel.Formats.Cr2;

/// <summary>
/// What an sRAW or mRAW file needs, besides its samples, to give camera RGB. The camera wrote luma and
/// colour differences of an image it had scaled per channel, so camera RGB is the stored image with that
/// scaling undone.
/// </summary>
internal readonly struct Cr2SRawColor
{
    /// <summary>
    /// The value of a colour difference of zero with the <see cref="Cr2SRawMatrix.FullDifference"/> matrix. The
    /// 5D Mark III and 5DS samples show it: their blown highlights, which the camera stores without colour, hold
    /// exactly this value in both differences.
    /// </summary>
    public const int ChromaMidpoint = 16384;

    /// <summary>
    /// The luma of white, above black, where LibRaw 0.22.3 puts it on every sample.
    /// </summary>
    public const int ReferenceWhite = 14348;

    public Cr2SRawColor(int lumaBlack, int unclippedWhite, int chromaZero, Cr2SRawMatrix matrix, Vector3? cameraScale)
    {
        this.LumaBlack = lumaBlack;
        this.UnclippedWhite = unclippedWhite;
        this.ChromaZero = chromaZero;
        this.Matrix = matrix;
        this.CameraScale = cameraScale;
    }

    /// <summary>
    /// Gets what a ColorData version without a <see cref="Cr2SRawLayout"/> is taken to be: the matrix, the black and
    /// the chroma zero that every known version from 10 on has. No sample supports it. With the layout
    /// of the EOS 40D a photo comes out hazy this way, and with that of the EOS 50D almost grey, and nothing in the
    /// file tells the matrices apart (build/cr2-sraw.md).
    /// </summary>
    public static Cr2SRawColor Unknown => new(0, ReferenceWhite, ChromaMidpoint, Cr2SRawMatrix.FullDifference, null);

    /// <summary>
    /// Gets the luma value of black.
    /// </summary>
    public int LumaBlack { get; }

    /// <summary>
    /// Gets the luma of white for a file whose samples do not show where the camera clipped the highlights.
    /// </summary>
    public int UnclippedWhite { get; }

    /// <summary>
    /// Gets the value of a colour difference of zero.
    /// </summary>
    public int ChromaZero { get; }

    public Cr2SRawMatrix Matrix { get; }

    /// <summary>
    /// Gets the factors for red, green and blue that turn the stored image into the counts above black of
    /// the camera's raw mosaic, or null when the file does not give them in a layout this reader knows.
    /// </summary>
    public Vector3? CameraScale { get; }
}
