// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

internal sealed record Cr2Development(bool AutoBrighten, bool CameraWhiteBalance, LibRawOutputColor OutputColor)
{
    public static Cr2Development Pinned { get; } = new(AutoBrighten: false, CameraWhiteBalance: true, OutputColor: LibRawOutputColor.Srgb);
}
