// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

[Trait("Format", "Cr2")]
public sealed class SnapshotComparerTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "cr2-snapshots-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(this.directory))
        {
            Directory.Delete(this.directory, recursive: true);
        }
    }

    [Fact]
    public void Compare_PassesWhenOutputMatchesTheRegeneratedSnapshot()
    {
        RgbRaster output = Picture(40, 32, offset: 0);
        Assert.Equal(SnapshotOutcome.Regenerated, new SnapshotComparer(this.directory, regenerate: true).Compare("a", output).Outcome);

        SnapshotResult result = new SnapshotComparer(this.directory, regenerate: false).Compare("a", output);
        Assert.Equal(SnapshotOutcome.Matched, result.Outcome);
        Assert.Equal(0, result.MaxSampleDifference);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Compare_TheSnapshotIsA16BitEightTimesDownscaledPng()
    {
        new SnapshotComparer(this.directory, regenerate: true).Compare("a", Picture(40, 32, offset: 0));
        using Image<Rgb48> stored = Image.Load<Rgb48>(Path.Combine(this.directory, "a.png"));
        Assert.Equal((5, 4), (stored.Width, stored.Height));
        Assert.Equal(16, Image.Identify(Path.Combine(this.directory, "a.png")).PixelType.BitsPerPixel / 3);
    }

    [Fact]
    public void Compare_FailsWhenOutputChanges()
    {
        new SnapshotComparer(this.directory, regenerate: true).Compare("a", Picture(40, 32, offset: 0));

        SnapshotResult result = new SnapshotComparer(this.directory, regenerate: false).Compare("a", Picture(40, 32, offset: 500));
        Assert.Equal(SnapshotOutcome.Mismatched, result.Outcome);
        Assert.False(result.IsSuccess);
        Assert.InRange(result.MaxSampleDifference, 499, 501);
    }

    [Fact]
    public void Compare_ToleratesDifferencesUpToTheLimitOnly()
    {
        new SnapshotComparer(this.directory, regenerate: true).Compare("a", Picture(40, 32, offset: 0));

        Assert.True(new SnapshotComparer(this.directory, false, maxSampleDifference: 16).Compare("a", Picture(40, 32, offset: 16)).IsSuccess);
        Assert.False(new SnapshotComparer(this.directory, false, maxSampleDifference: 16).Compare("a", Picture(40, 32, offset: 17)).IsSuccess);
    }

    [Fact]
    public void Compare_FailsOnADifferentSize()
    {
        new SnapshotComparer(this.directory, regenerate: true).Compare("a", Picture(40, 32, offset: 0));
        Assert.Equal(SnapshotOutcome.Mismatched, new SnapshotComparer(this.directory, false).Compare("a", Picture(48, 32, offset: 0)).Outcome);
    }

    [Fact]
    public void Compare_FailsWithoutASnapshotUnlessRegenerating()
    {
        RgbRaster output = Picture(40, 32, offset: 0);
        Assert.Equal(SnapshotOutcome.Missing, new SnapshotComparer(this.directory, regenerate: false).Compare("none", output).Outcome);
        Assert.False(File.Exists(Path.Combine(this.directory, "none.png")));
    }

    [Fact]
    public void Regenerate_ReplacesAnOutdatedSnapshot()
    {
        new SnapshotComparer(this.directory, regenerate: true).Compare("a", Picture(40, 32, offset: 0));
        RgbRaster changed = Picture(40, 32, offset: 500);
        Assert.False(new SnapshotComparer(this.directory, false).Compare("a", changed).IsSuccess);

        new SnapshotComparer(this.directory, regenerate: true).Compare("a", changed);
        Assert.True(new SnapshotComparer(this.directory, false).Compare("a", changed).IsSuccess);
    }

    // Reads the real environment, so a CI run with the switch set fails here.
    [Fact]
    public void FromEnvironment_AcceptsTheEnvironmentOfThisRun() => Assert.NotNull(SnapshotComparer.FromEnvironment(this.directory));

    [Theory]
    [InlineData("true")]
    [InlineData("TRUE")]
    public void FromEnvironment_RegenerateUnderCi_Throws(string ci)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => SnapshotComparer.FromEnvironment(this.directory, Variables("1", ci)));

        Assert.Contains(SnapshotComparer.RegenerateVariable, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1", null, nameof(SnapshotOutcome.Regenerated))]
    [InlineData("1", "false", nameof(SnapshotOutcome.Regenerated))]
    [InlineData(null, "true", nameof(SnapshotOutcome.Missing))]
    [InlineData("0", "true", nameof(SnapshotOutcome.Missing))]
    public void FromEnvironment_OtherwiseFollowsTheSwitch(string regenerate, string ci, string expected)
    {
        SnapshotComparer comparer = SnapshotComparer.FromEnvironment(this.directory, Variables(regenerate, ci));

        Assert.Equal(expected, comparer.Compare("a", Picture(40, 32, offset: 0)).Outcome.ToString());
    }

    private static Func<string, string> Variables(string regenerate, string ci) =>
        name => name == SnapshotComparer.RegenerateVariable ? regenerate : name == "CI" ? ci : null;

    private static RgbRaster Picture(int width, int height, int offset)
    {
        var raster = new RgbRaster(width, height, new ushort[width * height * 3]);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                raster[y, x, RgbChannel.Red] = (ushort)((x * 1000) + offset);
                raster[y, x, RgbChannel.Green] = (ushort)((y * 1500) + offset);
                raster[y, x, RgbChannel.Blue] = (ushort)(20000 + offset);
            }
        }

        return raster;
    }
}
