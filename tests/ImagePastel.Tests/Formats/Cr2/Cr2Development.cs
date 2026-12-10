// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>How Magick.NET develops a CR2. The names follow the <c>dng:</c> defines it reads.</summary>
internal sealed record Cr2Development(bool AutoBrighten, bool CameraWhiteBalance, int OutputColor)
{
    /// <summary>No auto-brightening, as-shot white balance, sRGB output.</summary>
    public static Cr2Development Pinned { get; } = new(AutoBrighten: false, CameraWhiteBalance: true, OutputColor: 1);
}
