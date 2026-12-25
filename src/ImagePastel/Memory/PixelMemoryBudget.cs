// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Runtime.CompilerServices;

namespace PinataLabs.ImagePastel.Memory;

/// <summary>
/// Applies <see cref="MemoryAllocatorOptions.AllocationLimitMegabytes"/> to the pixels of all the frames of one
/// decode together. The allocator applies it to each frame alone, and a frame can cost a few bytes in a file.
/// Without a configured limit there is no total, because the platform default would refuse valid long files.
/// </summary>
internal sealed class PixelMemoryBudget
{
    private readonly bool isLimited;
    private readonly long limit;
    private long remaining;

    public PixelMemoryBudget(MemoryAllocator allocator)
    {
        this.isLimited = allocator.HasConfiguredAllocationLimit;
        this.remaining = this.limit = allocator.MemoryGroupAllocationLimitBytes;
    }

    /// <summary>
    /// Counts the pixels of a frame. Call this before the frame is allocated.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="width">The width of the frame, not negative.</param>
    /// <param name="height">The height of the frame, not negative.</param>
    /// <exception cref="InvalidMemoryOperationException">The frames need more bytes than the limit.</exception>
    public void Add<TPixel>(int width, int height)
        where TPixel : struct
    {
        if (!this.isLimited)
        {
            return;
        }

        // The product of two int values fits in a long, but its size in bytes may not.
        long pixels = (long)width * height;
        if (pixels > this.remaining / Unsafe.SizeOf<TPixel>())
        {
            throw new InvalidMemoryOperationException(
                $"The frames decoded so far use {this.limit - this.remaining} bytes. A frame of {width}x{height} pixels of {Unsafe.SizeOf<TPixel>()} bytes would exceed the limit of {this.limit} bytes for all frames, which {nameof(MemoryAllocatorOptions)}.{nameof(MemoryAllocatorOptions.AllocationLimitMegabytes)} sets.");
        }

        this.remaining -= pixels * Unsafe.SizeOf<TPixel>();
    }
}
