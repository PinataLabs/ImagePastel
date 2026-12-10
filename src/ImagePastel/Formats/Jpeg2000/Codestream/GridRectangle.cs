// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>A half-open rectangle on one of the codestream's grids: <c>[X0, X1) x [Y0, Y1)</c>.</summary>
internal readonly struct GridRectangle
{
    public GridRectangle(int x0, int y0, int x1, int y1)
    {
        this.X0 = x0;
        this.Y0 = y0;
        this.X1 = x1;
        this.Y1 = y1;
    }

    public int X0 { get; }

    public int Y0 { get; }

    public int X1 { get; }

    public int Y1 { get; }

    public int Width => this.X1 - this.X0;

    public int Height => this.Y1 - this.Y0;

    public bool IsEmpty => this.X1 <= this.X0 || this.Y1 <= this.Y0;

    public long Area => this.IsEmpty ? 0 : (long)this.Width * this.Height;
}
