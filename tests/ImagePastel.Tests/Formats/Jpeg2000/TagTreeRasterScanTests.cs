// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Tier2;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

[Trait("Format", "Jpeg2000")]
public class TagTreeRasterScanTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 5)]
    [InlineData(8, 8)]
    [InlineData(1, 19)]
    [InlineData(19, 1)]
    [InlineData(33, 2)]
    [InlineData(13, 21)]
    public void TryNext_ReadsTheBitsOfAQueryForEachLeafInRasterOrder(int width, int height)
    {
        Random random = new((width * 1000) + height);
        byte[] buffer = new byte[4096];
        for (int trial = 0; trial < 200; trial++)
        {
            // Mostly zero bits leave whole subtrees above the threshold, and mostly one bits include every leaf.
            int oneBitsIn8 = 1 + random.Next(7);
            Span<byte> data = buffer.AsSpan(0, 1 + random.Next(trial % 2 == 0 ? 40 : buffer.Length));
            for (int i = 0; i < data.Length; i++)
            {
                int value = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    value = (value << 1) | (random.Next(8) < oneBitsIn8 ? 1 : 0);
                }

                data[i] = (byte)value;
            }

            TagTree queried = new(width, height);
            TagTree scanned = new(width, height);
            bool[] found = new bool[width * height];
            PacketBitReader queryBits = new(data);
            PacketBitReader scanBits = new(data);
            TagTree.RasterScan scan = new();
            for (int threshold = 1; threshold <= 12 && !queryBits.IsExhausted; threshold++)
            {
                // As in a packet header, a leaf found by an earlier threshold costs one bit, and no query.
                List<int> expected = [];
                for (int leaf = 0; leaf < found.Length && !queryBits.IsExhausted; leaf++)
                {
                    if (found[leaf])
                    {
                        queryBits.ReadBit();
                        expected.Add(leaf);
                    }
                    else if (queried.IsBelow(ref queryBits, leaf % width, leaf / width, threshold))
                    {
                        expected.Add(leaf);
                    }
                }

                List<int> actual = [];
                scan.Begin(scanned, threshold);
                while (scan.TryNext(ref scanBits, out int leaf))
                {
                    if (found[leaf])
                    {
                        scanBits.ReadBit();
                    }

                    actual.Add(leaf);
                }

                if (queryBits.IsExhausted)
                {
                    Assert.True(scanBits.IsExhausted);
                    break;
                }

                Assert.Equal(expected, actual);
                Assert.Equal(queryBits.Position, scanBits.Position);
                Assert.Equal(queryBits.ReadBits(8), scanBits.ReadBits(8));
                foreach (int leaf in expected)
                {
                    found[leaf] = true;
                }
            }
        }
    }
}
