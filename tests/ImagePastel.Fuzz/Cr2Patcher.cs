// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// Turns an input of the <c>cr2-fields</c> target into a CR2 file: a seed of <see cref="Cr2SeedGenerator"/> with some
/// bytes overwritten. Most mutations of a whole file insert or erase bytes, which breaks every offset after
/// them, so the <c>cr2</c> target rarely gets a damaged field past the container checks.
/// </summary>
internal static class Cr2Patcher
{
    public const string TemplateFolder = "cr2-templates";

    private const int PatchSize = 3;

    private static readonly byte[][] Templates = Directory
        .GetFiles(Path.Combine(AppContext.BaseDirectory, TemplateFolder), "*.cr2")
        .OrderBy(f => f, StringComparer.Ordinal)
        .Select(File.ReadAllBytes)
        .ToArray();

    /// <summary>
    /// Builds the file.
    /// </summary>
    /// <param name="data">The template's index, then for each patch the 16-bit little-endian offset and the byte to write.</param>
    /// <returns>The file.</returns>
    public static byte[] Apply(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return [];
        }

        byte[] file = Templates[data[0] % Templates.Length].AsSpan().ToArray();
        for (int i = 1; i + PatchSize <= data.Length; i += PatchSize)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(i)) % file.Length;
            file[offset] = data[i + 2];
        }

        return file;
    }

    // One input for each template, whose patch writes the 'I' that the file starts with.
    public static void WriteSeeds(string corpus)
    {
        for (int i = 0; i < Templates.Length; i++)
        {
            File.WriteAllBytes(Path.Combine(corpus, $"template-{i}"), [(byte)i, 0, 0, (byte)'I']);
        }
    }
}
