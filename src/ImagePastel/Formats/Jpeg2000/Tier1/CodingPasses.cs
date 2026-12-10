// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier1;

/// <summary>
/// How a code-block's coding passes are numbered and grouped into codeword segments. Pass 0 is the cleanup
/// pass of the first coded bit-plane. Each bit-plane after it has a significance propagation pass, a
/// magnitude refinement pass and a cleanup pass.
/// </summary>
internal static class CodingPasses
{
    // T.800 D.6: with selective bypass, the passes of the first four bit-planes stay arithmetically coded.
    private const int FirstBypassPass = 10;

    public static CodingPassKind Kind(int pass) => (CodingPassKind)(pass % 3);

    /// <summary>Gets how many bit-planes below the first coded one a pass codes.</summary>
    public static int BitPlaneOffset(int pass) => (pass + 2) / 3;

    /// <summary>Gets a value indicating whether a pass's bits bypass the arithmetic coder (T.800 D.6).</summary>
    public static bool IsRaw(int pass, CodeBlockStyle style)
        => (style & CodeBlockStyle.SelectiveBypass) != 0 && pass >= FirstBypassPass && Kind(pass) != CodingPassKind.Cleanup;

    /// <summary>
    /// Gets the pass after the last pass of the codeword segment that holds <paramref name="pass"/>
    /// (T.800 Table D.9). A packet header signals one length per segment that it adds to.
    /// </summary>
    public static int SegmentEnd(int pass, CodeBlockStyle style)
    {
        if ((style & CodeBlockStyle.TerminateEachPass) != 0)
        {
            return pass + 1;
        }

        if ((style & CodeBlockStyle.SelectiveBypass) == 0)
        {
            return int.MaxValue;
        }

        if (pass < FirstBypassPass)
        {
            return FirstBypassPass;
        }

        // A raw segment holds a significance propagation pass and the magnitude refinement pass after it.
        return Kind(pass) == CodingPassKind.SignificancePropagation ? pass + 2 : pass + 1;
    }
}
