// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// Compares our decoder's output with a committed snapshot: the output box-downscaled by 8 and stored as a
/// 16-bit PNG, so a snapshot stays small and the comparison tight.
/// </summary>
internal sealed class SnapshotComparer(string directory, bool regenerate, int maxSampleDifference = SnapshotComparer.DefaultMaxSampleDifference)
{
    public const string RegenerateVariable = "CR2_REGENERATE_SNAPSHOTS";

    public const int Downscale = 8;

    // 16 of 65535 is below one step of an 8-bit sample (257), so only a real change in output exceeds it.
    public const int DefaultMaxSampleDifference = 16;

    public static bool RegenerateRequested => Environment.GetEnvironmentVariable(RegenerateVariable) == "1";

    public static SnapshotComparer FromEnvironment(string directory) => new(directory, RegenerateRequested);

    public SnapshotResult Compare(string name, RgbRaster output)
    {
        string path = Path.Combine(directory, name + ".png");
        RgbRaster actual = output.BoxDownscale(Downscale);

        if (regenerate)
        {
            Directory.CreateDirectory(directory);
            using Image<Rgb48> image = actual.ToImage();
            image.SaveAsPng(path);
            return new SnapshotResult(SnapshotOutcome.Regenerated, 0, path);
        }

        if (!File.Exists(path))
        {
            return new SnapshotResult(SnapshotOutcome.Missing, 0, path);
        }

        using Image<Rgb48> stored = Image.Load<Rgb48>(path);
        RgbRaster expected = RgbRaster.FromImage(stored);
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            return new SnapshotResult(SnapshotOutcome.Mismatched, ushort.MaxValue, path);
        }

        int max = 0;
        for (int i = 0; i < expected.Samples.Length; i++)
        {
            max = Math.Max(max, Math.Abs(expected.Samples[i] - actual.Samples[i]));
        }

        return new SnapshotResult(max <= maxSampleDifference ? SnapshotOutcome.Matched : SnapshotOutcome.Mismatched, max, path);
    }
}
