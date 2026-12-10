// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>
/// Decodes damaged copies of every codestream fixture. A PDF can embed any bytes as a codestream, so the
/// decoder must answer each with one of its documented exceptions, or with an image, and do so quickly.
/// </summary>
[Trait("Format", "Jpeg2000")]
public class Jpeg2000HostileInputTests
{
    private const int Seed = 395;
    private const int HeaderRegion = 160;
    private static readonly TimeSpan DecodeTimeLimit = TimeSpan.FromSeconds(5);

    public static TheoryData<string> Codestreams
    {
        get
        {
            TheoryData<string> data = [];
            foreach (Jpeg2000Fixtures.Fixture fixture in Jpeg2000Fixtures.All.Where(f => !f.IsJp2))
            {
                data.Add(fixture.Name);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Codestreams))]
    public void Decode_DamagedCodestream_ThrowsOnlyDocumentedExceptions(string name)
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes(name);
        Random random = new(Seed + name.Sum(c => c));

        foreach ((string damage, byte[] codestream) in Damage(original, random))
        {
            DecodeOrFail(name, damage, codestream);
        }
    }

    [Fact]
    public void Decode_TruncatedAtManyLengths_ThrowsOnlyDocumentedExceptions()
    {
        // The headers end before byte 200. Past them, every seventh length still cuts each packet somewhere.
        byte[] original = Jpeg2000Fixtures.ReadBytes("gray_default.j2k");
        for (int length = 0; length < original.Length; length += length < 200 ? 1 : 7)
        {
            DecodeOrFail("gray_default.j2k", $"truncated to {length}", original.AsSpan(0, length).ToArray());
        }
    }

    private static IEnumerable<(string Damage, byte[] Codestream)> Damage(byte[] original, Random random)
    {
        for (int i = 0; i < 6; i++)
        {
            // Half of the cuts fall in the headers, where every marker segment is a chance to read past the end.
            int length = random.Next(i % 2 == 0 ? Math.Min(HeaderRegion, original.Length) : original.Length);
            yield return ($"truncated to {length}", original.AsSpan(0, length).ToArray());
        }

        for (int i = 0; i < 10; i++)
        {
            byte[] codestream = (byte[])original.Clone();
            int offset = random.Next(2, i % 2 == 0 ? Math.Min(HeaderRegion, original.Length) : original.Length);
            byte value = (byte)random.Next(256);
            codestream[offset] = value;
            yield return ($"byte {offset} set to {value:X2}", codestream);
        }

        for (int i = 0; i < 4; i++)
        {
            byte[] codestream = (byte[])original.Clone();
            int offset = random.Next(2, original.Length);
            int bit = random.Next(8);
            codestream[offset] ^= (byte)(1 << bit);
            yield return ($"bit {bit} of byte {offset} flipped", codestream);
        }

        foreach ((int marker, int offset) in Jpeg2000CodestreamBuilder.HeaderMarkers(original))
        {
            if (marker is Jpeg2000CodestreamBuilder.Soc or Jpeg2000CodestreamBuilder.Sod)
            {
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(original.AsSpan(offset + 2));
            int[] lengths = [0, 1, 2, length - 1, length + 1, length + 7, 0xFFFF];
            int corrupt = lengths[random.Next(lengths.Length)];
            byte[] codestream = (byte[])original.Clone();
            BinaryPrimitives.WriteUInt16BigEndian(codestream.AsSpan(offset + 2), (ushort)corrupt);
            yield return ($"length of marker {marker:X4} at {offset} set to {corrupt}", codestream);
        }

        int startOfTile = Jpeg2000CodestreamBuilder.OffsetOf(original, Jpeg2000CodestreamBuilder.Sot);
        foreach (uint tilePartLength in new uint[] { 0, 13, 0xFFFFFFFF })
        {
            byte[] codestream = (byte[])original.Clone();
            BinaryPrimitives.WriteUInt32BigEndian(codestream.AsSpan(startOfTile + 6), tilePartLength);
            yield return ($"Psot set to {tilePartLength}", codestream);
        }
    }

    private static void DecodeOrFail(string name, string damage, byte[] codestream)
    {
        // The limits keep a damaged size header from costing more than a few megabytes.
        Jpeg2000RawDecoderOptions options = new() { MaxSamples = 1 << 20, MaxMemoryBytes = 64 * 1024 * 1024 };
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(DecodeTimeLimit);
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            Jpeg2000RawImage image = Jpeg2000RawDecoder.DecodeCodestream(codestream, options, timeout.Token);
            AssertSamplesAreInRange(name, damage, image);
        }
        catch (Exception exception) when (exception is InvalidImageContentException or NotSupportedException or InvalidMemoryOperationException)
        {
        }
        catch (Exception exception) when (exception is not Xunit.Sdk.XunitException)
        {
            Assert.Fail($"{name}, {damage}: {exception}");
        }

        Assert.True(stopwatch.Elapsed < DecodeTimeLimit, $"{name}, {damage}: the decode took {stopwatch.Elapsed}.");
    }

    private static void AssertSamplesAreInRange(string name, string damage, Jpeg2000RawImage image)
    {
        foreach (Jpeg2000Component component in image.Components)
        {
            int min = component.IsSigned ? -(1 << (component.BitDepth - 1)) : 0;
            int max = min + (1 << component.BitDepth) - 1;
            Assert.Equal(component.Width * component.Height, component.Samples.Length);
            foreach (int sample in component.Samples.Span)
            {
                if (sample < min || sample > max)
                {
                    Assert.Fail($"{name}, {damage}: a decoded sample is {sample}, outside {min} to {max}.");
                }
            }
        }
    }
}
