// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Microsoft.DotNet.RemoteExecutor;
using PinataLabs.ImagePastel.Memory.Internals;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Memory.Allocators;

public partial class UniformUnmanagedMemoryPoolTests
{
    [Collection(nameof(NonParallelTests))]
    public class Trim
    {
        [CollectionDefinition(nameof(NonParallelTests), DisableParallelization = true)]
        public class NonParallelTests
        {
        }

        [Fact]
        public void TrimPeriodElapsed_TrimsHalfOfUnusedArrays()
        {
            // The child waits up to three minutes for the trims.
            RemoteExecutorRunner.Invoke(RunTest, new RemoteInvokeOptions { TimeOut = 300_000 }).Dispose();
            static void RunTest()
            {
                var pool = new UniformUnmanagedMemoryPool(128, 256, TimedTrimSettings(5_000));

                UnmanagedMemoryHandle[] a = pool.Rent(64);
                UnmanagedMemoryHandle[] b = pool.Rent(64);

                // Rented buffers are never trimmed, so this count does not depend on the time.
                Assert.Equal(128, UnmanagedMemoryHandle.TotalOutstandingHandles);
                pool.Return(a);

                // We expect at least 2 Trim actions, first trim 32, then 16 arrays.
                // 128 - 32 - 16 = 80
                bool trimmedTwice = SpinWait.SpinUntil(() => UnmanagedMemoryHandle.TotalOutstandingHandles <= 80, TimeSpan.FromMinutes(3));
                Assert.True(
                    trimmedTwice,
                    $"UnmanagedMemoryHandle.TotalOutstandingHandles={UnmanagedMemoryHandle.TotalOutstandingHandles} > 80");
                pool.Return(b);
            }
        }

        // Complicated Xunit ceremony to disable parallel execution of an individual test,
        // MultiplePoolInstances_TrimPeriodElapsed_AllAreTrimmed, which waits for trim timers.
        [CollectionDefinition(nameof(NonParallelCollection), DisableParallelization = true)]
        public class NonParallelCollection
        {
        }

        [Collection(nameof(NonParallelCollection))]
        public class NonParallel
        {
            public static bool IsNotMacOS => !TestEnvironment.IsMacOS;

            // TODO: Investigate failures on macOS. All handles are released after GC.
            // (It seems to happen more consistently on .NET 6.)
            [Fact(Skip = "Fails on macOS.", SkipUnless = nameof(IsNotMacOS))]
            public void MultiplePoolInstances_TrimPeriodElapsed_AllAreTrimmed()
            {
                // The child waits up to three minutes for the trims.
                RemoteExecutorRunner.Invoke(RunTest, new RemoteInvokeOptions { TimeOut = 300_000 }).Dispose();

                static void RunTest()
                {
                    var pool1 = new UniformUnmanagedMemoryPool(128, 256, TimedTrimSettings(6_000));
                    Thread.Sleep(8_000); // Let some callbacks fire already
                    var pool2 = new UniformUnmanagedMemoryPool(128, 256, TimedTrimSettings(3_000));

                    // Rented buffers are never trimmed, so this count does not depend on the time.
                    UnmanagedMemoryHandle[] rented1 = pool1.Rent(64);
                    UnmanagedMemoryHandle[] rented2 = pool2.Rent(64);
                    Assert.Equal(128, UnmanagedMemoryHandle.TotalOutstandingHandles);

                    // This exercises pool weak reference list trimming:
                    LeakPoolInstance();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();

                    pool1.Return(rented1);
                    pool2.Return(rented2);

                    // Trims of one pool alone leave the 64 buffers of the other, however long the wait is.
                    bool bothTrimmed = SpinWait.SpinUntil(() => UnmanagedMemoryHandle.TotalOutstandingHandles < 64, TimeSpan.FromMinutes(3));
                    Assert.True(
                        bothTrimmed,
                        $"UnmanagedMemoryHandle.TotalOutstandingHandles={UnmanagedMemoryHandle.TotalOutstandingHandles} >= 64");
                    GC.KeepAlive(pool1);
                    GC.KeepAlive(pool2);
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                static void LeakPoolInstance()
                    => _ = new UniformUnmanagedMemoryPool(128, 256, TimedTrimSettings(4_000));
            }
        }

        // Each collection runs the pool's Gen2GcCallback, which calls Trim, on the finalizer thread.
        [Fact]
        public static void GC_Collect_TrimPeriodNotElapsed_KeepsAllBuffers()
        {
            RemoteExecutorRunner.Invoke(RunTest).Dispose();

            static void RunTest()
            {
                const int OneHour = 3_600_000;
                var pool = new UniformUnmanagedMemoryPool(128, 256, TimedTrimSettings(OneHour));
                pool.Return(pool.Rent(64));

                for (int i = 0; i < 3; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                Assert.Equal(64, UnmanagedMemoryHandle.TotalOutstandingHandles);

                // Prevent eager collection of the pool:
                GC.KeepAlive(pool);
            }
        }

#if !NETSTANDARD_LIBRARY
        // netstandard2.1 has no GC.GetGCMemoryInfo, so that build cannot see the memory load.
        [Fact]
        public static void GC_Collect_OnHighLoad_TrimsEntirePool()
        {
            RemoteExecutorRunner.Invoke(RunTest, RemoteExecutorRunner.HighMemoryLoadOptions()).Dispose();

            static void RunTest()
            {
                const int OneMb = 1 << 20;
                var trimSettings = new UniformUnmanagedMemoryPool.TrimSettings();

                GC.Collect();
                GCMemoryInfo memoryInfo = GC.GetGCMemoryInfo();
                Assert.True(
                    memoryInfo.MemoryLoadBytes >= memoryInfo.HighMemoryLoadThresholdBytes * trimSettings.HighPressureThresholdRate,
                    $"Expected high memory load: MemoryLoadBytes={memoryInfo.MemoryLoadBytes}, HighMemoryLoadThresholdBytes={memoryInfo.HighMemoryLoadThresholdBytes}");

                var pool = new UniformUnmanagedMemoryPool(OneMb, 16, trimSettings);
                UnmanagedMemoryHandle[] rented = pool.Rent(16);
                Assert.Equal(16, UnmanagedMemoryHandle.TotalOutstandingHandles);

                // From here on, any collection can trim the pool, so the next count is after the forced ones.
                pool.Return(rented);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                GC.WaitForPendingFinalizers();

                Assert.Equal(0, UnmanagedMemoryHandle.TotalOutstandingHandles);

                // Prevent eager collection of the pool:
                GC.KeepAlive(pool);
            }
        }
#endif

        // Under memory pressure a pool drops all its unused buffers, whatever its period. No memory load
        // reaches this threshold, so a pool is trimmed only when its period has elapsed.
        private static UniformUnmanagedMemoryPool.TrimSettings TimedTrimSettings(int period)
            => new() { TrimPeriodMilliseconds = period, HighPressureThresholdRate = float.PositiveInfinity };
    }
}
