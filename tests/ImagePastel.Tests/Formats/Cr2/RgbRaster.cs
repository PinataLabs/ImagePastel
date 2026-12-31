// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

internal sealed class RgbRaster
{
    public RgbRaster(int width, int height, ushort[] samples)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNotEqual(samples.Length, width * height * 3);
        this.Width = width;
        this.Height = height;
        this.Samples = samples;
    }

    public int Width { get; }

    public int Height { get; }

    public ushort[] Samples { get; }

    public ushort this[int row, int column, RgbChannel channel]
    {
        get => this.Samples[(((row * this.Width) + column) * 3) + (int)channel];
        set => this.Samples[(((row * this.Width) + column) * 3) + (int)channel] = value;
    }

    public static RgbRaster FromImage<TPixel>(Image<TPixel> image)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<Rgb48> rgb = image.CloneAs<Rgb48>();
        var pixels = new Rgb48[rgb.Width * rgb.Height];
        rgb.CopyPixelDataTo(pixels);
        var samples = new ushort[pixels.Length * 3];
        for (int i = 0; i < pixels.Length; i++)
        {
            samples[i * 3] = pixels[i].R;
            samples[(i * 3) + 1] = pixels[i].G;
            samples[(i * 3) + 2] = pixels[i].B;
        }

        return new RgbRaster(rgb.Width, rgb.Height, samples);
    }

    public Image<Rgb48> ToImage()
    {
        var pixels = new Rgb48[this.Width * this.Height];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Rgb48(this.Samples[i * 3], this.Samples[(i * 3) + 1], this.Samples[(i * 3) + 2]);
        }

        return Image.LoadPixelData<Rgb48>(pixels, this.Width, this.Height);
    }

    public RgbRaster Crop(Point corner, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(corner.X);
        ArgumentOutOfRangeException.ThrowIfNegative(corner.Y);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(corner.X + width, this.Width);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(corner.Y + height, this.Height);

        var samples = new ushort[width * height * 3];
        for (int y = 0; y < height; y++)
        {
            Array.Copy(this.Samples, (((corner.Y + y) * this.Width) + corner.X) * 3, samples, y * width * 3, width * 3);
        }

        return new RgbRaster(width, height, samples);
    }

    public RgbRaster BoxDownscaleWholeBlocks(int factor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 1);
        int width = this.Width / factor;
        int height = this.Height / factor;
        if (width == 0 || height == 0)
        {
            throw new ArgumentException($"A {this.Width}x{this.Height} image is smaller than one {factor}x{factor} block.");
        }

        var samples = new ushort[width * height * 3];
        long count = (long)factor * factor;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < 3; c++)
                {
                    long sum = 0;
                    for (int dy = 0; dy < factor; dy++)
                    {
                        for (int dx = 0; dx < factor; dx++)
                        {
                            sum += this.Samples[(((((y * factor) + dy) * this.Width) + (x * factor) + dx) * 3) + c];
                        }
                    }

                    samples[(((y * width) + x) * 3) + c] = (ushort)((sum + (count / 2)) / count);
                }
            }
        }

        return new RgbRaster(width, height, samples);
    }
}
