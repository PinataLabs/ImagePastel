// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.Memory.Internals;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Memory.Allocators;

public class SharedArrayPoolBufferTests
{
    [Fact]
    public void AllocatesArrayPoolArray()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();

        static void RunTest()
        {
            using var listener = new SharedArrayPoolListener();
            byte[] array;
            using (var buffer = new SharedArrayPoolBuffer<byte>(900))
            {
                Assert.Equal(900, buffer.GetSpan().Length);
                buffer.GetSpan().Fill(42);
                array = buffer.Array;
            }

            byte[] expected = Enumerable.Repeat((byte)42, 900).ToArray();

            Assert.True(expected.AsSpan().SequenceEqual(array.AsSpan(0, 900)));
            Assert.True(listener.WasRented(array));
            Assert.True(listener.WasReturned(array));
        }
    }

    [Fact]
    public void OutstandingReferences_RetainArrays()
    {
        RemoteExecutorRunner.Invoke(RunTest).Dispose();

        static void RunTest()
        {
            using var listener = new SharedArrayPoolListener();
            var buffer = new SharedArrayPoolBuffer<byte>(900);
            byte[] array = buffer.Array;
            Span<byte> span = buffer.GetSpan();

            buffer.AddRef();
            ((IDisposable)buffer).Dispose();
            span.Fill(42);
            Assert.False(listener.WasReturned(array));

            buffer.ReleaseRef();
            byte[] expected = Enumerable.Repeat((byte)42, 900).ToArray();
            Assert.True(expected.AsSpan().SequenceEqual(array.AsSpan(0, 900)));
            Assert.True(listener.WasReturned(array));
        }
    }
}
