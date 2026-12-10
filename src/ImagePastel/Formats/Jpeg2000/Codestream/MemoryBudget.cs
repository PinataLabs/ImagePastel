// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;

/// <summary>
/// The bytes the decoder may still allocate. Each large allocation is charged before it is made, so a header
/// that declares a huge structure fails before any memory is committed.
/// </summary>
internal sealed class MemoryBudget
{
    private const int MaxArrayLength = 0x7FFFFFC7;

    private long remaining;

    public MemoryBudget(long bytes) => this.remaining = bytes;

    public void Charge(long bytes)
    {
        if (bytes > this.remaining)
        {
            throw new InvalidMemoryOperationException("Decoding the JPEG 2000 codestream needs more memory than Jpeg2000RawDecoderOptions.MaxMemoryBytes allows.");
        }

        this.remaining -= bytes;
    }

    public void Release(long bytes) => this.remaining += bytes;

    public T[] Allocate<T>(long count, int elementSize)
    {
        if (count > MaxArrayLength)
        {
            throw new InvalidMemoryOperationException("Decoding the JPEG 2000 codestream needs an array larger than the runtime can hold.");
        }

        this.Charge(count * elementSize);
        return new T[count];
    }
}
