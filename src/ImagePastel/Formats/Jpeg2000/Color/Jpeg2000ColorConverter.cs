// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Numerics;
using PinataLabs.ImagePastel.ColorManagement;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Color;

/// <summary>
/// Turns the components of a <see cref="Jpeg2000RawImage"/> into grey, RGB, grey-alpha or RGBA rows of 8 or 16
/// bit samples (ITU-T T.800 Annex I and its colour specification and channel definition boxes). It reads
/// nothing but the image, so it needs neither the codestream decoder nor a <see cref="Configuration"/>.
/// </summary>
/// <remarks>It keeps a buffer per channel, so one instance converts one row at a time.</remarks>
internal sealed class Jpeg2000ColorConverter
{
    private const int MaxDirectDepth = 16;

    private readonly Jpeg2000ColorLayout layout;
    private readonly IccColorTransform cmykTransform;
    private readonly Channel[] channels;
    private readonly int max;
    private readonly ushort[][] planes;
    private Vector4[] cmykRow;

    /// <summary>Initializes a new instance of the <see cref="Jpeg2000ColorConverter"/> class.</summary>
    /// <param name="image">The decoded components and the colour boxes.</param>
    /// <param name="layout">The layout of <paramref name="image"/>, from <see cref="Jpeg2000ColorLayout.Create"/>.</param>
    /// <param name="cmykTransform">The transform from the CMYK profile to RGB, or <see langword="null"/> for the CMYK-to-RGB formula.</param>
    public Jpeg2000ColorConverter(Jpeg2000RawImage image, Jpeg2000ColorLayout layout, IccColorTransform cmykTransform)
    {
        this.layout = layout;
        this.cmykTransform = layout.Kind == Jpeg2000ColorKind.Cmyk ? cmykTransform : null;
        this.Width = image.Width;
        this.Height = image.Height;

        int used = layout.UsedChannelCount;
        int[] order = new int[used];
        layout.ColorChannels.CopyTo(order, 0);
        if (layout.HasAlpha)
        {
            order[used - 1] = layout.OpacityChannel;
        }

        int deepest = 1;
        this.channels = new Channel[used];
        for (int i = 0; i < used; i++)
        {
            this.channels[i] = Channel.Create(image, layout.Channels[order[i]]);
            deepest = Math.Max(deepest, this.channels[i].Depth);
        }

        this.Bits = deepest <= 8 ? 8 : 16;
        this.max = (1 << this.Bits) - 1;
        this.planes = new ushort[used][];
        for (int i = 0; i < used; i++)
        {
            this.channels[i].Prepare(this.Bits);
            this.planes[i] = new ushort[this.Width];
        }
    }

    /// <summary>Gets the width of the output image.</summary>
    public int Width { get; }

    /// <summary>Gets the height of the output image.</summary>
    public int Height { get; }

    /// <summary>Gets the bits of each output sample: 8 when every channel the image uses is 8 bits or less, 16 otherwise.</summary>
    public int Bits { get; }

    /// <summary>Gets a value indicating whether the output is grey.</summary>
    public bool IsGray => this.layout.IsGray;

    /// <summary>Gets a value indicating whether the output has an alpha channel.</summary>
    public bool HasAlpha => this.layout.HasAlpha;

    /// <summary>Gets the number of samples in an output pixel: 1 to 4.</summary>
    public int ChannelCount => (this.layout.IsGray ? 1 : 3) + (this.layout.HasAlpha ? 1 : 0);

    /// <summary>Converts one row.</summary>
    /// <param name="y">The row, from 0.</param>
    /// <param name="destination">
    /// The interleaved samples: <see cref="ChannelCount"/> per pixel, in the order grey or red, green, blue, then alpha.
    /// </param>
    public void ConvertRow(int y, Span<ushort> destination)
    {
        int colorCount = this.layout.ColorChannels.Length;
        for (int i = 0; i < this.channels.Length; i++)
        {
            this.channels[i].ReadRow(y, this.planes[i]);
        }

        ushort[] alpha = this.layout.HasAlpha ? this.planes[colorCount] : null;
        if (this.layout.IsPremultiplied)
        {
            this.Unpremultiply(alpha);
        }

        int stride = this.ChannelCount;
        int width = this.Width;
        switch (this.layout.Kind)
        {
            case Jpeg2000ColorKind.Gray:
                for (int x = 0; x < width; x++)
                {
                    destination[x * stride] = this.planes[0][x];
                }

                break;
            case Jpeg2000ColorKind.Rgb:
                for (int x = 0; x < width; x++)
                {
                    int o = x * stride;
                    destination[o] = this.planes[0][x];
                    destination[o + 1] = this.planes[1][x];
                    destination[o + 2] = this.planes[2][x];
                }

                break;
            case Jpeg2000ColorKind.Ycc:
                this.WriteYcc(destination, stride);
                break;
            default:
                this.WriteCmyk(destination, stride);
                break;
        }

        if (alpha is not null)
        {
            for (int x = 0; x < width; x++)
            {
                destination[(x * stride) + stride - 1] = alpha[x];
            }
        }
    }

    private void Unpremultiply(ushort[] alpha)
    {
        for (int c = 0; c < this.layout.ColorChannels.Length; c++)
        {
            ushort[] plane = this.planes[c];
            for (int x = 0; x < plane.Length; x++)
            {
                int a = alpha[x];
                plane[x] = a == 0 ? (ushort)0 : (ushort)Math.Min(this.max, (((long)plane[x] * this.max) + (a / 2)) / a);
            }
        }
    }

    // JFIF full-range YCbCr, which is what sYCC (IEC 61966-2-1 Amd 1) specifies.
    private void WriteYcc(Span<ushort> destination, int stride)
    {
        double half = (this.max + 1) / 2.0;
        for (int x = 0; x < this.Width; x++)
        {
            double y = this.planes[0][x];
            double cb = this.planes[1][x] - half;
            double cr = this.planes[2][x] - half;
            int o = x * stride;
            destination[o] = this.Round(y + (1.402 * cr));
            destination[o + 1] = this.Round(y - (0.344136 * cb) - (0.714136 * cr));
            destination[o + 2] = this.Round(y + (1.772 * cb));
        }
    }

    // The formula the JPEG and TIFF decoders use for CMYK: R = (1 - C) * (1 - K), and likewise for G and B.
    private void WriteCmyk(Span<ushort> destination, int stride)
    {
        int width = this.Width;
        if (this.cmykTransform is not null)
        {
            this.cmykRow ??= new Vector4[width];
            for (int x = 0; x < width; x++)
            {
                this.cmykRow[x] = new Vector4(this.planes[0][x], this.planes[1][x], this.planes[2][x], this.planes[3][x]) / this.max;
            }

            IccPixelConversion.ConvertRow(this.cmykTransform, this.cmykRow);
            for (int x = 0; x < width; x++)
            {
                int o = x * stride;
                Vector4 rgb = this.cmykRow[x];
                destination[o] = this.Round(rgb.X * this.max);
                destination[o + 1] = this.Round(rgb.Y * this.max);
                destination[o + 2] = this.Round(rgb.Z * this.max);
            }

            return;
        }

        for (int x = 0; x < width; x++)
        {
            double white = 1.0 - ((double)this.planes[3][x] / this.max);
            int o = x * stride;
            for (int c = 0; c < 3; c++)
            {
                destination[o + c] = this.Round((1.0 - ((double)this.planes[c][x] / this.max)) * white * this.max);
            }
        }
    }

    private ushort Round(double value) => (ushort)Math.Clamp((int)Math.Floor(value + 0.5), 0, this.max);

    // One channel: a component, through a palette column when the file has one. A sample is looked up in a
    // table that holds the value at the output depth, so the per-sample work is an index and a load.
    private sealed class Channel
    {
        private readonly ReadOnlyMemory<int> samples;
        private readonly int componentWidth;
        private readonly int componentHeight;
        private readonly int horizontalSeparation;
        private readonly int verticalSeparation;
        private readonly int originX;
        private readonly int originY;
        private readonly int width;
        private readonly int indexOffset;
        private readonly Jpeg2000Palette palette;
        private readonly int paletteColumn;
        private int[] columns;
        private ushort[] table;

        private Channel(Jpeg2000RawImage image, Jpeg2000Component component, Jpeg2000Palette palette, int paletteColumn)
        {
            this.samples = component.Samples;
            this.componentWidth = component.Width;
            this.componentHeight = component.Height;
            this.horizontalSeparation = component.HorizontalSeparation;
            this.verticalSeparation = component.VerticalSeparation;
            this.originX = image.OriginX;
            this.originY = image.OriginY;
            this.width = image.Width;
            this.indexOffset = component.IsSigned ? 1 << (component.BitDepth - 1) : 0;
            this.palette = palette;
            this.paletteColumn = paletteColumn;
            this.Depth = component.BitDepth;
            if (palette is not null)
            {
                // A column deeper than 31 bits keeps its top 31 bits.
                this.Depth = Math.Min(palette.BitDepths[paletteColumn], 31);
            }
        }

        /// <summary>Gets the bit depth of the channel's values.</summary>
        public int Depth { get; }

        public static Channel Create(Jpeg2000RawImage image, Jpeg2000ColorLayout.Source source)
        {
            Jpeg2000Component component = image.Components[source.Component];
            Jpeg2000Palette palette = source.PaletteColumn >= 0 ? image.ColorMetadata.Palette : null;
            if (source.PaletteColumn >= 0 && (palette is null || source.PaletteColumn >= palette.ColumnCount))
            {
                throw new InvalidImageContentException("A component mapping names a palette column that does not exist.");
            }

            if (component.Width < 1 || component.Height < 1 || component.HorizontalSeparation < 1 || component.VerticalSeparation < 1 || component.Samples.Length < (long)component.Width * component.Height)
            {
                throw new InvalidImageContentException("A component has no samples.");
            }

            return new Channel(image, component, palette, source.PaletteColumn);
        }

        public void Prepare(int outputBits)
        {
            int outputMax = (1 << outputBits) - 1;
            if (this.palette is null)
            {
                if (this.Depth > MaxDirectDepth)
                {
                    throw new NotSupportedException("A JPEG 2000 component deeper than 16 bits is not supported.");
                }

                this.table = new ushort[1 << this.Depth];
                for (int i = 0; i < this.table.Length; i++)
                {
                    this.table[i] = Scale(i, this.Depth, outputMax);
                }
            }
            else
            {
                this.table = new ushort[this.palette.EntryCount];
                ReadOnlySpan<int> entries = this.palette.Entries.Span;
                int sign = this.palette.IsSigned[this.paletteColumn] ? 1 << (this.Depth - 1) : 0;
                for (int e = 0; e < this.table.Length; e++)
                {
                    long value = (long)entries[(e * this.palette.ColumnCount) + this.paletteColumn] + sign;
                    this.table[e] = Scale(Math.Clamp(value, 0, (1L << this.Depth) - 1), this.Depth, outputMax);
                }
            }

            this.columns = new int[this.width];
            int firstColumn = CeilDivide(this.originX, this.horizontalSeparation);
            for (int x = 0; x < this.width; x++)
            {
                int column = ((this.originX + x) / this.horizontalSeparation) - firstColumn;
                this.columns[x] = Math.Clamp(column, 0, this.componentWidth - 1);
            }
        }

        public void ReadRow(int y, ushort[] destination)
        {
            int firstRow = CeilDivide(this.originY, this.verticalSeparation);
            int row = Math.Clamp(((this.originY + y) / this.verticalSeparation) - firstRow, 0, this.componentHeight - 1);
            ReadOnlySpan<int> source = this.samples.Span.Slice(row * this.componentWidth, this.componentWidth);
            ushort[] lookup = this.table;
            int last = lookup.Length - 1;
            int[] map = this.columns;
            for (int x = 0; x < destination.Length; x++)
            {
                long index = (long)source[map[x]] + this.indexOffset;
                destination[x] = lookup[index < 0 ? 0 : index > last ? last : (int)index];
            }
        }

        private static ushort Scale(long value, int depth, int outputMax)
        {
            long inputMax = (1L << depth) - 1;
            return (ushort)(((value * outputMax) + (inputMax / 2)) / inputMax);
        }

        private static int CeilDivide(int value, int divisor) => (value + divisor - 1) / divisor;
    }
}
