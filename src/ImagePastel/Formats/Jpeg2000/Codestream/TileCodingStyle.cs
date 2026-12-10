// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>The part of COD that applies to the whole tile: <c>Scod</c>'s marker flags and <c>SGcod</c>.</summary>
internal sealed class TileCodingStyle
{
    public TileCodingStyle(ProgressionOrder progressionOrder, int layers, bool usesComponentTransform, bool usesSopMarkers, bool usesEphMarkers)
    {
        this.ProgressionOrder = progressionOrder;
        this.Layers = layers;
        this.UsesComponentTransform = usesComponentTransform;
        this.UsesSopMarkers = usesSopMarkers;
        this.UsesEphMarkers = usesEphMarkers;
    }

    public ProgressionOrder ProgressionOrder { get; }

    public int Layers { get; }

    public bool UsesComponentTransform { get; }

    public bool UsesSopMarkers { get; }

    public bool UsesEphMarkers { get; }
}
