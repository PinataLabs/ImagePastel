// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using PinataLabs.ImagePastel.Formats.Jpeg2000;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Jp2;
using Xunit;
using static PinataLabs.ImagePastel.Tests.Formats.Jpeg2000.Jp2BoxWriter;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

[Trait("Format", "Jpeg2000")]
public class Jp2FileReaderTests
{
    private static readonly byte[] Stream = [0xFF, 0x4F, 0xFF, 0x51, 1, 2, 3];

    private static byte[] File(byte[] header, byte[] codestreamBox, params byte[][] extra)
        => Concat(Signature(), FileType(), header, Concat(extra), codestreamBox);

    private static byte[] SimpleHeader(params byte[][] boxes) => Header(ImageHeader(4, 4, 3), Concat(boxes));

    [Fact]
    public void Read_FindsTheCodestreamAndTheColour()
    {
        byte[] file = File(SimpleHeader(EnumeratedColor(16)), Codestream(Stream));

        Jp2File jp2 = Jp2FileReader.Read(file);

        Assert.Equal(file.Length - Stream.Length, jp2.CodestreamOffset);
        Assert.Equal(Stream.Length, jp2.CodestreamLength);
        Jpeg2000ColorSpecification color = Assert.Single(jp2.ColorMetadata.ColorSpecifications);
        Assert.Equal(Jpeg2000ColorMethod.Enumerated, color.Method);
        Assert.Equal(16u, color.EnumeratedColorSpace);
        Assert.Null(jp2.ColorMetadata.Palette);
        Assert.Empty(jp2.ColorMetadata.ComponentMappings);
        Assert.Empty(jp2.ColorMetadata.ChannelDefinitions);
    }

    [Fact]
    public void Read_HandlesExtendedLengthBoxes()
    {
        byte[] file = Concat(
            Signature(),
            FileType(),
            ExtendedLengthBox("jp2h", ImageHeader(4, 4, 3), EnumeratedColor(16)),
            ExtendedLengthBox("jp2c", Stream));

        Jp2File jp2 = Jp2FileReader.Read(file);

        Assert.Equal(file.Length - Stream.Length, jp2.CodestreamOffset);
        Assert.Equal(Stream.Length, jp2.CodestreamLength);
        Assert.Single(jp2.ColorMetadata.ColorSpecifications);
    }

    [Fact]
    public void Read_CodestreamBoxOfLengthZero_RunsToTheEndOfTheFile()
    {
        byte[] file = File(SimpleHeader(EnumeratedColor(16)), ToEndBox("jp2c", Stream));

        Jp2File jp2 = Jp2FileReader.Read(file);

        Assert.Equal(file.Length - Stream.Length, jp2.CodestreamOffset);
        Assert.Equal(Stream.Length, jp2.CodestreamLength);
    }

    [Fact]
    public void Read_KeepsEveryColorSpecificationInOrder()
    {
        byte[] icc = [9, 8, 7, 6];
        byte[] file = File(
            SimpleHeader(EnumeratedColor(18, 1), IccColor(2, icc), IccColor(3, icc), Box("colr", [4, 0, 0, 1, 2, 3])),
            Codestream(Stream));

        IReadOnlyList<Jpeg2000ColorSpecification> colors = Jp2FileReader.Read(file).ColorMetadata.ColorSpecifications;

        Assert.Equal(4, colors.Count);
        Assert.Equal(Jpeg2000ColorMethod.Enumerated, colors[0].Method);
        Assert.Equal(18u, colors[0].EnumeratedColorSpace);
        Assert.Equal(1, colors[0].Precedence);
        Assert.Equal(Jpeg2000ColorMethod.RestrictedIcc, colors[1].Method);
        Assert.Equal(icc, colors[1].Data.ToArray());
        Assert.Equal(Jpeg2000ColorMethod.AnyIcc, colors[2].Method);
        Assert.Equal(icc, colors[2].Data.ToArray());
        Assert.Equal(Jpeg2000ColorMethod.Vendor, colors[3].Method);
        Assert.Equal(new byte[] { 1, 2, 3 }, colors[3].Data.ToArray());
    }

    [Fact]
    public void Read_EnumeratedColorSpaceKeepsItsParameters()
    {
        byte[] lab = Box("colr", [1, 0, 0], U32(14), [1, 2, 3, 4]);
        byte[] file = File(SimpleHeader(lab), Codestream(Stream));

        Jpeg2000ColorSpecification color = Assert.Single(Jp2FileReader.Read(file).ColorMetadata.ColorSpecifications);

        Assert.Equal(14u, color.EnumeratedColorSpace);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, color.Data.ToArray());
    }

    [Fact]
    public void Read_ParsesPaletteMappingAndChannelDefinitions()
    {
        byte[] pclr = Palette([8, 12, 38], [false, true, false], [[10, -5, 0x3F_FFFF_FFFFL], [255, 2047, 0x20_0000_0000L]]);
        byte[] cmap = ComponentMap((0, 1, 2), (0, 1, 0), (1, 0, 0));
        byte[] cdef = ChannelDefinition((0, 0, 1), (1, 0, 2), (2, 1, 0));
        byte[] file = File(SimpleHeader(EnumeratedColor(16), pclr, cmap, cdef), Codestream(Stream));

        Jpeg2000ColorMetadata metadata = Jp2FileReader.Read(file).ColorMetadata;

        Jpeg2000Palette palette = metadata.Palette;
        Assert.Equal(2, palette.EntryCount);
        Assert.Equal(3, palette.ColumnCount);
        Assert.Equal(new[] { 8, 12, 38 }, palette.BitDepths);
        Assert.Equal(new[] { false, true, false }, palette.IsSigned);

        // 5 bytes hold the 38-bit column; its top 31 bits are kept.
        Assert.Equal(new[] { 10, -5, 0x7FFF_FFFF, 255, 2047, 0x4000_0000 }, palette.Entries.ToArray());

        Assert.Equal(3, metadata.ComponentMappings.Count);
        Assert.Equal((0, true, 2), (metadata.ComponentMappings[0].Component, metadata.ComponentMappings[0].IsPaletteMapped, metadata.ComponentMappings[0].PaletteColumn));
        Assert.Equal((0, true, 0), (metadata.ComponentMappings[1].Component, metadata.ComponentMappings[1].IsPaletteMapped, metadata.ComponentMappings[1].PaletteColumn));
        Assert.Equal((1, false, 0), (metadata.ComponentMappings[2].Component, metadata.ComponentMappings[2].IsPaletteMapped, metadata.ComponentMappings[2].PaletteColumn));

        Assert.Equal(3, metadata.ChannelDefinitions.Count);
        Assert.Equal((0, Jpeg2000ChannelType.Color, 1), (metadata.ChannelDefinitions[0].Channel, metadata.ChannelDefinitions[0].Type, metadata.ChannelDefinitions[0].Association));
        Assert.Equal((2, Jpeg2000ChannelType.Opacity, 0), (metadata.ChannelDefinitions[2].Channel, metadata.ChannelDefinitions[2].Type, metadata.ChannelDefinitions[2].Association));
    }

    [Fact]
    public void Read_ChannelDefinitionTypes_MapToTheEnum()
    {
        byte[] cdef = ChannelDefinition((0, 0, 1), (1, 1, 0), (2, 2, 0), (3, 65535, 65535));
        byte[] file = Concat(Signature(), Header(ImageHeader(4, 4, 4), cdef), Codestream(Stream));

        IReadOnlyList<Jpeg2000ChannelDefinition> definitions = Jp2FileReader.Read(file).ColorMetadata.ChannelDefinitions;

        Assert.Equal(
            new[] { Jpeg2000ChannelType.Color, Jpeg2000ChannelType.Opacity, Jpeg2000ChannelType.PremultipliedOpacity, Jpeg2000ChannelType.Unspecified },
            new[] { definitions[0].Type, definitions[1].Type, definitions[2].Type, definitions[3].Type });
        Assert.Equal(65535, definitions[3].Association);
    }

    [Fact]
    public void Read_IgnoresBoxesItDoesNotUse()
    {
        byte[] file = File(
            Header(
                ImageHeader(4, 4, 3),
                Box("bpcc", [7, 7, 7]),
                Box("res ", [1, 2, 3]),
                Box("xxxx", [1]),
                EnumeratedColor(16)),
            Codestream(Stream),
            Box("uuid", new byte[16]),
            Box("xml ", [60, 62]),
            Box("jp2i", [1]));

        Jp2File jp2 = Jp2FileReader.Read(file);

        Assert.Single(jp2.ColorMetadata.ColorSpecifications);
        Assert.Equal(Stream.Length, jp2.CodestreamLength);
    }

    [Fact]
    public void Read_UsesTheFirstCodestreamBox()
    {
        byte[] second = [0xFF, 0x4F, 0xFF, 0x51, 9];
        byte[] file = File(SimpleHeader(EnumeratedColor(16)), Concat(Codestream(Stream), Codestream(second)));

        Jp2File jp2 = Jp2FileReader.Read(file);

        Assert.Equal(Stream.Length, jp2.CodestreamLength);
        Assert.Equal(Stream, file.AsSpan(jp2.CodestreamOffset, jp2.CodestreamLength).ToArray());
    }

    [Fact]
    public void Read_FragmentTableOnly_IsNotSupported()
    {
        byte[] file = Concat(Signature(), FileType(), SimpleHeader(EnumeratedColor(16)), Box("ftbl", Box("flst", [0, 0])));

        Assert.Throws<NotSupportedException>(() => Jp2FileReader.Read(file));
    }

    public static TheoryData<string> Malformed() => [
        "empty",
        "no signature",
        "bad signature content",
        "length past end",
        "length below header",
        "xl length past end",
        "xl truncated header",
        "box header truncated",
        "no jp2h",
        "no jp2c",
        "jp2c before jp2h",
        "jp2h length past end",
        "no ihdr",
        "truncated ihdr",
        "zero components",
        "truncated bpcc",
        "truncated ftyp",
        "truncated colr",
        "truncated enumerated colr",
        "empty icc colr",
        "truncated pclr",
        "pclr without entries",
        "pclr without columns",
        "pclr data short",
        "pclr column too deep",
        "truncated cmap",
        "cmap component out of range",
        "cmap column out of range",
        "cmap palette without pclr",
        "truncated cdef",
        "cdef count past end",
        "cdef channel out of range",
        "cdef channel out of range with cmap",
    ];

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Read_MalformedInput_ThrowsInvalidImageContent(string name)
    {
        byte[] file = BuildMalformed(name);

        Assert.Throws<InvalidImageContentException>(() => Jp2FileReader.Read(file));
    }

    [Fact]
    public void Read_TruncationAndByteFlipSweepOfARealFile_OnlyThrowsExpectedExceptions()
    {
        byte[] original = Jpeg2000Fixtures.ReadBytes("rgb_jp2.jp2");
        Random random = new(20260610);
        int decoded = 0;

        for (int length = 0; length < original.Length; length += length < 600 ? 1 : 97)
        {
            decoded += ReadOrAssertExpected(original.AsSpan(0, length).ToArray());
        }

        for (int i = 0; i < 3000; i++)
        {
            byte[] copy = (byte[])original.Clone();
            int flips = 1 + random.Next(4);
            for (int f = 0; f < flips; f++)
            {
                // Most of the file is the codestream, which this reader never looks into, so bias to the first bytes.
                int index = random.Next(3) == 0 ? random.Next(copy.Length) : random.Next(Math.Min(copy.Length, 300));
                copy[index] = (byte)random.Next(256);
            }

            decoded += ReadOrAssertExpected(copy);
        }

        Assert.True(decoded > 0, "no mutated file read cleanly, so the sweep did not reach the box contents");
    }

    private static int ReadOrAssertExpected(byte[] file)
    {
        try
        {
            Jp2File jp2 = Jp2FileReader.Read(file);
            Assert.InRange(jp2.CodestreamOffset, 0, file.Length);
            Assert.InRange(jp2.CodestreamLength, 0, file.Length - jp2.CodestreamOffset);
            return 1;
        }
        catch (Exception ex) when (ex is InvalidImageContentException or NotSupportedException)
        {
            return 0;
        }
    }

    private static byte[] BuildMalformed(string name)
    {
        byte[] codestream = Codestream(Stream);
        byte[] ihdr = ImageHeader(4, 4, 3);
        byte[] colr = EnumeratedColor(16);
        byte[] okPalette = Palette([8], [false], [[1], [2]]);

        byte[] WithHeader(params byte[][] boxes) => Concat(Signature(), FileType(), Header(boxes), codestream);

        byte[] Cut(byte[] box, int newLength)
        {
            byte[] copy = box.AsSpan(0, newLength).ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(copy, (uint)newLength);
            return copy;
        }

        byte[] Mutate(byte[] box, int index, byte value)
        {
            byte[] copy = (byte[])box.Clone();
            copy[index] = value;
            return copy;
        }

        switch (name)
        {
            case "empty":
                return [];
            case "no signature":
                return Concat(FileType(), Header(ihdr, colr), codestream);
            case "bad signature content":
                return Concat(Mutate(Signature(), 8, 0), FileType(), Header(ihdr, colr), codestream);
            case "length past end":
                return Concat(Signature(), FileType(), Header(ihdr, colr), Mutate(codestream, 3, 200));
            case "length below header":
                return Concat(Signature(), FileType(), Header(ihdr, colr), Mutate(codestream, 3, 4));
            case "xl length past end":
                return Concat(Signature(), FileType(), Header(ihdr, colr), Mutate(ExtendedLengthBox("jp2c", Stream), 15, 200));
            case "xl truncated header":
                return Concat(Signature(), FileType(), Header(ihdr, colr), [0, 0, 0, 1, 0x6A, 0x70, 0x32, 0x63, 0, 0]);
            case "box header truncated":
                return Concat(Signature(), FileType(), Header(ihdr, colr), [0, 0, 0]);
            case "no jp2h":
                return Concat(Signature(), FileType(), codestream);
            case "no jp2c":
                return Concat(Signature(), FileType(), Header(ihdr, colr));
            case "jp2c before jp2h":
                return Concat(Signature(), FileType(), codestream, Header(ihdr, colr));
            case "jp2h length past end":
                return Concat(Signature(), FileType(), Mutate(Header(ihdr, colr), 3, 250), codestream);
            case "no ihdr":
                return WithHeader(colr);
            case "truncated ihdr":
                return WithHeader(Cut(ihdr, 8 + 10), colr);
            case "zero components":
                return WithHeader(ImageHeader(4, 4, 0), colr);
            case "truncated bpcc":
                return WithHeader(ihdr, Box("bpcc", [7, 7]), colr);
            case "truncated ftyp":
                return Concat(Signature(), Box("ftyp", [1, 2, 3, 4]), Header(ihdr, colr), codestream);
            case "truncated colr":
                return WithHeader(ihdr, Box("colr", [1, 0]));
            case "truncated enumerated colr":
                return WithHeader(ihdr, Box("colr", [1, 0, 0, 0, 0]));
            case "empty icc colr":
                return WithHeader(ihdr, Box("colr", [2, 0, 0]));
            case "truncated pclr":
                return WithHeader(ihdr, colr, Box("pclr", [0, 2]));
            case "pclr without entries":
                return WithHeader(ihdr, colr, Box("pclr", [0, 0, 1, 7]));
            case "pclr without columns":
                return WithHeader(ihdr, colr, Box("pclr", [0, 2, 0]));
            case "pclr data short":
                return WithHeader(ihdr, colr, Cut(Palette([8, 8], [false, false], [[1, 2], [3, 4]]), 8 + 3 + 2 + 3));
            case "pclr column too deep":
                return WithHeader(ihdr, colr, Box("pclr", [0, 1, 1, 38, 1, 2, 3, 4, 5]));
            case "truncated cmap":
                return WithHeader(ihdr, colr, okPalette, Box("cmap", [0, 0, 1]));
            case "cmap component out of range":
                return WithHeader(ihdr, colr, okPalette, ComponentMap((3, 1, 0)));
            case "cmap column out of range":
                return WithHeader(ihdr, colr, okPalette, ComponentMap((0, 1, 1)));
            case "cmap palette without pclr":
                return WithHeader(ihdr, colr, ComponentMap((0, 1, 0)));
            case "truncated cdef":
                return WithHeader(ihdr, colr, Box("cdef", [0]));
            case "cdef count past end":
                return WithHeader(ihdr, colr, Box("cdef", [0xFF, 0xFF, 0, 0, 0, 0, 0, 1]));
            case "cdef channel out of range":
                return WithHeader(ihdr, colr, ChannelDefinition((3, 0, 1)));
            case "cdef channel out of range with cmap":
                return WithHeader(ihdr, colr, okPalette, ComponentMap((0, 1, 0)), ChannelDefinition((1, 0, 1)));
            default:
                throw new InvalidDataException(name);
        }
    }
}
