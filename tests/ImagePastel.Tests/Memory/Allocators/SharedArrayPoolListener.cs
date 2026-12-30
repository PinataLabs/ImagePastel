// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Runtime.CompilerServices;

namespace PinataLabs.ImagePastel.Tests.Memory.Allocators;

/// <summary>
/// Records which arrays <see cref="ArrayPool{T}.Shared"/> rents out and gets back.
/// </summary>
/// <remarks>
/// Under high memory load, the shared pool can drop a returned array in any gen-2 GC. A test that rents again
/// and expects the same array can thus fail at random, but the pool reports each return.
/// </remarks>
internal sealed class SharedArrayPoolListener : EventListener
{
    private readonly ConcurrentQueue<(string Name, int ArrayId)> events = new();

    public bool WasRented(byte[] array) => this.Contains("BufferRented", array);

    public bool WasReturned(byte[] array) => this.Contains("BufferReturned", array);

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
        {
            this.EnableEvents(eventSource, EventLevel.Verbose);
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        // The payload is the array id, the array size and the pool id. The ids are hash codes.
        if (eventData.EventName is "BufferRented" or "BufferReturned"
            && (int)eventData.Payload[2] == ArrayPool<byte>.Shared.GetHashCode())
        {
            this.events.Enqueue((eventData.EventName, (int)eventData.Payload[0]));
        }
    }

    private bool Contains(string name, byte[] array) => this.events.Contains((name, RuntimeHelpers.GetHashCode(array)));
}
