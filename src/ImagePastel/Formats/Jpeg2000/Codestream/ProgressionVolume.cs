// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// One run of packets in a single progression order (T.800 B.12.2): the packets of the layers below
/// <see cref="LayerEnd"/>, the resolutions in <c>[ResolutionStart, ResolutionEnd)</c> and the components in
/// <c>[ComponentStart, ComponentEnd)</c> that no earlier volume of the tile held. A tile without POC has one
/// volume that covers everything.
/// </summary>
internal readonly struct ProgressionVolume
{
    public ProgressionVolume(ProgressionOrder order, int layerEnd, int resolutionStart, int resolutionEnd, int componentStart, int componentEnd)
    {
        this.Order = order;
        this.LayerEnd = layerEnd;
        this.ResolutionStart = resolutionStart;
        this.ResolutionEnd = resolutionEnd;
        this.ComponentStart = componentStart;
        this.ComponentEnd = componentEnd;
    }

    public ProgressionOrder Order { get; }

    public int LayerEnd { get; }

    public int ResolutionStart { get; }

    public int ResolutionEnd { get; }

    public int ComponentStart { get; }

    public int ComponentEnd { get; }
}
