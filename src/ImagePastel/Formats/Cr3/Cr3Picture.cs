// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// The full-size picture the camera made, as the sample entry of its track describes it.
/// </summary>
internal sealed class Cr3Picture
{
    public Cr3Picture(Cr3PictureCodec codec, Size size, Cr3Range data)
    {
        this.Codec = codec;
        this.Size = size;
        this.Data = data;
    }

    public Cr3PictureCodec Codec { get; }

    /// <summary>
    /// Gets the size the sample entry states. The coded picture is not read to check it.
    /// </summary>
    public Size Size { get; }

    /// <summary>
    /// Gets the coded picture, which lies inside the file.
    /// </summary>
    public Cr3Range Data { get; }
}
