// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Memory.Internals;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Memory.Allocators;

public class UnmanagedBufferTests
{
    public class AllocatorBufferTests : BufferTestSuite
    {
        public AllocatorBufferTests()
            : base(new UnmanagedMemoryAllocator(1024 * 64))
        {
        }
    }

    [Fact]
    public void Allocate_CreatesValidBuffer()
    {
        using var buffer = UnmanagedBuffer<int>.Allocate(10);
        Span<int> span = buffer.GetSpan();
        Assert.Equal(10, span.Length);
        span[9] = 123;
        Assert.Equal(123, span[9]);
    }

    [Fact]
    public unsafe void Dispose_DoesNotReleaseOutstandingReferences()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();

        static void RunTest()
        {
            var buffer = UnmanagedBuffer<int>.Allocate(10);
            Assert.Equal(1, UnmanagedMemoryHandle.TotalOutstandingHandles);
            Span<int> span = buffer.GetSpan();

            // Pin should AddRef
            using (MemoryHandle h = buffer.Pin())
            {
                int* ptr = (int*)h.Pointer;
                ((IDisposable)buffer).Dispose();
                Assert.Equal(1, UnmanagedMemoryHandle.TotalOutstandingHandles);
                ptr[3] = 13;
                Assert.Equal(13, span[3]);
            } // Unpin should ReleaseRef

            Assert.Equal(0, UnmanagedMemoryHandle.TotalOutstandingHandles);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(12)]
    public void BufferFinalization_TracksAllocations(int count)
    {
        RemoteExecutorRunner.Invoke(RunTest, count.ToString()).Dispose();

        static void RunTest(string countStr)
        {
            int countInner = int.Parse(countStr);
            List<UnmanagedBuffer<byte>> l = FillList(countInner);

            l.RemoveRange(0, l.Count / 2);

            GC.Collect();
            GC.WaitForPendingFinalizers();

            Assert.Equal(countInner / 2, l.Count);
            Assert.Equal(countInner / 2, UnmanagedMemoryHandle.TotalOutstandingHandles);

            // Prevent eager finalization of the list's elements:
            GC.KeepAlive(l);
        }

        static List<UnmanagedBuffer<byte>> FillList(int countInner)
        {
            var l = new List<UnmanagedBuffer<byte>>();
            for (int i = 0; i < countInner; i++)
            {
                var h = UnmanagedBuffer<byte>.Allocate(42);
                l.Add(h);
            }

            return l;
        }
    }
}
