// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpeg2000;

/// <summary>
/// The fixtures under <c>tests/Images/Input/Jpeg2000</c>, which <c>generate.py</c> wrote with the OpenJPEG tools,
/// and their per-component reference output.
/// </summary>
internal static class Jpeg2000Fixtures
{
    public static string Directory => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, "Jpeg2000");

    public static IReadOnlyList<Fixture> All { get; } = Load();

    /// <summary>Gets each fixture with each reduction it has a reference for.</summary>
    public static TheoryData<string, int> Cases()
    {
        TheoryData<string, int> data = [];
        foreach (Fixture fixture in All)
        {
            foreach (int reduce in fixture.References.Keys)
            {
                data.Add(fixture.Name, reduce);
            }
        }

        return data;
    }

    public static Fixture Get(string name) => All.Single(f => f.Name == name);

    public static byte[] ReadBytes(string name) => File.ReadAllBytes(Path.Combine(Directory, name));

    private static List<Fixture> Load()
    {
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Directory, "manifest.json")));
        List<Fixture> fixtures = [];
        foreach (JsonElement e in manifest.RootElement.EnumerateArray())
        {
            Dictionary<int, string[]> references = e.GetProperty("references").EnumerateObject()
                .ToDictionary(p => int.Parse(p.Name), p => p.Value.EnumerateArray().Select(f => f.GetString()).ToArray());
            fixtures.Add(new Fixture(e.GetProperty("name").GetString(), e.GetProperty("tolerance").GetInt32(), references));
        }

        return fixtures;
    }

    /// <summary>One fixture: its file name, how far a sample may be from the reference, and the reference PGX files per reduction.</summary>
    public sealed record Fixture(string Name, int Tolerance, IReadOnlyDictionary<int, string[]> References)
    {
        public bool IsJp2 => this.Name.EndsWith(".jp2", StringComparison.Ordinal);

        public IEnumerable<Pgx> ReadReferences(int reduce)
            => this.References[reduce].Select(f => Pgx.Read(Path.Combine(Directory, "reference", f)));
    }

    /// <summary>A PGX file: one component, as <c>opj_decompress</c> writes it.</summary>
    public sealed record Pgx(int Width, int Height, int BitDepth, bool IsSigned, int[] Samples)
    {
        public static Pgx Read(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            int end = Array.IndexOf(bytes, (byte)'\n');

            // "PG ML + 8 61 47": byte order, sign, depth, width, height. The T.803 references also write
            // "PG ML 8 61 47" and "PG ML -4 61 47", some with CRLF; an absent sign means unsigned.
            Match header = Regex.Match(Encoding.ASCII.GetString(bytes, 0, end), @"^PG\s*(ML|LM)\s*([+-]?)\s*(\d+)\s+(\d+)\s+(\d+)\s*$");
            Assert.True(header.Success, $"{path} has no PGX header");
            bool bigEndian = header.Groups[1].Value == "ML";
            bool signed = header.Groups[2].Value == "-";
            int depth = int.Parse(header.Groups[3].Value);
            int width = int.Parse(header.Groups[4].Value);
            int height = int.Parse(header.Groups[5].Value);
            int bytesPerSample = depth <= 8 ? 1 : 2;
            int[] samples = new int[width * height];
            ReadOnlySpan<byte> data = bytes.AsSpan(end + 1);
            Assert.Equal(samples.Length * bytesPerSample, data.Length);
            for (int i = 0; i < samples.Length; i++)
            {
                int v = bytesPerSample == 1 ? data[i]
                    : bigEndian ? (data[2 * i] << 8) | data[(2 * i) + 1]
                    : data[2 * i] | (data[(2 * i) + 1] << 8);
                if (signed)
                {
                    v = bytesPerSample == 1 ? (sbyte)v : (short)v;
                }

                samples[i] = v;
            }

            return new Pgx(width, height, depth, signed, samples);
        }
    }
}
