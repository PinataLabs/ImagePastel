// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Formats.Raw;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// What the CMP1 box of the full-size raw track says about its image, and where that image lies.
/// </summary>
internal sealed class Cr3RawImage
{
    public Cr3RawImage(Size size, Size tileSize, int bitsPerSample, CfaPattern cfaPattern, int waveletLevels, bool hasKnownCodecFields, long headersLength, Cr3Range data)
    {
        this.Size = size;
        this.TileSize = tileSize;
        this.BitsPerSample = bitsPerSample;
        this.CfaPattern = cfaPattern;
        this.WaveletLevels = waveletLevels;
        this.HasKnownCodecFields = hasKnownCodecFields;
        this.HeadersLength = headersLength;
        this.Data = data;
    }

    /// <summary>
    /// Gets the size of the sensor, masked borders included. It has at most 2^28 photosites.
    /// </summary>
    public Size Size { get; }

    /// <summary>
    /// Gets the size of a tile. Tiles divide every CR3 sample evenly; the tile counts round up otherwise.
    /// </summary>
    public Size TileSize { get; }

    public int TileColumns => (this.Size.Width + this.TileSize.Width - 1) / this.TileSize.Width;

    public int TileRows => (this.Size.Height + this.TileSize.Height - 1) / this.TileSize.Height;

    public int BitsPerSample { get; }

    /// <summary>
    /// Gets the CFA pattern, named from the sensor's top-left photosite, not the active area's.
    /// </summary>
    public CfaPattern CfaPattern { get; }

    public int WaveletLevels { get; }

    /// <summary>
    /// Gets a value indicating whether the codec version and the fields that no public source explains have the
    /// values that they have in every lossless sample.
    /// </summary>
    public bool HasKnownCodecFields { get; }

    /// <summary>
    /// Gets the length that the box states for the headers at the start of <see cref="Data"/>. It is not checked.
    /// </summary>
    public long HeadersLength { get; }

    public Cr3RawKind Kind => this.WaveletLevels == 0 ? Cr3RawKind.Raw : Cr3RawKind.CRaw;

    /// <summary>
    /// Gets the coded image, which lies inside the file.
    /// </summary>
    public Cr3Range Data { get; }
}
