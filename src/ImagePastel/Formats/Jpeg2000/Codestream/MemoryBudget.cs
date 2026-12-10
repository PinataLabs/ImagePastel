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

    /// <summary>Gets the bytes that remain, to hand to <see cref="ReleaseTo"/> later.</summary>
    public long Mark() => this.remaining;

    /// <summary>Releases everything charged since <see cref="Mark"/> returned <paramref name="mark"/>.</summary>
    public void ReleaseTo(long mark) => this.remaining = mark;

    /// <summary>Charges an array of <paramref name="count"/> elements, and rejects one that the runtime cannot hold.</summary>
    public void ChargeArray(long count, int elementSize)
    {
        if (count > MaxArrayLength)
        {
            throw new InvalidMemoryOperationException("Decoding the JPEG 2000 codestream needs an array larger than the runtime can hold.");
        }

        this.Charge(count * elementSize);
    }

    public T[] Allocate<T>(long count, int elementSize)
    {
        this.ChargeArray(count, elementSize);
        return new T[count];
    }
}
