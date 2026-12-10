// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// The coding marker segments of one scope: the main header, or the tile-part headers of one tile. A value the
/// scope did not set is <see langword="null"/>, and <see cref="TileComponentParameters"/> then falls back.
/// </summary>
internal sealed class CodingParameters
{
    // Each progression order change costs a pass over the tile's resolution levels, so a codestream may not
    // declare them without bound. OpenJPEG has the same limit.
    private const int MaxProgressionChanges = 32;

    private Dictionary<int, ComponentCodingStyle> componentCoding;
    private Dictionary<int, QuantizationStyle> componentQuantization;
    private Dictionary<int, int> regionOfInterestShifts;

    /// <summary>Gets the tile-wide part of COD.</summary>
    public TileCodingStyle Style { get; private set; }

    /// <summary>Gets COD's parameters for the components that have no COC.</summary>
    public ComponentCodingStyle DefaultCoding { get; private set; }

    /// <summary>Gets QCD.</summary>
    public QuantizationStyle DefaultQuantization { get; private set; }

    /// <summary>Gets the POC entries in codestream order, or <see langword="null"/>.</summary>
    public List<ProgressionVolume> ProgressionChanges { get; private set; }

    public ComponentCodingStyle ComponentCoding(int component)
        => this.componentCoding is not null && this.componentCoding.TryGetValue(component, out ComponentCodingStyle coding) ? coding : null;

    public QuantizationStyle ComponentQuantization(int component)
        => this.componentQuantization is not null && this.componentQuantization.TryGetValue(component, out QuantizationStyle quantization) ? quantization : null;

    public int? RegionOfInterestShift(int component)
        => this.regionOfInterestShifts is not null && this.regionOfInterestShifts.TryGetValue(component, out int shift) ? shift : null;

    /// <summary>Reads a COD, COC, QCD, QCC, RGN or POC segment into this scope.</summary>
    /// <returns><see langword="false"/> if <paramref name="marker"/> is none of those.</returns>
    public bool TryRead(int marker, ReadOnlySpan<byte> segment, int componentCount)
    {
        BigEndianReader reader = new(segment);
        switch (marker)
        {
            case Markers.Cod:
                this.ReadCodingStyleDefault(ref reader);
                return true;
            case Markers.Coc:
            {
                int component = ReadComponentIndex(ref reader, componentCount);
                bool definesPrecincts = (reader.ReadByte() & 1) != 0;
                (this.componentCoding ??= [])[component] = ComponentCodingStyle.Read(ref reader, definesPrecincts);
                return true;
            }

            case Markers.Qcd:
                this.DefaultQuantization = QuantizationStyle.Read(ref reader);
                return true;
            case Markers.Qcc:
            {
                int component = ReadComponentIndex(ref reader, componentCount);
                (this.componentQuantization ??= [])[component] = QuantizationStyle.Read(ref reader);
                return true;
            }

            case Markers.Rgn:
            {
                int component = ReadComponentIndex(ref reader, componentCount);
                if (reader.ReadByte() != 0)
                {
                    throw new NotSupportedException("JPEG 2000 Part 2 region of interest styles are not supported.");
                }

                (this.regionOfInterestShifts ??= [])[component] = reader.ReadByte();
                return true;
            }

            case Markers.Poc:
                this.ReadProgressionChanges(ref reader, componentCount);
                return true;
            default:
                return false;
        }
    }

    private static int ReadComponentIndex(ref BigEndianReader reader, int componentCount)
    {
        int component = componentCount < 257 ? reader.ReadByte() : reader.ReadUInt16();
        if (component >= componentCount)
        {
            throw new InvalidImageContentException("A JPEG 2000 marker segment names a component that SIZ does not declare.");
        }

        return component;
    }

    private void ReadCodingStyleDefault(ref BigEndianReader reader)
    {
        int flags = reader.ReadByte();
        int progressionOrder = reader.ReadByte();
        int layers = reader.ReadUInt16();
        int componentTransform = reader.ReadByte();
        if (progressionOrder > (int)ProgressionOrder.ComponentPositionResolutionLayer || layers == 0 || componentTransform > 1)
        {
            throw new InvalidImageContentException("The JPEG 2000 COD marker segment declares an invalid progression order, layer count or component transform.");
        }

        this.Style = new TileCodingStyle((ProgressionOrder)progressionOrder, layers, componentTransform == 1, (flags & 2) != 0, (flags & 4) != 0);
        this.DefaultCoding = ComponentCodingStyle.Read(ref reader, (flags & 1) != 0);
    }

    private void ReadProgressionChanges(ref BigEndianReader reader, int componentCount)
    {
        bool wideComponents = componentCount >= 257;
        int entryLength = wideComponents ? 9 : 7;
        this.ProgressionChanges ??= [];
        while (reader.Remaining >= entryLength)
        {
            int resolutionStart = reader.ReadByte();
            int componentStart = wideComponents ? reader.ReadUInt16() : reader.ReadByte();
            int layerEnd = reader.ReadUInt16();
            int resolutionEnd = reader.ReadByte();
            int componentEnd = wideComponents ? reader.ReadUInt16() : reader.ReadByte();
            int order = reader.ReadByte();
            if (order > (int)ProgressionOrder.ComponentPositionResolutionLayer)
            {
                throw new InvalidImageContentException("The JPEG 2000 POC marker segment declares an invalid progression order.");
            }

            // T.800 Table A.32: in the one-byte form, 0 stands for 256.
            if (componentEnd == 0 && !wideComponents)
            {
                componentEnd = 256;
            }

            if (this.ProgressionChanges.Count == MaxProgressionChanges)
            {
                throw new InvalidImageContentException($"The JPEG 2000 codestream declares more than {MaxProgressionChanges} progression order changes for one tile.");
            }

            this.ProgressionChanges.Add(new ProgressionVolume((ProgressionOrder)order, layerEnd, resolutionStart, resolutionEnd, componentStart, componentEnd));
        }
    }
}
