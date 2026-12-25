// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff.Compression;

[Trait("Format", "Tiff")]
public class DeflateBlockReaderTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Read_ValidData_GivesTheOutputLengthOfTheInflater(int seed)
    {
        Random random = new(seed);
        for (int i = 0; i < 100; i++)
        {
            byte[] deflated = CreateBlocks(random, out int length);

            Assert.Equal(length, CountOutput(deflated));
            Assert.Equal(length, Inflate(deflated));
        }
    }

    // A few bits are changed, often in the tables at the start, or the end is missing. The inflater reads such data up
    // to an error or the end, and gives what comes before it.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Read_DamagedData_GivesTheOutputLengthOfTheInflater(int seed)
    {
        Random random = new(seed);
        int damaged = 0;
        for (int i = 0; i < 2000; i++)
        {
            byte[] deflated = CreateBlocks(random, out int length);
            if (random.Next(4) == 0)
            {
                deflated = deflated.Take(random.Next(1, deflated.Length)).ToArray();
            }

            for (int flips = random.Next(4); flips > 0; flips--)
            {
                int end = random.Next(2) == 0 ? Math.Min(deflated.Length, 80) : deflated.Length;
                deflated[random.Next(end)] ^= (byte)(1 << random.Next(8));
            }

            int expected = Inflate(deflated);
            damaged += expected == length ? 0 : 1;

            Assert.True(expected == CountOutput(deflated), $"Case {i}: {expected} bytes, not {CountOutput(deflated)}: {Convert.ToHexString(deflated.AsSpan(0, Math.Min(200, deflated.Length)))}");
        }

        Assert.InRange(damaged, 800, 2000);
    }

    // Noise often starts with a block of code tables that are not valid, or a fixed block.
    [Fact]
    public void Read_Noise_GivesTheOutputLengthOfTheInflater()
    {
        Random random = new(1);
        for (int i = 0; i < 20_000; i++)
        {
            byte[] noise = new byte[random.Next(1, 300)];
            random.NextBytes(noise);

            Assert.True(Inflate(noise) == CountOutput(noise), $"Case {i}");
        }
    }

    // The code of the code lengths has one symbol of one bit. The inflater accepts such a code for literals and distances
    // only, and stops after the lengths of the code.
    [Fact]
    public void Read_CodeOfCodeLengthsWithOneSymbol_StopsWhereTheInflaterStops()
    {
        for (int i = 0; i < 19; i++)
        {
            // A block with tables, whose header says that 19 lengths of 3 bits follow from bit 17 on.
            byte[] deflated = new byte[100];
            deflated[0] = 0x04;
            deflated[1] = 0xE0;
            deflated[2] = 0x01;
            int bit = 17 + (3 * i);
            deflated[bit / 8] |= (byte)(1 << (bit % 8));
            using OneByteStream stream = new(deflated);
            using DeflateStream inflater = new(stream, CompressionMode.Decompress);
            Assert.Throws<InvalidDataException>(() => inflater.ReadByte());

            Assert.Equal(stream.Position, (Read(deflated).BitsRead + 7) / 8);
        }
    }

    private static DeflateBlockReader Read(byte[] deflated)
    {
        DeflateBlockReader reader = new();
        using MemoryStream stream = new(deflated);
        reader.Read(stream, deflated.Length, long.MaxValue);
        Assert.InRange(reader.BitsRead, 0, 8L * deflated.Length);
        return reader;
    }

    private static long CountOutput(byte[] deflated) => Read(deflated).OutputLength;

    private static int Inflate(byte[] deflated) => Math.Max(Inflate(deflated, 0), Inflate(deflated, 1));

    private static int Inflate(byte[] deflated, byte marker)
    {
        using DeflateStream stream = new(new MemoryStream(deflated), CompressionMode.Decompress);
        byte[] output = { marker };
        int length = 0;
        try
        {
            while (stream.Read(output, 0, 1) == 1)
            {
                length++;
                output[0] = marker;
            }
        }
        catch (InvalidDataException)
        {
            // The same call can give a byte and find an error after it.
            length += output[0] == marker ? 0 : 1;
        }

        return length;
    }

    /// <summary>
    /// Creates blocks of all types from samples of random kinds.
    /// </summary>
    private static byte[] CreateBlocks(Random random, out int length)
    {
        List<byte> deflated = new();
        length = 0;
        for (int part = random.Next(1, 4); part > 0; part--)
        {
            byte[] samples = new byte[random.Next(1, random.Next(6) == 0 ? 40_000 : 1000)];
            int values = random.Next(1, 257);
            for (int i = 0; i < samples.Length; i++)
            {
                // Values that are not equally likely have codes of many lengths, and copies have distances of all sizes.
                samples[i] = random.Next(8) == 0 ? samples[random.Next(i + 1)] : (byte)(random.Next(values) * random.Next(values) / values);
                if (i > 0 && random.Next(50) == 0)
                {
                    int count = Math.Min(samples.Length - i, random.Next(3, 300));
                    int distance = random.Next(1, Math.Min(i, 32_768) + 1);
                    for (int end = i + count; i < end; i++)
                    {
                        samples[i] = samples[i - distance];
                    }
                }
            }

            using MemoryStream stream = new();
            using (DeflateStream deflate = new(stream, (CompressionLevel)random.Next(4), true))
            {
                deflate.Write(samples);
                deflate.Flush();
            }

            // Closing the stream wrote a last block. Without it, the next part can follow, as the flush ends at a whole byte.
            byte[] blocks = stream.ToArray();
            int flush = blocks.AsSpan().LastIndexOf(new byte[] { 0, 0, 0xFF, 0xFF });
            bool isStored = flush < 0 || flush + 4 == blocks.Length;
            deflated.AddRange(part == 1 || isStored ? blocks : blocks.Take(flush + 4));
            length += samples.Length;
            if (isStored)
            {
                break;
            }
        }

        return deflated.ToArray();
    }

    /// <summary>
    /// Gives one byte at a time, so that the position shows how much the inflater needed.
    /// </summary>
    private sealed class OneByteStream : MemoryStream
    {
        public OneByteStream(byte[] buffer)
            : base(buffer)
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 1));
    }
}
