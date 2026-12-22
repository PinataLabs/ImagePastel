// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// Image decoder for generating an image out of a jpg stream.
/// </summary>
internal interface IJpegDecoderOptions : IColorProfileDecoderOptions
{
    /// <summary>
    /// Gets a value indicating whether a component stored at half resolution is interpolated, not repeated.
    /// </summary>
    bool SmoothUpsampling { get; }
}
