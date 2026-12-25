// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// A tile and everything in it: tile-components, resolution levels, sub-bands, precincts and code-blocks
/// (T.800 Annex B), built from the coding parameters in force for the tile.
/// </summary>
internal sealed class Tile
{
    private const int PrecinctBytes = 320;
    private const int CodeBlockBytes = 160;
    private const int ResolutionBytes = 512;
    private const int MaxBitPlanes = 30;

    private Tile(GridRectangle bounds, TileCodingStyle style, TileComponent[] components, IReadOnlyList<ProgressionVolume> volumes)
    {
        this.Bounds = bounds;
        this.Style = style;
        this.Components = components;
        this.Volumes = volumes;
    }

    /// <summary>Gets the tile's area on the reference grid.</summary>
    public GridRectangle Bounds { get; }

    public TileCodingStyle Style { get; }

    public TileComponent[] Components { get; }

    /// <summary>Gets the progression volumes that order the tile's packets.</summary>
    public IReadOnlyList<ProgressionVolume> Volumes { get; }

    /// <summary>Builds a tile.</summary>
    /// <remarks>
    /// The structure is charged to the budget and the charge is never released, tile after tile. A hostile
    /// codestream can declare thousands of tiles and of components in a few kilobytes, and building each tile's
    /// structure costs time in proportion to what it charges. The budget therefore bounds that time too.
    /// </remarks>
    public static Tile Build(CodestreamLayout layout, int tileIndex, int discardLevels, MemoryBudget budget)
    {
        ImageSize size = layout.Size;
        CodingParameters main = layout.Main;
        CodingParameters own = layout.Tiles[tileIndex].Parameters;
        GridRectangle bounds = size.TileBounds(tileIndex);
        TileCodingStyle style = own.Style ?? main.Style;

        budget.Charge((long)size.Components.Length * ResolutionBytes);
        TileComponent[] components = new TileComponent[size.Components.Length];
        int maxResolutions = 0;
        for (int c = 0; c < components.Length; c++)
        {
            TileComponentParameters parameters = TileComponentParameters.Resolve(main, own, c);
            components[c] = BuildComponent(size.Components[c], size.ComponentBounds(bounds, c, 0), bounds, parameters, discardLevels, budget);
            maxResolutions = Math.Max(maxResolutions, components[c].Resolutions.Length);
        }

        IReadOnlyList<ProgressionVolume> volumes = own.ProgressionChanges ?? main.ProgressionChanges
            ?? [new ProgressionVolume(style.ProgressionOrder, style.Layers, 0, maxResolutions, 0, components.Length)];
        return new Tile(bounds, style, components, volumes);
    }

    private static TileComponent BuildComponent(
        ComponentSize size,
        GridRectangle bounds,
        GridRectangle tileBounds,
        TileComponentParameters parameters,
        int discardLevels,
        MemoryBudget budget)
    {
        ComponentCodingStyle coding = parameters.Coding;
        int levels = coding.DecompositionLevels;
        if (discardLevels > levels)
        {
            throw new InvalidImageContentException($"Cannot discard {discardLevels} resolution levels. A JPEG 2000 tile-component has {levels} decomposition levels.");
        }

        budget.Charge((long)(levels + 1) * ResolutionBytes);

        Resolution[] resolutions = new Resolution[levels + 1];
        for (int r = 0; r <= levels; r++)
        {
            GridRectangle resolutionBounds = Scale(bounds, levels - r, 0, 0);
            Subband[] bands = r == 0
                ? [BuildBand(SubbandOrientation.LL, resolutionBounds, r, size, parameters, 0, 0)]
                : BuildDetailBands(bounds, levels - r + 1, r, size, parameters, resolutions[r - 1].Bounds);
            PrecinctPartition precincts = BuildPrecincts(resolutionBounds, bands, r, size, coding, tileBounds, budget);
            resolutions[r] = new Resolution(resolutionBounds, bands, precincts);
        }

        return new TileComponent(size, coding, parameters.RegionOfInterestShift, resolutions, levels + 1 - discardLevels);
    }

    /// <summary>
    /// Maps a tile-component's area to a resolution level or a sub-band, <paramref name="level"/> decompositions
    /// down (T.800 equations B-14 and B-15). A high-pass sub-band takes the odd samples, so its origin is offset.
    /// </summary>
    private static GridRectangle Scale(GridRectangle bounds, int level, int highPassX, int highPassY)
    {
        long offsetX = level == 0 ? 0 : (long)highPassX << (level - 1);
        long offsetY = level == 0 ? 0 : (long)highPassY << (level - 1);
        return new GridRectangle(
            (int)GridMath.CeilingShift(bounds.X0 - offsetX, level),
            (int)GridMath.CeilingShift(bounds.Y0 - offsetY, level),
            (int)GridMath.CeilingShift(bounds.X1 - offsetX, level),
            (int)GridMath.CeilingShift(bounds.Y1 - offsetY, level));
    }

    private static Subband[] BuildDetailBands(GridRectangle bounds, int level, int resolution, ComponentSize size, TileComponentParameters parameters, GridRectangle lower)
        =>
        [
            BuildBand(SubbandOrientation.HL, Scale(bounds, level, 1, 0), resolution, size, parameters, lower.Width, 0),
            BuildBand(SubbandOrientation.LH, Scale(bounds, level, 0, 1), resolution, size, parameters, 0, lower.Height),
            BuildBand(SubbandOrientation.HH, Scale(bounds, level, 1, 1), resolution, size, parameters, lower.Width, lower.Height),
        ];

    private static Subband BuildBand(SubbandOrientation orientation, GridRectangle bounds, int resolution, ComponentSize size, TileComponentParameters parameters, int bufferX, int bufferY)
    {
        (int exponent, int mantissa) = parameters.Quantization.StepSize(resolution, orientation);

        // T.800 equation E-2, and H.1 for the region of interest: the Maxshift value adds that many bit-planes.
        int bitPlanes = Math.Max(0, parameters.Quantization.GuardBits + exponent - 1) + parameters.RegionOfInterestShift;
        if (bitPlanes > MaxBitPlanes)
        {
            throw new InvalidImageContentException($"A JPEG 2000 sub-band declares {bitPlanes} magnitude bit-planes. At most {MaxBitPlanes} are supported.");
        }

        float stepSize = 1;
        if (parameters.Coding.Wavelet == WaveletFilter.Irreversible97)
        {
            // T.800 equation E-3. The dynamic range is the component's depth plus the sub-band's gain (Table E.1).
            int gain = orientation switch
            {
                SubbandOrientation.LL => 0,
                SubbandOrientation.HH => 2,
                _ => 1,
            };
            stepSize = (float)((1 + (mantissa / 2048.0)) * Math.Pow(2, size.BitDepth + gain - exponent));
        }

        return new Subband(orientation, bounds, bitPlanes, stepSize, bufferX, bufferY);
    }

    private static PrecinctPartition BuildPrecincts(
        GridRectangle resolutionBounds,
        Subband[] bands,
        int resolution,
        ComponentSize size,
        ComponentCodingStyle coding,
        GridRectangle tileBounds,
        MemoryBudget budget)
    {
        if (resolutionBounds.IsEmpty)
        {
            return PrecinctPartition.Empty;
        }

        PrecinctPartition precincts = new(resolutionBounds, bands, resolution, size, coding, tileBounds);
        budget.ChargeArray(precincts.LongCount, PrecinctBytes);
        budget.Charge(precincts.CountBlocks() * CodeBlockBytes);
        precincts.Allocate();
        return precincts;
    }
}
