// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Jxl.Frame;
using PinataLabs.ImagePastel.Formats.Jxl.RenderPipeline;
using PinataLabs.ImagePastel.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// The patches that <see cref="JxlPatchDictionary.GetPatchesForRow"/> gives for each row, against a search of all of them.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlPatchDictionaryRowTests
{
    private const int Size = 64;

    [Theory]
    [InlineData("random")]
    [InlineData("down")]
    [InlineData("up")]
    [InlineData("same")]
    public void GetPatchesForRow_GivesThePatchesOfTheRowInStreamOrder(string order)
    {
        Random random = new(1);
        for (int i = 0; i < 100; i++)
        {
            JxlTestRefPatch[] refPatches = Enumerable.Range(0, random.Next(1, 5)).Select(_ => RandomRefPatch(random, order)).ToArray();
            JxlTestBitWriter w = new();
            new JxlTestPatchDictionary(refPatches).Write(w, 0);
            JxlPatchDictionary dictionary = new(References(Size, Size));
            dictionary.Decode(w.ToReader(), Size, Size, 0, TestContext.Current.CancellationToken);
            (int Y0, int Y1)[] patches = refPatches.SelectMany(r => r.Patches.Select(p => (p.Y, p.Y + (int)r.YSize))).ToArray();

            List<int> actual = new();
            for (int y = 0; y < Size; y++)
            {
                dictionary.GetPatchesForRow(y, actual);

                Assert.Equal(Enumerable.Range(0, patches.Length).Where(p => y >= patches[p].Y0 && y < patches[p].Y1), actual);
            }
        }
    }

    // Slot 0 with a frame that patches may use. The dictionary only looks at its size.
    internal static JxlReferenceFrames References(int width, int height)
    {
        JxlReferenceFrames references = new();
        references.Save(0, new JxlReferenceFrame(Array.Empty<Buffer2D<float>>(), width, height, isInXyb: true));
        return references;
    }

    private static JxlTestRefPatch RandomRefPatch(Random random, string order)
    {
        int ysize = random.Next(1, 20);
        int[] y = Enumerable.Range(0, random.Next(1, 40)).Select(_ => random.Next(Size - ysize + 1)).ToArray();
        y = order switch
        {
            "down" => y.OrderBy(v => v).ToArray(),
            "up" => y.OrderByDescending(v => v).ToArray(),
            "same" => y.Select(_ => y[0]).ToArray(),
            _ => y,
        };
        return new JxlTestRefPatch(0, 0, 0, 2, (uint)ysize, y.Select(v => new JxlTestPatch(random.Next(Size - 1), v, new JxlTestPatchBlending(JxlPatchBlendMode.Add))).ToArray());
    }
}
