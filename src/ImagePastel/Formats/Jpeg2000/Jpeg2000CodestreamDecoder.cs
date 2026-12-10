// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jpeg2000.Codestream;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>
/// Decodes a JPEG 2000 codestream (ITU-T T.800 Annex A to G) to its components.
/// </summary>
internal static class Jpeg2000CodestreamDecoder
{
    // T.800 Table A.15: a tile-component has at most 32 decomposition levels.
    private const int MaxDecompositionLevels = 32;

    /// <summary>Reads the main header up to and including SIZ, without decoding any tile.</summary>
    public static Jpeg2000CodestreamInfo Identify(ReadOnlySpan<byte> codestream)
    {
        BigEndianReader reader = new(codestream);
        ImageSize size = CodestreamLayout.ReadImageSize(ref reader);
        int maxBitDepth = 0;
        foreach (ComponentSize component in size.Components)
        {
            maxBitDepth = Math.Max(maxBitDepth, component.BitDepth);
        }

        return new Jpeg2000CodestreamInfo(size.Area.Width, size.Area.Height, size.Components.Length, maxBitDepth);
    }

    /// <summary>Decodes every tile and returns the image area's size and components at the decoded resolution.</summary>
    public static (int Width, int Height, Jpeg2000Component[] Components) Decode(ReadOnlySpan<byte> codestream, Jpeg2000RawDecoderOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int discardLevels = options.DiscardLevels;
        if (discardLevels < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "DiscardLevels must not be negative.");
        }

        BigEndianReader reader = new(codestream);
        ImageSize size = CodestreamLayout.ReadImageSize(ref reader);
        if (discardLevels > MaxDecompositionLevels)
        {
            throw new InvalidImageContentException($"Cannot discard {discardLevels} resolution levels. A JPEG 2000 tile-component has at most {MaxDecompositionLevels} decomposition levels.");
        }

        if (size.CountSamples(discardLevels) > options.MaxSamples)
        {
            throw new InvalidMemoryOperationException("The JPEG 2000 image holds more samples than Jpeg2000RawDecoderOptions.MaxSamples allows.");
        }

        MemoryBudget budget = new(options.MaxMemoryBytes);
        CodestreamLayout layout = CodestreamLayout.Read(ref reader, size);

        GridRectangle[] bounds = new GridRectangle[size.Components.Length];
        int[][] samples = new int[bounds.Length][];
        bool everyTileIsPresent = Array.TrueForAll(layout.Tiles, tile => tile is not null);
        for (int c = 0; c < bounds.Length; c++)
        {
            bounds[c] = size.ComponentBounds(size.Area, c, discardLevels);
            samples[c] = budget.Allocate<int>(bounds[c].Area, sizeof(int));
            if (!everyTileIsPresent && !size.Components[c].IsSigned)
            {
                // A tile with no tile-part has no coefficients, which decodes to the DC level.
                samples[c].AsSpan().Fill(1 << (size.Components[c].BitDepth - 1));
            }
        }

        TileDecoder tileDecoder = new(layout, discardLevels, budget, cancellationToken);
        for (int t = 0; t < layout.Tiles.Length; t++)
        {
            if (layout.Tiles[t] is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                tileDecoder.Decode(codestream, t, samples);
            }
        }

        Jpeg2000Component[] components = new Jpeg2000Component[bounds.Length];
        for (int c = 0; c < components.Length; c++)
        {
            ComponentSize component = size.Components[c];
            components[c] = new Jpeg2000Component(bounds[c].Width, bounds[c].Height, component.HorizontalSeparation, component.VerticalSeparation, component.BitDepth, component.IsSigned, samples[c]);
        }

        GridRectangle area = size.ReducedArea(discardLevels);
        return (area.Width, area.Height, components);
    }
}
