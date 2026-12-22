// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

internal sealed class SnapshotComparer(string directory, bool regenerate, int maxSampleDifference = SnapshotComparer.DefaultMaxSampleDifference)
{
    public const string RegenerateVariable = "CR2_REGENERATE_SNAPSHOTS";

    public const int Downscale = 8;

    public const int DefaultMaxSampleDifference = EightBitStep / 16;

    private const int EightBitStep = 257;

    public static SnapshotComparer FromEnvironment(string directory) => FromEnvironment(directory, Environment.GetEnvironmentVariable);

    internal static SnapshotComparer FromEnvironment(string directory, Func<string, string> getVariable)
    {
        bool regenerate = getVariable(RegenerateVariable) == "1";

        // A regenerated snapshot passes whatever the output is, so CI would test nothing.
        if (regenerate && string.Equals(getVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"{RegenerateVariable}=1 must not be set in CI. Regenerate snapshots locally and commit them.");
        }

        return new SnapshotComparer(directory, regenerate);
    }

    public SnapshotResult Compare(string name, RgbRaster output)
    {
        string path = Path.Combine(directory, name + ".png");
        RgbRaster actual = output.BoxDownscaleWholeBlocks(Downscale);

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
