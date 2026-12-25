// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>A frame of many small Modular channels must not prepare a large MA tree for each of them.</summary>
[Trait("Format", "Jxl")]
public class JxlSmallChannelsTests
{
    private const int GroupSide = 128;
    private const int ExtraChannels = 17;
    private const int TopProperty = 6;
    private const int LeftProperty = 7;

    [Theory]
    [InlineData(TopProperty, LeftProperty)]
    [InlineData(TopProperty, 0)]
    [InlineData(TopProperty, 1)]
    public void Load_LargeTreeAndSmallChannels_DoesNotPrepareItForEach(int property, int otherProperty)
    {
        const int Splits = 600;
        const int MoreGroups = 20;

        // The first load compiles the code and fills the pools.
        Allocated(CreateCodestream(2, Splits, property, otherProperty));
        long few = Allocated(CreateCodestream(2, Splits, property, otherProperty));
        long many = Allocated(CreateCodestream(2 + MoreGroups, Splits, property, otherProperty));

        // A copy of the tree takes over 40 KB, as each flattened node takes 36 bytes or more.
        long perChannel = (many - few) / (MoreGroups * (3 + ExtraChannels));
        Assert.InRange(perChannel, 0, 8192);
    }

    private static long Allocated(byte[] codestream)
    {
        using MemoryStream stream = new(codestream);
        long before = GC.GetAllocatedBytesForCurrentThread();
        using (Image<Rgba32> image = Image.Load<Rgba32>(stream))
        {
            // The offset 1 of the gradient predictor's leaf, which every sample reaches, counts up along the group.
            Assert.Equal(1, image[0, 0].R);
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // An image one sample wide of groups of 128 rows, whose values cost no bits. The tree is one path of splits, on two
    // properties in turn, that the samples follow to its end.
    private static byte[] CreateCodestream(int groups, int splits, int property, int otherProperty)
    {
        JxlTestBitWriter global = new();
        global.Bit(true).Bit(true); // default DC quantization, global tree
        WriteTree(global, splits, property, otherProperty);
        JxlTestEntropyValues.Write(global, new int[splits + 1], new List<(int Context, long Value)>());
        global.Bit(true).Bit(true).Write(2, 0); // group header: global tree, default weighted predictor, no transforms
        byte[] group = new JxlTestBitWriter().Bit(true).Bit(true).Write(2, 0).ToArray();
        int dcGroups = ((groups - 1) / 8) + 1;
        List<byte[]> sections = new() { global.ToArray() };
        sections.AddRange(Enumerable.Repeat(Array.Empty<byte>(), dcGroups + 1));
        sections.AddRange(Enumerable.Repeat(group, groups));

        JxlTestBitWriter w = new();
        w.Write(16, 0x0AFF);
        w.Bit(false).Write(2, 1).Write(13, (ulong)((groups * GroupSide) - 1)).Write(3, 0).Write(2, 0).Write(9, 0); // size
        w.Bit(false).Bit(false); // not all default, no extra fields
        w.Bit(false).Write(2, 0).Bit(true); // 8 bits, 16-bit buffers
        w.Write(2, 2).Write(4, ExtraChannels - 2).Bits(ExtraChannels, true); // extra channels, each the default alpha
        w.Bit(false).Bit(true).Write(2, 0).Bit(true); // not XYB, sRGB, no extensions, default transform data

        JxlTestBitWriter frame = new();
        frame.Bit(false).Write(2, 0).Bit(true).Write(2, 0).Bit(false); // regular frame, Modular, no flags, no YCbCr
        frame.Write(2, 0).Write(2 * ExtraChannels, 0); // no upsampling
        frame.Write(2, 0).Write(2, 0).Bit(false); // groups of 128, one pass, no crop
        frame.Write(2 * (1 + ExtraChannels), 0).Bit(true).Write(2, 0); // replace, last frame, no name
        frame.Bit(false).Bit(false).Write(2, 0).Write(2, 0).Write(2, 0); // no loop filters, no extensions
        frame.Bit(false); // no permutation
        List<byte> file = new(w.ToArray());
        file.AddRange(frame.ToArray());
        JxlTestBitWriter toc = new();
        foreach (byte[] section in sections)
        {
            toc.Write(2, section.Length < 1024 ? 0U : 1U).Write(section.Length < 1024 ? 10 : 14, (ulong)(section.Length < 1024 ? section.Length : section.Length - 1024));
        }

        file.AddRange(toc.ToArray());
        foreach (byte[] section in sections)
        {
            file.AddRange(section);
        }

        return file.ToArray();
    }

    // Breadth first: each split leads on from the values that are not above it, and those above it are at a leaf.
    private static void WriteTree(JxlTestBitWriter w, int splits, int property, int otherProperty)
    {
        const int SplitValue = 0;
        const int Property = 1;
        const int Predictor = 2;
        const int Offset = 3;
        const int MultiplierLog = 4;
        const int MultiplierBits = 5;
        List<(int Context, long Value)> values = new();
        for (int i = 0; i < splits; i++)
        {
            int highest = 1_000_000 - i;
            values.Add((Property, 1 + (i % 2 == 0 ? property : otherProperty)));
            values.Add((SplitValue, 2L * highest));
            AddLeaf(0, 0);
        }

        AddLeaf(5, 1);
        JxlTestEntropyValues.Write(w, new[] { 0, 1, 2, 3, 4, 5 }, values);

        void AddLeaf(int predictor, int offset)
            => values.AddRange(new (int Context, long Value)[] { (Property, 0), (Predictor, predictor), (Offset, 2 * offset), (MultiplierLog, 0), (MultiplierBits, 0) });
    }
}
