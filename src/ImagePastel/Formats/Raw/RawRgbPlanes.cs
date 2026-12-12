// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// A full-frame image in float32, one buffer per channel. Development works on it in place.
/// </summary>
internal sealed class RawRgbPlanes : IDisposable
{
    private readonly Buffer2D<float>[] planes;

    private RawRgbPlanes(Buffer2D<float>[] planes)
    {
        this.planes = planes;
        this.Width = planes[0].Width;
        this.Height = planes[0].Height;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>
    /// Allocates three zeroed planes.
    /// </summary>
    /// <param name="allocator">The allocator, whose limits apply.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <returns>The planes. The caller disposes them.</returns>
    /// <exception cref="InvalidMemoryOperationException">The planes are too large to allocate.</exception>
    public static RawRgbPlanes Allocate(MemoryAllocator allocator, int width, int height)
    {
        var planes = new Buffer2D<float>[3];
        try
        {
            for (int i = 0; i < planes.Length; i++)
            {
                planes[i] = allocator.Allocate2D<float>(width, height, AllocationOptions.Clean);
            }
        }
        catch
        {
            foreach (Buffer2D<float> plane in planes)
            {
                plane?.Dispose();
            }

            throw;
        }

        return new RawRgbPlanes(planes);
    }

    /// <summary>
    /// Gets a plane by channel.
    /// </summary>
    /// <param name="channel">0 for red, 1 for green, 2 for blue.</param>
    /// <returns>The plane.</returns>
    public Buffer2D<float> Plane(int channel) => this.planes[channel];

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (Buffer2D<float> plane in this.planes)
        {
            plane.Dispose();
        }
    }
}
