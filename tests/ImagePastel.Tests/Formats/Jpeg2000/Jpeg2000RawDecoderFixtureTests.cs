// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>
/// Decodes every fixture with <see cref="Jpeg2000RawDecoder"/> and compares each component with OpenJPEG's.
/// Reversible fixtures match exactly; irreversible ones within the manifest's tolerance, as OpenJPEG's 9/7
/// arithmetic rounds differently.
/// </summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000RawDecoderFixtureTests
{
    public static TheoryData<string, int> Cases => Jpeg2000Fixtures.Cases();

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decode_MatchesOpenJpeg(string name, int reduce)
    {
        Jpeg2000Fixtures.Fixture fixture = Jpeg2000Fixtures.Get(name);
        byte[] bytes = Jpeg2000Fixtures.ReadBytes(name);
        Jpeg2000RawDecoderOptions options = new() { DiscardLevels = reduce };

        Jpeg2000RawImage image = fixture.IsJp2
            ? Jpeg2000RawDecoder.DecodeJp2(bytes, options, TestContext.Current.CancellationToken)
            : Jpeg2000RawDecoder.DecodeCodestream(bytes, options, TestContext.Current.CancellationToken);

        Jpeg2000Fixtures.Pgx[] expected = fixture.ReadReferences(reduce).ToArray();
        Assert.Equal(expected.Length, image.Components.Count);
        for (int c = 0; c < expected.Length; c++)
        {
            Jpeg2000Component actual = image.Components[c];
            Jpeg2000Fixtures.Pgx reference = expected[c];
            Assert.Equal((reference.Width, reference.Height), (actual.Width, actual.Height));
            Assert.Equal(reference.BitDepth, actual.BitDepth);
            Assert.Equal(reference.IsSigned, actual.IsSigned);

            ReadOnlySpan<int> samples = actual.Samples.Span;
            int worst = 0;
            int worstIndex = -1;
            for (int i = 0; i < samples.Length; i++)
            {
                int difference = Math.Abs(samples[i] - reference.Samples[i]);
                if (difference > worst)
                {
                    worst = difference;
                    worstIndex = i;
                }
            }

            Assert.True(
                worst <= fixture.Tolerance,
                $"component {c}: sample {worstIndex} (x {worstIndex % Math.Max(1, actual.Width)}, y {worstIndex / Math.Max(1, actual.Width)}) is {worst} from OpenJPEG; tolerance {fixture.Tolerance}");
        }
    }
}
