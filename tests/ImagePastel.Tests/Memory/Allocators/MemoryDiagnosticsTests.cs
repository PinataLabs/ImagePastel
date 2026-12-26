// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.DotNet.RemoteExecutor;
using PinataLabs.ImagePastel.Diagnostics;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Memory.Allocators;

public class MemoryDiagnosticsTests
{
    private const int OneMb = 1 << 20;

    private static MemoryAllocator Allocator => Configuration.Default.MemoryAllocator;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PerfectCleanup_NoLeaksReported(bool isGroupOuter)
    {
        RemoteExecutorRunner.Invoke(RunTest, isGroupOuter.ToString()).Dispose();

        static void RunTest(string isGroupInner)
        {
            bool isGroup = bool.Parse(isGroupInner);
            int leakCounter = 0;
            MemoryDiagnostics.UndisposedAllocation += _ => Interlocked.Increment(ref leakCounter);

            List<IDisposable> buffers = new();

            Assert.Equal(0, MemoryDiagnostics.TotalUndisposedAllocationCount);
            for (int length = 1024; length <= 64 * OneMb; length *= 2)
            {
                long cntBefore = MemoryDiagnostics.TotalUndisposedAllocationCount;
                IDisposable buffer = isGroup ?
                    Allocator.AllocateGroup<byte>(length, 1024) :
                    Allocator.Allocate<byte>(length);
                buffers.Add(buffer);
                long cntAfter = MemoryDiagnostics.TotalUndisposedAllocationCount;
                Assert.True(cntAfter > cntBefore);
            }

            foreach (IDisposable buffer in buffers)
            {
                long cntBefore = MemoryDiagnostics.TotalUndisposedAllocationCount;
                buffer.Dispose();
                long cntAfter = MemoryDiagnostics.TotalUndisposedAllocationCount;
                Assert.True(cntAfter < cntBefore);
            }

            Assert.Equal(0, MemoryDiagnostics.TotalUndisposedAllocationCount);
            Assert.Equal(0, leakCounter);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MissingCleanup_LeaksAreReported(bool isGroupOuter, bool subscribeLeakHandleOuter)
    {
        // The child waits up to three minutes for the callbacks.
        RemoteExecutorRunner.Invoke(RunTest, isGroupOuter.ToString(), subscribeLeakHandleOuter.ToString(), new RemoteInvokeOptions { TimeOut = 300_000 }).Dispose();

        static void RunTest(string isGroupInner, string subscribeLeakHandleInner)
        {
            bool isGroup = bool.Parse(isGroupInner);
            bool subscribeLeakHandle = bool.Parse(subscribeLeakHandleInner);
            int leakCounter = 0;
            bool stackTraceOk = true;
            if (subscribeLeakHandle)
            {
                MemoryDiagnostics.UndisposedAllocation += stackTrace =>
                {
                    stackTraceOk &= stackTrace.Contains(nameof(RunTest)) && stackTrace.Contains(nameof(AllocateAndForget));
                    Assert.Contains(nameof(AllocateAndForget), stackTrace);
                    Interlocked.Increment(ref leakCounter);
                };
            }

            Assert.Equal(0, MemoryDiagnostics.TotalUndisposedAllocationCount);
            for (int length = 1024; length <= 64 * OneMb; length *= 2)
            {
                long cntBefore = MemoryDiagnostics.TotalUndisposedAllocationCount;
                AllocateAndForget(length, isGroup);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long cntAfter = MemoryDiagnostics.TotalUndisposedAllocationCount;
                Assert.True(cntAfter > cntBefore);
            }

            if (subscribeLeakHandle)
            {
                // The callbacks run on the ThreadPool. The limit is a hang guard only.
                bool enoughLeaks = SpinWait.SpinUntil(() => Volatile.Read(ref leakCounter) > 3, TimeSpan.FromMinutes(3));
                Assert.True(enoughLeaks, $"leakCounter did not count enough leaks ({leakCounter} only)");
            }

            Assert.True(stackTraceOk);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void AllocateAndForget(int length, bool isGroup)
        {
            if (isGroup)
            {
                _ = Allocator.AllocateGroup<byte>(length, 1024);
            }
            else
            {
                _ = Allocator.Allocate<byte>(length);
            }
        }
    }
}
