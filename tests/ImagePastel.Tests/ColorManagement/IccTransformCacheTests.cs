// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Linq;
using System.Runtime.CompilerServices;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.ColorManagement;

/// <summary>
/// The tests count builds, live transforms and allocated bytes, not time (#658).
/// </summary>
public class IccTransformCacheTests
{
    // A lookup compares with the profiles kept, so this also limits its work.
    [Fact]
    public void GetOrCreate_ManyProfiles_KeepsAFixedNumberOfTransforms()
    {
        var cache = new IccTransformCache();

        WeakReference[] transforms = Enumerable.Range(0, 1000).Select(i => BuildTransform(cache, i)).ToArray();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.InRange(transforms.Count(t => t.IsAlive), 1, IccTransformCache.Capacity);
        Assert.Equal(IccTransformCache.Capacity, cache.Count);
        GC.KeepAlive(cache);
    }

    [Fact]
    public void GetOrCreate_ProfileInRegularUseBetweenManyOthers_IsBuiltOnce()
    {
        var cache = new IccTransformCache();
        int builds = 0;
        for (int i = 0; i < 200; i++)
        {
            cache.GetOrCreate(CreateProfile(-1), () =>
            {
                builds++;
                return new IccColorTransform(null, null);
            });
            cache.GetOrCreate(CreateProfile(i), () => null);
        }

        Assert.Equal(1, builds);
    }

    [Fact]
    public void GetOrCreate_ProfilesThatDifferInTheLastByte_DoNotShareATransform()
    {
        var cache = new IccTransformCache();
        var first = new IccColorTransform(null, null);
        var second = new IccColorTransform(null, null);

        cache.GetOrCreate(CreateProfile(1), () => first);
        cache.GetOrCreate(CreateProfile(2), () => second);
        cache.GetOrCreate(null, () => null);

        Assert.Same(first, cache.GetOrCreate(CreateProfile(1), () => throw new InvalidOperationException()));
        Assert.Same(second, cache.GetOrCreate(CreateProfile(2), () => throw new InvalidOperationException()));
        Assert.Null(cache.GetOrCreate(null, () => throw new InvalidOperationException()));
    }

    // The frames of a GIF all use the profile of the image, which can be much larger than a frame.
    [Fact]
    public void GetOrCreate_SameInstanceManyTimes_DoesNotCopyTheProfileEachTime()
    {
        const int ProfileLength = 1 << 20;
        var cache = new IccTransformCache();
        var profile = new IccProfile(new byte[ProfileLength]);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            cache.GetOrCreate(profile, () => null);
        }

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2 * ProfileLength);
    }

    // A separate method, so that no local variable of the test keeps the transform alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference BuildTransform(IccTransformCache cache, int id)
        => new(cache.GetOrCreate(CreateProfile(id), () => new IccColorTransform(null, null)));

    private static IccProfile CreateProfile(int id)
    {
        byte[] bytes = new byte[256];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(bytes.Length - sizeof(int)), id);
        return new IccProfile(bytes);
    }
}
