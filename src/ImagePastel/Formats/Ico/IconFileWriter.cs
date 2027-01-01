// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// Writes icon and cursor files.
/// </summary>
internal static class IconFileWriter
{
    /// <summary>
    /// Writes a file with one image, and with resized copies of it.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="isCursor">Whether to write a cursor. Its hotspot comes from the metadata of the image.</param>
    /// <param name="sizes">The sizes of the copies, or null for none.</param>
    /// <param name="encoding">How to store the entries, or null to choose from the size.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The file, with the position at its start.</returns>
    public static MemoryStream Write<TPixel>(
        Image<TPixel> image,
        bool isCursor,
        IEnumerable<Size> sizes,
        IconEntryEncoding? encoding,
        CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Point hotspot = (isCursor ? image.Metadata.GetFormatMetadataOrNull(CurFormat.Instance)?.Hotspot : null) ?? default;
        var allSizes = new List<Size> { image.Size() };
        foreach (Size size in sizes ?? Array.Empty<Size>())
        {
            if (!allSizes.Contains(size))
            {
                allSizes.Add(size);
            }
        }

        // No size may fail after the work of resizing has started.
        allSizes.ForEach(VerifySize);

        var entries = new List<IconEntry> { new(image, hotspot) };
        try
        {
            // Only the first frame is written, so the others need no resizing.
            using Image<TPixel> firstFrame = allSizes.Count > 1 ? image.Frames.CloneFrame(0) : null;
            for (int i = 1; i < allSizes.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Size size = allSizes[i];
                var scaledHotspot = new Point(
                    (int)((long)hotspot.X * size.Width / image.Width),
                    (int)((long)hotspot.Y * size.Height / image.Height));
                entries.Add(new IconEntry(firstFrame.Clone(context => context.Resize(size)), scaledHotspot));
            }

            return Write(entries, isCursor, encoding, cancellationToken);
        }
        finally
        {
            for (int i = 1; i < entries.Count; i++)
            {
                entries[i].Image.Dispose();
            }
        }
    }

    /// <summary>
    /// Writes a file with the given entries. Of an image with several frames, only the first is written.
    /// </summary>
    /// <param name="entries">The entries.</param>
    /// <param name="isCursor">Whether to write a cursor.</param>
    /// <param name="encoding">How to store the entries, or null to choose from the size.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The file, with the position at its start.</returns>
    public static MemoryStream Write(
        IReadOnlyList<IconEntry> entries,
        bool isCursor,
        IconEntryEncoding? encoding,
        CancellationToken cancellationToken)
    {
        if (encoding is not (null or IconEntryEncoding.Bmp or IconEntryEncoding.Png))
        {
            throw new ImageFormatException($"The icon entry encoding {encoding} is not known.");
        }

        if (entries.Count is 0 or > ushort.MaxValue)
        {
            throw new ImageFormatException($"An icon or cursor file must have 1 to {ushort.MaxValue} entries, not {entries.Count}.");
        }

        foreach (IconEntry entry in entries)
        {
            VerifySize(entry.Image.Size());
            if (isCursor && (entry.Hotspot.X is < 0 or > ushort.MaxValue || entry.Hotspot.Y is < 0 or > ushort.MaxValue))
            {
                throw new ImageFormatException($"The hotspot {entry.Hotspot} does not fit in a cursor file. Each value must be from 0 to {ushort.MaxValue}.");
            }
        }

        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)0);
        writer.Write(isCursor ? IcoConstants.CursorFileType : IcoConstants.IconFileType);
        writer.Write((ushort)entries.Count);

        // The images go after the directory, which needs their lengths.
        stream.Position += (long)entries.Count * IcoConstants.DirectoryRecordSize;
        for (int i = 0; i < entries.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Image image = entries[i].Image;
            long offset = stream.Position;
            if ((encoding ?? ChooseEncoding(image)) == IconEntryEncoding.Png)
            {
                // Windows needs 8 bit RGBA here.
                image.Save(stream, new PngEncoder { ColorType = PngColorType.RgbWithAlpha, BitDepth = PngBitDepth.Bit8 });
            }
            else
            {
                image.AcceptVisitor(new BmpEntryVisitor(stream));
            }

            long end = stream.Position;
            stream.Position = IcoConstants.FileHeaderSize + ((long)i * IcoConstants.DirectoryRecordSize);

            // A size of 256 is stored as 0. The palette size is 0, because there is no palette.
            writer.Write((byte)image.Width);
            writer.Write((byte)image.Height);
            writer.Write((ushort)0);
            writer.Write((ushort)(isCursor ? entries[i].Hotspot.X : 1));
            writer.Write((ushort)(isCursor ? entries[i].Hotspot.Y : 32));
            writer.Write((uint)(end - offset));
            writer.Write((uint)offset);
            stream.Position = end;
        }

        stream.Position = 0;
        return stream;
    }

    private static IconEntryEncoding ChooseEncoding(Image image)
        => image.Width == IcoConstants.MaxSize && image.Height == IcoConstants.MaxSize ? IconEntryEncoding.Png : IconEntryEncoding.Bmp;

    private static void VerifySize(Size size)
    {
        if (size.Width is < 1 or > IcoConstants.MaxSize || size.Height is < 1 or > IcoConstants.MaxSize)
        {
            throw new ImageFormatException(
                $"An icon or cursor entry must be from 1x1 to {IcoConstants.MaxSize}x{IcoConstants.MaxSize}, not {size.Width}x{size.Height}.");
        }
    }

    /// <summary>
    /// Writes a 32 bit bitmap without a file header, and its mask.
    /// </summary>
    private sealed class BmpEntryVisitor : IImageVisitor
    {
        private readonly Stream stream;

        public BmpEntryVisitor(Stream stream) => this.stream = stream;

        public void Visit<TPixel>(Image<TPixel> image)
            where TPixel : unmanaged, IPixel<TPixel>
        {
            int width = image.Width;
            int height = image.Height;

            // The height counts the mask too.
            Span<byte> header = stackalloc byte[BmpInfoHeader.SizeV3];
            new BmpInfoHeader(
                headerSize: BmpInfoHeader.SizeV3,
                width: width,
                height: height * 2,
                planes: 1,
                bitsPerPixel: 32,
                imageSize: width * height * 4).WriteV3Header(header);
            this.stream.Write(header);

            Buffer2D<TPixel> pixels = image.Frames.RootFrame.PixelBuffer;
            int maskStride = (width + 31) / 32 * 4;
            byte[] mask = new byte[maskStride * height];
            var row = new Bgra32[width];
            for (int i = 0; i < height; i++)
            {
                PixelOperations<TPixel>.Instance.ToBgra32(image.GetConfiguration(), pixels.DangerousGetRowSpan(height - 1 - i), row);
                for (int x = 0; x < width; x++)
                {
                    if (row[x].A == 0)
                    {
                        // A masked pixel with a color inverts the screen if Windows does not use the alpha channel.
                        row[x] = default;
                        mask[(i * maskStride) + (x / 8)] |= (byte)(0x80 >> (x % 8));
                    }
                }

                this.stream.Write(MemoryMarshal.AsBytes(row.AsSpan()));
            }

            this.stream.Write(mask);
        }
    }
}
