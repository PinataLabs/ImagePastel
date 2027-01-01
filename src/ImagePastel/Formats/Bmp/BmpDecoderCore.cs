// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using PinataLabs.ImagePastel.Common.Helpers;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Bmp;

/// <summary>
/// Performs the bitmap decoding operation.
/// </summary>
/// <remarks>
/// A useful decoding source example can be found at <see href="https://dxr.mozilla.org/mozilla-central/source/image/decoders/nsBMPDecoder.cpp"/>
/// </remarks>
internal sealed class BmpDecoderCore : IImageDecoderInternals
{
    /// <summary>
    /// The default mask for the red part of the color for 16 bit rgb bitmaps.
    /// </summary>
    private const int DefaultRgb16RMask = 0x7C00;

    /// <summary>
    /// The default mask for the green part of the color for 16 bit rgb bitmaps.
    /// </summary>
    private const int DefaultRgb16GMask = 0x3E0;

    /// <summary>
    /// The default mask for the blue part of the color for 16 bit rgb bitmaps.
    /// </summary>
    private const int DefaultRgb16BMask = 0x1F;

    /// <summary>
    /// RLE flag value that indicates following byte has special meaning.
    /// </summary>
    private const int RleCommand = 0x00;

    /// <summary>
    /// RLE flag value marking end of a scan line.
    /// </summary>
    private const int RleEndOfLine = 0x00;

    /// <summary>
    /// RLE flag value marking end of bitmap data.
    /// </summary>
    private const int RleEndOfBitmap = 0x01;

    /// <summary>
    /// RLE flag value marking the start of [x,y] offset instruction.
    /// </summary>
    private const int RleDelta = 0x02;

    /// <summary>
    /// The stream to decode from.
    /// </summary>
    private BufferedReadStream stream;

    /// <summary>
    /// The metadata.
    /// </summary>
    private ImageMetadata metadata;

    /// <summary>
    /// The bitmap specific metadata.
    /// </summary>
    private BmpMetadata bmpMetadata;

    /// <summary>
    /// The file header containing general information.
    /// </summary>
    private BmpFileHeader fileHeader;

    /// <summary>
    /// Indicates which bitmap file marker was read.
    /// </summary>
    private BmpFileMarkerType fileMarkerType;

    /// <summary>
    /// The info header containing detailed information about the bitmap.
    /// </summary>
    private BmpInfoHeader infoHeader;

    /// <summary>
    /// Used for allocating memory during processing operations.
    /// </summary>
    private readonly MemoryAllocator memoryAllocator;

    /// <summary>
    /// The bitmap decoder options.
    /// </summary>
    private readonly IBmpDecoderOptions options;

    /// <summary>
    /// The length in bytes of the icon entry to decode, or null for a bitmap file.
    /// </summary>
    private readonly int? iconEntryLength;

    /// <summary>
    /// The stream position that the pixel offset in <see cref="fileHeader"/> counts from: the start of the file,
    /// or of the icon entry.
    /// </summary>
    private long dataStart;

    /// <summary>
    /// The stream position where the bitmap's data ends: the end of the icon entry, or of the stream.
    /// </summary>
    private long dataEnd;

    /// <summary>
    /// Initializes a new instance of the <see cref="BmpDecoderCore"/> class.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="options">The options.</param>
    /// <param name="iconEntryLength">
    /// Null for a bitmap file. For the bitmap of an icon or cursor, the length of its entry, which must lie inside
    /// the stream. Such a bitmap has no file header, its header gives twice the height, and a 1 bit per pixel
    /// transparency mask follows the pixels.
    /// </param>
    public BmpDecoderCore(Configuration configuration, IBmpDecoderOptions options, int? iconEntryLength = null)
    {
        this.Configuration = configuration;
        this.memoryAllocator = configuration.MemoryAllocator;
        this.options = options;
        this.iconEntryLength = iconEntryLength;
    }

    /// <inheritdoc />
    public Configuration Configuration { get; }

    /// <summary>
    /// Gets the dimensions of the image.
    /// </summary>
    public Size Dimensions => new Size(this.infoHeader.Width, this.infoHeader.Height);

    /// <inheritdoc />
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Image<TPixel> image = null;
        try
        {
            int bytesPerColorMapEntry = this.ReadImageHeaders(stream, out bool inverted, out byte[] palette);
            this.VerifyUncompressedPixelDataLength();
            this.VerifyRlePixelDataLength();

            bool useIconMask = this.iconEntryLength.HasValue && !this.HasIconAlpha();
            if (useIconMask)
            {
                this.VerifyIconMaskLength();
            }

            if (this.infoHeader.Compression is BmpCompression.RLE4 or BmpCompression.RLE8)
            {
                // The RLE reader always reads 4 byte palette entries.
                palette = GetFullPalette(palette, this.infoHeader.BitsPerPixel, 4);
            }
            else if (this.infoHeader.Compression == BmpCompression.RGB && this.infoHeader.BitsPerPixel <= 8)
            {
                palette = GetFullPalette(palette, this.infoHeader.BitsPerPixel, bytesPerColorMapEntry);
            }

            image = new Image<TPixel>(this.Configuration, this.infoHeader.Width, this.infoHeader.Height, this.metadata);

            Buffer2D<TPixel> pixels = image.GetRootFramePixelBuffer();

            switch (this.infoHeader.Compression)
            {
                case BmpCompression.RGB:
                    if (this.infoHeader.BitsPerPixel == 32)
                    {
                        // The top byte of an icon's pixels is alpha with every header version.
                        if (this.iconEntryLength.HasValue || this.bmpMetadata.InfoHeaderType == BmpInfoHeaderType.WinVersion3)
                        {
                            this.ReadRgb32Slow(pixels, this.infoHeader.Width, this.infoHeader.Height, inverted);
                        }
                        else
                        {
                            this.ReadRgb32Fast(pixels, this.infoHeader.Width, this.infoHeader.Height, inverted);
                        }
                    }
                    else if (this.infoHeader.BitsPerPixel == 24)
                    {
                        this.ReadRgb24(pixels, this.infoHeader.Width, this.infoHeader.Height, inverted);
                    }
                    else if (this.infoHeader.BitsPerPixel == 16)
                    {
                        this.ReadRgb16(pixels, this.infoHeader.Width, this.infoHeader.Height, inverted);
                    }
                    else if (this.infoHeader.BitsPerPixel <= 8)
                    {
                        this.ReadRgbPalette(
                            pixels,
                            palette,
                            this.infoHeader.Width,
                            this.infoHeader.Height,
                            this.infoHeader.BitsPerPixel,
                            bytesPerColorMapEntry,
                            inverted);
                    }

                    break;

                case BmpCompression.RLE24:
                    this.ReadRle24(pixels, this.infoHeader.Width, this.infoHeader.Height, inverted);

                    break;

                case BmpCompression.RLE8:
                case BmpCompression.RLE4:
                    this.ReadRle(this.infoHeader.Compression, pixels, palette, this.infoHeader.Width, this.infoHeader.Height, inverted);

                    break;

                case BmpCompression.BitFields:
                case BmpCompression.BI_ALPHABITFIELDS:
                    this.ReadBitFields(pixels, inverted);

                    break;

                default:
                    BmpThrowHelper.ThrowNotSupportedException("Does not support this kind of bitmap files.");

                    break;
            }

            if (useIconMask)
            {
                this.ApplyIconMask(pixels, inverted);
            }

            return image;
        }
        catch (IndexOutOfRangeException e)
        {
            image?.Dispose();
            throw new ImageFormatException("Bitmap does not have a valid format.", e);
        }
        catch
        {
            image?.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        this.ReadImageHeaders(stream, out _, out _);
        return new ImageInfo(new PixelTypeInfo(this.infoHeader.BitsPerPixel), this.infoHeader.Width, this.infoHeader.Height, this.metadata);
    }

    /// <summary>
    /// Returns the y- value based on the given height.
    /// </summary>
    /// <param name="y">The y- value representing the current row.</param>
    /// <param name="height">The height of the bitmap.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    /// <returns>The <see cref="int"/> representing the inverted value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Invert(int y, int height, bool inverted) => (!inverted) ? height - y - 1 : y;

    /// <summary>
    /// Calculates the amount of bytes to pad a row.
    /// </summary>
    /// <param name="width">The image width.</param>
    /// <param name="componentCount">The pixel component count.</param>
    /// <returns>
    /// The padding.
    /// </returns>
    private static int CalculatePadding(int width, int componentCount)
    {
        int padding = (width * componentCount) % 4;

        if (padding != 0)
        {
            padding = 4 - padding;
        }

        return padding;
    }

    /// <summary>
    /// Checks that the stream holds pixel data for every row of an uncompressed bitmap,
    /// so that a small file cannot make the decoder allocate a large pixel buffer.
    /// The padding of the last row may be missing.
    /// </summary>
    private void VerifyUncompressedPixelDataLength()
    {
        if (!this.infoHeader.IsUncompressed)
        {
            return;
        }

        long rowBits = (long)this.infoHeader.Width * this.infoHeader.BitsPerPixel;
        long stride = (rowBits + 31) / 32 * 4;

        // A row can have 2^33 bytes, and there can be 2^31 rows.
        decimal requiredLength = ((decimal)stride * (this.infoHeader.Height - 1)) + ((rowBits + 7) / 8);
        long remainingLength = this.dataEnd - this.stream.Position;
        if (requiredLength > remainingLength)
        {
            BmpThrowHelper.ThrowInvalidImageContentException(
                $"The bitmap needs {requiredLength} bytes of pixel data, but only {remainingLength} bytes remain in the stream.");
        }
    }

    /// <summary>
    /// Gets the stream position of an icon's mask, which follows the pixel data.
    /// </summary>
    /// <returns>The position.</returns>
    private long GetIconMaskPosition()
    {
        long stride = (((long)this.infoHeader.Width * this.infoHeader.BitsPerPixel) + 31) / 32 * 4;
        return this.dataStart + this.fileHeader.Offset + (stride * this.infoHeader.Height);
    }

    /// <summary>
    /// Checks that an icon entry holds its whole mask. The padding of the last row may be missing.
    /// </summary>
    private void VerifyIconMaskLength()
    {
        long width = this.infoHeader.Width;
        long requiredLength = ((width + 31) / 32 * 4 * (this.infoHeader.Height - 1)) + ((width + 7) / 8);
        long remainingLength = Math.Max(0, this.dataEnd - this.GetIconMaskPosition());
        if (requiredLength > remainingLength)
        {
            BmpThrowHelper.ThrowInvalidImageContentException(
                $"The icon needs {requiredLength} bytes of mask data, but only {remainingLength} bytes remain in its entry.");
        }
    }

    /// <summary>
    /// Tells whether an icon has an alpha channel, which then replaces the mask. Windows treats the alpha channel
    /// of a 32 bit icon as absent if every value is zero, and other bit depths have none.
    /// The alpha mask of a header is cleared when there is no alpha, so that the pixels are read as opaque.
    /// </summary>
    /// <returns>True if any pixel has an alpha value above zero.</returns>
    private bool HasIconAlpha()
    {
        if (this.infoHeader.BitsPerPixel != 32)
        {
            return false;
        }

        uint alphaMask = this.infoHeader.Compression == BmpCompression.RGB ? 0xFF000000 : (uint)this.infoHeader.AlphaMask;
        long pixelPosition = this.stream.Position;
        bool hasAlpha = false;

        using (IMemoryOwner<byte> row = this.memoryAllocator.Allocate<byte>(this.infoHeader.Width * 4))
        {
            Span<byte> rowSpan = row.GetSpan();
            for (int y = 0; y < this.infoHeader.Height && alphaMask != 0 && !hasAlpha; y++)
            {
                this.stream.Read(rowSpan);
                for (int offset = 0; offset < rowSpan.Length; offset += 4)
                {
                    if ((BinaryPrimitives.ReadUInt32LittleEndian(rowSpan.Slice(offset)) & alphaMask) != 0)
                    {
                        hasAlpha = true;
                        break;
                    }
                }
            }
        }

        this.stream.Position = pixelPosition;
        if (!hasAlpha)
        {
            this.infoHeader.AlphaMask = 0;
        }

        return hasAlpha;
    }

    /// <summary>
    /// Makes the pixels transparent whose bit is set in the icon's mask. With a pixel color other than black, such
    /// a bit asks Windows to invert the screen. An image cannot hold that, so these pixels become transparent too.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The decoded pixels.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    private void ApplyIconMask<TPixel>(Buffer2D<TPixel> pixels, bool inverted)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int width = this.infoHeader.Width;
        int height = this.infoHeader.Height;
        int rowLength = (int)((width + 7L) / 8);
        long stride = (width + 31L) / 32 * 4;
        long maskPosition = this.GetIconMaskPosition();

        TPixel transparent = default;
        transparent.FromRgba32(default);

        using IMemoryOwner<byte> row = this.memoryAllocator.Allocate<byte>(rowLength);
        Span<byte> rowSpan = row.GetSpan();
        for (int y = 0; y < height; y++)
        {
            this.stream.Position = maskPosition + (y * stride);
            this.stream.Read(rowSpan);
            Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(Invert(y, height, inverted));
            for (int x = 0; x < width; x++)
            {
                if ((rowSpan[x >> 3] & (0x80 >> (x & 7))) != 0)
                {
                    pixelRow[x] = transparent;
                }
            }
        }
    }

    /// <summary>
    /// Checks that the stream holds enough data to cover every pixel of a run length encoded bitmap,
    /// so that a small file cannot make the decoder allocate a large pixel buffer.
    /// </summary>
    /// <remarks>
    /// No RLE command moves the decoder further per byte than a delta: 4 bytes that skip up to 255 rows and 255 pixels.
    /// A run covers at most 255 pixels and an end of line at most one row. The end of bitmap command is counted
    /// like a delta, so a bitmap with nothing but that command may be up to 255 rows tall.
    /// </remarks>
    private void VerifyRlePixelDataLength()
    {
        if (this.infoHeader.Compression is not (BmpCompression.RLE4 or BmpCompression.RLE8 or BmpCompression.RLE24))
        {
            return;
        }

        // The uncompressed bitmap is held in one buffer, which must not be longer than int.MaxValue bytes.
        long pixelCount = (long)this.infoHeader.Width * this.infoHeader.Height;
        long bufferLength = this.infoHeader.Compression is BmpCompression.RLE24 ? pixelCount * 3 : pixelCount;
        if (bufferLength > int.MaxValue)
        {
            BmpThrowHelper.ThrowInvalidImageContentException(
                $"The bitmap has {pixelCount} pixels, which is too many to decode with {this.infoHeader.Compression} compression.");
        }

        long remainingLength = this.stream.Length - this.stream.Position;
        long commandCount = (remainingLength + 3) / 4;

        // One delta per row covers the whole bitmap. This also keeps the product below from overflowing.
        if (commandCount >= this.infoHeader.Height)
        {
            return;
        }

        long maxPixelCount = commandCount * 255 * (this.infoHeader.Width + 1L);
        if (pixelCount > maxPixelCount)
        {
            BmpThrowHelper.ThrowInvalidImageContentException(
                $"The bitmap has {pixelCount} pixels, but the {remainingLength} bytes of RLE data that remain in the stream cover at most {maxPixelCount} pixels.");
        }
    }

    /// <summary>
    /// Decodes a bitmap containing the BITFIELDS Compression type. For each color channel, there will be a bitmask
    /// which will be used to determine which bits belong to that channel.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The output pixel buffer containing the decoded image.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    private void ReadBitFields<TPixel>(Buffer2D<TPixel> pixels, bool inverted)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        if (this.infoHeader.BitsPerPixel == 16)
        {
            this.ReadRgb16(
                pixels,
                this.infoHeader.Width,
                this.infoHeader.Height,
                inverted,
                this.infoHeader.RedMask,
                this.infoHeader.GreenMask,
                this.infoHeader.BlueMask);
        }
        else
        {
            this.ReadRgb32BitFields(
                pixels,
                this.infoHeader.Width,
                this.infoHeader.Height,
                inverted,
                this.infoHeader.RedMask,
                this.infoHeader.GreenMask,
                this.infoHeader.BlueMask,
                this.infoHeader.AlphaMask);
        }
    }

    /// <summary>
    /// Looks up color values and builds the image from de-compressed RLE8 or RLE4 data.
    /// Compressed RLE8 stream is uncompressed by <see cref="UncompressRle8(int, Span{byte}, Span{bool}, Span{bool})"/>
    /// Compressed RLE4 stream is uncompressed by <see cref="UncompressRle4(int, Span{byte}, Span{bool}, Span{bool})"/>
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="compression">The compression type. Either RLE4 or RLE8.</param>
    /// <param name="pixels">The <see cref="Buffer2D{TPixel}"/> to assign the palette to.</param>
    /// <param name="colors">The <see cref="T:byte[]"/> containing the colors.</param>
    /// <param name="width">The width of the bitmap.</param>
    /// <param name="height">The height of the bitmap.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    private void ReadRle<TPixel>(BmpCompression compression, Buffer2D<TPixel> pixels, byte[] colors, int width, int height, bool inverted)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        TPixel color = default;
        using (IMemoryOwner<byte> buffer = this.memoryAllocator.Allocate<byte>(width * height, AllocationOptions.Clean))
        using (IMemoryOwner<bool> undefinedPixels = this.memoryAllocator.Allocate<bool>(width * height, AllocationOptions.Clean))
        using (IMemoryOwner<bool> rowsWithUndefinedPixels = this.memoryAllocator.Allocate<bool>(height, AllocationOptions.Clean))
        {
            Span<bool> rowsWithUndefinedPixelsSpan = rowsWithUndefinedPixels.Memory.Span;
            Span<bool> undefinedPixelsSpan = undefinedPixels.Memory.Span;
            Span<byte> bufferSpan = buffer.Memory.Span;
            if (compression is BmpCompression.RLE8)
            {
                this.UncompressRle8(width, bufferSpan, undefinedPixelsSpan, rowsWithUndefinedPixelsSpan);
            }
            else
            {
                this.UncompressRle4(width, bufferSpan, undefinedPixelsSpan, rowsWithUndefinedPixelsSpan);
            }

            TPixel skippedColor = this.GetSkippedPixelColor<TPixel>(Unsafe.As<byte, Bgr24>(ref colors[0]));
            for (int y = 0; y < height; y++)
            {
                int newY = Invert(y, height, inverted);
                int rowStartIdx = y * width;
                Span<byte> bufferRow = bufferSpan.Slice(rowStartIdx, width);
                Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(newY);

                bool rowHasUndefinedPixels = rowsWithUndefinedPixelsSpan[y];
                if (rowHasUndefinedPixels)
                {
                    // Slow path with undefined pixels.
                    Span<bool> undefinedRow = undefinedPixelsSpan.Slice(rowStartIdx, width);
                    for (int x = 0; x < width; x++)
                    {
                        if (undefinedRow[x])
                        {
                            int skipped = undefinedRow.Slice(x).IndexOf(false);
                            skipped = skipped < 0 ? width - x : skipped;
                            pixelRow.Slice(x, skipped).Fill(skippedColor);
                            x += skipped - 1;
                            continue;
                        }

                        color.FromBgr24(Unsafe.As<byte, Bgr24>(ref colors[bufferRow[x] * 4]));
                        pixelRow[x] = color;
                    }
                }
                else
                {
                    // Fast path without any undefined pixels.
                    for (int x = 0; x < width; x++)
                    {
                        color.FromBgr24(Unsafe.As<byte, Bgr24>(ref colors[bufferRow[x] * 4]));
                        pixelRow[x] = color;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Returns the color of the pixels that a run length encoded bitmap skips.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="firstPaletteColor">The first color of the palette.</param>
    /// <returns>The color.</returns>
    private TPixel GetSkippedPixelColor<TPixel>(Bgr24 firstPaletteColor)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        TPixel color = default;
        switch (this.options.RleSkippedPixelHandling)
        {
            case RleSkippedPixelHandling.FirstColorOfPalette:
                color.FromBgr24(firstPaletteColor);
                break;
            case RleSkippedPixelHandling.Transparent:
                color.FromScaledVector4(Vector4.Zero);
                break;

            // Default handling for skipped pixels is black (which is what System.Drawing is also doing).
            default:
                color.FromScaledVector4(new Vector4(0.0f, 0.0f, 0.0f, 1.0f));
                break;
        }

        return color;
    }

    /// <summary>
    /// Looks up color values and builds the image from de-compressed RLE24.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The <see cref="Buffer2D{TPixel}"/> to assign the palette to.</param>
    /// <param name="width">The width of the bitmap.</param>
    /// <param name="height">The height of the bitmap.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    private void ReadRle24<TPixel>(Buffer2D<TPixel> pixels, int width, int height, bool inverted)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        TPixel color = default;
        using (IMemoryOwner<byte> buffer = this.memoryAllocator.Allocate<byte>(width * height * 3, AllocationOptions.Clean))
        using (IMemoryOwner<bool> undefinedPixels = this.memoryAllocator.Allocate<bool>(width * height, AllocationOptions.Clean))
        using (IMemoryOwner<bool> rowsWithUndefinedPixels = this.memoryAllocator.Allocate<bool>(height, AllocationOptions.Clean))
        {
            Span<bool> rowsWithUndefinedPixelsSpan = rowsWithUndefinedPixels.Memory.Span;
            Span<bool> undefinedPixelsSpan = undefinedPixels.Memory.Span;
            Span<byte> bufferSpan = buffer.GetSpan();

            this.UncompressRle24(width, bufferSpan, undefinedPixelsSpan, rowsWithUndefinedPixelsSpan);

            // There is no palette, so its first color counts as black.
            TPixel skippedColor = this.GetSkippedPixelColor<TPixel>(default);
            for (int y = 0; y < height; y++)
            {
                int newY = Invert(y, height, inverted);
                Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(newY);
                bool rowHasUndefinedPixels = rowsWithUndefinedPixelsSpan[y];
                if (rowHasUndefinedPixels)
                {
                    // Slow path with undefined pixels.
                    var yMulWidth = y * width;
                    int rowStartIdx = yMulWidth * 3;
                    Span<bool> undefinedRow = undefinedPixelsSpan.Slice(yMulWidth, width);
                    for (int x = 0; x < width; x++)
                    {
                        if (undefinedRow[x])
                        {
                            int skipped = undefinedRow.Slice(x).IndexOf(false);
                            skipped = skipped < 0 ? width - x : skipped;
                            pixelRow.Slice(x, skipped).Fill(skippedColor);
                            x += skipped - 1;
                            continue;
                        }

                        color.FromBgr24(Unsafe.As<byte, Bgr24>(ref bufferSpan[rowStartIdx + (x * 3)]));
                        pixelRow[x] = color;
                    }
                }
                else
                {
                    // Fast path without any undefined pixels.
                    int rowStartIdx = y * width * 3;
                    for (int x = 0; x < width; x++)
                    {
                        int idx = rowStartIdx + (x * 3);
                        color.FromBgr24(Unsafe.As<byte, Bgr24>(ref bufferSpan[idx]));
                        pixelRow[x] = color;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Produce uncompressed bitmap data from a RLE4 stream.
    /// </summary>
    /// <remarks>
    /// RLE4 is a 2-byte run-length encoding.
    /// <br/>If first byte is 0, the second byte may have special meaning.
    /// <br/>Otherwise, the first byte is the length of the run and second byte contains two color indexes.
    /// </remarks>
    /// <param name="w">The width of the bitmap.</param>
    /// <param name="buffer">Buffer for uncompressed data.</param>
    /// <param name="undefinedPixels">Keeps track over skipped and therefore undefined pixels.</param>
    /// <param name="rowsWithUndefinedPixels">Keeps track of rows, which have undefined pixels.</param>
    private void UncompressRle4(int w, Span<byte> buffer, Span<bool> undefinedPixels, Span<bool> rowsWithUndefinedPixels)
    {
        Span<byte> cmd = stackalloc byte[2];
        int count = 0;

        while (count < buffer.Length)
        {
            if (this.stream.Read(cmd, 0, cmd.Length) != 2)
            {
                BmpThrowHelper.ThrowInvalidImageContentException("Failed to read 2 bytes from the stream while uncompressing RLE4 bitmap.");
            }

            if (cmd[0] == RleCommand)
            {
                switch (cmd[1])
                {
                    case RleEndOfBitmap:
                        int skipEoB = buffer.Length - count;
                        RleSkipEndOfBitmap(count, w, skipEoB, undefinedPixels, rowsWithUndefinedPixels);

                        return;

                    case RleEndOfLine:
                        count += RleSkipEndOfLine(count, w, undefinedPixels, rowsWithUndefinedPixels);

                        break;

                    case RleDelta:
                        int dx = this.stream.ReadByte();
                        int dy = this.stream.ReadByte();
                        count += RleSkipDelta(count, w, dx, dy, undefinedPixels, rowsWithUndefinedPixels);

                        break;

                    default:
                        // If the second byte > 2, we are in 'absolute mode'.
                        // The second byte contains the number of color indexes that follow.
                        int max = cmd[1];
                        int bytesToRead = (max + 1) / 2;

                        var run = new byte[bytesToRead];

                        this.stream.Read(run, 0, run.Length);

                        int idx = 0;
                        for (int i = 0; i < max; i++)
                        {
                            byte twoPixels = run[idx];
                            if (i % 2 == 0)
                            {
                                byte leftPixel = (byte)((twoPixels >> 4) & 0xF);
                                buffer[count++] = leftPixel;
                            }
                            else
                            {
                                byte rightPixel = (byte)(twoPixels & 0xF);
                                buffer[count++] = rightPixel;
                                idx++;
                            }
                        }

                        // Absolute mode data is aligned to two-byte word-boundary.
                        int padding = bytesToRead & 1;

                        this.stream.Skip(padding);

                        break;
                }
            }
            else
            {
                int max = cmd[0];

                // The second byte contains two color indexes, one in its high-order 4 bits and one in its low-order 4 bits.
                byte twoPixels = cmd[1];
                byte rightPixel = (byte)(twoPixels & 0xF);
                byte leftPixel = (byte)((twoPixels >> 4) & 0xF);

                for (int idx = 0; idx < max; idx++)
                {
                    if (idx % 2 == 0)
                    {
                        buffer[count] = leftPixel;
                    }
                    else
                    {
                        buffer[count] = rightPixel;
                    }

                    count++;
                }
            }
        }
    }

    /// <summary>
    /// Produce uncompressed bitmap data from a RLE8 stream.
    /// </summary>
    /// <remarks>
    /// RLE8 is a 2-byte run-length encoding.
    /// <br/>If first byte is 0, the second byte may have special meaning.
    /// <br/>Otherwise, the first byte is the length of the run and second byte is the color for the run.
    /// </remarks>
    /// <param name="w">The width of the bitmap.</param>
    /// <param name="buffer">Buffer for uncompressed data.</param>
    /// <param name="undefinedPixels">Keeps track of skipped and therefore undefined pixels.</param>
    /// <param name="rowsWithUndefinedPixels">Keeps track of rows, which have undefined pixels.</param>
    private void UncompressRle8(int w, Span<byte> buffer, Span<bool> undefinedPixels, Span<bool> rowsWithUndefinedPixels)
    {
        Span<byte> cmd = stackalloc byte[2];
        int count = 0;

        while (count < buffer.Length)
        {
            if (this.stream.Read(cmd, 0, cmd.Length) != 2)
            {
                BmpThrowHelper.ThrowInvalidImageContentException("Failed to read 2 bytes from stream while uncompressing RLE8 bitmap.");
            }

            if (cmd[0] == RleCommand)
            {
                switch (cmd[1])
                {
                    case RleEndOfBitmap:
                        int skipEoB = buffer.Length - count;
                        RleSkipEndOfBitmap(count, w, skipEoB, undefinedPixels, rowsWithUndefinedPixels);

                        return;

                    case RleEndOfLine:
                        count += RleSkipEndOfLine(count, w, undefinedPixels, rowsWithUndefinedPixels);

                        break;

                    case RleDelta:
                        int dx = this.stream.ReadByte();
                        int dy = this.stream.ReadByte();
                        count += RleSkipDelta(count, w, dx, dy, undefinedPixels, rowsWithUndefinedPixels);

                        break;

                    default:
                        // If the second byte > 2, we are in 'absolute mode'.
                        // Take this number of bytes from the stream as uncompressed data.
                        int length = cmd[1];
                        VerifyRleRunLength(length, buffer.Length - count);

                        var run = new byte[length];

                        this.stream.Read(run, 0, run.Length);

                        run.AsSpan().CopyTo(buffer.Slice(count));

                        count += run.Length;

                        // Absolute mode data is aligned to two-byte word-boundary.
                        int padding = length & 1;

                        this.stream.Skip(padding);

                        break;
                }
            }
            else
            {
                int max = count + cmd[0]; // as we start at the current count in the following loop, max is count + cmd[0]
                byte colorIdx = cmd[1]; // store the value to avoid the repeated indexer access inside the loop.

                for (; count < max; count++)
                {
                    buffer[count] = colorIdx;
                }
            }
        }
    }

    /// <summary>
    /// Produce uncompressed bitmap data from a RLE24 stream.
    /// </summary>
    /// <remarks>
    /// <br/>If first byte is 0, the second byte may have special meaning.
    /// <br/>Otherwise, the first byte is the length of the run and following three bytes are the color for the run.
    /// </remarks>
    /// <param name="w">The width of the bitmap.</param>
    /// <param name="buffer">Buffer for uncompressed data.</param>
    /// <param name="undefinedPixels">Keeps track of skipped and therefore undefined pixels.</param>
    /// <param name="rowsWithUndefinedPixels">Keeps track of rows, which have undefined pixels.</param>
    private void UncompressRle24(int w, Span<byte> buffer, Span<bool> undefinedPixels, Span<bool> rowsWithUndefinedPixels)
    {
        Span<byte> cmd = stackalloc byte[2];
        int uncompressedPixels = 0;

        while (uncompressedPixels < buffer.Length / 3)
        {
            if (this.stream.Read(cmd, 0, cmd.Length) != 2)
            {
                BmpThrowHelper.ThrowInvalidImageContentException("Failed to read 2 bytes from stream while uncompressing RLE24 bitmap.");
            }

            if (cmd[0] == RleCommand)
            {
                switch (cmd[1])
                {
                    case RleEndOfBitmap:
                        int skipEoB = (buffer.Length - (uncompressedPixels * 3)) / 3;
                        RleSkipEndOfBitmap(uncompressedPixels, w, skipEoB, undefinedPixels, rowsWithUndefinedPixels);

                        return;

                    case RleEndOfLine:
                        uncompressedPixels += RleSkipEndOfLine(uncompressedPixels, w, undefinedPixels, rowsWithUndefinedPixels);

                        break;

                    case RleDelta:
                        int dx = this.stream.ReadByte();
                        int dy = this.stream.ReadByte();
                        uncompressedPixels += RleSkipDelta(uncompressedPixels, w, dx, dy, undefinedPixels, rowsWithUndefinedPixels);

                        break;

                    default:
                        // If the second byte > 2, we are in 'absolute mode'.
                        // Take this number of bytes from the stream as uncompressed data.
                        int length = cmd[1];
                        VerifyRleRunLength(length, (buffer.Length / 3) - uncompressedPixels);

                        var run = new byte[length * 3];

                        this.stream.Read(run, 0, run.Length);

                        run.AsSpan().CopyTo(buffer.Slice(start: uncompressedPixels * 3));

                        uncompressedPixels += length;

                        // Absolute mode data is aligned to two-byte word-boundary.
                        int padding = run.Length & 1;

                        this.stream.Skip(padding);

                        break;
                }
            }
            else
            {
                int max = uncompressedPixels + cmd[0];
                byte blueIdx = cmd[1];
                byte greenIdx = (byte)this.stream.ReadByte();
                byte redIdx = (byte)this.stream.ReadByte();

                int bufferIdx = uncompressedPixels * 3;
                for (; uncompressedPixels < max; uncompressedPixels++)
                {
                    buffer[bufferIdx++] = blueIdx;
                    buffer[bufferIdx++] = greenIdx;
                    buffer[bufferIdx++] = redIdx;
                }
            }
        }
    }

    /// <summary>
    /// Checks that the pixels of an absolute mode command fit in the bitmap.
    /// </summary>
    /// <param name="length">The number of pixels in the command.</param>
    /// <param name="remainingPixels">The number of pixels that have not been uncompressed.</param>
    private static void VerifyRleRunLength(int length, int remainingPixels)
    {
        if (length > remainingPixels)
        {
            BmpThrowHelper.ThrowInvalidImageContentException("An absolute mode command has more pixels than remain in the bitmap.");
        }
    }

    /// <summary>
    /// Keeps track of skipped / undefined pixels, when the EndOfBitmap command occurs.
    /// </summary>
    /// <param name="count">The already processed pixel count.</param>
    /// <param name="w">The width of the image.</param>
    /// <param name="skipPixelCount">The skipped pixel count.</param>
    /// <param name="undefinedPixels">The undefined pixels.</param>
    /// <param name="rowsWithUndefinedPixels">Rows with undefined pixels.</param>
    private static void RleSkipEndOfBitmap(
        int count,
        int w,
        int skipPixelCount,
        Span<bool> undefinedPixels,
        Span<bool> rowsWithUndefinedPixels)
    {
        if (skipPixelCount > 0)
        {
            undefinedPixels.Slice(count, skipPixelCount).Fill(true);
        }

        int skippedRowIdx = count / w;
        int skippedRows = (skipPixelCount / w) - 1;
        int lastSkippedRow = Math.Min(skippedRowIdx + skippedRows, rowsWithUndefinedPixels.Length - 1);
        for (int i = skippedRowIdx; i <= lastSkippedRow; i++)
        {
            rowsWithUndefinedPixels[i] = true;
        }
    }

    /// <summary>
    /// Keeps track of undefined / skipped pixels, when the EndOfLine command occurs.
    /// </summary>
    /// <param name="count">The already uncompressed pixel count.</param>
    /// <param name="w">The width of image.</param>
    /// <param name="undefinedPixels">The undefined pixels.</param>
    /// <param name="rowsWithUndefinedPixels">The rows with undefined pixels.</param>
    /// <returns>The number of skipped pixels.</returns>
    private static int RleSkipEndOfLine(int count, int w, Span<bool> undefinedPixels, Span<bool> rowsWithUndefinedPixels)
    {
        rowsWithUndefinedPixels[count / w] = true;
        int remainingPixelsInRow = count % w;
        if (remainingPixelsInRow > 0)
        {
            int skipEoL = w - remainingPixelsInRow;
            undefinedPixels.Slice(count, skipEoL).Fill(true);

            return skipEoL;
        }

        return 0;
    }

    /// <summary>
    /// Keeps track of undefined / skipped pixels, when the delta command occurs.
    /// </summary>
    /// <param name="count">The count.</param>
    /// <param name="w">The width of the image.</param>
    /// <param name="dx">Delta skip in x direction.</param>
    /// <param name="dy">Delta skip in y direction.</param>
    /// <param name="undefinedPixels">The undefined pixels.</param>
    /// <param name="rowsWithUndefinedPixels">The rows with undefined pixels.</param>
    /// <returns>The number of skipped pixels.</returns>
    private static int RleSkipDelta(
        int count,
        int w,
        int dx,
        int dy,
        Span<bool> undefinedPixels,
        Span<bool> rowsWithUndefinedPixels)
    {
        // The end of the stream reads as -1. A delta without its last byte can still end at the last pixel.
        long skipDelta = ((long)w * dy) + dx;
        if (skipDelta < 0 || skipDelta > undefinedPixels.Length - count)
        {
            BmpThrowHelper.ThrowInvalidImageContentException("A delta command skips pixels past the end of the bitmap.");
        }

        undefinedPixels.Slice(count, (int)skipDelta).Fill(true);

        int skippedRowIdx = count / w;
        int lastSkippedRow = Math.Min(skippedRowIdx + dy, rowsWithUndefinedPixels.Length - 1);
        for (int i = skippedRowIdx; i <= lastSkippedRow; i++)
        {
            rowsWithUndefinedPixels[i] = true;
        }

        return (int)skipDelta;
    }

    /// <summary>
    /// Returns a palette with an entry for every index the bit depth can address.
    /// Indices beyond the end of a short palette are black.
    /// </summary>
    /// <param name="palette">The palette read from the stream, or <see langword="null"/> if there is none.</param>
    /// <param name="bitsPerPixel">The number of bits per pixel.</param>
    /// <param name="bytesPerColorMapEntry">The size of one palette entry in bytes. At least 3.</param>
    /// <returns>The palette, padded with black entries if it is short.</returns>
    /// <exception cref="InvalidImageContentException">The palette has no complete entry.</exception>
    private static byte[] GetFullPalette(byte[] palette, int bitsPerPixel, int bytesPerColorMapEntry)
    {
        int entryCount = (palette?.Length ?? 0) / bytesPerColorMapEntry;
        if (entryCount == 0)
        {
            BmpThrowHelper.ThrowInvalidImageContentException("The indexed bitmap has no color palette.");
        }

        int colorCount = ColorNumerics.GetColorCountForBitDepth(bitsPerPixel);
        if (entryCount >= colorCount)
        {
            return palette;
        }

        // Only whole entries are copied, so an incomplete last entry is also black.
        byte[] fullPalette = new byte[colorCount * bytesPerColorMapEntry];
        palette.AsSpan(0, entryCount * bytesPerColorMapEntry).CopyTo(fullPalette);
        return fullPalette;
    }

    /// <summary>
    /// Reads the color palette from the stream.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The <see cref="Buffer2D{TPixel}"/> to assign the palette to.</param>
    /// <param name="colors">The <see cref="T:byte[]"/> containing the colors.</param>
    /// <param name="width">The width of the bitmap.</param>
    /// <param name="height">The height of the bitmap.</param>
    /// <param name="bitsPerPixel">The number of bits per pixel.</param>
    /// <param name="bytesPerColorMapEntry">Usually 4 bytes, but in case of Windows 2.x bitmaps or OS/2 1.x bitmaps
    /// the bytes per color palette entry's can be 3 bytes instead of 4.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    private void ReadRgbPalette<TPixel>(Buffer2D<TPixel> pixels, byte[] colors, int width, int height, int bitsPerPixel, int bytesPerColorMapEntry, bool inverted)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // Pixels per byte (bits per pixel).
        int ppb = 8 / bitsPerPixel;

        int arrayWidth = (width + ppb - 1) / ppb;

        // Bit mask
        int mask = 0xFF >> (8 - bitsPerPixel);

        // Rows are aligned on 4 byte boundaries.
        int padding = arrayWidth % 4;
        if (padding != 0)
        {
            padding = 4 - padding;
        }

        using IMemoryOwner<byte> row = this.memoryAllocator.Allocate<byte>(arrayWidth + padding, AllocationOptions.Clean);
        TPixel color = default;
        Span<byte> rowSpan = row.GetSpan();

        for (int y = 0; y < height; y++)
        {
            int newY = Invert(y, height, inverted);
            this.stream.Read(rowSpan);
            int offset = 0;
            Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(newY);

            for (int x = 0; x < arrayWidth; x++)
            {
                int colOffset = x * ppb;
                for (int shift = 0, newX = colOffset; shift < ppb && newX < width; shift++, newX++)
                {
                    int colorIndex = ((rowSpan[offset] >> (8 - bitsPerPixel - (shift * bitsPerPixel))) & mask) * bytesPerColorMapEntry;

                    color.FromBgr24(Unsafe.As<byte, Bgr24>(ref colors[colorIndex]));
                    pixelRow[newX] = color;
                }

                offset++;
            }
        }
    }

    /// <summary>
    /// Reads the 16 bit color palette from the stream.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The <see cref="Buffer2D{TPixel}"/> to assign the palette to.</param>
    /// <param name="width">The width of the bitmap.</param>
    /// <param name="height">The height of the bitmap.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    /// <param name="redMask">The bitmask for the red channel.</param>
    /// <param name="greenMask">The bitmask for the green channel.</param>
    /// <param name="blueMask">The bitmask for the blue channel.</param>
    private void ReadRgb16<TPixel>(Buffer2D<TPixel> pixels, int width, int height, bool inverted, int redMask = DefaultRgb16RMask, int greenMask = DefaultRgb16GMask, int blueMask = DefaultRgb16BMask)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int padding = CalculatePadding(width, 2);
        TPixel color = default;

        int rightShiftRedMask = CalculateRightShift((uint)redMask);
        int rightShiftGreenMask = CalculateRightShift((uint)greenMask);
        int rightShiftBlueMask = CalculateRightShift((uint)blueMask);

        // The largest value of each color channel. Only the lower 16 bits of a mask select pixel bits.
        int maxValueRed = (redMask & 0xFFFF) >> rightShiftRedMask;
        int maxValueGreen = (greenMask & 0xFFFF) >> rightShiftGreenMask;
        int maxValueBlue = (blueMask & 0xFFFF) >> rightShiftBlueMask;

        using IMemoryOwner<byte> buffer = this.memoryAllocator.AllocatePaddedPixelRowBuffer(width, 2, padding);
        Span<byte> bufferSpan = buffer.GetSpan();

        for (int y = 0; y < height; y++)
        {
            this.stream.Read(bufferSpan);
            int newY = Invert(y, height, inverted);
            Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(newY);

            int offset = 0;
            for (int x = 0; x < width; x++)
            {
                ushort temp = BinaryPrimitives.ReadUInt16LittleEndian(bufferSpan.Slice(offset));

                // Rescale values, so the values range from 0 to 255.
                byte r = GetBytesFromMaskedValue((temp & redMask) >> rightShiftRedMask, maxValueRed);
                byte g = GetBytesFromMaskedValue((temp & greenMask) >> rightShiftGreenMask, maxValueGreen);
                byte b = GetBytesFromMaskedValue((temp & blueMask) >> rightShiftBlueMask, maxValueBlue);
                var rgb = new Rgb24(r, g, b);

                color.FromRgb24(rgb);
                pixelRow[x] = color;
                offset += 2;
            }
        }
    }

    /// <summary>
    /// Scales a masked and shifted value of up to 16 bits to an 8bit one.
    /// </summary>
    /// <param name="value">The masked and shifted value.</param>
    /// <param name="maxValue">The largest value the mask allows.</param>
    /// <returns>The <see cref="byte"/></returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte GetBytesFromMaskedValue(int value, int maxValue) => maxValue switch
    {
        0 => 0,
        0x1F => GetBytesFrom5BitValue(value),
        0x3F => GetBytesFrom6BitValue(value),
        _ => (byte)(((value * 255) + (maxValue / 2)) / maxValue),
    };

    /// <summary>
    /// Performs final shifting from a 5bit value to an 8bit one.
    /// </summary>
    /// <param name="value">The masked and shifted value.</param>
    /// <returns>The <see cref="byte"/></returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte GetBytesFrom5BitValue(int value) => (byte)((value << 3) | (value >> 2));

    /// <summary>
    /// Performs final shifting from a 6bit value to an 8bit one.
    /// </summary>
    /// <param name="value">The masked and shifted value.</param>
    /// <returns>The <see cref="byte"/></returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte GetBytesFrom6BitValue(int value) => (byte)((value << 2) | (value >> 4));

    /// <summary>
    /// Reads the 24 bit color palette from the stream.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The <see cref="Buffer2D{TPixel}"/> to assign the palette to.</param>
    /// <param name="width">The width of the bitmap.</param>
    /// <param name="height">The height of the bitmap.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    private void ReadRgb24<TPixel>(Buffer2D<TPixel> pixels, int width, int height, bool inverted)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int padding = CalculatePadding(width, 3);
        using IMemoryOwner<byte> row = this.memoryAllocator.AllocatePaddedPixelRowBuffer(width, 3, padding);
        Span<byte> rowSpan = row.GetSpan();

        for (int y = 0; y < height; y++)
        {
            this.stream.Read(rowSpan);
            int newY = Invert(y, height, inverted);
            Span<TPixel> pixelSpan = pixels.DangerousGetRowSpan(newY);
            PixelOperations<TPixel>.Instance.FromBgr24Bytes(
                this.Configuration,
                rowSpan,
                pixelSpan,
                width);
        }
    }

    /// <summary>
    /// Reads the 32 bit color palette from the stream.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The <see cref="Buffer2D{TPixel}"/> to assign the palette to.</param>
    /// <param name="width">The width of the bitmap.</param>
    /// <param name="height">The height of the bitmap.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    private void ReadRgb32Fast<TPixel>(Buffer2D<TPixel> pixels, int width, int height, bool inverted)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int padding = CalculatePadding(width, 4);
        using IMemoryOwner<byte> row = this.memoryAllocator.AllocatePaddedPixelRowBuffer(width, 4, padding);
        Span<byte> rowSpan = row.GetSpan();

        for (int y = 0; y < height; y++)
        {
            this.stream.Read(rowSpan);
            int newY = Invert(y, height, inverted);
            Span<TPixel> pixelSpan = pixels.DangerousGetRowSpan(newY);
            PixelOperations<TPixel>.Instance.FromBgra32Bytes(
                this.Configuration,
                rowSpan,
                pixelSpan,
                width);
        }
    }

    /// <summary>
    /// Reads the 32 bit color palette from the stream, checking the alpha component of each pixel.
    /// This is a special case only used for 32bpp WinBMPv3 files, which could be in either BGR0 or BGRA format.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The <see cref="Buffer2D{TPixel}"/> to assign the palette to.</param>
    /// <param name="width">The width of the bitmap.</param>
    /// <param name="height">The height of the bitmap.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    private void ReadRgb32Slow<TPixel>(Buffer2D<TPixel> pixels, int width, int height, bool inverted)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int padding = CalculatePadding(width, 4);
        using IMemoryOwner<byte> row = this.memoryAllocator.AllocatePaddedPixelRowBuffer(width, 4, padding);
        using IMemoryOwner<Bgra32> bgraRow = this.memoryAllocator.Allocate<Bgra32>(width);
        Span<byte> rowSpan = row.GetSpan();
        Span<Bgra32> bgraRowSpan = bgraRow.GetSpan();
        long currentPosition = this.stream.Position;
        bool hasAlpha = false;

        // Loop though the rows checking each pixel. We start by assuming it's
        // an BGR0 image. If we hit a non-zero alpha value, then we know it's
        // actually a BGRA image, and change tactics accordingly.
        for (int y = 0; y < height; y++)
        {
            this.stream.Read(rowSpan);

            PixelOperations<Bgra32>.Instance.FromBgra32Bytes(
                this.Configuration,
                rowSpan,
                bgraRowSpan,
                width);

            // Check each pixel in the row to see if it has an alpha value.
            for (int x = 0; x < width; x++)
            {
                Bgra32 bgra = bgraRowSpan[x];
                if (bgra.A > 0)
                {
                    hasAlpha = true;
                    break;
                }
            }

            if (hasAlpha)
            {
                break;
            }
        }

        // Reset our stream for a second pass.
        this.stream.Position = currentPosition;

        // Process the pixels in bulk taking the raw alpha component value.
        if (hasAlpha)
        {
            for (int y = 0; y < height; y++)
            {
                this.stream.Read(rowSpan);

                int newY = Invert(y, height, inverted);
                Span<TPixel> pixelSpan = pixels.DangerousGetRowSpan(newY);

                PixelOperations<TPixel>.Instance.FromBgra32Bytes(
                    this.Configuration,
                    rowSpan,
                    pixelSpan,
                    width);
            }

            return;
        }

        // Slow path. We need to set each alpha component value to fully opaque.
        for (int y = 0; y < height; y++)
        {
            this.stream.Read(rowSpan);
            PixelOperations<Bgra32>.Instance.FromBgra32Bytes(
                this.Configuration,
                rowSpan,
                bgraRowSpan,
                width);

            int newY = Invert(y, height, inverted);
            Span<TPixel> pixelSpan = pixels.DangerousGetRowSpan(newY);

            for (int x = 0; x < width; x++)
            {
                Bgra32 bgra = bgraRowSpan[x];
                bgra.A = byte.MaxValue;
                ref TPixel pixel = ref pixelSpan[x];
                pixel.FromBgra32(bgra);
            }
        }
    }

    /// <summary>
    /// Decode an 32 Bit Bitmap containing a bitmask for each color channel.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The output pixel buffer containing the decoded image.</param>
    /// <param name="width">The width of the image.</param>
    /// <param name="height">The height of the image.</param>
    /// <param name="inverted">Whether the bitmap is inverted.</param>
    /// <param name="redMask">The bitmask for the red channel.</param>
    /// <param name="greenMask">The bitmask for the green channel.</param>
    /// <param name="blueMask">The bitmask for the blue channel.</param>
    /// <param name="alphaMask">The bitmask for the alpha channel.</param>
    private void ReadRgb32BitFields<TPixel>(Buffer2D<TPixel> pixels, int width, int height, bool inverted, int redMask, int greenMask, int blueMask, int alphaMask)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        TPixel color = default;
        int padding = CalculatePadding(width, 4);

        int rightShiftRedMask = CalculateRightShift((uint)redMask);
        int rightShiftGreenMask = CalculateRightShift((uint)greenMask);
        int rightShiftBlueMask = CalculateRightShift((uint)blueMask);
        int rightShiftAlphaMask = CalculateRightShift((uint)alphaMask);

        int bitsRedMask = CountBits((uint)redMask);
        int bitsGreenMask = CountBits((uint)greenMask);
        int bitsBlueMask = CountBits((uint)blueMask);
        int bitsAlphaMask = CountBits((uint)alphaMask);
        float invMaxValueRed = 1.0f / (0xFFFFFFFF >> (32 - bitsRedMask));
        float invMaxValueGreen = 1.0f / (0xFFFFFFFF >> (32 - bitsGreenMask));
        float invMaxValueBlue = 1.0f / (0xFFFFFFFF >> (32 - bitsBlueMask));
        uint maxValueAlpha = 0xFFFFFFFF >> (32 - bitsAlphaMask);
        float invMaxValueAlpha = 1.0f / maxValueAlpha;

        // Only contiguous 8 bit masks can be read without scaling. A zero alpha mask means the image is opaque.
        bool unusualBitMask = !Is8BitMask(redMask, rightShiftRedMask)
            || !Is8BitMask(greenMask, rightShiftGreenMask)
            || !Is8BitMask(blueMask, rightShiftBlueMask)
            || (alphaMask != 0 && !Is8BitMask(alphaMask, rightShiftAlphaMask));

        using IMemoryOwner<byte> buffer = this.memoryAllocator.AllocatePaddedPixelRowBuffer(width, 4, padding);
        Span<byte> bufferSpan = buffer.GetSpan();

        for (int y = 0; y < height; y++)
        {
            this.stream.Read(bufferSpan);
            int newY = Invert(y, height, inverted);
            Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(newY);

            int offset = 0;
            for (int x = 0; x < width; x++)
            {
                uint temp = BinaryPrimitives.ReadUInt32LittleEndian(bufferSpan.Slice(offset));

                if (unusualBitMask)
                {
                    uint r = (uint)(temp & redMask) >> rightShiftRedMask;
                    uint g = (uint)(temp & greenMask) >> rightShiftGreenMask;
                    uint b = (uint)(temp & blueMask) >> rightShiftBlueMask;
                    float alpha = alphaMask != 0 ? invMaxValueAlpha * ((uint)(temp & alphaMask) >> rightShiftAlphaMask) : 1.0f;
                    var vector4 = new Vector4(
                        r * invMaxValueRed,
                        g * invMaxValueGreen,
                        b * invMaxValueBlue,
                        alpha);
                    color.FromScaledVector4(vector4);
                }
                else
                {
                    byte r = (byte)((temp & redMask) >> rightShiftRedMask);
                    byte g = (byte)((temp & greenMask) >> rightShiftGreenMask);
                    byte b = (byte)((temp & blueMask) >> rightShiftBlueMask);
                    byte a = alphaMask != 0 ? (byte)((temp & alphaMask) >> rightShiftAlphaMask) : (byte)255;
                    color.FromRgba32(new Rgba32(r, g, b, a));
                }

                pixelRow[x] = color;
                offset += 4;
            }
        }
    }

    /// <summary>
    /// Checks whether a color bitmask selects exactly 8 contiguous bits.
    /// </summary>
    /// <param name="mask">The color bit mask.</param>
    /// <param name="rightShift">The right shift of the mask.</param>
    /// <returns>True, if the masked and shifted value ranges from 0 to 255.</returns>
    private static bool Is8BitMask(int mask, int rightShift) => ((uint)mask >> rightShift) == 0xFF;

    /// <summary>
    /// Calculates the necessary right shifts for a given color bitmask (the 0 bits to the right).
    /// </summary>
    /// <param name="n">The color bit mask.</param>
    /// <returns>Number of bits to shift right.</returns>
    private static int CalculateRightShift(uint n)
    {
        int count = 0;
        while (n > 0)
        {
            if ((1 & n) == 0)
            {
                count++;
            }
            else
            {
                break;
            }

            n >>= 1;
        }

        return count;
    }

    /// <summary>
    /// Counts none zero bits.
    /// </summary>
    /// <param name="n">A color mask.</param>
    /// <returns>The none zero bits.</returns>
    private static int CountBits(uint n)
    {
        int count = 0;
        while (n != 0)
        {
            count++;
            n &= n - 1;
        }

        return count;
    }

    /// <summary>
    /// Reads the <see cref="BmpInfoHeader"/> from the stream.
    /// </summary>
    private void ReadInfoHeader()
    {
        Span<byte> buffer = stackalloc byte[BmpInfoHeader.MaxHeaderSize];

        // A V5 header's profile offset is relative to the start of the info header.
        long infoHeaderStart = this.stream.Position;

        // Read the header size.
        this.stream.Read(buffer, 0, BmpInfoHeader.HeaderSizeSize);

        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        if (headerSize < BmpInfoHeader.CoreSize || headerSize > BmpInfoHeader.MaxHeaderSize)
        {
            BmpThrowHelper.ThrowNotSupportedException($"ImageSharp does not support this BMP file. HeaderSize is '{headerSize}'.");
        }

        // Read the rest of the header.
        this.stream.Read(buffer, BmpInfoHeader.HeaderSizeSize, headerSize - BmpInfoHeader.HeaderSizeSize);

        BmpInfoHeaderType infoHeaderType = BmpInfoHeaderType.WinVersion2;
        if (headerSize == BmpInfoHeader.CoreSize)
        {
            // 12 bytes
            infoHeaderType = BmpInfoHeaderType.WinVersion2;
            this.infoHeader = BmpInfoHeader.ParseCore(buffer);
        }
        else if (headerSize == BmpInfoHeader.Os22ShortSize)
        {
            // 16 bytes
            infoHeaderType = BmpInfoHeaderType.Os2Version2Short;
            this.infoHeader = BmpInfoHeader.ParseOs22Short(buffer);
        }
        else if (headerSize == BmpInfoHeader.SizeV3)
        {
            // == 40 bytes
            infoHeaderType = BmpInfoHeaderType.WinVersion3;
            this.infoHeader = BmpInfoHeader.ParseV3(buffer);

            // If the info header is BMP version 3 and the compression type is BITFIELDS,
            // color masks for each color channel follow the info header.
            if (this.infoHeader.Compression == BmpCompression.BitFields)
            {
                var bitfieldsBuffer = new byte[12];
                this.stream.Read(bitfieldsBuffer, 0, 12);
                Span<byte> data = bitfieldsBuffer.AsSpan();
                this.infoHeader.RedMask = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(0, 4));
                this.infoHeader.GreenMask = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4, 4));
                this.infoHeader.BlueMask = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(8, 4));
            }
            else if (this.infoHeader.Compression == BmpCompression.BI_ALPHABITFIELDS)
            {
                var bitfieldsBuffer = new byte[16];
                this.stream.Read(bitfieldsBuffer, 0, 16);
                Span<byte> data = bitfieldsBuffer.AsSpan();
                this.infoHeader.RedMask = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(0, 4));
                this.infoHeader.GreenMask = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4, 4));
                this.infoHeader.BlueMask = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(8, 4));
                this.infoHeader.AlphaMask = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(12, 4));
            }
        }
        else if (headerSize == BmpInfoHeader.AdobeV3Size)
        {
            // == 52 bytes
            infoHeaderType = BmpInfoHeaderType.AdobeVersion3;
            this.infoHeader = BmpInfoHeader.ParseAdobeV3(buffer, withAlpha: false);
        }
        else if (headerSize == BmpInfoHeader.AdobeV3WithAlphaSize)
        {
            // == 56 bytes
            infoHeaderType = BmpInfoHeaderType.AdobeVersion3WithAlpha;
            this.infoHeader = BmpInfoHeader.ParseAdobeV3(buffer, withAlpha: true);
        }
        else if (headerSize == BmpInfoHeader.Os2v2Size)
        {
            // == 64 bytes
            infoHeaderType = BmpInfoHeaderType.Os2Version2;
            this.infoHeader = BmpInfoHeader.ParseOs2Version2(buffer);
        }
        else if (headerSize >= BmpInfoHeader.SizeV4)
        {
            // >= 108 bytes
            infoHeaderType = headerSize == BmpInfoHeader.SizeV4 ? BmpInfoHeaderType.WinVersion4 : BmpInfoHeaderType.WinVersion5;
            this.infoHeader = headerSize == BmpInfoHeader.SizeV5 ? BmpInfoHeader.ParseV5(buffer) : BmpInfoHeader.ParseV4(buffer);
        }
        else
        {
            BmpThrowHelper.ThrowNotSupportedException($"ImageSharp does not support this BMP file. HeaderSize '{headerSize}'.");
        }

        // Resolution is stored in PPM.
        var meta = new ImageMetadata
        {
            ResolutionUnits = PixelResolutionUnit.PixelsPerMeter
        };
        if (this.infoHeader.XPelsPerMeter > 0 && this.infoHeader.YPelsPerMeter > 0)
        {
            meta.HorizontalResolution = this.infoHeader.XPelsPerMeter;
            meta.VerticalResolution = this.infoHeader.YPelsPerMeter;
        }
        else
        {
            // Convert default metadata values to PPM.
            meta.HorizontalResolution = Math.Round(UnitConverter.InchToMeter(ImageMetadata.DefaultHorizontalResolution));
            meta.VerticalResolution = Math.Round(UnitConverter.InchToMeter(ImageMetadata.DefaultVerticalResolution));
        }

        this.metadata = meta;

        short bitsPerPixel = this.infoHeader.BitsPerPixel;
        this.bmpMetadata = this.metadata.GetBmpMetadata();
        this.bmpMetadata.InfoHeaderType = infoHeaderType;
        this.bmpMetadata.BitsPerPixel = (BmpBitsPerPixel)bitsPerPixel;

        // V4 and V5 headers carry a color space. A V4 header has no profile fields, and other
        // header sizes of 108 bytes or more are read as V4.
        if (headerSize >= BmpInfoHeader.SizeV4 && !this.options.IgnoreMetadata)
        {
            if (this.infoHeader.CsType == BmpColorSpaceType.CalibratedRgb)
            {
                this.metadata.IccProfile = BmpCalibratedRgbProfile.Create(this.infoHeader);
            }
            else if (headerSize == BmpInfoHeader.SizeV5)
            {
                this.ReadEmbeddedIccProfile(infoHeaderStart);
            }
        }
    }

    /// <summary>
    /// Reads the ICC profile that a V5 header embeds and sets it as the pixel profile.
    /// <c>LCS_sRGB</c> and <c>LCS_WINDOWS_COLOR_SPACE</c> mean sRGB, so they give no pixel profile.
    /// A linked profile names a file, and is ignored.
    /// A profile that lies outside the stream, overlaps the info header, or is not a valid profile is dropped.
    /// </summary>
    /// <param name="infoHeaderStart">The stream position of the start of the info header.</param>
    private void ReadEmbeddedIccProfile(long infoHeaderStart)
    {
        // The smallest and largest profile sizes IccProfile.CheckIsValid accepts.
        const int MinProfileSize = 128;
        const int MaxProfileSize = 50_000_000;

        if (this.infoHeader.CsType != BmpColorSpaceType.ProfileEmbedded)
        {
            return;
        }

        int offset = this.infoHeader.ProfileData;
        int size = this.infoHeader.ProfileSize;
        long profileStart = infoHeaderStart + offset;
        if (offset < BmpInfoHeader.SizeV5
            || size is < MinProfileSize or > MaxProfileSize
            || profileStart + size > this.stream.Length)
        {
            return;
        }

        long position = this.stream.Position;
        byte[] profileBytes = new byte[size];
        this.stream.Position = profileStart;
        int bytesRead = 0;
        int read;
        while (bytesRead < size && (read = this.stream.Read(profileBytes, bytesRead, size - bytesRead)) > 0)
        {
            bytesRead += read;
        }

        this.stream.Position = position;

        if (bytesRead == size)
        {
            // BMP pixels are always color, so only an RGB profile describes them.
            var profile = new IccProfile(profileBytes);
            if (profile.CheckIsValid() && DecoderColorProfileConversion.CanBePixelProfile(profile, gray: false))
            {
                this.metadata.IccProfile = profile;
            }
        }
    }

    /// <summary>
    /// Reads the <see cref="BmpFileHeader"/> from the stream.
    /// </summary>
    private void ReadFileHeader()
    {
        Span<byte> buffer = stackalloc byte[BmpFileHeader.Size];
        this.stream.Read(buffer, 0, BmpFileHeader.Size);

        short fileTypeMarker = BinaryPrimitives.ReadInt16LittleEndian(buffer);
        switch (fileTypeMarker)
        {
            case BmpConstants.TypeMarkers.Bitmap:
                this.fileMarkerType = BmpFileMarkerType.Bitmap;
                this.fileHeader = BmpFileHeader.Parse(buffer);
                break;
            case BmpConstants.TypeMarkers.BitmapArray:
                this.fileMarkerType = BmpFileMarkerType.BitmapArray;

                // Because we only decode the first bitmap in the array, the array header will be ignored.
                // The bitmap file header of the first image follows the array header.
                this.stream.Read(buffer, 0, BmpFileHeader.Size);
                this.fileHeader = BmpFileHeader.Parse(buffer);
                if (this.fileHeader.Type != BmpConstants.TypeMarkers.Bitmap)
                {
                    BmpThrowHelper.ThrowNotSupportedException($"Unsupported bitmap file inside a BitmapArray file. File header bitmap type marker '{this.fileHeader.Type}'.");
                }

                break;

            default:
                BmpThrowHelper.ThrowNotSupportedException($"ImageSharp does not support this BMP file. File header bitmap type marker '{fileTypeMarker}'.");
                break;
        }
    }

    /// <summary>
    /// Reads the <see cref="BmpInfoHeader"/> of an icon entry, and sets the <see cref="BmpFileHeader"/> that a
    /// bitmap file with the same content has, except that its offset counts from the start of the entry.
    /// The height becomes that of the image, without the mask.
    /// </summary>
    private void ReadIconHeaders()
    {
        this.dataEnd = this.dataStart + this.iconEntryLength.Value;
        if (this.iconEntryLength.Value < BmpInfoHeader.SizeV3)
        {
            BmpThrowHelper.ThrowInvalidImageContentException("The icon entry is too short for a bitmap header.");
        }

        this.ReadInfoHeader();
        if (this.infoHeader.HeaderSize < BmpInfoHeader.SizeV3 || !this.infoHeader.IsUncompressed)
        {
            BmpThrowHelper.ThrowNotSupportedException(
                $"Icon entries with bitmap header size '{this.infoHeader.HeaderSize}' and compression '{this.infoHeader.Compression}' are not supported.");
        }

        // A version 3 header is followed by the color masks, if the compression type has them.
        long offset = this.infoHeader.HeaderSize;
        if (this.infoHeader.HeaderSize == BmpInfoHeader.SizeV3)
        {
            offset += this.infoHeader.Compression switch
            {
                BmpCompression.BitFields => 12,
                BmpCompression.BI_ALPHABITFIELDS => 16,
                _ => 0
            };
        }

        if (this.infoHeader.ClrUsed == 0 && this.infoHeader.BitsPerPixel is 1 or 2 or 4 or 8)
        {
            this.infoHeader.ClrUsed = ColorNumerics.GetColorCountForBitDepth(this.infoHeader.BitsPerPixel);
        }

        offset += (uint)this.infoHeader.ClrUsed * 4L;
        if (offset > this.iconEntryLength.Value)
        {
            BmpThrowHelper.ThrowInvalidImageContentException("The bitmap header or color map of the icon entry does not fit in the entry.");
        }

        this.infoHeader.Height /= 2;
        this.fileMarkerType = BmpFileMarkerType.Bitmap;
        this.fileHeader = new BmpFileHeader(BmpConstants.TypeMarkers.Bitmap, 0, 0, (int)offset);
    }

    /// <summary>
    /// Reads the <see cref="BmpFileHeader"/> and <see cref="BmpInfoHeader"/> from the stream and sets the corresponding fields.
    /// </summary>
    /// <returns>Bytes per color palette entry. Usually 4 bytes, but in case of Windows 2.x bitmaps or OS/2 1.x bitmaps
    /// the bytes per color palette entry's can be 3 bytes instead of 4.</returns>
    private int ReadImageHeaders(BufferedReadStream stream, out bool inverted, out byte[] palette)
    {
        this.stream = stream;
        this.dataStart = stream.Position;

        if (this.iconEntryLength.HasValue)
        {
            this.ReadIconHeaders();
        }
        else
        {
            this.dataEnd = stream.Length;
            this.ReadFileHeader();
            this.ReadInfoHeader();
        }

        short bitsPerPixel = this.infoHeader.BitsPerPixel;
        bool isValidBitsPerPixel = this.infoHeader.Compression switch
        {
            BmpCompression.RLE8 => bitsPerPixel == 8,
            BmpCompression.RLE4 => bitsPerPixel == 4,
            BmpCompression.RLE24 => bitsPerPixel == 24,
            BmpCompression.BitFields or BmpCompression.BI_ALPHABITFIELDS => bitsPerPixel is 16 or 32,

            // Embedded JPEG and PNG data may declare a bit depth of zero. Decoding them is not supported.
            BmpCompression.JPEG or BmpCompression.PNG => bitsPerPixel is 0 or 1 or 2 or 4 or 8 or 16 or 24 or 32,
            _ => bitsPerPixel is 1 or 2 or 4 or 8 or 16 or 24 or 32
        };

        if (!isValidBitsPerPixel)
        {
            BmpThrowHelper.ThrowInvalidImageContentException(
                $"Invalid bits per pixel '{bitsPerPixel}' for compression '{this.infoHeader.Compression}'.");
        }

        // see http://www.drdobbs.com/architecture-and-design/the-bmp-file-format-part-1/184409517
        // If the height is negative, then this is a Windows bitmap whose origin
        // is the upper-left corner and not the lower-left. The inverted flag
        // indicates a lower-left origin.Our code will be outputting an
        // upper-left origin pixel array.
        inverted = false;
        if (this.infoHeader.Height < 0)
        {
            inverted = true;
            this.infoHeader.Height = -this.infoHeader.Height;
        }

        int bytesPerColorMapEntry = 4;
        int colorMapSizeBytes = -1;
        if (this.infoHeader.ClrUsed == 0)
        {
            if (this.infoHeader.BitsPerPixel is 1 or 2 or 4 or 8)
            {
                switch (this.fileMarkerType)
                {
                    case BmpFileMarkerType.Bitmap:
                        long fileLength = stream.Length - this.dataStart;
                        if (this.fileHeader.Offset > fileLength)
                        {
                            BmpThrowHelper.ThrowInvalidImageContentException(
                                $"Pixel data offset {this.fileHeader.Offset} exceeds file size {fileLength}.");
                        }

                        colorMapSizeBytes = this.fileHeader.Offset - BmpFileHeader.Size - this.infoHeader.HeaderSize;
                        if (this.infoHeader.HeaderSize == BmpInfoHeader.CoreSize)
                        {
                            // A BITMAPCOREHEADER palette usually has 3 byte entries, but some files use 4 byte entries.
                            // Guess the entry size from the space before the pixel data. A less-than-full-sized palette gives 3.
                            int colorCountForBitDepth = ColorNumerics.GetColorCountForBitDepth(this.infoHeader.BitsPerPixel);
                            bytesPerColorMapEntry = Math.Clamp(colorMapSizeBytes / colorCountForBitDepth, 3, 4);
                        }

                        break;
                    case BmpFileMarkerType.BitmapArray:
                    case BmpFileMarkerType.ColorIcon:
                    case BmpFileMarkerType.ColorPointer:
                    case BmpFileMarkerType.Icon:
                    case BmpFileMarkerType.Pointer:
                        // OS/2 bitmaps always have 3 colors per color palette entry.
                        bytesPerColorMapEntry = 3;
                        colorMapSizeBytes = ColorNumerics.GetColorCountForBitDepth(this.infoHeader.BitsPerPixel) * bytesPerColorMapEntry;
                        break;
                }
            }
        }
        else
        {
            // Saturate rather than overflow, so the bitmap offset check below rejects a ClrUsed that is too large.
            colorMapSizeBytes = (int)Math.Min((long)this.infoHeader.ClrUsed * bytesPerColorMapEntry, int.MaxValue);
        }

        palette = null;

        if (colorMapSizeBytes > 0)
        {
            // Usually the color palette is 1024 byte (256 colors * 4), but the documentation does not mention a size limit.
            // Make sure, that we will not read pass the bitmap offset (starting position of image data).
            if ((this.stream.Position - this.dataStart + colorMapSizeBytes) > this.fileHeader.Offset)
            {
                BmpThrowHelper.ThrowInvalidImageContentException(
                    $"Reading the color map would read beyond the bitmap offset. Either the color map size of '{colorMapSizeBytes}' is invalid or the bitmap offset.");
            }

            palette = new byte[colorMapSizeBytes];

            this.stream.Read(palette, 0, colorMapSizeBytes);
        }

        this.infoHeader.VerifyDimensions();

        long pixelStart = this.dataStart + this.fileHeader.Offset;
        if (pixelStart > this.stream.Length)
        {
            BmpThrowHelper.ThrowInvalidImageContentException("Invalid fileheader offset found. Offset is greater than the stream length.");
        }

        if (pixelStart > this.stream.Position)
        {
            this.stream.Position = pixelStart;
        }

        // The header of a broken file can declare any size, so Identify also needs the pixel data of a very large bitmap.
        if (Math.Max(this.infoHeader.Width, this.infoHeader.Height) > BmpInfoHeader.MaxCompressedDimension)
        {
            this.VerifyUncompressedPixelDataLength();
        }

        return bytesPerColorMapEntry;
    }
}
