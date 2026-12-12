// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Threading;

namespace PinataLabs.ImagePastel.Formats.Raw;

/// <summary>
/// Fills in the two channels a photosite did not measure. It sits between levels and white balance on one side
/// and the colour matrix on the other.
/// </summary>
internal interface IRawDemosaicer
{
    /// <summary>
    /// Completes the planes in place.
    /// </summary>
    /// <param name="planes">
    /// The planes, holding each photosite's measured value in the plane of its colour. An implementation reads
    /// only these planes and mirrors at their edges.
    /// </param>
    /// <param name="pattern">The CFA pattern, named from the top-left pixel of the planes.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    void Demosaic(RawRgbPlanes planes, CfaPattern pattern, CancellationToken cancellationToken);
}
