// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>The SIZ marker segment (T.800 A.5.1): the image area, the tile grid and the components.</summary>
internal sealed class ImageSize
{
    private const int MaxComponents = 16384;
    private const int MaxTiles = 65535;
    private const int MaxBitDepth = 16;

    private readonly long tileWidth;
    private readonly long tileHeight;
    private readonly long tileGridX0;
    private readonly long tileGridY0;

    private ImageSize(GridRectangle area, long tileGridX0, long tileGridY0, long tileWidth, long tileHeight, ComponentSize[] components)
    {
        this.Area = area;
        this.tileGridX0 = tileGridX0;
        this.tileGridY0 = tileGridY0;
        this.tileWidth = tileWidth;
        this.tileHeight = tileHeight;
        this.Components = components;

        long tilesWide = GridMath.CeilingDivide(area.X1 - tileGridX0, tileWidth);
        long tilesHigh = GridMath.CeilingDivide(area.Y1 - tileGridY0, tileHeight);
        if (tilesWide * tilesHigh > MaxTiles)
        {
            throw new InvalidImageContentException($"The JPEG 2000 codestream declares {tilesWide}x{tilesHigh} tiles. At most {MaxTiles} are allowed.");
        }

        this.TilesWide = (int)tilesWide;
        this.TileCount = (int)(tilesWide * tilesHigh);
    }

    /// <summary>Gets the image area on the reference grid: <c>[XOsiz, Xsiz) x [YOsiz, Ysiz)</c>.</summary>
    public GridRectangle Area { get; }

    public ComponentSize[] Components { get; }

    public int TilesWide { get; }

    public int TileCount { get; }

    /// <summary>Reads the segment. The reader is just past the SIZ marker code.</summary>
    public static ImageSize Read(ref BigEndianReader reader)
    {
        int length = reader.ReadUInt16();
        int capabilities = reader.ReadUInt16();
        if ((capabilities & 0x8000) != 0)
        {
            throw new NotSupportedException("JPEG 2000 Part 2 extensions (ITU-T T.801) are not supported.");
        }

        if ((capabilities & 0x4000) != 0)
        {
            throw new NotSupportedException("High-Throughput JPEG 2000 (ITU-T T.814) is not supported.");
        }

        uint x1 = reader.ReadUInt32();
        uint y1 = reader.ReadUInt32();
        uint x0 = reader.ReadUInt32();
        uint y0 = reader.ReadUInt32();
        uint tileWidth = reader.ReadUInt32();
        uint tileHeight = reader.ReadUInt32();
        uint tileGridX0 = reader.ReadUInt32();
        uint tileGridY0 = reader.ReadUInt32();
        int componentCount = reader.ReadUInt16();

        if (componentCount is < 1 or > MaxComponents || length != 38 + (3 * componentCount))
        {
            throw new InvalidImageContentException("The JPEG 2000 SIZ marker segment has an invalid component count or length.");
        }

        if (x1 > int.MaxValue || y1 > int.MaxValue)
        {
            throw new NotSupportedException("JPEG 2000 reference grids larger than 2^31 - 1 are not supported.");
        }

        // T.800 B.3: the first tile must hold the image area's top-left sample.
        if (x0 >= x1 || y0 >= y1 || tileWidth == 0 || tileHeight == 0
            || tileGridX0 > x0 || tileGridY0 > y0
            || (long)tileGridX0 + tileWidth <= x0 || (long)tileGridY0 + tileHeight <= y0)
        {
            throw new InvalidImageContentException("The JPEG 2000 SIZ marker segment declares an invalid image area or tile grid.");
        }

        ComponentSize[] components = new ComponentSize[componentCount];
        for (int i = 0; i < components.Length; i++)
        {
            int format = reader.ReadByte();
            int horizontalSeparation = reader.ReadByte();
            int verticalSeparation = reader.ReadByte();
            int bitDepth = (format & 0x7F) + 1;
            if (horizontalSeparation == 0 || verticalSeparation == 0 || bitDepth > 38)
            {
                throw new InvalidImageContentException("The JPEG 2000 SIZ marker segment declares an invalid component.");
            }

            if (bitDepth > MaxBitDepth)
            {
                throw new NotSupportedException($"JPEG 2000 components deeper than {MaxBitDepth} bits are not supported.");
            }

            components[i] = new ComponentSize(bitDepth, (format & 0x80) != 0, horizontalSeparation, verticalSeparation);
        }

        return new ImageSize(new GridRectangle((int)x0, (int)y0, (int)x1, (int)y1), tileGridX0, tileGridY0, tileWidth, tileHeight, components);
    }

    /// <summary>Gets a tile's area on the reference grid (T.800 B.3).</summary>
    public GridRectangle TileBounds(int tileIndex)
    {
        int column = tileIndex % this.TilesWide;
        int row = tileIndex / this.TilesWide;
        long x0 = Math.Max(this.tileGridX0 + (column * this.tileWidth), this.Area.X0);
        long y0 = Math.Max(this.tileGridY0 + (row * this.tileHeight), this.Area.Y0);
        long x1 = Math.Min(this.tileGridX0 + ((column + 1) * this.tileWidth), this.Area.X1);
        long y1 = Math.Min(this.tileGridY0 + ((row + 1) * this.tileHeight), this.Area.Y1);
        return new GridRectangle((int)x0, (int)y0, (int)x1, (int)y1);
    }

    /// <summary>Maps an area of the reference grid to a component's samples, after discarding resolution levels.</summary>
    public GridRectangle ComponentBounds(GridRectangle area, int component, int discardLevels)
    {
        ComponentSize size = this.Components[component];
        return new GridRectangle(
            Reduce(area.X0, size.HorizontalSeparation, discardLevels),
            Reduce(area.Y0, size.VerticalSeparation, discardLevels),
            Reduce(area.X1, size.HorizontalSeparation, discardLevels),
            Reduce(area.Y1, size.VerticalSeparation, discardLevels));
    }

    /// <summary>Gets the image area's size on the reference grid, after discarding resolution levels.</summary>
    public GridRectangle ReducedArea(int discardLevels)
        => new(Reduce(this.Area.X0, 1, discardLevels), Reduce(this.Area.Y0, 1, discardLevels), Reduce(this.Area.X1, 1, discardLevels), Reduce(this.Area.Y1, 1, discardLevels));

    /// <summary>Counts the samples of all components, after discarding resolution levels.</summary>
    public long CountSamples(int discardLevels)
    {
        long samples = 0;
        for (int i = 0; i < this.Components.Length; i++)
        {
            samples += this.ComponentBounds(this.Area, i, discardLevels).Area;
        }

        return samples;
    }

    private static int Reduce(int coordinate, int separation, int discardLevels)
        => (int)GridMath.CeilingShift(GridMath.CeilingDivide(coordinate, separation), discardLevels);
}
