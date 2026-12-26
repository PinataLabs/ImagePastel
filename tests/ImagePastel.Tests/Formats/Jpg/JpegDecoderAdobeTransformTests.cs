// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

/// <summary>
/// With three components in a DCT frame, the transform of an Adobe marker is RGB if it is 0 and YCbCr if not, whatever the component
/// ids and the JFIF marker say. ImageMagick 7.1.2 and Pillow 13.0 decode the files here to the same colors, except those
/// with transform 0 and a JFIF marker: there they follow the JFIF marker, and this decoder follows the Adobe marker.
/// </summary>
[Trait("Format", "Jpg")]
public class JpegDecoderAdobeTransformTests
{
    private const int Size = 16;

    private static readonly Rgb24 Color = new(200, 60, 30);

    private static readonly byte[] Jfif = { 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 };

    public static TheoryData<byte, byte[], bool> ThreeComponents
    {
        get
        {
            var data = new TheoryData<byte, byte[], bool>();
            foreach (byte transform in new byte[] { 0, 1, 2, 3 })
            {
                foreach (byte[] ids in new[] { new byte[] { 1, 2, 3 }, new byte[] { 10, 11, 12 }, new[] { (byte)'R', (byte)'G', (byte)'B' } })
                {
                    data.Add(transform, ids, false);
                    data.Add(transform, ids, true);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(ThreeComponents))]
    public void Decode_ThreeComponents_TransformGivesTheColorSpace(byte transform, byte[] ids, bool jfif)
    {
        JpegColorType[] colorTypes = transform == 0
            ? new[] { JpegColorType.Rgb }
            : new[] { JpegColorType.YCbCrRatio444, JpegColorType.YCbCrRatio420 };
        foreach (JpegColorType colorType in colorTypes)
        {
            byte[] jpeg = Build(transform, ids, jfif, colorType);

            using Image<Rgb24> image = Image.Load<Rgb24>(jpeg);
            Assert.Equal(colorType, image.Metadata.GetJpegMetadata().ColorType);
            Assert.Equal(colorType, Image.Identify(jpeg).Metadata.GetJpegMetadata().ColorType);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    AssertColor(image[x, y]);
                }
            }

            JpegRawImage raw = JpegRawDecoder.Decode(jpeg, null, TestContext.Current.CancellationToken);
            Assert.True(raw.HasAdobeMarker);
            Assert.Equal(transform, raw.AdobeTransform);
            Assert.Equal(transform == 0 ? 0 : 1, raw.ColorTransform);
            Assert.Equal(3, raw.ComponentCount);
            ReadOnlySpan<byte> samples = raw.Samples.Span;
            Assert.Equal(Size * Size * 3, samples.Length);
            for (int i = 0; i < samples.Length; i += 3)
            {
                AssertColor(new Rgb24(samples[i], samples[i + 1], samples[i + 2]));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Decode_FourComponents_TransformGivesTheColorSpace(byte transform)
    {
        byte[] jpeg = FourComponents(transform);

        JpegRawImage raw = JpegRawDecoder.Decode(jpeg, null, TestContext.Current.CancellationToken);

        Assert.Equal(4, raw.ComponentCount);
        Assert.Equal(transform, raw.ColorTransform);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Decode_FourComponentsWithAnotherTransform_ThrowsNotSupportedException(byte transform)
    {
        byte[] jpeg = FourComponents(transform);

        Assert.Throws<NotSupportedException>(() => Image.Load<Rgb24>(jpeg));
        Assert.Throws<NotSupportedException>(() => JpegRawDecoder.Decode(jpeg, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Decode_CutOrDamagedFile_ThrowsOnlyInvalidImageContentException()
    {
        byte[] jpeg = Build(2, new byte[] { 10, 11, 12 }, jfif: false, JpegColorType.YCbCrRatio420);
        for (int length = 20; length < jpeg.Length; length++)
        {
            AssertLoadsOrThrowsInvalidImageContent(jpeg.Take(length).ToArray());
        }

        // The Adobe marker and the frame header come first, so this damages their fields, but leaves their sizes.
        int frame = Array.FindIndex(jpeg, 2, b => b == 0xC0);
        foreach (int offset in new[] { 7, 12, 17, frame + 9, frame + 11, frame + 12, frame + 14 })
        {
            foreach (byte value in new byte[] { 0, 1, 0x11, 0x44, 0xFF })
            {
                byte[] damaged = (byte[])jpeg.Clone();
                damaged[offset] = value;
                AssertLoadsOrThrowsInvalidImageContent(damaged);
            }
        }
    }

    private static void AssertLoadsOrThrowsInvalidImageContent(byte[] jpeg)
    {
        try
        {
            using Image<Rgb24> image = Image.Load<Rgb24>(jpeg);
        }
        catch (InvalidImageContentException)
        {
        }
    }

    private static void AssertColor(Rgb24 actual)
    {
        Assert.InRange(actual.R - Color.R, -3, 3);
        Assert.InRange(actual.G - Color.G, -3, 3);
        Assert.InRange(actual.B - Color.B, -3, 3);
    }

    private static byte[] FourComponents(byte transform)
    {
        byte[] jpeg = (byte[])TestFile.Create(TestImages.Jpeg.Baseline.MultiScanBaselineCMYK).Bytes.Clone();
        int adobe = jpeg.AsSpan().IndexOf(new byte[] { 0xFF, 0xEE, 0, 14 });
        Assert.Equal(2, jpeg[adobe + 15]);
        jpeg[adobe + 15] = transform;
        return jpeg;
    }

    private static byte[] Build(byte transform, byte[] ids, bool jfif, JpegColorType colorType)
    {
        using var image = new Image<Rgb24>(Size, Size, Color);
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder { ColorType = colorType, Quality = 100 });
        byte[] encoded = stream.ToArray();

        var jpeg = new List<byte> { 0xFF, 0xD8 };
        jpeg.AddRange(new byte[] { 0xFF, 0xEE, 0, 14, (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, transform });
        if (jfif)
        {
            jpeg.AddRange(Jfif);
        }

        int offset = 2;
        while (offset < encoded.Length)
        {
            byte marker = encoded[offset + 1];
            int length = 2 + (encoded[offset + 2] << 8) + encoded[offset + 3];
            byte[] segment = encoded.Skip(offset).Take(marker == 0xDA ? encoded.Length : length).ToArray();
            for (int i = 0; i < 3; i++)
            {
                if (marker == 0xC0)
                {
                    segment[10 + (3 * i)] = ids[i];
                }
                else if (marker == 0xDA)
                {
                    segment[5 + (2 * i)] = ids[i];
                }
            }

            if (marker is not (0xE0 or 0xEE))
            {
                jpeg.AddRange(segment);
            }

            offset += segment.Length;
        }

        return jpeg.ToArray();
    }
}
