// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Transform;

/// <summary>The 1D synthesis of one wavelet filter.</summary>
/// <typeparam name="T">The type of the samples.</typeparam>
internal interface IWaveletSynthesis<T>
    where T : unmanaged
{
    /// <summary>Synthesizes an interleaved row in place.</summary>
    /// <param name="line">The row. Its low-pass samples sit at the even coordinates.</param>
    /// <param name="firstLow">The index of the first low-pass sample.</param>
    void SynthesizeRow(Span<T> line, int firstLow);

    /// <summary>Synthesizes a strip of interleaved columns in place, as <see cref="SynthesizeRow"/> does one line.</summary>
    /// <param name="strip">The strip, <paramref name="width"/> samples per row.</param>
    /// <param name="width">The number of columns.</param>
    /// <param name="firstLow">The index of the first low-pass row.</param>
    void SynthesizeStrip(Span<T> strip, int width, int firstLow);
}
