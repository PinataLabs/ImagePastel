// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// A tile and everything in it: tile-components, resolution levels, sub-bands, precincts and code-blocks
/// (T.800 Annex B), built from the coding parameters in force for the tile.
/// </summary>
internal sealed class Tile
{
    // Estimates of what the objects of one precinct and one code-block cost, tag tree nodes included.
    private const int PrecinctBytes = 320;
    private const int CodeBlockBytes = 160;
    private const int ResolutionBytes = 512;
    private const int MaxBitPlanes = 30;

    private Tile(GridRectangle bounds, TileCodingStyle style, TileComponent[] components, IReadOnlyList<ProgressionVolume> volumes, long structureBytes)
    {
        this.Bounds = bounds;
        this.Style = style;
        this.Components = components;
        this.Volumes = volumes;
        this.StructureBytes = structureBytes;
    }

    /// <summary>Gets the tile's area on the reference grid.</summary>
    public GridRectangle Bounds { get; }

    public TileCodingStyle Style { get; }

    public TileComponent[] Components { get; }

    /// <summary>Gets the progression volumes that order the tile's packets.</summary>
    public IReadOnlyList<ProgressionVolume> Volumes { get; }

    /// <summary>Gets the bytes that building the tile charged to the memory budget.</summary>
    public long StructureBytes { get; }

    public static Tile Build(CodestreamLayout layout, int tileIndex, int discardLevels, MemoryBudget budget)
    {
        ImageSize size = layout.Size;
        CodingParameters main = layout.Main;
        CodingParameters own = layout.Tiles[tileIndex].Parameters;
        GridRectangle bounds = size.TileBounds(tileIndex);
        TileCodingStyle style = own.Style ?? main.Style;

        long charged = (long)size.Components.Length * ResolutionBytes;
        budget.Charge(charged);
        TileComponent[] components = new TileComponent[size.Components.Length];
        int maxResolutions = 0;
        for (int c = 0; c < components.Length; c++)
        {
            TileComponentParameters parameters = TileComponentParameters.Resolve(main, own, c);
            components[c] = BuildComponent(size.Components[c], size.ComponentBounds(bounds, c, 0), bounds, parameters, discardLevels, budget, ref charged);
            maxResolutions = Math.Max(maxResolutions, components[c].Resolutions.Length);
        }

        IReadOnlyList<ProgressionVolume> volumes = own.ProgressionChanges ?? main.ProgressionChanges
            ?? [new ProgressionVolume(style.ProgressionOrder, style.Layers, 0, maxResolutions, 0, components.Length)];
        return new Tile(bounds, style, components, volumes, charged);
    }

    private static TileComponent BuildComponent(
        ComponentSize size,
        GridRectangle bounds,
        GridRectangle tileBounds,
        TileComponentParameters parameters,
        int discardLevels,
        MemoryBudget budget,
        ref long charged)
    {
        ComponentCodingStyle coding = parameters.Coding;
        int levels = coding.DecompositionLevels;
        if (discardLevels > levels)
        {
            throw new InvalidImageContentException($"Cannot discard {discardLevels} resolution levels. A JPEG 2000 tile-component has {levels} decomposition levels.");
        }

        long resolutionBytes = (long)(levels + 1) * ResolutionBytes;
        budget.Charge(resolutionBytes);
        charged += resolutionBytes;

        Resolution[] resolutions = new Resolution[levels + 1];
        for (int r = 0; r <= levels; r++)
        {
            GridRectangle resolutionBounds = Scale(bounds, levels - r, 0, 0);
            Subband[] bands = r == 0
                ? [BuildBand(SubbandOrientation.LL, resolutionBounds, r, size, parameters, 0, 0)]
                : BuildDetailBands(bounds, levels - r + 1, r, size, parameters, resolutions[r - 1].Bounds);
            Precinct[] precincts = BuildPrecincts(resolutionBounds, bands, r, size, coding, tileBounds, budget, ref charged);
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

    private static Precinct[] BuildPrecincts(
        GridRectangle resolutionBounds,
        Subband[] bands,
        int resolution,
        ComponentSize size,
        ComponentCodingStyle coding,
        GridRectangle tileBounds,
        MemoryBudget budget,
        ref long charged)
    {
        if (resolutionBounds.IsEmpty)
        {
            return [];
        }

        int widthExponent = coding.PrecinctWidthExponent(resolution);
        int heightExponent = coding.PrecinctHeightExponent(resolution);
        int firstColumn = resolutionBounds.X0 >> widthExponent;
        int firstRow = resolutionBounds.Y0 >> heightExponent;
        long precinctsWide = GridMath.CeilingShift(resolutionBounds.X1, widthExponent) - firstColumn;
        long precinctsHigh = GridMath.CeilingShift(resolutionBounds.Y1, heightExponent) - firstRow;

        // T.800 B.7: above resolution 0 a precinct covers half its size in each sub-band, and a code-block is no larger than that.
        int bandShift = resolution == 0 ? 0 : 1;
        int blockWidthExponent = Math.Min(coding.CodeBlockWidthExponent, widthExponent - bandShift);
        int blockHeightExponent = Math.Min(coding.CodeBlockHeightExponent, heightExponent - bandShift);

        long blocks = 0;
        foreach (Subband band in bands)
        {
            blocks += CountCells(band.Bounds, blockWidthExponent, blockHeightExponent);
        }

        long bytes = (precinctsWide * precinctsHigh * PrecinctBytes) + (blocks * CodeBlockBytes);
        budget.Charge(bytes);
        charged += bytes;
        if (precinctsWide * precinctsHigh > int.MaxValue / 2)
        {
            throw new InvalidMemoryOperationException("A JPEG 2000 resolution level declares more precincts than can be held.");
        }

        // T.800 B.12.1.3: a precinct column starts where the reference grid column is a multiple of this step.
        int levelsBelowFull = coding.DecompositionLevels - resolution;
        long stepX = ((long)size.HorizontalSeparation << widthExponent) << levelsBelowFull;
        long stepY = ((long)size.VerticalSeparation << heightExponent) << levelsBelowFull;

        Precinct[] precincts = new Precinct[precinctsWide * precinctsHigh];
        for (int row = 0; row < precinctsHigh; row++)
        {
            for (int column = 0; column < precinctsWide; column++)
            {
                PrecinctBand[] precinctBands = new PrecinctBand[bands.Length];
                for (int b = 0; b < bands.Length; b++)
                {
                    GridRectangle cell = Cell(firstColumn + column, firstRow + row, widthExponent - bandShift, heightExponent - bandShift);
                    precinctBands[b] = BuildPrecinctBand(bands[b], Intersect(cell, bands[b].Bounds), blockWidthExponent, blockHeightExponent);
                }

                precincts[(row * precinctsWide) + column] = new Precinct(
                    precinctBands,
                    Math.Max(tileBounds.X0, (firstColumn + column) * stepX),
                    Math.Max(tileBounds.Y0, (firstRow + row) * stepY));
            }
        }

        return precincts;
    }

    private static PrecinctBand BuildPrecinctBand(Subband band, GridRectangle area, int blockWidthExponent, int blockHeightExponent)
    {
        if (area.IsEmpty)
        {
            return new PrecinctBand(band, [], 0);
        }

        int firstColumn = area.X0 >> blockWidthExponent;
        int firstRow = area.Y0 >> blockHeightExponent;
        int blocksWide = (int)GridMath.CeilingShift(area.X1, blockWidthExponent) - firstColumn;
        int blocksHigh = (int)GridMath.CeilingShift(area.Y1, blockHeightExponent) - firstRow;
        CodeBlock[] blocks = new CodeBlock[blocksWide * blocksHigh];
        for (int row = 0; row < blocksHigh; row++)
        {
            for (int column = 0; column < blocksWide; column++)
            {
                GridRectangle cell = Cell(firstColumn + column, firstRow + row, blockWidthExponent, blockHeightExponent);
                blocks[(row * blocksWide) + column] = new CodeBlock(Intersect(cell, area));
            }
        }

        return new PrecinctBand(band, blocks, blocksWide);
    }

    private static long CountCells(GridRectangle area, int widthExponent, int heightExponent)
        => area.IsEmpty
            ? 0
            : (GridMath.CeilingShift(area.X1, widthExponent) - (area.X0 >> widthExponent))
                * (GridMath.CeilingShift(area.Y1, heightExponent) - (area.Y0 >> heightExponent));

    /// <summary>Gets one cell of a partition whose cells are 2^<paramref name="widthExponent"/> by 2^<paramref name="heightExponent"/> and anchored at 0.</summary>
    private static GridRectangle Cell(int column, int row, int widthExponent, int heightExponent)
        => new(
            column << widthExponent,
            row << heightExponent,
            (int)Math.Min(int.MaxValue, ((long)column + 1) << widthExponent),
            (int)Math.Min(int.MaxValue, ((long)row + 1) << heightExponent));

    private static GridRectangle Intersect(GridRectangle a, GridRectangle b)
        => new(Math.Max(a.X0, b.X0), Math.Max(a.Y0, b.Y0), Math.Min(a.X1, b.X1), Math.Min(a.Y1, b.Y1));
}
