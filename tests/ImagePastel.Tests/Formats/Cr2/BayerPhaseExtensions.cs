// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

internal static class BayerPhaseExtensions
{
    private const RgbChannel R = RgbChannel.Red;
    private const RgbChannel G = RgbChannel.Green;
    private const RgbChannel B = RgbChannel.Blue;

    // Indexed by BayerPhase, then (row & 1) * 2 + (column & 1).
    private static readonly RgbChannel[][] Blocks =
    [
        [R, G, G, B],
        [B, G, G, R],
        [G, R, B, G],
        [G, B, R, G],
    ];

    public static RgbChannel ChannelAt(this BayerPhase phase, int row, int column)
        => Blocks[(int)phase][((row & 1) << 1) | (column & 1)];
}
