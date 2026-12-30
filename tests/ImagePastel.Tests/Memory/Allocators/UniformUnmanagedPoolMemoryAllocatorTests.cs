// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Memory.Internals;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory.DiscontiguousBuffers;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Memory.Allocators;

public class UniformUnmanagedPoolMemoryAllocatorTests
{
    public class BufferTests1 : BufferTestSuite
    {
        private static MemoryAllocator CreateMemoryAllocator() =>
            new UniformUnmanagedMemoryPoolMemoryAllocator(
                sharedArrayPoolThresholdInBytes: 1024,
                poolBufferSizeInBytes: 2048,
                maxPoolSizeInBytes: 2048 * 4,
                unmanagedBufferSizeInBytes: 4096);

        public BufferTests1()
            : base(CreateMemoryAllocator())
        {
        }
    }

    public class BufferTests2 : BufferTestSuite
    {
        private static MemoryAllocator CreateMemoryAllocator() =>
            new UniformUnmanagedMemoryPoolMemoryAllocator(
                sharedArrayPoolThresholdInBytes: 512,
                poolBufferSizeInBytes: 1024,
                maxPoolSizeInBytes: 1024 * 4,
                unmanagedBufferSizeInBytes: 2048);

        public BufferTests2()
            : base(CreateMemoryAllocator())
        {
        }
    }

    public static TheoryData<object, int, int, int, int, long, int, int, int, int> AllocateData =
        new TheoryData<object, int, int, int, int, long, int, int, int, int>()
        {
            { default(S4), 16, 256, 256, 1024, 64, 64, 1, -1, 64 },
            { default(S4), 16, 256, 256, 1024, 256, 256, 1, -1, 256 },
            { default(S4), 16, 256, 256, 1024, 250, 256, 1, -1, 250 },
            { default(S4), 16, 256, 256, 1024, 248, 250, 1, -1, 248 },
            { default(S4), 16, 1024, 2048, 4096, 512, 256, 2, 256, 256 },
            { default(S4), 16, 1024, 1024, 1024, 511, 256, 2, 256, 255 },
        };

    // The products are 2^64 and just over 2^64 bytes, which are 0 and a small number in 64 bits.
    [Theory]
    [InlineData(1 << 30, 1 << 30)]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(1518494220, 1518506280)]
    public void Allocate2D_SizeInBytesOver64Bits_Throws(int width, int height)
    {
        foreach (MemoryAllocator allocator in new[] { MemoryAllocator.Create(), MemoryAllocator.Create(new MemoryAllocatorOptions { AllocationLimitMegabytes = int.MaxValue }), new SimpleGcMemoryAllocator() })
        {
            Assert.Throws<InvalidMemoryOperationException>(() => allocator.Allocate2D<Rgba64>(width, height));
            Assert.Throws<InvalidMemoryOperationException>(() => allocator.Allocate2D<RgbaVector>(width, height));
        }
    }

    [Theory]
    [MemberData(nameof(AllocateData))]
    public void AllocateGroup_BufferSizesAreCorrect<T>(
        T dummy,
        int sharedArrayPoolThresholdInBytes,
        int maxContiguousPoolBufferInBytes,
        int maxPoolSizeInBytes,
        int maxCapacityOfUnmanagedBuffers,
        long allocationLengthInElements,
        int bufferAlignmentInElements,
        int expectedNumberOfBuffers,
        int expectedBufferSize,
        int expectedSizeOfLastBuffer)
        where T : struct
    {
        var allocator = new UniformUnmanagedMemoryPoolMemoryAllocator(
            sharedArrayPoolThresholdInBytes,
            maxContiguousPoolBufferInBytes,
            maxPoolSizeInBytes,
            maxCapacityOfUnmanagedBuffers);

        using MemoryGroup<T> g = allocator.AllocateGroup<T>(allocationLengthInElements, bufferAlignmentInElements);
        MemoryGroupTests.Allocate.ValidateAllocateMemoryGroup(
            expectedNumberOfBuffers,
            expectedBufferSize,
            expectedSizeOfLastBuffer,
            g);
    }

    [Fact]
    public void AllocateGroup_MultipleTimes_ExceedPoolLimit()
    {
        var allocator = new UniformUnmanagedMemoryPoolMemoryAllocator(
            64,
            128,
            1024,
            1024);

        var groups = new List<MemoryGroup<S4>>();
        for (int i = 0; i < 16; i++)
        {
            int lengthInElements = 128 / Unsafe.SizeOf<S4>();
            MemoryGroup<S4> g = allocator.AllocateGroup<S4>(lengthInElements, 32);
            MemoryGroupTests.Allocate.ValidateAllocateMemoryGroup(1, -1, lengthInElements, g);
            groups.Add(g);
        }

        foreach (MemoryGroup<S4> g in groups)
        {
            g.Dispose();
        }
    }

    [Fact]
    public void AllocateGroup_SizeInBytesOverLongMaxValue_ThrowsInvalidMemoryOperationException()
    {
        var allocator = new UniformUnmanagedMemoryPoolMemoryAllocator(null);
        Assert.Throws<InvalidMemoryOperationException>(() => allocator.AllocateGroup<S4>(int.MaxValue * (long)int.MaxValue, int.MaxValue));
    }

    public static TheoryData<int> InvalidLengths { get; set; } = new()
    {
        { -1 },
        { (1 << 30) + 1 }
    };

    [Theory]
    [MemberData(nameof(InvalidLengths))]
    public void Allocate_IncorrectAmount_ThrowsCorrect_InvalidMemoryOperationException(int length)
        => Assert.Throws<InvalidMemoryOperationException>(() => new UniformUnmanagedMemoryPoolMemoryAllocator(null).Allocate<S512>(length));

    [Fact]
    public unsafe void Allocate_MemoryIsPinnableMultipleTimes()
    {
        var allocator = new UniformUnmanagedMemoryPoolMemoryAllocator(null);
        using IMemoryOwner<byte> memoryOwner = allocator.Allocate<byte>(100);

        using (MemoryHandle pin = memoryOwner.Memory.Pin())
        {
            Assert.NotEqual(IntPtr.Zero, (IntPtr)pin.Pointer);
        }

        using (MemoryHandle pin = memoryOwner.Memory.Pin())
        {
            Assert.NotEqual(IntPtr.Zero, (IntPtr)pin.Pointer);
        }
    }

    [Fact]
    public void MemoryAllocator_Create_WithoutSettings_AllocatesDiscontiguousMemory()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();

        static void RunTest()
        {
            var allocator = MemoryAllocator.Create();
            long sixteenMegabytes = 16 * (1 << 20);

            // Should allocate 4 times 4MB discontiguos blocks:
            MemoryGroup<byte> g = allocator.AllocateGroup<byte>(sixteenMegabytes, 1024);
            Assert.Equal(4, g.Count);
        }
    }

    [Fact]
    public void MemoryAllocator_Create_LimitPoolSize()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();

        static void RunTest()
        {
            var allocator = MemoryAllocator.Create(new MemoryAllocatorOptions()
            {
                MaximumPoolSizeMegabytes = 8
            });

            // Keep the first group rented, so that a pool trim under high memory load cannot change the result.
            using MemoryGroup<byte> pooled = allocator.AllocateGroup<byte>(B(8), 1024);
            using MemoryGroup<byte> notPooled = allocator.AllocateGroup<byte>(B(8), 1024);

            // The pool has blocks of 4 MB, so 8 MB fills it. The next 8 MB is one block that is not from the pool.
            Assert.Equal(2, pooled.Count);
            Assert.Equal(1, notPooled.Count);
        }

        static long B(int value) => value << 20;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BufferDisposal_ReturnsToPool(bool shared)
    {
        RemoteExecutorRunner.Invoke(RunTest, shared.ToString()).Dispose();

        static void RunTest(string sharedStr)
        {
            UniformUnmanagedMemoryPoolMemoryAllocator allocator = CreateNonTrimmingAllocator();
            if (bool.Parse(sharedStr))
            {
                using var listener = new SharedArrayPoolListener();
                IMemoryOwner<byte> buffer = allocator.Allocate<byte>(300);
                byte[] array = GetSharedArray(buffer.Memory);
                Assert.True(listener.WasRented(array));
                buffer.Dispose();
                Assert.True(listener.WasReturned(array));
                return;
            }

            IMemoryOwner<byte> buffer0 = allocator.Allocate<byte>(600);
            buffer0.GetSpan()[0] = 42;
            buffer0.Dispose();
            using IMemoryOwner<byte> buffer1 = allocator.Allocate<byte>(600);
            Assert.Equal(42, buffer1.GetSpan()[0]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MemoryGroupDisposal_ReturnsToPool(bool shared)
    {
        RemoteExecutorRunner.Invoke(RunTest, shared.ToString()).Dispose();

        static void RunTest(string sharedStr)
        {
            UniformUnmanagedMemoryPoolMemoryAllocator allocator = CreateNonTrimmingAllocator();
            if (bool.Parse(sharedStr))
            {
                using var listener = new SharedArrayPoolListener();
                MemoryGroup<byte> g = allocator.AllocateGroup<byte>(300, 100);
                byte[] array = GetSharedArray(g.Single());
                Assert.True(listener.WasRented(array));
                g.Dispose();
                Assert.True(listener.WasReturned(array));
                return;
            }

            MemoryGroup<byte> g0 = allocator.AllocateGroup<byte>(600, 100);
            g0.Single().Span[0] = 42;
            g0.Dispose();
            using MemoryGroup<byte> g1 = allocator.AllocateGroup<byte>(600, 100);
            Assert.Equal(42, g1.Single().Span[0]);
        }
    }

    [Fact]
    public void ReleaseRetainedResources_ShouldFreePooledMemory()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();
        static void RunTest()
        {
            UniformUnmanagedMemoryPoolMemoryAllocator allocator = CreateNonTrimmingAllocator(128, 512);
            MemoryGroup<byte> g = allocator.AllocateGroup<byte>(2048, 128);
            g.Dispose();
            Assert.Equal(4, UnmanagedMemoryHandle.TotalOutstandingHandles);
            allocator.ReleaseRetainedResources();
            Assert.Equal(0, UnmanagedMemoryHandle.TotalOutstandingHandles);
        }
    }

    [Fact]
    public void ReleaseRetainedResources_DoesNotFreeOutstandingBuffers()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();
        static void RunTest()
        {
            UniformUnmanagedMemoryPoolMemoryAllocator allocator = CreateNonTrimmingAllocator(128, 512);
            IMemoryOwner<byte> b = allocator.Allocate<byte>(256);
            MemoryGroup<byte> g = allocator.AllocateGroup<byte>(2048, 128);
            Assert.Equal(5, UnmanagedMemoryHandle.TotalOutstandingHandles);
            allocator.ReleaseRetainedResources();
            Assert.Equal(5, UnmanagedMemoryHandle.TotalOutstandingHandles);
            b.Dispose();
            g.Dispose();
            Assert.Equal(5, UnmanagedMemoryHandle.TotalOutstandingHandles);
            allocator.ReleaseRetainedResources();
            Assert.Equal(0, UnmanagedMemoryHandle.TotalOutstandingHandles);
        }
    }

    [Theory]
    [InlineData(300)] // Group of single SharedArrayPoolBuffer<T>
    [InlineData(600)] // Group of single UniformUnmanagedMemoryPool buffer
    [InlineData(1200)] // Group of two UniformUnmanagedMemoryPool buffers
    public void AllocateMemoryGroup_Finalization_ReturnsToPool(int length)
    {
        RemoteExecutorRunner.Invoke(RunTest, length.ToString(), RemoteExecutorRunner.HighMemoryLoadOptions()).Dispose();

        static void RunTest(string lengthStr)
        {
            UniformUnmanagedMemoryPoolMemoryAllocator allocator = CreateNonTrimmingAllocator();
            int lengthInner = int.Parse(lengthStr);

            if (lengthInner == 300)
            {
                using var listener = new SharedArrayPoolListener();
                byte[] array = AllocateSharedGroupAndForget(allocator, lengthInner);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Assert.True(listener.WasReturned(array));
                return;
            }

            AllocateGroupAndForget(allocator, lengthInner);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            AllocateGroupAndForget(allocator, lengthInner, true);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            using MemoryGroup<byte> g = allocator.AllocateGroup<byte>(lengthInner, 100);
            Assert.Equal(42, g.First().Span[0]);
        }
    }

    // Under high memory load, the pool's gen-2 trim frees every retained buffer, and a gen-2 GC can
    // happen at any time. Pool trimming has its own tests, so it is off here.
    private static UniformUnmanagedMemoryPoolMemoryAllocator CreateNonTrimmingAllocator(
        int sharedArrayPoolThresholdInBytes = 512,
        int poolBufferSizeInBytes = 1024) =>
        new(sharedArrayPoolThresholdInBytes, poolBufferSizeInBytes, 16 * poolBufferSizeInBytes, 1024, new UniformUnmanagedMemoryPool.TrimSettings { Rate = 0 });

    private static void AllocateGroupAndForget(UniformUnmanagedMemoryPoolMemoryAllocator allocator, int length, bool check = false)
    {
        MemoryGroup<byte> g = allocator.AllocateGroup<byte>(length, 100);
        if (check)
        {
            Assert.Equal(42, g.First().Span[0]);
        }

        g.First().Span[0] = 42;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] AllocateSharedGroupAndForget(UniformUnmanagedMemoryPoolMemoryAllocator allocator, int length)
        => GetSharedArray(allocator.AllocateGroup<byte>(length, 100).Single());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] AllocateSharedSingleAndForget(UniformUnmanagedMemoryPoolMemoryAllocator allocator, int length)
        => GetSharedArray(allocator.Allocate<byte>(length).Memory);

    private static byte[] GetSharedArray(ReadOnlyMemory<byte> memory)
    {
        Assert.True(MemoryMarshal.TryGetMemoryManager(memory, out SharedArrayPoolBuffer<byte> buffer));
        return buffer.Array;
    }

    [Theory]
    [InlineData(300)] // Group of single SharedArrayPoolBuffer<T>
    [InlineData(600)] // Group of single UniformUnmanagedMemoryPool buffer
    public void AllocateSingleMemoryOwner_Finalization_ReturnsToPool(int length)
    {
        RemoteExecutorRunner.Invoke(RunTest, length.ToString(), RemoteExecutorRunner.HighMemoryLoadOptions()).Dispose();

        static void RunTest(string lengthStr)
        {
            UniformUnmanagedMemoryPoolMemoryAllocator allocator = CreateNonTrimmingAllocator();
            int lengthInner = int.Parse(lengthStr);

            if (lengthInner == 300)
            {
                using var listener = new SharedArrayPoolListener();
                byte[] array = AllocateSharedSingleAndForget(allocator, lengthInner);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Assert.True(listener.WasReturned(array));
                return;
            }

            AllocateSingleAndForget(allocator, lengthInner);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            AllocateSingleAndForget(allocator, lengthInner, true);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            using IMemoryOwner<byte> g = allocator.Allocate<byte>(lengthInner);
            Assert.Equal(42, g.GetSpan()[0]);
            GC.KeepAlive(allocator);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AllocateSingleAndForget(UniformUnmanagedMemoryPoolMemoryAllocator allocator, int length, bool check = false)
    {
        IMemoryOwner<byte> g = allocator.Allocate<byte>(length);
        if (check)
        {
            Assert.Equal(42, g.GetSpan()[0]);
        }

        g.GetSpan()[0] = 42;
    }

    [Fact]
    public void Allocate_OverLimit_ThrowsInvalidMemoryOperationException()
    {
        MemoryAllocator allocator = MemoryAllocator.Create(new MemoryAllocatorOptions()
        {
            AllocationLimitMegabytes = 4
        });
        const int oneMb = 1 << 20;
        allocator.Allocate<byte>(4 * oneMb).Dispose(); // Should work
        Assert.Throws<InvalidMemoryOperationException>(() => allocator.Allocate<byte>(5 * oneMb));
    }

    [Fact]
    public void AllocateGroup_OverLimit_ThrowsInvalidMemoryOperationException()
    {
        MemoryAllocator allocator = MemoryAllocator.Create(new MemoryAllocatorOptions()
        {
            AllocationLimitMegabytes = 4
        });
        const int oneMb = 1 << 20;
        allocator.AllocateGroup<byte>(4 * oneMb, 1024).Dispose(); // Should work
        Assert.Throws<InvalidMemoryOperationException>(() => allocator.AllocateGroup<byte>(5 * oneMb, 1024));
    }

#if !NETSTANDARD_LIBRARY
    [Fact]
    public void Issue2001_NegativeMemoryReportedByGc()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();

        static void RunTest()
        {
            // Emulate GC.GetGCMemoryInfo() issue https://github.com/dotnet/runtime/issues/65466
            UniformUnmanagedMemoryPoolMemoryAllocator.GetTotalAvailableMemoryBytes = () => -402354176;
            _ = MemoryAllocator.Create();
        }
    }
#endif

    [Fact(Skip = "Requires a 64-bit process.", SkipType = typeof(Environment), SkipUnless = nameof(Environment.Is64BitProcess))]
    public void MemoryAllocator_Create_SetHighLimit()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();
        static void RunTest()
        {
            const long threeGB = 3L * (1 << 30);
            MemoryAllocator allocator = MemoryAllocator.Create(new MemoryAllocatorOptions()
            {
                AllocationLimitMegabytes = (int)(threeGB / 1024)
            });
            using MemoryGroup<byte> memoryGroup = allocator.AllocateGroup<byte>(threeGB, 1024);
            Assert.Equal(threeGB, memoryGroup.TotalLength);
        }
    }
}
