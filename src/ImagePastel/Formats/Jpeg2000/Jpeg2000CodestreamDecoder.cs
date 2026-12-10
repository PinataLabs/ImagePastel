// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Decodes a JPEG 2000 codestream (ITU-T T.800 Annex A to G) to its components.
/// </summary>
internal static class Jpeg2000CodestreamDecoder
{
    /// <summary>Reads the main header up to and including SIZ, without decoding any tile.</summary>
    public static Jpeg2000CodestreamInfo Identify(ReadOnlySpan<byte> codestream)
        => throw new NotImplementedException();

    /// <summary>Decodes every tile and returns the image area's size and components at the decoded resolution.</summary>
    public static (int Width, int Height, Jpeg2000Component[] Components) Decode(ReadOnlySpan<byte> codestream, Jpeg2000RawDecoderOptions options, CancellationToken cancellationToken)
        => throw new NotImplementedException();
}
