// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Raw;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Cr3;

/// <summary>
/// Decodes the raw image of a CR3 file, which is in Canon's own codec, CRX.
/// </summary>
internal static class CrxDecoder
{
    // The most tiles that a sample has, side by side (docs/cr3/crx.md, entry 6).
    private const int MaxTileColumns = 2;

    // No band of a plane this wide has a single column: each of the three levels halves the width at most.
    private const int MinWidthOfTwoBitRows = 2 << CrxWaveletPlaneDecoder.Levels;

    /// <summary>
    /// Decodes the raw mosaic.
    /// </summary>
    /// <param name="configuration">The configuration, which gives the allocator and the degree of parallelism.</param>
    /// <param name="stream">The stream of the file.</param>
    /// <param name="image">The raw image.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The samples of the whole sensor. The caller disposes them.</returns>
    /// <exception cref="InvalidImageContentException">The coded image is not valid.</exception>
    /// <exception cref="InvalidMemoryOperationException">The image exceeds the allocation limit.</exception>
    /// <exception cref="NotSupportedException">The image is in a form that no known file has.</exception>
    public static Buffer2D<ushort> Decode(Configuration configuration, Stream stream, Cr3RawImage image, CancellationToken cancellationToken)
    {
        CheckSupported(image);
        CrxPlane[] planes = ReadHeaders(stream, image, out (long Offset, int Length) mapRange);

        MemoryAllocator allocator = configuration.MemoryAllocator;
        var dataRange = new Cr3Range(image.Data.Offset + image.HeadersLength, image.Data.Length - image.HeadersLength);
        using IMemoryOwner<byte> data = dataRange.ReadBytes(stream, allocator);
        using CrxQuantizerMap map = image.Form == CrxForm.QuantizerMap
            ? CrxQuantizerMap.Decode(data.Memory.Span.Slice((int)mapRange.Offset, mapRange.Length), planes[0].Size, allocator, cancellationToken)
            : null;
        Buffer2D<ushort> mosaic = allocator.Allocate2D<ushort>(image.Size.Width, image.Size.Height);
        try
        {
            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = configuration.MaxDegreeOfParallelism,
                CancellationToken = cancellationToken,
            };
            Parallel.For(0, planes.Length, options, i =>
            {
                CrxPlane plane = planes[i];
                if (image.Form == CrxForm.Lossless)
                {
                    CrxSubband band = plane.Subbands[0];
                    CrxPlaneDecoder.Decode(data.Memory.Span.Slice((int)band.Offset, band.Length), plane, mosaic, allocator, cancellationToken);
                    return;
                }

                CrxWaveletPlaneDecoder.Decode(data.Memory, plane, map, mosaic, allocator, cancellationToken);
            });
            return mosaic;
        }
        catch (AggregateException exception)
        {
            mosaic.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            ExceptionDispatchInfo.Capture(exception.InnerExceptions[0]).Throw();
            throw;
        }
        catch
        {
            mosaic.Dispose();
            throw;
        }
    }

    // docs/cr3/crx.md, "What is refused".
    private static void CheckSupported(Cr3RawImage image)
    {
        if (image.Form == CrxForm.Unknown)
        {
            throw new NotSupportedException("This CR3 raw image has codec fields that no known file has, which is not supported.");
        }

        if (image.BitsPerSample != CrxPlaneDecoder.BitsPerSample)
        {
            throw new NotSupportedException($"A CR3 raw image of {image.BitsPerSample} bits is not supported, only one of {CrxPlaneDecoder.BitsPerSample} bits is.");
        }

        if (image.CfaPattern != CfaPattern.Rggb)
        {
            throw new NotSupportedException($"A CR3 raw image with the CFA pattern {image.CfaPattern} is not supported, only {CfaPattern.Rggb} is.");
        }

        Size tile = image.TileSize;
        if (image.TileColumns > MaxTileColumns
            || image.Size != new Size(tile.Width * image.TileColumns, tile.Height)
            || ((tile.Width | tile.Height) & 1) != 0)
        {
            throw new NotSupportedException(
                $"A CR3 raw image of {image.Size.Width}x{image.Size.Height} in tiles of {tile.Width}x{tile.Height} is not supported, only one or two equal tiles side by side with even sizes are.");
        }

        if (image.Form == CrxForm.Lossless)
        {
            return;
        }

        if (image.Form == CrxForm.QuantizerMap && image.TileColumns > 1)
        {
            throw new NotSupportedException("A C-RAW image with a quantizer map and more than one tile is not supported.");
        }

        // Entry 37 is known only for planes of an even width.
        const int MinTileSize = 2 * CrxWaveletPlaneDecoder.MinPlaneSize;
        if (tile.Width < MinTileSize || tile.Height < MinTileSize || (image.TileColumns > 1 && tile.Width % 4 != 0))
        {
            throw new NotSupportedException($"A C-RAW image in {image.TileColumns} tiles of {tile.Width}x{tile.Height} is not supported.");
        }
    }

    private static CrxPlane[] ReadHeaders(Stream stream, Cr3RawImage image, out (long Offset, int Length) map)
    {
        int length = CrxHeaders.GetLength(image.Form, image.TileColumns);
        if (image.HeadersLength != length || image.Data.Length <= length)
        {
            throw new InvalidImageContentException(
                $"CR3 raw track of {image.Data.Length} bytes states {image.HeadersLength} bytes of headers for {image.TileColumns} tiles.");
        }

        Span<byte> headers = stackalloc byte[length];
        Cr3BoxReader.Fill(stream, image.Data.Offset, headers);
        CrxPlane[] planes = CrxHeaders.Read(image, headers, out map);

        // A run that fills a row takes two bits (entries 24 and 29), and nothing shorter codes two columns or more. A row of
        // one column takes one bit, and so does a value of the map. So this refuses a short plane before the mosaic is
        // allocated, and a short map before the map is.
        int rowBits = planes[0].Size.Width >= MinWidthOfTwoBitRows ? 2 : 1;
        foreach (CrxPlane plane in planes)
        {
            for (int band = 0; band < plane.Subbands.Length; band++)
            {
                int rows = image.Form == CrxForm.Lossless ? plane.Size.Height : CrxWaveletPlaneDecoder.GetBandHeight(plane.Size.Height, band);
                if (plane.Subbands[band].Length * 8L < (long)rows * rowBits)
                {
                    throw new InvalidImageContentException($"CR3 raw subband of {plane.Subbands[band].Length} bytes is too short for {rows} rows.");
                }
            }
        }

        if (image.Form == CrxForm.QuantizerMap)
        {
            Size size = CrxQuantizerMap.GetSize(planes[0].Size);
            if (map.Length * 8L < (long)size.Width * size.Height)
            {
                throw new InvalidImageContentException($"CR3 quantizer map of {map.Length} bytes is too short for {size.Width}x{size.Height} values.");
            }
        }

        return planes;
    }
}
