// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Jp2;

/// <summary>
/// Reads the boxes of a JP2 (ITU-T T.800 Annex I) or JPX (ITU-T T.801 Annex M) file: the header's colour
/// boxes and where the first codestream is.
/// </summary>
internal static class Jp2FileReader
{
    public static Jp2File Read(ReadOnlySpan<byte> file)
        => throw new NotImplementedException();
}
