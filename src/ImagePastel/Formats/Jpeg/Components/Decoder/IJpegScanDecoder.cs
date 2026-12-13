// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// What <see cref="JpegDecoderCore.ParseStream"/> needs from the decoder of a frame's entropy-coded scans.
/// </summary>
internal interface IJpegScanDecoder
{
    /// <summary>
    /// Gets the kinds of frame this decoder decodes. A frame of another kind is not read past its header.
    /// </summary>
    JpegFrameTypes AcceptedFrameTypes { get; }

    /// <summary>
    /// Sets the restart interval from the DRI marker, in MCUs. Zero means no restart markers.
    /// </summary>
    int ResetInterval { set; }

    /// <summary>
    /// Gets or sets the scan header's Ss: the start of spectral selection, or the predictor in a lossless scan.
    /// </summary>
    int SpectralStart { get; set; }

    /// <summary>
    /// Gets or sets the scan header's Se: the end of spectral selection.
    /// </summary>
    int SpectralEnd { get; set; }

    /// <summary>
    /// Gets or sets the scan header's Ah: the successive approximation high bit position.
    /// </summary>
    int SuccessiveHigh { get; set; }

    /// <summary>
    /// Gets or sets the scan header's Al: the successive approximation low bit position,
    /// or the point transform in a lossless scan.
    /// </summary>
    int SuccessiveLow { get; set; }

    /// <summary>
    /// Receives the frame once its header is parsed.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <param name="jpegData">The raw jpeg data of the frame.</param>
    void InjectFrameData(JpegFrame frame, IRawJpegData jpegData);

    /// <summary>
    /// Builds the Huffman table of a DHT marker.
    /// </summary>
    /// <param name="tableClass">The table class.</param>
    /// <param name="index">The table destination.</param>
    /// <param name="codeLengths">The number of codes of each length, at indices 1 to 16.</param>
    /// <param name="values">The symbols in order of increasing code length.</param>
    /// <param name="workspace">Spare memory of <see cref="HuffmanTable.WorkspaceByteSize"/> bytes.</param>
    void BuildHuffmanTable(HuffmanTableClass tableClass, int index, ReadOnlySpan<byte> codeLengths, ReadOnlySpan<byte> values, Span<uint> workspace);

    /// <summary>
    /// Decodes the entropy-coded data of one scan.
    /// </summary>
    /// <param name="scanComponentCount">The number of components in the scan.</param>
    void ParseEntropyCodedData(int scanComponentCount);
}
