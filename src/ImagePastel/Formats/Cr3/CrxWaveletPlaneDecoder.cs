// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Threading;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Decodes one plane of a C-RAW image: ten bands of quantized coefficients and three levels of the 5/3 wavelet.
/// </summary>
/// <remarks>
/// The numbers in the comments are the entries of docs/cr3/crx.md, which give the source of each rule and value.
/// </remarks>
internal static class CrxWaveletPlaneDecoder
{
    /// <summary>
    /// The only number of wavelet levels that the rules are known for (entry 32).
    /// </summary>
    public const int Levels = 3;

    /// <summary>
    /// The number of bands of a plane (entry 33).
    /// </summary>
    public const int BandCount = 1 + (3 * Levels);

    /// <summary>
    /// The smallest width and height of a plane in which no band is empty (entry 36).
    /// </summary>
    public const int MinPlaneSize = 5;

    private const int MaxSample = (1 << CrxPlaneDecoder.BitsPerSample) - 1;

    private const int SampleOffset = 1 << (CrxPlaneDecoder.BitsPerSample - 1);

    private const int RowsPerCancellationCheck = 16;

    /// <summary>
    /// Gets the number of rows of a band. The bands are in file order: LL3, HL3, LH3, HH3, HL2 and so on (entry 33).
    /// </summary>
    /// <param name="height">The height of the plane.</param>
    /// <param name="band">The number of the band.</param>
    public static int GetBandHeight(int height, int band)
    {
        for (int level = 1; level < GetLevel(band); level++)
        {
            height = (height + 1) / 2;
        }

        return band != 0 && (band - 1) % 3 > 0 ? height / 2 : (height + 1) / 2;
    }

    /// <summary>
    /// Decodes a plane into its places in the mosaic.
    /// </summary>
    /// <param name="data">The coded image, without its headers.</param>
    /// <param name="plane">The plane, which lies inside the mosaic.</param>
    /// <param name="map">The quantizer map, or null if the image has none.</param>
    /// <param name="mosaic">The whole sensor.</param>
    /// <param name="allocator">The allocator for the rows that the bands and the wavelet keep.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <exception cref="InvalidImageContentException">The coded plane is not valid.</exception>
    public static void Decode(ReadOnlyMemory<byte> data, CrxPlane plane, CrxQuantizerMap map, Buffer2D<ushort> mosaic, MemoryAllocator allocator, CancellationToken cancellationToken)
    {
        Span<LevelWidths> widths = stackalloc LevelWidths[Levels];
        GetWidths(plane, widths);
        int mapWidth = map is null ? 0 : CrxQuantizerMap.GetSize(plane.Size).Width;

        int length = CrxBandDecoder.GetBufferLength(widths[Levels - 1].Low, mapWidth);
        foreach (LevelWidths level in widths)
        {
            length += CrxWaveletLevel.GetBufferLength(level.Output, plane.HasLeftTile, plane.HasRightTile)
                + CrxBandDecoder.GetBufferLength(level.Low, mapWidth)
                + (2 * CrxBandDecoder.GetBufferLength(level.High, mapWidth));
        }

        using IMemoryOwner<int> owner = allocator.Allocate<int>(length, AllocationOptions.Clean);
        Memory<int> buffer = owner.Memory;
        CrxBandDecoder ll = CreateBand(0, widths[Levels - 1].Low, ref buffer);
        CrxWaveletLevel wavelet = null;
        for (int level = Levels; level > 0; level--)
        {
            LevelWidths width = widths[level - 1];
            int first = 1 + (3 * (Levels - level));
            int height = GetBandHeight(plane.Size.Height, first) + GetBandHeight(plane.Size.Height, first + 1);
            CrxBandDecoder hl = CreateBand(first, width.High, ref buffer);
            CrxBandDecoder lh = CreateBand(first + 1, width.Low, ref buffer);
            CrxBandDecoder hh = CreateBand(first + 2, width.High, ref buffer);
            Memory<int> lines = Take(ref buffer, CrxWaveletLevel.GetBufferLength(width.Output, plane.HasLeftTile, plane.HasRightTile));
            wavelet = new CrxWaveletLevel(wavelet, ll, hl, lh, hh, new Size(width.Output, height), plane.HasLeftTile, plane.HasRightTile, lines);
        }

        for (int y = 0; y < plane.Size.Height; y++)
        {
            if (y % RowsPerCancellationCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            // Entry 65.
            ReadOnlySpan<int> row = wavelet.ReadRow().Slice(0, plane.Size.Width);
            Span<ushort> target = mosaic.DangerousGetRowSpan(plane.Origin.Y + (2 * y)).Slice(plane.Origin.X);
            for (int x = 0; x < row.Length; x++)
            {
                target[2 * x] = (ushort)Math.Min(Math.Max(row[x] + SampleOffset, 0), MaxSample);
            }
        }

        CrxBandDecoder CreateBand(int band, int width, ref Memory<int> buffer)
        {
            CrxSubband subband = plane.Subbands[band];
            return new CrxBandDecoder(
                data.Slice((int)subband.Offset, subband.Length),
                subband,
                new Size(width, GetBandHeight(plane.Size.Height, band)),
                GetLevel(band),
                band == 0,
                map,
                Take(ref buffer, CrxBandDecoder.GetBufferLength(width, mapWidth)));
        }
    }

    private static int GetLevel(int band) => band == 0 ? Levels : Levels - ((band - 1) / 3);

    private static Memory<int> Take(ref Memory<int> buffer, int length)
    {
        Memory<int> taken = buffer.Slice(0, length);
        buffer = buffer.Slice(length);
        return taken;
    }

    // Entries 36 to 38, finest level first.
    private static void GetWidths(CrxPlane plane, Span<LevelWidths> widths)
    {
        int output = plane.Size.Width + (plane.HasRightTile ? 1 : 0);
        for (int level = 0; level < widths.Length; level++)
        {
            int low = (output + 1) / 2;
            int high = (plane.HasRightTile ? low : output / 2) + (plane.HasLeftTile ? 1 : 0);
            if (plane.HasRightTile && level < widths.Length - 1)
            {
                low |= 1;
            }

            widths[level] = new LevelWidths(output, low, high);
            output = low;
        }
    }

    /// <summary>
    /// The width of the output of a level, and the widths of its bands of low and of high horizontal frequencies.
    /// </summary>
    private readonly struct LevelWidths
    {
        public LevelWidths(int output, int low, int high)
        {
            this.Output = output;
            this.Low = low;
            this.High = high;
        }

        public int Output { get; }

        public int Low { get; }

        public int High { get; }
    }
}
