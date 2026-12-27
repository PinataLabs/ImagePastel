// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr2;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// Shrinks the committed CR2 samples into seeds of a few KB. Each seed keeps its camera's directories, MakerNote and
/// Huffman tables, but the sensor is a 32x24 crop with a small preview, because a fuzzer cannot work on files of 10 MB.
/// </summary>
internal static class Cr2SeedGenerator
{
    private const int Width = 32;
    private const int Height = 24;

    // Columns left of the active area, which measure the black level, and rows above it.
    private const int LeftBorder = 8;
    private const int TopBorder = 4;

    // Where both sRAW and mRAW samples hold the levels of their colours (build/cr2-sraw.md).
    private const int SampleLevelsIndex = 0x4E;
    private const ushort ColourlessDifference = 16384;
    private const ushort UnknownVersion = 2;

    private static readonly Recipe[] Recipes =
    [
        new("eos-20d", "one-slice", 1, [0x11, 0x11], null),
        new("eos-350d", "two-slices", 1, [0x11, 0x11], [1, 16, 16]),
        new("eos-1000d", "uneven-slices", 1, [0x11, 0x11], [1, 12, 20]),
        new("eos-40d", "three-slices", 1, [0x11, 0x11], [2, 8, 16]),
        new("eos-40d", "four-components", 1, [0x11, 0x11, 0x11, 0x11], [1, 16, 16]),

        // The 5D Mark IV codes a frame twice as wide and half as high as its sensor.
        new("eos-40d", "wide-frame", 2, [0x11, 0x11, 0x11, 0x11], [1, 16, 16]),
        new("eos-40d", "black-mask", 1, [0x11, 0x11], [1, 16, 16]) { HasBlackMask = true },
        new("eos-40d", "clipped", 1, [0x11, 0x11], [1, 16, 16]) { ClippedLevel = 13824 },

        // The decoder drops this camera's two leading samples.
        new("eos-1000d", "leading-samples", 1, [0x11, 0x11], [1, 16, 16]) { Model = "Canon EOS-1D Mark III" },

        // The slices count samples, and hold whole groups: 4 samples for 2 pixels of sRAW, and 6 for 2x2 pixels of mRAW.
        SRaw("sraw"),
        MRaw("mraw"),

        // No committed sample has the versions below, so these seeds change the version of the two above.
        SRaw("version-7") with { Version = 7 },
        MRaw("version-9-no-borders") with { Version = 9, HasBorders = false },
        SRaw("version-11") with { Version = 11, LevelsIndex = 0x7B },
        SRaw("version-12-clipped") with { Version = 12, LevelsIndex = 0x80, ClippedLevel = 13408 },
        SRaw("version-15-no-borders") with { Version = 15, LevelsIndex = 0x80, HasBorders = false },

        // The EOS 6D and 70D code an mRAW frame with the sides of the image swapped, and the 5D Mark IV one half as wide
        // and twice as high.
        MRaw("version-10-swapped-frame") with { Version = 10, LevelsIndex = 0x7B, Frame = new Size(Height, Width) },
        MRaw("version-13-tall-frame-clipped") with { Version = 13, LevelsIndex = 0x80, Frame = new Size(Width / 2, Height * 2), ClippedLevel = 14708 },

        // The EOS-1D Mark III, whose sRAW files the decoder refuses to develop.
        SRaw("version-2") with { Version = UnknownVersion },
    ];

    public static void Write(string samples, string corpus)
    {
        Directory.CreateDirectory(corpus);
        foreach (Recipe recipe in Recipes)
        {
            byte[] seed = Shrink(File.ReadAllBytes(Path.Combine(samples, recipe.Sample + ".cr2")), recipe);
            string name = $"{recipe.Sample}-{recipe.Name}.cr2";
            File.WriteAllBytes(Path.Combine(corpus, name), seed);
            Console.WriteLine($"{name}\t{seed.Length} bytes");
        }
    }

    private static byte[] Shrink(byte[] sample, Recipe recipe)
    {
        TiffDirectory[] directories = TiffDirectory.ReadChain(sample);
        TiffDirectory raw = directories[3];
        byte[] rawStrip = raw.GetBytes(TiffDirectory.StripOffsets, TiffDirectory.StripByteCounts, sample);

        LosslessJpegWriter writer = new(rawStrip);
        bool isSubsampled = recipe.SamplingFactors[0] != 0x11;
        ActiveBorders borders = new(LeftBorder, TopBorder);
        ushort[] crop = null;
        byte[] strip;
        if (isSubsampled)
        {
            Size frame = recipe.Frame ?? new Size(Width, Height);
            strip = writer.Write(frame.Width, frame.Height, recipe.SamplingFactors, SyntheticSamples(frame, recipe));
        }
        else
        {
            crop = Crop(sample, out borders);
            if (recipe.ClippedLevel is { } level)
            {
                crop.AsSpan(crop.Length / 2).Fill(level);
            }

            ushort[] coded = Slice(crop, recipe.Slices ?? [0, 0, Width]);
            int components = recipe.SamplingFactors.Length;
            int lineLength = Width * recipe.WidthFactor;
            strip = writer.Write(
                lineLength / components,
                Height / recipe.WidthFactor,
                recipe.SamplingFactors,
                (component, x, y) => coded[(y * lineLength) + (x * components) + component]);
        }

        if (recipe.Slices is not null)
        {
            raw.Set(TiffDirectory.Slices, recipe.Slices);
        }

        TiffDirectory first = directories[0];
        if (recipe.Model is not null)
        {
            first.Set(TiffDirectory.Model, Encoding.ASCII.GetBytes(recipe.Model + "\0"));
        }

        TiffDirectory makerNote = first.Child(TiffDirectory.Exif).Child(TiffDirectory.MakerNote);
        SetSensorInfo(makerNote, borders, recipe);
        if (recipe.Version is { } version)
        {
            SetSRawLayout(makerNote, version, recipe.LevelsIndex);
        }

        byte[] seed = TiffDirectory.WriteChain(directories, CreatePreview(), strip);
        if (crop is not null && recipe.Model is null)
        {
            CheckMosaic(seed, crop, recipe);
        }

        if (isSubsampled)
        {
            CheckDevelops(seed, recipe);
        }

        return seed;
    }

    private static void CheckMosaic(byte[] seed, ushort[] crop, Recipe recipe)
    {
        using Image<L16> mosaic = DecodeMosaic(seed);
        for (int i = 0; i < crop.Length; i++)
        {
            if (mosaic[i % Width, i / Width].PackedValue != crop[i])
            {
                throw new InvalidOperationException($"The {recipe.Name} seed of {recipe.Sample} does not decode to the samples it was made from.");
            }
        }
    }

    private static void CheckDevelops(byte[] seed, Recipe recipe)
    {
        bool develops = true;
        try
        {
            using Image photo = new Cr2Decoder().Decode(Configuration.Default, new MemoryStream(seed), CancellationToken.None);
        }
        catch (NotSupportedException)
        {
            develops = false;
        }

        if (develops != (recipe.Version is not UnknownVersion))
        {
            throw new InvalidOperationException($"The {recipe.Name} seed of {recipe.Sample} develops: {develops}.");
        }
    }

    private static Image<L16> DecodeMosaic(byte[] file)
        => new Cr2Decoder { Target = Cr2DecodeTarget.RawMosaic }.Decode<L16>(Configuration.Default, new MemoryStream(file), CancellationToken.None);

    // ExifTool, "Canon SensorInfo Tags": the width and height, the borders of the active area from index 5, and those of
    // the black mask from index 9. The right and bottom borders are inclusive.
    private static void SetSensorInfo(TiffDirectory makerNote, ActiveBorders borders, Recipe recipe)
    {
        ushort[] info = makerNote.GetShorts(TiffDirectory.SensorInfo);
        info[1] = Width;
        info[2] = Height;
        info[5] = (ushort)(recipe.HasBorders ? borders.Left : 0);
        info[6] = (ushort)(recipe.HasBorders ? borders.Top : 0);
        info[7] = (ushort)(Width - (recipe.HasBorders ? 3 : 1));
        info[8] = (ushort)(Height - (recipe.HasBorders ? 3 : 1));
        if (recipe.HasBlackMask)
        {
            info[9] = 1;
            info[10] = 4;
            info[11] = 4;
            info[12] = Height - 5;
        }

        makerNote.Set(TiffDirectory.SensorInfo, info);
    }

    // The four levels move from their place in the sample to that of the version (build/cr2-sraw.md).
    private static void SetSRawLayout(TiffDirectory makerNote, ushort version, int levelsIndex)
    {
        ushort[] colorData = makerNote.GetShorts(TiffDirectory.ColorData);
        colorData[0] = version;
        colorData.AsSpan(SampleLevelsIndex, 4).ToArray().CopyTo(colorData, levelsIndex);
        makerNote.Set(TiffDirectory.ColorData, colorData);
    }

    // The crop starts on an even row and column, so the CFA pattern tag still holds.
    private static ushort[] Crop(byte[] sample, out ActiveBorders borders)
    {
        using Image<L16> mosaic = DecodeMosaic(sample);
        Rectangle active = mosaic.Metadata.GetCr2Metadata().ActiveArea;
        int left = (active.X - LeftBorder) & ~1;
        int top = (active.Y - TopBorder) & ~1;
        borders = new ActiveBorders(active.X - left, active.Y - top);

        ushort[] crop = new ushort[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                crop[(y * Width) + x] = mosaic[left + x, top + y].PackedValue;
            }
        }

        return crop;
    }

    private static ushort[] Slice(ushort[] mosaic, ushort[] slices)
    {
        List<ushort> coded = new(mosaic.Length);
        int left = 0;
        for (int slice = 0; slice <= slices[0]; slice++)
        {
            int width = slice < slices[0] ? slices[1] : slices[2];
            for (int y = 0; y < Height; y++)
            {
                coded.AddRange(mosaic.AsSpan((y * Width) + left, width));
            }

            left += width;
        }

        return coded.ToArray();
    }

    // No public API gives the YCbCr samples of the sRAW and mRAW files.
    private static Func<int, int, int, ushort> SyntheticSamples(Size frame, Recipe recipe) => (component, x, y) =>
    {
        bool isLuma = component == 0;
        int rows = isLuma ? frame.Height : frame.Height / (recipe.SamplingFactors[0] & 15);
        if (recipe.ClippedLevel is { } level && y >= rows / 2)
        {
            return isLuma ? level : ColourlessDifference;
        }

        return (ushort)((isLuma ? 2048 : ColourlessDifference) + (x * 96) + (y * 32) + (((x * 7) + (y * 13)) % 11));
    };

    private static Recipe SRaw(string name) => new("eos-40d-sraw2", name, 1, [0x21, 0x11, 0x11], [3, 16, 16]);

    private static Recipe MRaw(string name) => new("eos-50d-mraw", name, 1, [0x22, 0x11, 0x11], [2, 30, 36]);

    private static byte[] CreatePreview()
    {
        using Image<Rgb24> preview = new(16, 8);
        for (int y = 0; y < preview.Height; y++)
        {
            for (int x = 0; x < preview.Width; x++)
            {
                preview[x, y] = new Rgb24((byte)(x * 16), (byte)(y * 31), (byte)((x ^ y) * 8));
            }
        }

        using MemoryStream stream = new();
        preview.Save(stream, new JpegEncoder());
        return stream.ToArray();
    }

    private readonly record struct ActiveBorders(int Left, int Top);

    private sealed record Recipe(string Sample, string Name, int WidthFactor, byte[] SamplingFactors, ushort[] Slices)
    {
        public bool HasBlackMask { get; init; }

        // An active area that is the whole image reads the last stored colour difference of each line and column.
        public bool HasBorders { get; init; } = true;

        // The ColorData version of an sRAW or mRAW seed, unless it is the sample's own, and the index of its four levels.
        public ushort? Version { get; init; }

        public int LevelsIndex { get; init; } = SampleLevelsIndex;

        // The size in the frame header of an sRAW or mRAW seed, unless it is that of the image.
        public Size? Frame { get; init; }

        // The value of the lower half of the sensor: enough photosites for the decoder to detect a white level.
        public ushort? ClippedLevel { get; init; }

        public string Model { get; init; }
    }
}
