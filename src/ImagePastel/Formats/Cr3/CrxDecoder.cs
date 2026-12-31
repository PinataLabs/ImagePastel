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
/// Decodes the raw image of a CR3 file, which is in Canon's own codec, CRX. Only the lossless form is supported.
/// </summary>
internal static class CrxDecoder
{
    // The most tiles that a lossless sample has, side by side (docs/cr3/crx.md, entry 6).
    private const int MaxTileColumns = 2;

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
    /// <exception cref="NotSupportedException">The image is a C-RAW image, or in a form that no known file has.</exception>
    public static Buffer2D<ushort> Decode(Configuration configuration, Stream stream, Cr3RawImage image, CancellationToken cancellationToken)
    {
        CheckSupported(image);
        CrxPlane[] planes = ReadHeaders(stream, image);

        MemoryAllocator allocator = configuration.MemoryAllocator;
        var dataRange = new Cr3Range(image.Data.Offset + image.HeadersLength, image.Data.Length - image.HeadersLength);
        using IMemoryOwner<byte> data = dataRange.ReadBytes(stream, allocator);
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
                ReadOnlySpan<byte> coded = data.Memory.Span.Slice((int)plane.Offset, plane.Length);
                CrxPlaneDecoder.Decode(coded, plane, mosaic, allocator, cancellationToken);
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
        if (image.Kind == Cr3RawKind.CRaw)
        {
            throw new NotSupportedException("This CR3 file is a C-RAW file. Its lossy raw image is not supported, only the lossless RAW is.");
        }

        if (!image.HasKnownCodecFields)
        {
            throw new NotSupportedException("This CR3 raw image has codec fields that no known lossless file has, which is not supported.");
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
    }

    private static CrxPlane[] ReadHeaders(Stream stream, Cr3RawImage image)
    {
        int length = CrxHeaders.GetLength(image.TileColumns);
        if (image.HeadersLength != length || image.Data.Length <= length)
        {
            throw new InvalidImageContentException(
                $"CR3 raw track of {image.Data.Length} bytes states {image.HeadersLength} bytes of headers for {image.TileColumns} tiles.");
        }

        Span<byte> headers = stackalloc byte[length];
        Cr3BoxReader.Fill(stream, image.Data.Offset, headers);
        CrxPlane[] planes = CrxHeaders.Read(image, headers);

        // Every row takes at least one bit, so this refuses a short plane before the mosaic is allocated.
        foreach (CrxPlane plane in planes)
        {
            if (plane.Length * 8L < plane.Size.Height)
            {
                throw new InvalidImageContentException($"CR3 raw plane of {plane.Length} bytes is too short for {plane.Size.Height} rows.");
            }
        }

        return planes;
    }
}
