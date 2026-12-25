// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

[Trait("Format", "Jpg")]
public class CoefficientMapTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(5000)]
    public void FindNext_AfterAnyChanges_FindsTheSameBlockAsALinearSearch(int blockCount)
    {
        var random = new Random(blockCount);
        ulong[] expected = new ulong[blockCount];
        var map = new CoefficientMap(new ulong[CoefficientMap.GetMemoryLength(blockCount)], blockCount);

        long masksRead = 0;
        for (int i = 0; i < 3000; i++)
        {
            int start = random.Next(blockCount);
            int end = random.Next(start, blockCount) + 1;
            ulong bits = 1UL << random.Next(64);
            switch (random.Next(4))
            {
                case 0:
                    end = Math.Min(end, start + random.Next(100));
                    map.Mark(start, end, bits);
                    for (int block = start; block < end; block++)
                    {
                        expected[block] |= bits;
                    }

                    break;

                case 1:
                    map[start] = bits;
                    expected[start] = bits;
                    break;

                case 2:
                    // Clears most of the map, so that groups keep bits that none of their blocks has.
                    for (int block = start; block < end; block++)
                    {
                        map[block] = 0;
                        expected[block] = 0;
                    }

                    break;
            }

            ulong band = random.Next(2) == 0 ? bits : ulong.MaxValue << random.Next(64);
            int next = Array.FindIndex(expected, start, end - start, mask => (mask & band) != 0);
            Assert.Equal(next < 0 ? end : next, map.FindNext(start, end, band, ref masksRead));
        }
    }
}
