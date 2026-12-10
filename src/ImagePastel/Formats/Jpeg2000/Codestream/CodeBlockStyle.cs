// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>The code-block style bits of T.800 Table A.19.</summary>
[Flags]
internal enum CodeBlockStyle
{
    None = 0,
    SelectiveBypass = 1,
    ResetContexts = 2,
    TerminateEachPass = 4,
    VerticallyCausal = 8,
    PredictableTermination = 16,
    SegmentationSymbols = 32,
}
