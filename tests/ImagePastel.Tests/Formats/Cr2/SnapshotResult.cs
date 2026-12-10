// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

internal readonly record struct SnapshotResult(SnapshotOutcome Outcome, int MaxSampleDifference, string Path)
{
    public bool IsSuccess => this.Outcome is SnapshotOutcome.Matched or SnapshotOutcome.Regenerated;

    public override string ToString() => this.Outcome switch
    {
        SnapshotOutcome.Matched => $"{this.Path} matched (max sample difference {this.MaxSampleDifference}).",
        SnapshotOutcome.Mismatched => $"{this.Path} differs (max sample difference {this.MaxSampleDifference}). Set {SnapshotComparer.RegenerateVariable}=1 to accept the new output.",
        SnapshotOutcome.Missing => $"{this.Path} does not exist. Set {SnapshotComparer.RegenerateVariable}=1 to create it.",
        _ => $"{this.Path} regenerated.",
    };
}
