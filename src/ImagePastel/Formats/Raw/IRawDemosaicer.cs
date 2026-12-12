// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// Fills in the two channels a photosite did not measure. It sits between levels and white balance on one side
/// and the colour matrix on the other.
/// </summary>
internal interface IRawDemosaicer
{
    /// <summary>
    /// Completes the planes in place. The planes must be at least 2x2, so that a mirrored read always finds a
    /// photosite of the right colour.
    /// </summary>
    /// <param name="planes">
    /// The planes, holding each photosite's measured value in the plane of its colour. An implementation reads
    /// only these planes and mirrors at their edges.
    /// </param>
    /// <param name="pattern">The CFA pattern, named from the top-left pixel of the planes.</param>
    /// <param name="allocator">The allocator for scratch memory, whose limits apply.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <exception cref="ArgumentException">The planes are smaller than 2x2.</exception>
    /// <exception cref="InvalidMemoryOperationException">The scratch memory is too large to allocate.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    void Demosaic(RawRgbPlanes planes, CfaPattern pattern, MemoryAllocator allocator, CancellationToken cancellationToken);
}
