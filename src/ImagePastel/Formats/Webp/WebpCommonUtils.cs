// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.InteropServices;
using PinataLabs.ImagePastel.PixelFormats;
#if NETCOREAPP3_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif

namespace PinataLabs.ImagePastel.Formats.Webp;

/// <summary>
/// Utility methods for lossy and lossless webp format.
/// </summary>
internal static class WebpCommonUtils
{
#if NETCOREAPP3_0_OR_GREATER
    private static readonly Vector256<byte> AlphaMaskVector256 = Vector256.Create(0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255);

    private static readonly Vector128<byte> AlphaMask = Vector128.Create(0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255);
#endif

    /// <summary>
    /// Checks if the pixel row is not opaque.
    /// </summary>
    /// <param name="row">The row to check.</param>
    /// <returns>Returns true if alpha has non-0xff values.</returns>
    public static unsafe bool CheckNonOpaque(Span<Bgra32> row)
    {
#if NETCOREAPP3_0_OR_GREATER
        if (Avx2.IsSupported)
        {
            ReadOnlySpan<byte> rowBytes = MemoryMarshal.AsBytes(row);
            int i = 0;
            int length = (row.Length * 4) - 3;
            fixed (byte* src = rowBytes)
            {
                for (; i + 128 <= length; i += 128)
                {
                    Vector256<byte> a0 = Avx.LoadVector256(src + i).AsByte();
                    Vector256<byte> a1 = Avx.LoadVector256(src + i + 32).AsByte();
                    Vector256<byte> a2 = Avx.LoadVector256(src + i + 64).AsByte();
                    Vector256<byte> a3 = Avx.LoadVector256(src + i + 96).AsByte();

                    // The alpha of the result is 255 only if it is 255 in all of them.
                    Vector256<byte> all = Avx2.And(Avx2.And(a0, a1), Avx2.And(a2, a3));
                    Vector256<byte> bits = Avx2.CompareEqual(Avx2.And(all, AlphaMaskVector256), AlphaMaskVector256);
                    int mask = Avx2.MoveMask(bits);
                    if (mask != -1)
                    {
                        return true;
                    }
                }

                for (; i + 64 <= length; i += 64)
                {
                    if (IsNoneOpaque64Bytes(src, i))
                    {
                        return true;
                    }
                }

                for (; i + 32 <= length; i += 32)
                {
                    if (IsNoneOpaque32Bytes(src, i))
                    {
                        return true;
                    }
                }

                for (; i <= length; i += 4)
                {
                    if (src[i + 3] != 0xFF)
                    {
                        return true;
                    }
                }
            }
        }
        else if (Sse2.IsSupported)
        {
            ReadOnlySpan<byte> rowBytes = MemoryMarshal.AsBytes(row);
            int i = 0;
            int length = (row.Length * 4) - 3;
            fixed (byte* src = rowBytes)
            {
                for (; i + 64 <= length; i += 64)
                {
                    if (IsNoneOpaque64Bytes(src, i))
                    {
                        return true;
                    }
                }

                for (; i + 32 <= length; i += 32)
                {
                    if (IsNoneOpaque32Bytes(src, i))
                    {
                        return true;
                    }
                }

                for (; i <= length; i += 4)
                {
                    if (src[i + 3] != 0xFF)
                    {
                        return true;
                    }
                }
            }
        }
        else
#endif
        {
            for (int x = 0; x < row.Length; x++)
            {
                if (row[x].A != 0xFF)
                {
                    return true;
                }
            }
        }

        return false;
    }

#if NETCOREAPP3_0_OR_GREATER
    private static unsafe bool IsNoneOpaque64Bytes(byte* src, int i)
    {
        Vector128<byte> a0 = Sse2.LoadVector128(src + i).AsByte();
        Vector128<byte> a1 = Sse2.LoadVector128(src + i + 16).AsByte();
        Vector128<byte> a2 = Sse2.LoadVector128(src + i + 32).AsByte();
        Vector128<byte> a3 = Sse2.LoadVector128(src + i + 48).AsByte();

        return IsNoneOpaque(Sse2.And(Sse2.And(a0, a1), Sse2.And(a2, a3)));
    }

    private static unsafe bool IsNoneOpaque32Bytes(byte* src, int i)
    {
        Vector128<byte> a0 = Sse2.LoadVector128(src + i).AsByte();
        Vector128<byte> a1 = Sse2.LoadVector128(src + i + 16).AsByte();

        return IsNoneOpaque(Sse2.And(a0, a1));
    }

    // The bits of all pixels to check, combined with And: an alpha is 255 only if it is 255 in each of them.
    private static bool IsNoneOpaque(Vector128<byte> all)
    {
        Vector128<byte> bits = Sse2.CompareEqual(Sse2.And(all, AlphaMask), AlphaMask);
        return Sse2.MoveMask(bits) != 0xFFFF;
    }
#endif
}
