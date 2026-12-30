// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Advanced;
using PinataLabs.ImagePastel.Compression.Zlib;
using PinataLabs.ImagePastel.Formats.Tiff.Compression;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Formats.Tiff.Writers;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Processing;
using PinataLabs.ImagePastel.Processing.Processors.Quantization;

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// Performs the TIFF encoding operation.
/// </summary>
internal sealed class TiffEncoderCore : IImageEncoderInternals
{
    private static readonly ushort ByteOrderMarker = BitConverter.IsLittleEndian
            ? TiffConstants.ByteOrderLittleEndianShort
            : TiffConstants.ByteOrderBigEndianShort;

    /// <summary>
    /// Used for allocating memory during processing operations.
    /// </summary>
    private readonly MemoryAllocator memoryAllocator;

    /// <summary>
    /// A scratch buffer to reduce allocations.
    /// </summary>
    private readonly byte[] buffer = new byte[4];

    /// <summary>
    /// The global configuration.
    /// </summary>
    private Configuration configuration;

    /// <summary>
    /// The quantizer for creating color palette image.
    /// </summary>
    private readonly IQuantizer quantizer;

    /// <summary>
    /// Sets the deflate compression level.
    /// </summary>
    private readonly DeflateCompressionLevel compressionLevel;

    /// <summary>
    /// The bits per pixel from the encoder options, if set.
    /// </summary>
    private readonly TiffBitsPerPixel? bitsPerPixelOption;

    /// <summary>
    /// The photometric interpretation from the encoder options, if set.
    /// </summary>
    private readonly TiffPhotometricInterpretation? photometricInterpretationOption;

    /// <summary>
    /// The compression from the encoder options, if set.
    /// </summary>
    private readonly TiffCompression? compressionOption;

    /// <summary>
    /// The predictor from the encoder options, if set.
    /// </summary>
    private readonly TiffPredictor? predictorOption;

    /// <summary>
    /// The default predictor is None.
    /// </summary>
    private const TiffPredictor DefaultPredictor = TiffPredictor.None;

    /// <summary>
    /// The default bits per pixel is Bit24.
    /// </summary>
    private const TiffBitsPerPixel DefaultBitsPerPixel = TiffBitsPerPixel.Bit24;

    /// <summary>
    /// The default compression is None.
    /// </summary>
    private const TiffCompression DefaultCompression = TiffCompression.None;

    /// <summary>
    /// The default photometric interpretation is Rgb.
    /// </summary>
    private const TiffPhotometricInterpretation DefaultPhotometricInterpretation = TiffPhotometricInterpretation.Rgb;

    private readonly List<(long, uint)> frameMarkers = new List<(long, uint)>();

    /// <summary>
    /// Initializes a new instance of the <see cref="TiffEncoderCore"/> class.
    /// </summary>
    /// <param name="options">The options for the encoder.</param>
    /// <param name="memoryAllocator">The memory allocator.</param>
    public TiffEncoderCore(ITiffEncoderOptions options, MemoryAllocator memoryAllocator)
    {
        this.memoryAllocator = memoryAllocator;
        this.photometricInterpretationOption = options.PhotometricInterpretation;
        this.quantizer = options.Quantizer ?? KnownQuantizers.Octree;
        this.bitsPerPixelOption = options.BitsPerPixel;
        this.predictorOption = options.HorizontalPredictor;
        this.compressionOption = options.Compression;
        this.compressionLevel = options.CompressionLevel ?? DeflateCompressionLevel.DefaultCompression;
    }

    /// <summary>
    /// Gets the photometric interpretation implementation to use when encoding the current frame.
    /// </summary>
    internal TiffPhotometricInterpretation? PhotometricInterpretation { get; private set; }

    /// <summary>
    /// Gets the compression implementation to use when encoding the current frame.
    /// </summary>
    internal TiffCompression? CompressionType { get; private set; }

    /// <summary>
    /// Gets a value indicating which horizontal predictor to use for the current frame. This can improve the compression ratio with deflate compression.
    /// </summary>
    internal TiffPredictor? HorizontalPredictor { get; private set; }

    /// <summary>
    /// Gets the bits per pixel of the current frame.
    /// </summary>
    internal TiffBitsPerPixel? BitsPerPixel { get; private set; }

    /// <summary>
    /// Encodes the image to the specified stream from the <see cref="Image{TPixel}"/>.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="image">The <see cref="Image{TPixel}"/> to encode from.</param>
    /// <param name="stream">The <see cref="Stream"/> to encode the image data to.</param>
    /// <param name="cancellationToken">The token to request cancellation.</param>
    public void Encode<TPixel>(Image<TPixel> image, Stream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(image, nameof(image));
        Guard.NotNull(stream, nameof(stream));

        this.configuration = image.GetConfiguration();

        TiffFrameMetadata rootFrameTiffMetaData = GetTiffMetadata(image.Frames.RootFrame);

        using var writer = new TiffStreamWriter(stream);
        long ifdMarker = this.WriteHeader(writer);

        bool isRootFrame = true;
        foreach (ImageFrame<TPixel> frame in image.Frames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var subfileType = (TiffNewSubfileType)(frame.Metadata.ExifProfile?.GetValue(ExifTag.SubfileType)?.Value ?? (int)TiffNewSubfileType.FullImage);

            this.SetFrameEncoderOptions(GetTiffMetadata(frame), rootFrameTiffMetaData, image.PixelType.BitsPerPixel);
            ifdMarker = this.WriteFrame(writer, frame, image.Metadata, isRootFrame, ifdMarker);
            isRootFrame = false;
        }

        long currentOffset = writer.BaseStream.Position;
        foreach ((long, uint) marker in this.frameMarkers)
        {
            writer.WriteMarkerFast(marker.Item1, marker.Item2);
        }

        writer.BaseStream.Seek(currentOffset, SeekOrigin.Begin);
    }

    /// <summary>
    /// Writes the TIFF file header.
    /// </summary>
    /// <param name="writer">The <see cref="TiffStreamWriter" /> to write data to.</param>
    /// <returns>
    /// The marker to write the first IFD offset.
    /// </returns>
    public long WriteHeader(TiffStreamWriter writer)
    {
        writer.Write(ByteOrderMarker);
        writer.Write(TiffConstants.HeaderMagicNumber);
        return writer.PlaceMarker();
    }

    /// <summary>
    /// Writes all data required to define an image.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="writer">The <see cref="BinaryWriter" /> to write data to.</param>
    /// <param name="frame">The tiff frame.</param>
    /// <param name="imageMetadata">The image metadata (resolution values for each frame, profiles for the root frame).</param>
    /// <param name="isRootFrame">Whether the frame is the root frame of the image.</param>
    /// <param name="ifdOffset">The marker to write this IFD offset.</param>
    /// <returns>
    /// The next IFD offset value.
    /// </returns>
    private long WriteFrame<TPixel>(
        TiffStreamWriter writer,
        ImageFrame<TPixel> frame,
        ImageMetadata imageMetadata,
        bool isRootFrame,
        long ifdOffset)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using TiffBaseCompressor compressor = TiffCompressorFactory.Create(
            this.CompressionType ?? TiffCompression.None,
            writer.BaseStream,
            this.memoryAllocator,
            frame.Width,
            (int)this.BitsPerPixel,
            this.compressionLevel,
            this.HorizontalPredictor == TiffPredictor.Horizontal ? this.HorizontalPredictor.Value : TiffPredictor.None);

        var entriesCollector = new TiffEncoderEntriesCollector();
        using TiffBaseColorWriter<TPixel> colorWriter = TiffColorWriterFactory.Create(
            this.PhotometricInterpretation,
            frame,
            this.quantizer,
            this.memoryAllocator,
            this.configuration,
            entriesCollector,
            (int)this.BitsPerPixel);

        int rowsPerStrip = this.CalcRowsPerStrip(frame.Height, colorWriter.BytesPerRow, this.CompressionType);

        colorWriter.Write(compressor, rowsPerStrip);

        // The profiles of the image describe the root frame, so later frames are written with only their own profiles.
        entriesCollector.ProcessMetadata(frame, isRootFrame ? imageMetadata : null);

        entriesCollector.ProcessFrameInfo(frame, imageMetadata);
        entriesCollector.ProcessImageFormat(this);

        List<IExifValue> entries = entriesCollector.GetEntries();
        this.WriteSubIfd(writer, entries, ExifParts.ExifTags, ExifTagValue.SubIFDOffset);
        this.WriteSubIfd(writer, entries, ExifParts.GpsTags, ExifTagValue.GPSIFDOffset);

        this.frameMarkers.Add((ifdOffset, (uint)writer.Position));

        return this.WriteIfd(writer, entries);
    }

    /// <summary>
    /// Calculates the number of rows written per strip.
    /// </summary>
    /// <param name="height">The height of the image.</param>
    /// <param name="bytesPerRow">The number of bytes per row.</param>
    /// <param name="compression">The compression used.</param>
    /// <returns>Number of rows per strip.</returns>
    private int CalcRowsPerStrip(int height, int bytesPerRow, TiffCompression? compression)
    {
        DebugGuard.MustBeGreaterThan(height, 0, nameof(height));
        DebugGuard.MustBeGreaterThan(bytesPerRow, 0, nameof(bytesPerRow));

        // Jpeg compressed images should be written in one strip.
        if (compression is TiffCompression.Jpeg)
        {
            return height;
        }

        // If compression is used, change stripSizeInBytes heuristically to a larger value to not write to many strips.
        int stripSizeInBytes = compression is TiffCompression.Deflate || compression is TiffCompression.Lzw ? TiffConstants.DefaultStripSize * 2 : TiffConstants.DefaultStripSize;
        int rowsPerStrip = stripSizeInBytes / bytesPerRow;

        if (rowsPerStrip > 0)
        {
            if (rowsPerStrip < height)
            {
                return rowsPerStrip;
            }

            return height;
        }

        return 1;
    }

    /// <summary>
    /// Moves the entries that belong in a directory of their own from the entries of the page to that directory,
    /// and adds the pointer to it. Writes nothing if there are none.
    /// </summary>
    /// <param name="writer">The <see cref="TiffStreamWriter"/> to write data to.</param>
    /// <param name="pageEntries">The entries of the main directory of the page, which is written after this one.</param>
    /// <param name="directory">The part of the Exif that the directory holds.</param>
    /// <param name="pointerTag">The tag of the main directory that points to the directory.</param>
    private void WriteSubIfd(TiffStreamWriter writer, List<IExifValue> pageEntries, ExifParts directory, ExifTagValue pointerTag)
    {
        bool IsInDirectory(IExifValue entry) => TiffExifTags.GetDirectory(entry.Tag) == directory;

        List<IExifValue> entries = pageEntries.FindAll(IsInDirectory);
        if (entries.Count == 0)
        {
            return;
        }

        // TIFF 6.0 requires a directory to begin on a word boundary, and the image data can have an odd length.
        if (writer.Position % 2 == 1)
        {
            writer.Write((byte)0);
        }

        pageEntries.RemoveAll(IsInDirectory);
        pageEntries.Add(new ExifLong(pointerTag) { Value = (uint)writer.Position });
        this.WriteIfd(writer, entries);
    }

    /// <summary>
    /// Writes a TIFF IFD block.
    /// </summary>
    /// <param name="writer">The <see cref="BinaryWriter"/> to write data to.</param>
    /// <param name="entries">The IFD entries to write to the file.</param>
    /// <returns>The marker to write the next IFD offset (if present).</returns>
    private long WriteIfd(TiffStreamWriter writer, List<IExifValue> entries)
    {
        if (entries.Count == 0)
        {
            TiffThrowHelper.ThrowArgumentException("There must be at least one entry per IFD.");
        }

        uint dataOffset = (uint)writer.Position + (uint)(6 + (entries.Count * 12));
        var largeDataBlocks = new List<byte[]>();

        entries.Sort((a, b) => (ushort)a.Tag - (ushort)b.Tag);

        writer.Write((ushort)entries.Count);

        foreach (IExifValue entry in entries)
        {
            writer.Write((ushort)entry.Tag);
            writer.Write((ushort)entry.DataType);
            writer.Write(ExifWriter.GetNumberOfComponents(entry));

            uint length = ExifWriter.GetLength(entry);
            if (length <= 4)
            {
                int sz = ExifWriter.WriteValue(entry, this.buffer, 0);
                DebugGuard.IsTrue(sz == length, "Incorrect number of bytes written");
                writer.WritePadded(this.buffer.AsSpan(0, sz));
            }
            else
            {
                byte[] raw = new byte[length];
                int sz = ExifWriter.WriteValue(entry, raw, 0);
                DebugGuard.IsTrue(sz == raw.Length, "Incorrect number of bytes written");
                largeDataBlocks.Add(raw);
                writer.Write(dataOffset);
                dataOffset += (uint)(raw.Length + (raw.Length % 2));
            }
        }

        long nextIfdMarker = writer.PlaceMarker();

        foreach (byte[] dataBlock in largeDataBlocks)
        {
            writer.Write(dataBlock);

            if (dataBlock.Length % 2 == 1)
            {
                writer.Write(0);
            }
        }

        return nextIfdMarker;
    }

    private static TiffFrameMetadata GetTiffMetadata(ImageFrame frame)
        => frame.Metadata.GetFormatMetadataOrNull(TiffFormat.Instance) ?? new TiffFrameMetadata();

    /// <summary>
    /// Determines the values to encode a frame with: EncoderOptions > Metadata of the frame > Default.
    /// </summary>
    /// <param name="frameMetadata">The metadata of the frame.</param>
    /// <param name="rootFrameMetadata">The metadata of the root frame.</param>
    /// <param name="inputBitsPerPixel">The bits per pixel of the pixel format of the image.</param>
    private void SetFrameEncoderOptions(TiffFrameMetadata frameMetadata, TiffFrameMetadata rootFrameMetadata, int inputBitsPerPixel)
    {
        TiffCompression? metadataCompression = frameMetadata.Compression;
        TiffPredictor? metadataPredictor = frameMetadata.Predictor;

        // A frame without TIFF metadata did not come from a TIFF file, so nothing says that its pixels fit the color type of the root frame.
        // Only the compression and the predictor follow the root frame, unless the compression would reduce the pixels to bilevel data.
        bool hasMetadata = frameMetadata.BitsPerPixel.HasValue || frameMetadata.PhotometricInterpretation.HasValue || metadataCompression.HasValue || metadataPredictor.HasValue;
        if (!hasMetadata
            && !(IsCcittCompression(rootFrameMetadata.Compression) && this.bitsPerPixelOption != TiffBitsPerPixel.Bit1))
        {
            metadataCompression = rootFrameMetadata.Compression;
            metadataPredictor = rootFrameMetadata.Predictor;
        }

        // Make sure, the Encoder options makes sense in combination with each other.
        this.SanitizeAndSetEncoderOptions(
            this.bitsPerPixelOption ?? frameMetadata.BitsPerPixel,
            inputBitsPerPixel,
            this.photometricInterpretationOption ?? frameMetadata.PhotometricInterpretation,
            this.compressionOption ?? metadataCompression ?? DefaultCompression,
            this.predictorOption ?? metadataPredictor ?? DefaultPredictor);
    }

    private void SanitizeAndSetEncoderOptions(TiffBitsPerPixel? bitsPerPixel, int inputBitsPerPixel, TiffPhotometricInterpretation? photometricInterpretation, TiffCompression compression, TiffPredictor predictor)
    {
        // CCITT compression can only encode bilevel data.
        if (IsCcittCompression(compression) && bitsPerPixel.HasValue && bitsPerPixel != TiffBitsPerPixel.Bit1)
        {
            if (this.compressionOption.HasValue)
            {
                // The compression was set in the encoder options, so the bit depth has to follow it.
                bitsPerPixel = TiffBitsPerPixel.Bit1;
            }
            else
            {
                // The compression comes from the metadata and does not fit the bit depth, so it is not used.
                // A photometric interpretation from the metadata describes the CCITT data, so it is not used either.
                compression = DefaultCompression;
                photometricInterpretation = this.photometricInterpretationOption;
            }
        }

        // JPEG compression can only encode continuous-tone data (8 bit gray or 24 bit RGB), not bilevel or palette data.
        bool isPalette = bitsPerPixel == TiffBitsPerPixel.Bit4 || photometricInterpretation == TiffPhotometricInterpretation.PaletteColor;
        if (compression == TiffCompression.Jpeg && (isPalette || bitsPerPixel == TiffBitsPerPixel.Bit1))
        {
            if (this.compressionOption.HasValue)
            {
                // The compression was set in the encoder options, so the data has to follow it: RGB for palette data, gray for bilevel data.
                bitsPerPixel = isPalette ? TiffBitsPerPixel.Bit24 : TiffBitsPerPixel.Bit8;
                photometricInterpretation = isPalette ? TiffPhotometricInterpretation.Rgb
                    : photometricInterpretation == TiffPhotometricInterpretation.WhiteIsZero ? TiffPhotometricInterpretation.WhiteIsZero : TiffPhotometricInterpretation.BlackIsZero;
            }
            else
            {
                // The compression comes from the metadata and does not fit the data, so it is not used.
                compression = DefaultCompression;
            }
        }

        // BitsPerPixel should be the primary source of truth for the encoder options.
        if (bitsPerPixel.HasValue)
        {
            switch (bitsPerPixel)
            {
                case TiffBitsPerPixel.Bit1:
                    if (IsCcittCompression(compression))
                    {
                        // The “normal” PhotometricInterpretation for bilevel CCITT compressed data is WhiteIsZero.
                        this.SetEncoderOptions(bitsPerPixel, TiffPhotometricInterpretation.WhiteIsZero, compression, TiffPredictor.None);
                        break;
                    }

                    this.SetEncoderOptions(bitsPerPixel, TiffPhotometricInterpretation.BlackIsZero, compression, TiffPredictor.None);
                    break;
                case TiffBitsPerPixel.Bit4:
                    this.SetEncoderOptions(bitsPerPixel, TiffPhotometricInterpretation.PaletteColor, compression, TiffPredictor.None);
                    break;
                case TiffBitsPerPixel.Bit8 when photometricInterpretation is null
                    or TiffPhotometricInterpretation.BlackIsZero
                    or TiffPhotometricInterpretation.WhiteIsZero
                    or TiffPhotometricInterpretation.PaletteColor:
                    this.SetEncoderOptions(bitsPerPixel, photometricInterpretation ?? TiffPhotometricInterpretation.BlackIsZero, compression, predictor);
                    break;
                case TiffBitsPerPixel.Bit6:
                case TiffBitsPerPixel.Bit10:
                case TiffBitsPerPixel.Bit12:
                case TiffBitsPerPixel.Bit14:
                case TiffBitsPerPixel.Bit16:
                case TiffBitsPerPixel.Bit30:
                case TiffBitsPerPixel.Bit36:
                case TiffBitsPerPixel.Bit42:
                case TiffBitsPerPixel.Bit48:
                    // Encoding not yet supported bits per pixel will default to 24 bits.
                    this.SetEncoderOptions(TiffBitsPerPixel.Bit24, TiffPhotometricInterpretation.Rgb, compression, TiffPredictor.None);
                    break;
                default:
                    // All other data is written as 24 bit RGB: other bit depths, which a loaded file can have (32 for RGBA and CMYK),
                    // and 8 bits with a photometric interpretation that is not gray or palette.
                    this.SetEncoderOptions(TiffBitsPerPixel.Bit24, TiffPhotometricInterpretation.Rgb, compression, predictor);
                    break;
            }

            return;
        }

        // CCITT compression can only encode bilevel data, whatever the input pixel format is.
        // As with an explicit Bit1, the photometric interpretation is the "normal" WhiteIsZero.
        if (IsCcittCompression(compression))
        {
            this.SetEncoderOptions(TiffBitsPerPixel.Bit1, TiffPhotometricInterpretation.WhiteIsZero, compression, TiffPredictor.None);
            return;
        }

        // If no photometric interpretation was chosen, the input image bit per pixel should be preserved.
        if (!photometricInterpretation.HasValue)
        {
            // At the moment only 8 and 32 bits per pixel can be preserved by the tiff encoder.
            if (inputBitsPerPixel == 8)
            {
                this.SetEncoderOptions(TiffBitsPerPixel.Bit8, TiffPhotometricInterpretation.BlackIsZero, compression, predictor);
                return;
            }

            this.SetEncoderOptions(TiffBitsPerPixel.Bit24, TiffPhotometricInterpretation.Rgb, compression, predictor);
            return;
        }

        switch (photometricInterpretation)
        {
            case TiffPhotometricInterpretation.BlackIsZero:
            case TiffPhotometricInterpretation.WhiteIsZero:
                this.SetEncoderOptions(TiffBitsPerPixel.Bit8, photometricInterpretation, compression, predictor);
                return;

            case TiffPhotometricInterpretation.PaletteColor:
                this.SetEncoderOptions(TiffBitsPerPixel.Bit8, photometricInterpretation, compression, predictor);
                return;

            case TiffPhotometricInterpretation.Rgb:
                this.SetEncoderOptions(TiffBitsPerPixel.Bit24, photometricInterpretation, compression, predictor);
                return;
        }

        this.SetEncoderOptions(DefaultBitsPerPixel, DefaultPhotometricInterpretation, compression, predictor);
    }

    private static bool IsCcittCompression(TiffCompression? compression)
        => compression is TiffCompression.Ccitt1D or TiffCompression.CcittGroup3Fax or TiffCompression.CcittGroup4Fax;

    private void SetEncoderOptions(TiffBitsPerPixel? bitsPerPixel, TiffPhotometricInterpretation? photometricInterpretation, TiffCompression compression, TiffPredictor predictor)
    {
        this.BitsPerPixel = bitsPerPixel;
        this.PhotometricInterpretation = photometricInterpretation;
        this.CompressionType = compression;

        // TIFF 6.0 defines the Predictor only for LZW, and the Deflate specification adds it for Deflate.
        // The other compressors do not predict the strips, so a predictor from the options or the metadata is dropped.
        this.HorizontalPredictor = compression is TiffCompression.Lzw or TiffCompression.Deflate ? predictor : TiffPredictor.None;
    }
}
