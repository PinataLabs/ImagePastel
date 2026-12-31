// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.Icc;

/// <summary>
/// Tags of <c>multiProcessElementsType</c> (ICC.1:2022, 10.16) in complete profiles.
/// </summary>
[Trait("Profile", "Icc")]
public class IccMultiProcessElementsTests
{
    // A D2B0 tag that Little CMS 2.20 (liblcms2) wrote from made-up values: a curve set with every type of segment, a
    // matrix from 3 to 4 channels, a CLUT from 4 to 3 channels and a matrix from 3 to 3 channels.
    private static readonly byte[] LittleCmsTag = Convert.FromBase64String(
        "bXBldAAAAAAAAwADAAAABAAAADAAAAEEAAABNAAAAEwAAAGAAAAA3AAAAlwAAAA8Y3ZzdAAAAAAAAwADAAAAJAAAAGgAAACMAAAATAAAANgAAA"
        + "AsY3VyZgAAAAAAAwAAAAAAAD+AAABwYXJmAAAAAAAAAAA/gAAAAAAAAAAAAAAAAAAAc2FtZgAAAAAAAAAEPYAAAD6AAAA/EAAAP4AAAHBhcmYA"
        + "AAAAAAAAAD+AAAA/gAAAAAAAAAAAAABjdXJmAAAAAAACAAA/AAAAcGFyZgAAAAAAAAAAQAzMzT+AAAAAAAAAAAAAAHBhcmYAAAAAAAEAAD+AAA"
        + "A/AAAAP4AAAD+AAAA9zMzNY3VyZgAAAAAAAQAAcGFyZgAAAAAAAgAAP4AAAEAAAAA/gAAAAAAAAL+AAABtYXRmAAAAAAADAAQ/gAAAAAAAAAAA"
        + "AAAAAAAAP4AAAAAAAAAAAAAAAAAAAD+AAAA+TMzNPpmZmj7MzM0AAAAAPCPXCjyj1wo89cKPY2x1dAAAAAAABAADAgICAgAAAAAAAAAAAAAAAA"
        + "AAAAA+ZznOPuc5zj8ta1s/ZznOPgQhCD61rWs/FKUpP05znT0EIQg+hCEIPve97z81rWs/b3vfPiUpSj7GMYw/HOc6P1a1rT2EIQg+lKUpPwQh"
        + "CD8973w/d73vPkYxjD7Wta0/JSlKP173vj3GMYw+pSlKPwxjGT9GMYwAAAAAPmc5zj7nOc4/LWtbP2c5zj4EIQg+ta1rPxSlKT9Oc509BCEIPo"
        + "QhCD73ve8/Na1rP2973z4lKUo+xjGMPxznOm1hdGYAAAAAAAMAAz7MzM0+mZmaPczMzT5MzM0/MzMzPXXCjzwj1wo9zMzNPzMzMwAAAAAAAAAA"
        + "AAAAAA==");

    [Fact]
    public void Entries_TagFromLittleCms_HasTheValuesItWasWrittenWith()
    {
        IccProfile profile = AddTags(IccProfileFactory.CreateSrgb(), LittleCmsTag, "D2B0");

        Assert.True(profile.TryGetTag(IccProfileTag.DToB0, out IccMultiProcessElementsTagDataEntry tag));
        Assert.Equal((3, 3), (tag.InputChannelCount, tag.OutputChannelCount));
        Assert.Equal(4, tag.Data.Length);

        IccCurveSegment[] first =
        [
            new IccFormulaCurveElement(IccFormulaCurveType.Type1, 1, 0, 0, 0, 0, 0),
            new IccSampledCurveElement([0.0625F, 0.25F, 0.5625F, 1]),
            new IccFormulaCurveElement(IccFormulaCurveType.Type1, 1, 1, 0, 0, 0, 0)
        ];
        IccCurveSegment[] second =
        [
            new IccFormulaCurveElement(IccFormulaCurveType.Type1, 2.2F, 1, 0, 0, 0, 0),
            new IccFormulaCurveElement(IccFormulaCurveType.Type2, 1, 0.5F, 1, 1, 0.1F, 0)
        ];
        IccCurveSegment[] third = [new IccFormulaCurveElement(IccFormulaCurveType.Type3, 0, 1, 2, 1, 0, -1)];
        IccOneDimensionalCurve[] curves = Assert.IsType<IccCurveSetProcessElement>(tag.Data[0]).Curves;
        Assert.Equal([new([0, 1], first), new([0.5F], second), new([], third)], curves);

        IccMatrixProcessElement matrix = Assert.IsType<IccMatrixProcessElement>(tag.Data[1]);
        Assert.Equal((3, 4), (matrix.InputChannelCount, matrix.OutputChannelCount));
        Assert.Equal([1, 0, 0, 0.2F, 0, 1, 0, 0.3F, 0, 0, 1, 0.4F], matrix.MatrixIxO.Data);
        Assert.Equal([0, 0.01F, 0.02F, 0.03F], matrix.MatrixOx1);

        IccClut clut = Assert.IsType<IccClutProcessElement>(tag.Data[2]).ClutValue;
        Assert.Equal([2, 2, 2, 2], clut.GridPointCount);
        Assert.Equal(Enumerable.Range(0, 48).Select(i => ((i * 7) % 31) / 31F), clut.Values.SelectMany(v => v));
        Assert.Equal((3, 3), (tag.Data[3].InputChannelCount, tag.Data[3].OutputChannelCount));
    }

    [Fact]
    public void WriteTagDataEntry_GivesTheBytesOfLittleCms()
    {
        IccProfile profile = AddTags(IccProfileFactory.CreateSrgb(), LittleCmsTag, "D2B0");
        profile.TryGetTag(IccProfileTag.DToB0, out IccTagDataEntry tag);

        using IccDataWriter writer = new();
        writer.WriteTagDataEntry(tag);

        Assert.Equal(LittleCmsTag, writer.GetData());
    }

    [Fact]
    public void Entries_TagPerIntent_AreFoundByTheirOwnSignature()
    {
        string[] signatures = ["D2B0", "D2B1", "D2B2", "D2B3", "B2D0", "B2D1", "B2D2", "B2D3"];
        IccProfileTag[] tags =
        [
            IccProfileTag.DToB0, IccProfileTag.DToB1, IccProfileTag.DToB2, IccProfileTag.DToB3,
            IccProfileTag.BToD0, IccProfileTag.BToD1, IccProfileTag.BToD2, IccProfileTag.BToD3
        ];
        IccProfile profile = AddTags(IccProfileFactory.CreateSrgb(), LittleCmsTag, signatures);

        Assert.Equal(signatures.Select(s => BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(s))), tags.Select(t => (uint)t));
        Assert.All(tags, t => Assert.True(profile.TryGetTag(t, out IccMultiProcessElementsTagDataEntry _), t.ToString()));
    }

    [Fact]
    public void DeepClone_AndSave_KeepTheTags()
    {
        IccProfile profile = AddTags(IccProfileFactory.CreateDisplayP3(), LittleCmsTag, "D2B0", "B2D0");
        IccTagDataEntry[] entries = profile.Entries;

        IccProfile clone = profile.DeepClone();
        using Image<Rgb24> image = new(1, 1);
        image.Metadata.IccProfile = profile;
        using MemoryStream stream = new();
        image.Save(stream, new PngEncoder());
        using Image saved = Image.Load(stream.ToArray());

        Assert.Equal(entries, clone.Entries);
        Assert.Equal(profile.ToByteArray(), saved.Metadata.IccProfile.ToByteArray());
        Assert.Equal(entries, saved.Metadata.IccProfile.Entries);
    }

    // ICC.1:2022, 8.10.2 a) and 10.16.1: an engine that does not support the elements uses the other tags. Version 5
    // profiles can have the elements in A2Bn and B2An tags too.
    [Theory]
    [InlineData(IccRenderingIntent.Perceptual)]
    [InlineData(IccRenderingIntent.MediaRelativeColorimetric)]
    [InlineData(IccRenderingIntent.Saturation)]
    [InlineData(IccRenderingIntent.AbsoluteColorimetric)]
    public void Transform_ProfileWithMultiProcessElements_UsesTheOtherTags(IccRenderingIntent intent)
    {
        IccProfile plain = IccProfileFactory.CreateDisplayP3();
        IccProfile profile = AddTags(plain, LittleCmsTag, "D2B0", "D2B1", "D2B2", "D2B3", "B2D0", "B2D1", "B2D2", "B2D3", "A2B0", "A2B1", "B2A0", "B2A1");
        IccColorTransformOptions options = new() { RenderingIntent = intent };
        Assert.Equal(12, profile.Entries.Count(e => e is IccMultiProcessElementsTagDataEntry));

        Assert.Equal(Transform(new IccColorTransform(plain, null, options)), Transform(new IccColorTransform(profile, null, options)));
        Assert.Equal(Transform(new IccColorTransform(null, plain, options)), Transform(new IccColorTransform(null, profile, options)));
    }

    [Fact]
    public void Transform_CmykProfileWithMultiProcessElements_UsesTheLookupTables()
    {
        IccProfile plain = new(File.ReadAllBytes(TestFile.GetInputFileFullPath(TestImages.Icc.TiffCmykTestProfile)));
        IccProfile profile = AddTags(plain, LittleCmsTag, "D2B0", "B2D0");

        Assert.Equal(Transform(new IccColorTransform(plain, null)), Transform(new IccColorTransform(profile, null)));
    }

    [Fact]
    public void Decode_ProfileWithMultiProcessElements_ConvertsTheImage()
    {
        IccProfile profile = AddTags(IccProfileFactory.CreateAdobeRgbCompatible(), LittleCmsTag, "D2B0", "B2D0");
        using Image<Rgb24> source = new(1, 1, new Rgb24(128, 64, 32));
        source.Metadata.IccProfile = profile;
        using MemoryStream stream = new();
        source.Save(stream, new PngEncoder());

        using Image<Rgb24> image = Image.Load<Rgb24>(stream.ToArray(), new PngDecoder { ColorProfileConversion = ColorProfileConversion.ToSrgb });

        // transicc: Adobe RGB (128, 64, 32) -> sRGB 146.1484 61.7724 23.4316.
        Assert.Equal(new Rgb24(146, 62, 23), image[0, 0]);
        Assert.Null(image.Metadata.IccProfile);
    }

    [Fact]
    public void IsSrgb_IgnoresMultiProcessElements()
        => Assert.True(AddTags(IccProfileFactory.CreateSrgb(), LittleCmsTag, "D2B0", "A2B0").IsSrgb());

    // The offsets are those of LittleCmsTag: the curve set starts at 48, and its first curve at 84.
    [Theory]
    [InlineData("channels of the tag", 11, 4)]
    [InlineData("offset of the first element", 16, 0x7F)]
    [InlineData("offset of the first element, as a negative number", 16, 0xFF)]
    [InlineData("signature of an element", 48, (byte)'x')]
    [InlineData("output channels of the curve set", 59, 4)]
    [InlineData("offset of the first curve", 60, 0x7F)]
    [InlineData("signature of a curve", 84, (byte)'x')]
    [InlineData("no segments", 93, 0)]
    [InlineData("signature of a segment", 104, (byte)'x')]
    [InlineData("function type", 113, 3)]
    [InlineData("number of samples", 140, 0x7F)]
    public void Entries_DamagedElement_DropsOnlyThatTag(string damage, int offset, byte value)
    {
        IccProfile plain = IccProfileFactory.CreateDisplayP3();
        byte[] tag = LittleCmsTag.ToArray();
        Assert.NotEqual(value, tag[offset]);
        tag[offset] = value;

        IccProfile profile = AddTags(plain, tag, "D2B0");

        Assert.True(profile.Entries.Length == plain.Entries.Length, damage);
        Assert.Equal(Transform(new IccColorTransform(plain, null)), Transform(new IccColorTransform(profile, null)));
    }

    private static Vector4[] Transform(IccColorTransform transform)
    {
        Vector4[] colors = [new(0, 0, 0, 1), new(0.5F, 0.25F, 0.125F, 1), new(0.1F, 0.9F, 0.4F, 1), new(1, 1, 1, 1)];
        transform.Transform(colors);
        return colors;
    }

    // Adds tags that share one block of data in front of the tags of a profile.
    private static IccProfile AddTags(IccProfile profile, byte[] tag, params string[] signatures)
    {
        byte[] data = IccTestDataSharedReads.AddTags(profile.ToByteArray(), tag, new int[signatures.Length]);
        for (int i = 0; i < signatures.Length; i++)
        {
            Encoding.ASCII.GetBytes(signatures[i], data.AsSpan(132 + (i * 12)));
        }

        return new IccProfile(data);
    }
}
