// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace PinataLabs.ImagePastel.Tests;

/// <summary>
/// Builds ICC profiles whose tags read the same bytes many times. The field layouts come from
/// ICC.1:2022 clause 10.
/// </summary>
internal static class IccTestDataSharedReads
{
    private const int HeaderSize = 128;

    /// <summary>
    /// Adds tags in front of those of a profile. All of them point into one block.
    /// </summary>
    /// <param name="profile">The profile to extend.</param>
    /// <param name="block">The block that holds the data of the new tags.</param>
    /// <param name="offsets">The offset in the block of each new tag. Its data runs to the end of the block.</param>
    /// <returns>The extended profile.</returns>
    public static byte[] AddTags(byte[] profile, byte[] block, params int[] offsets)
    {
        int count = (int)BinaryPrimitives.ReadUInt32BigEndian(profile.AsSpan(HeaderSize));
        int shift = offsets.Length * 12;
        int blockStart = profile.Length + shift;

        BigEndianBuilder b = new();
        b.Bytes(profile[..HeaderSize]).U32((uint)(count + offsets.Length));
        for (int i = 0; i < offsets.Length; i++)
        {
            b.Ascii($"x{i:000}").U32((uint)(blockStart + offsets[i])).U32((uint)(block.Length - offsets[i]));
        }

        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> tag = profile.AsSpan(HeaderSize + 4 + (i * 12), 12);
            b.Bytes(tag[..4].ToArray())
                .U32(BinaryPrimitives.ReadUInt32BigEndian(tag[4..]) + (uint)shift)
                .U32(BinaryPrimitives.ReadUInt32BigEndian(tag[8..]));
        }

        b.Bytes(profile[(HeaderSize + 4 + (count * 12))..]).Bytes(block);
        byte[] result = b.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(result, (uint)result.Length);
        return result;
    }

    public static byte[] SharedText(int records, int textLength)
        => new BigEndianBuilder().Bytes(Mluc(records, textLength)).Zeros(textLength).ToArray();

    // A record per language and country code. The codes are not valid, so .NET looks each one up and fails.
    public static byte[] DistinctCultures(int records)
    {
        BigEndianBuilder b = new BigEndianBuilder().Ascii("mluc").U32(0).U32((uint)records).U32(12);
        for (int i = 0; i < records; i++)
        {
            b.Bytes((byte)'!', (byte)(33 + (i % 90)), (byte)(33 + ((i / 90) % 90)), (byte)(33 + (i / 8100))).U32(0).U32(0);
        }

        return b.ToArray();
    }

    // The second text of each description is empty and ends where the description starts, so the
    // reader finds the same description again.
    public static byte[] RepeatedProfileDescription(int count, int records, int textLength)
    {
        byte[] first = Mluc(records, textLength);
        return new BigEndianBuilder()
            .Ascii("pseq").U32(0).U32((uint)count)
            .Zeros(20).Bytes(first).Zeros(textLength)
            .Ascii("mluc").U32(0).U32(1).U32(12).Ascii("enUS").U32(0).U32((uint)-(20 + first.Length + textLength))
            .Zeros(count * 20)
            .ToArray();
    }

    public static byte[] SharedProfileIdentifier(int count, int records, int textLength)
    {
        BigEndianBuilder b = new BigEndianBuilder().Ascii("psid").U32(0).U32((uint)count);
        SharedPositions(b, count, 12 + (count * 8));
        return b.Zeros(16).Bytes(Mluc(records, textLength)).Zeros(textLength).ToArray();
    }

    public static byte[] SharedResponseCurve(int count, int measurements)
    {
        BigEndianBuilder b = new BigEndianBuilder().Ascii("rcs2").U32(0).U16(1).U16((ushort)count);
        for (int i = 0; i < count; i++)
        {
            b.U32((uint)(12 + (count * 4)));
        }

        return b.Ascii("StaA").U32((uint)measurements).Zeros(12).Zeros(measurements * 6).ToArray();
    }

    public static byte[] SharedProcessElement(int count, byte[] element)
    {
        BigEndianBuilder b = new BigEndianBuilder().Ascii("mpet").U32(0).U16(1).U16(1).U32((uint)count);
        SharedPositions(b, count, 16 + (count * 8));
        return b.Bytes(element).ToArray();
    }

    // All channels share one curve.
    public static byte[] SampledCurveSet(int samples, ushort channels = 1)
    {
        BigEndianBuilder b = new BigEndianBuilder().Ascii("cvst").U32(0).U16(channels).U16(channels);
        SharedPositions(b, channels, 12 + (channels * 8));
        return b.Ascii("curf").U32(0).U16(1).U16(0)
            .Ascii("samf").U32(0).U32((uint)samples).Zeros(samples * 4)
            .ToArray();
    }

    public static byte[] FloatClut(byte gridPoints)
        => new BigEndianBuilder()
            .Ascii("clut").U32(0).U16(2).U16(1)
            .Bytes(gridPoints, gridPoints).Zeros(14).Zeros(gridPoints * gridPoints * 4)
            .ToArray();

    public static byte[] MatrixElement(ushort channels)
        => new BigEndianBuilder().Ascii("matf").U32(0).U16(channels).U16(channels).Zeros(64).ToArray();

    // A lookup table without output channels takes no bytes, whatever its number of grid points.
    public static byte[] Lut16WithoutOutputs()
        => new BigEndianBuilder().Ascii("mft2").U32(0).Bytes(3, 0, 255, 0).Zeros(36).U16(0).U16(0).Zeros(64).ToArray();

    /// <summary>
    /// Gets a block that starts with a number of tag headers. The data of each tag runs to the end of the block.
    /// </summary>
    /// <param name="type">The type signature.</param>
    /// <param name="tags">The number of tags.</param>
    /// <param name="length">The approximate length of the block.</param>
    /// <returns>The block and the length of one tag header.</returns>
    public static (byte[] Block, int Stride) OverlappingTags(string type, int tags, int length)
    {
        BigEndianBuilder b = new();
        int stride = Header(0).Length;
        for (int i = 0; i < tags; i++)
        {
            b.Bytes(Header((tags - i) * stride));
        }

        return (b.Zeros(length).ToArray(), stride);

        // distance: from the start of the tag to the first byte after all headers.
        byte[] Header(int distance)
        {
            BigEndianBuilder h = new BigEndianBuilder().Ascii(type).U32(0);
            uint d = (uint)distance;
            uint n = (uint)length;
            return (type switch
            {
                "curv" => h.U32(n / 2),
                "clro" => h.U32(n),
                "clrt" => h.U32(n / 38),
                "scrn" => h.U32(0).U32(n / 12),
                "chrm" => h.U16(ushort.MaxValue).U16(0),
                "desc" => h.U32(n / 2),
                "crdi" => h.U32(n / 2),
                "ncl2" => h.U32(0).U32(n / 44).U32(3).Zeros(64),
                "mAB " or "mBA " => h.Bytes(3, 1, 0, 0).U32(0).U32(0).U32(0).U32(d).U32(0),
                "mft1" => h.Bytes(3, 1, 64, 0).Zeros(36),
                "mft2" => h.Bytes(3, 1, 64, 0).Zeros(36).U16(2).U16(2),
                _ => h,
            }).ToArray();
        }
    }

    /// <summary>
    /// Writes the grid of the lookup table that the "mAB " and "mBA " tags of a block share.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="offset">The offset of the table.</param>
    public static void WriteSharedClut(byte[] block, int offset)
    {
        block.AsSpan(offset, 3).Fill(64);
        block[offset + 16] = 1;
    }

    // Tags of 32 bytes. The B, M and A curves of all tags are the same: curves without points, or gamma curves.
    public static byte[] TagsWithSharedCurves(string type, int tags, byte channels, bool parametric)
    {
        BigEndianBuilder b = new();
        for (int i = 0; i < tags; i++)
        {
            uint distance = (uint)((tags - i) * 32);
            b.Ascii(type).U32(0).Bytes(channels, channels, 0, 0).U32(distance).U32(0).U32(distance).U32(0).U32(distance);
        }

        for (int i = 0; i < channels; i++)
        {
            b.Ascii(parametric ? "para" : "curv").U32(0).U32(0);
            if (parametric)
            {
                b.U32(1 << 16);
            }
        }

        return b.Zeros(16).ToArray();
    }

    // The text of each record starts right after the records.
    private static byte[] Mluc(int records, int textLength)
    {
        BigEndianBuilder b = new BigEndianBuilder().Ascii("mluc").U32(0).U32((uint)records).U32(12);
        for (int i = 0; i < records; i++)
        {
            b.Ascii("enUS").U32((uint)textLength).U32((uint)(16 + (records * 12)));
        }

        return b.ToArray();
    }

    private static void SharedPositions(BigEndianBuilder b, int count, int offset)
    {
        for (int i = 0; i < count; i++)
        {
            b.U32((uint)offset).U32(0);
        }
    }

    private sealed class BigEndianBuilder
    {
        private readonly MemoryStream stream = new();

        public BigEndianBuilder Bytes(params byte[] value)
        {
            this.stream.Write(value);
            return this;
        }

        public BigEndianBuilder Zeros(int count) => this.Bytes(new byte[count]);

        public BigEndianBuilder Ascii(string value) => this.Bytes(Encoding.ASCII.GetBytes(value));

        public BigEndianBuilder U16(ushort value) => this.Bytes((byte)(value >> 8), (byte)value);

        public BigEndianBuilder U32(uint value) => this.U16((ushort)(value >> 16)).U16((ushort)value);

        public byte[] ToArray() => this.stream.ToArray();
    }
}
