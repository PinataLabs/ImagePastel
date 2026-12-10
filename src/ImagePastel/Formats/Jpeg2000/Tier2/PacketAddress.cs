// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;

/// <summary>Names one packet of a tile: one layer of one precinct.</summary>
internal readonly struct PacketAddress
{
    public PacketAddress(int component, int resolution, int precinct, int layer)
    {
        this.Component = component;
        this.Resolution = resolution;
        this.Precinct = precinct;
        this.Layer = layer;
    }

    public int Component { get; }

    public int Resolution { get; }

    public int Precinct { get; }

    public int Layer { get; }
}
