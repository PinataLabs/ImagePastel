// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using PinataLabs.ImagePastel.Formats.Jxl.VarDct;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// The inverse DCT must give, bit for bit, what running the 1D transform on every column gives, also for sparse
/// blocks, whose columns of one coefficient it does not transform.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlDctColumnShortcutTests
{
    private static readonly float[] SpecialValues = { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0f, 0f, float.MaxValue, -float.MaxValue, float.Epsilon, -float.Epsilon };

    [Theory]
    [MemberData(nameof(JxlDctTests.DctStrategies), MemberType = typeof(JxlDctTests))]
    public void TransformToPixels_RandomBlocks_GivesTheBitsOfTransformingEveryColumn(int rawStrategy)
    {
        JxlAcStrategy acs = JxlAcStrategy.FromRawStrategy(rawStrategy);
        int rows = acs.CoveredBlocksY * 8;
        int cols = acs.CoveredBlocksX * 8;
        int size = rows * cols;
        Random random = new(rawStrategy);
        float[] coefficients = new float[size];
        float[] pixels = new float[size];
        float[] scratch = new float[JxlDct.ScratchSize];
        int blocks = Math.Clamp((1 << 19) / size, 40, 2000);
        for (int i = 0; i < blocks; i++)
        {
            Fill(random, coefficients, i);
            float[] expected = TransformEveryColumn(coefficients, rows, cols);

            JxlDct.TransformToPixels(acs, coefficients, pixels, cols, scratch);

            for (int p = 0; p < size; p++)
            {
                bool same = float.IsNaN(expected[p])
                    ? float.IsNaN(pixels[p])
                    : BitConverter.SingleToInt32Bits(expected[p]) == BitConverter.SingleToInt32Bits(pixels[p]);
                Assert.True(same, $"Block {i}, pixel ({p % cols}, {p / cols}): {pixels[p]:R}, not {expected[p]:R}.");
            }
        }
    }

    // From a single coefficient to a full block, over zeros of either sign.
    private static void Fill(Random random, float[] coefficients, int block)
    {
        bool signedZeros = random.Next(3) == 0;
        for (int k = 0; k < coefficients.Length; k++)
        {
            coefficients[k] = signedZeros && random.Next(2) == 0 ? -0f : 0f;
        }

        bool special = random.Next(3) == 0;
        int count = random.Next(5) switch
        {
            0 => 1,
            1 => random.Next(1, 4),
            2 => random.Next(1, 20),
            3 => coefficients.Length / 4,
            _ => coefficients.Length,
        };
        for (int k = 0; k < count; k++)
        {
            int index = k == 0 && random.Next(2) == 0 ? 0 : random.Next(coefficients.Length);
            coefficients[index] = special && random.Next(4) == 0
                ? SpecialValues[random.Next(SpecialValues.Length)]
                : (float)((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-6, 6)));
        }

        if (block < SpecialValues.Length)
        {
            // The value alone, in the first coefficient.
            Array.Clear(coefficients, 0, coefficients.Length);
            coefficients[0] = SpecialValues[block];
        }
    }

    // ComputeScaledIDCT of libjxl, column by column: the longer side of the block is its row of coefficients.
    private static float[] TransformEveryColumn(float[] coefficients, int rows, int cols)
    {
        float[] block = rows < cols ? Transpose(coefficients, rows, cols) : coefficients;
        return TransformColumns(Transpose(TransformColumns(block, cols, rows), cols, rows), rows, cols);
    }

    private static float[] TransformColumns(float[] from, int n, int columns)
    {
        float[] to = new float[from.Length];
        float[] column = new float[n];
        float[] output = new float[n];
        float[] scratch = new float[2 * n];
        for (int i = 0; i < columns; i++)
        {
            for (int k = 0; k < n; k++)
            {
                column[k] = from[(k * columns) + i];
            }

            JxlDct.Idct1DImpl(n, column, output, scratch);
            for (int k = 0; k < n; k++)
            {
                to[(k * columns) + i] = output[k];
            }
        }

        return to;
    }

    private static float[] Transpose(float[] from, int rows, int cols)
    {
        float[] to = new float[from.Length];
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                to[(x * rows) + y] = from[(y * cols) + x];
            }
        }

        return to;
    }
}
