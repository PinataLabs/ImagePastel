// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// The precincts of a resolution level (T.800 B.6), in raster order. A header of a few bytes can declare one precinct
/// for each sample, so a precinct is built only when its first packet is read.
/// </summary>
internal sealed class PrecinctPartition
{
    private readonly Subband[] bands;
    private readonly int widthExponent;
    private readonly int heightExponent;
    private readonly int firstColumn;
    private readonly int firstRow;
    private readonly long precinctsWide;
    private readonly int bandShift;
    private readonly int blockWidthExponent;
    private readonly int blockHeightExponent;
    private readonly long stepX;
    private readonly long stepY;
    private readonly GridRectangle tileBounds;
    private Precinct[] precincts = [];

    public PrecinctPartition(GridRectangle resolutionBounds, Subband[] bands, int resolution, ComponentSize size, ComponentCodingStyle coding, GridRectangle tileBounds)
    {
        this.bands = bands;
        this.tileBounds = tileBounds;
        this.widthExponent = coding.PrecinctWidthExponent(resolution);
        this.heightExponent = coding.PrecinctHeightExponent(resolution);
        this.firstColumn = resolutionBounds.X0 >> this.widthExponent;
        this.firstRow = resolutionBounds.Y0 >> this.heightExponent;
        this.precinctsWide = GridMath.CeilingShift(resolutionBounds.X1, this.widthExponent) - this.firstColumn;
        long precinctsHigh = GridMath.CeilingShift(resolutionBounds.Y1, this.heightExponent) - this.firstRow;
        this.LongCount = this.precinctsWide * precinctsHigh;

        // T.800 B.7: above resolution 0 a precinct covers half its size in each sub-band, and a code-block is no larger than that.
        this.bandShift = resolution == 0 ? 0 : 1;
        this.blockWidthExponent = Math.Min(coding.CodeBlockWidthExponent, this.widthExponent - this.bandShift);
        this.blockHeightExponent = Math.Min(coding.CodeBlockHeightExponent, this.heightExponent - this.bandShift);

        // T.800 B.12.1.3: a precinct column starts where the reference grid column is a multiple of this step.
        int levelsBelowFull = coding.DecompositionLevels - resolution;
        this.stepX = ((long)size.HorizontalSeparation << this.widthExponent) << levelsBelowFull;
        this.stepY = ((long)size.VerticalSeparation << this.heightExponent) << levelsBelowFull;
    }

    private PrecinctPartition() => this.bands = [];

    /// <summary>Gets the partition of a resolution level with no samples, which has no precincts.</summary>
    public static PrecinctPartition Empty { get; } = new();

    /// <summary>Gets the number of precincts, which may be more than an array holds until the budget has checked it.</summary>
    public long LongCount { get; }

    /// <summary>Gets the number of precincts, after <see cref="Allocate"/>.</summary>
    public int Count => this.precincts.Length;

    /// <summary>Gets a precinct for a packet, and builds it if this packet is its first.</summary>
    /// <param name="index">The raster index of the precinct.</param>
    public Precinct this[int index] => this.precincts[index] ??= this.Build(index);

    /// <summary>Makes room for the precincts, once the budget has been charged for them.</summary>
    public void Allocate() => this.precincts = new Precinct[this.LongCount];

    /// <summary>Lists the precincts that a packet has reached, in raster order.</summary>
    /// <returns>The precincts.</returns>
    public IEnumerable<Precinct> Reached()
    {
        foreach (Precinct precinct in this.precincts)
        {
            if (precinct is not null)
            {
                yield return precinct;
            }
        }
    }

    /// <summary>Counts the code-blocks of all the precincts.</summary>
    /// <returns>The count.</returns>
    public long CountBlocks()
    {
        long blocks = 0;
        foreach (Subband band in this.bands)
        {
            blocks += CountCells(band.Bounds, this.blockWidthExponent, this.blockHeightExponent);
        }

        return blocks;
    }

    /// <summary>Gets the reference grid column at which the position-based progression orders reach a precinct.</summary>
    /// <param name="index">The raster index of the precinct.</param>
    /// <returns>The column. It rises along a row of precincts.</returns>
    public long ReferenceX(int index) => Math.Max(this.tileBounds.X0, (this.firstColumn + (index % this.precinctsWide)) * this.stepX);

    /// <summary>Gets the reference grid row at which the position-based progression orders reach a precinct.</summary>
    /// <param name="index">The raster index of the precinct.</param>
    /// <returns>The row. It rises from each row of precincts to the next.</returns>
    public long ReferenceY(int index) => Math.Max(this.tileBounds.Y0, (this.firstRow + (index / this.precinctsWide)) * this.stepY);

    private Precinct Build(int index)
    {
        int column = this.firstColumn + (int)(index % this.precinctsWide);
        int row = this.firstRow + (int)(index / this.precinctsWide);
        GridRectangle cell = Cell(column, row, this.widthExponent - this.bandShift, this.heightExponent - this.bandShift);
        PrecinctBand[] precinctBands = new PrecinctBand[this.bands.Length];
        for (int b = 0; b < precinctBands.Length; b++)
        {
            precinctBands[b] = BuildBand(this.bands[b], Intersect(cell, this.bands[b].Bounds), this.blockWidthExponent, this.blockHeightExponent);
        }

        return new Precinct(precinctBands);
    }

    private static PrecinctBand BuildBand(Subband band, GridRectangle area, int blockWidthExponent, int blockHeightExponent)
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
