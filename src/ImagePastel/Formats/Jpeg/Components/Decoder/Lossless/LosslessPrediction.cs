// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;

/// <summary>
/// Which samples a component with more than one line in each MCU predicts from. A component with one line
/// in each MCU decodes the same either way.
/// </summary>
internal enum LosslessPrediction
{
    /// <summary>
    /// ITU T.81 H.1.2.1: a sample predicts from its neighbours in the component's own lines.
    /// </summary>
    ComponentLines,

    /// <summary>
    /// A sample predicts from the sample of its component that was coded before it, so the lines of an MCU
    /// count as one line: the first sample of an MCU's second line predicts from the last sample of its
    /// first line. The first sample of an MCU row predicts from the first sample of the row above. Canon
    /// codes mRAW luma this way. The eos-50d-mraw sample settles it: read as T.81 says, its luma wraps
    /// around 2^16 over the whole image, and read this way every luma sample is within 2 of what LibRaw 0.22.3's
    /// <c>dcraw_emu -dsrawrgb2</c> writes (build/cr2-sraw.py).
    /// </summary>
    CodedOrder,
}
