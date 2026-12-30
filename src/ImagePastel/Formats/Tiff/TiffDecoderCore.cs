// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.ColorManagement.Icc;
using PinataLabs.ImagePastel.Formats.Tiff.Compression;
using PinataLabs.ImagePastel.Formats.Tiff.Compression.Decompressors;
using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.Formats.Tiff.PhotometricInterpretation;
using PinataLabs.ImagePastel.Formats.Tiff.Utils;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// Performs the tiff decoding operation.
/// </summary>
internal class TiffDecoderCore : IImageDecoderInternals
{
    /// <summary>
    /// The largest buffer, in bytes, used to read a band of rows from an uncompressed strip.
    /// </summary>
    private const int MaxUncompressedBandBytes = 16 * 1024 * 1024;

    /// <summary>
    /// The part of the directory value budget that does not grow with the file. It pays for the fixed
    /// cost of about half a million entries.
    /// </summary>
    private const long DirectoryValueBudgetBase = 64L << 20;

    /// <summary>
    /// The default of both YCbCrSubsampling values (TIFF 6.0, section 21).
    /// </summary>
    private const ushort DefaultYcbcrSubsampling = 2;

    /// <summary>
    /// The number of strips that are measured to find out whether YCbCr data is subsampled.
    /// </summary>
    private const int MaxMeasuredStrips = 4;

    /// <summary>
    /// Used for allocating memory during processing operations.
    /// </summary>
    private readonly MemoryAllocator memoryAllocator;

    /// <summary>
    /// The memory for the pixels of all frames.
    /// </summary>
    private readonly PixelMemoryBudget pixelMemoryBudget;

    /// <summary>
    /// Gets or sets a value indicating whether the metadata should be ignored when the image is being decoded.
    /// </summary>
    private readonly bool ignoreMetadata;

    /// <summary>
    /// Gets the decoding mode for multi-frame images
    /// </summary>
    private readonly FrameDecodingMode decodingMode;

    /// <summary>
    /// The options for converting from the embedded color profile.
    /// </summary>
    private readonly IColorProfileDecoderOptions colorProfileOptions;

    /// <summary>
    /// The target of the CMYK transforms of all pages, or null until a page needs it.
    /// </summary>
    private IccTransformTarget cmykTarget;

    /// <summary>
    /// The length of the file, less what the CMYK profiles of the pages before took from it.
    /// </summary>
    private long remainingCmykProfileBytes;

    /// <summary>
    /// The stream to decode from.
    /// </summary>
    private BufferedReadStream inputStream;

    /// <summary>
    /// The input stream with the bits of each byte reversed, or null until a strip needs it.
    /// </summary>
    private BufferedReadStream bitReversedStream;

    /// <summary>
    /// The limit of the bytes that do not explain the time to decode the strips, over all pages.
    /// </summary>
    private StripReadLimit stripReadLimit;

    /// <summary>
    /// Indicates the byte order of the stream.
    /// </summary>
    private ByteOrder byteOrder;

    /// <summary>
    /// Indicating whether is BigTiff format.
    /// </summary>
    private bool isBigTiff;

    /// <summary>
    /// Initializes a new instance of the <see cref="TiffDecoderCore" /> class.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="options">The decoder options.</param>
    public TiffDecoderCore(Configuration configuration, ITiffDecoderOptions options)
    {
        options ??= new TiffDecoder();

        this.Configuration = configuration ?? Configuration.Default;
        this.ignoreMetadata = options.IgnoreMetadata;
        this.decodingMode = options.DecodingMode;
        this.colorProfileOptions = options;
        this.memoryAllocator = this.Configuration.MemoryAllocator;
        this.pixelMemoryBudget = new PixelMemoryBudget(this.memoryAllocator);
    }

    /// <summary>
    /// Gets or sets the bits per sample.
    /// </summary>
    public TiffBitsPerSample BitsPerSample { get; set; }

    /// <summary>
    /// Gets or sets the bits per pixel.
    /// </summary>
    public int BitsPerPixel { get; set; }

    /// <summary>
    /// Gets or sets the lookup table for RGB palette colored images.
    /// </summary>
    public ushort[] ColorMap { get; set; }

    /// <summary>
    /// Gets or sets the photometric interpretation implementation to use when decoding the image.
    /// </summary>
    public TiffColorType ColorType { get; set; }

    /// <summary>
    /// Gets or sets the reference black and white for decoding YCbCr pixel data.
    /// </summary>
    public Rational[] ReferenceBlackAndWhite { get; set; }

    /// <summary>
    /// Gets or sets the YCbCr coefficients.
    /// </summary>
    public Rational[] YcbcrCoefficients { get; set; }

    /// <summary>
    /// Gets or sets the YCbCr sub sampling.
    /// </summary>
    public ushort[] YcbcrSubSampling { get; set; }

    /// <summary>
    /// Gets or sets the compression used, when the image was encoded.
    /// </summary>
    public TiffDecoderCompressionType CompressionType { get; set; }

    /// <summary>
    /// Gets or sets the Fax specific compression options.
    /// </summary>
    public FaxCompressionOptions FaxCompressionOptions { get; set; }

    /// <summary>
    /// Gets or sets the the logical order of bits within a byte.
    /// </summary>
    public TiffFillOrder FillOrder { get; set; }

    /// <summary>
    /// Gets or sets the extra samples type.
    /// </summary>
    public TiffExtraSampleType? ExtraSamplesType { get; set; }

    /// <summary>
    /// Gets or sets the JPEG tables when jpeg compression is used.
    /// </summary>
    public byte[] JpegTables { get; set; }

    /// <summary>
    /// Gets or sets the planar configuration type to use when decoding the image.
    /// </summary>
    public TiffPlanarConfiguration PlanarConfiguration { get; set; }

    /// <summary>
    /// Gets or sets the photometric interpretation.
    /// </summary>
    public TiffPhotometricInterpretation PhotometricInterpretation { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the file has a PhotometricInterpretation entry. Without it, the property has the default RGB.
    /// </summary>
    public bool HasPhotometricInterpretation { get; set; }

    /// <summary>
    /// Gets or sets the sample format.
    /// </summary>
    public TiffSampleFormat SampleFormat { get; set; }

    /// <summary>
    /// Gets or sets the horizontal predictor.
    /// </summary>
    public TiffPredictor Predictor { get; set; }

    /// <summary>
    /// Gets or sets the transform from the current frame's embedded CMYK profile, or
    /// <see langword="null"/> to convert CMYK samples with the CMYK-to-RGB formula.
    /// </summary>
    public IccColorTransform CmykTransform { get; set; }

    /// <summary>
    /// Gets the CMYK transforms that frames of this decode can share.
    /// </summary>
    public IccTransformCache CmykTransforms { get; } = new();

    /// <inheritdoc/>
    public Configuration Configuration { get; }

    /// <inheritdoc/>
    public Size Dimensions { get; private set; }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var frames = new List<ImageFrame<TPixel>>();
        try
        {
            this.inputStream = stream;
            this.stripReadLimit = new StripReadLimit(stream.Length);
            this.remainingCmykProfileBytes = stream.Length;
            DirectoryReader reader = this.CreateDirectoryReader(stream);

            IEnumerable<ExifProfile> directories = reader.Read();
            this.byteOrder = reader.ByteOrder;
            this.isBigTiff = reader.IsBigTiff;

            foreach (ExifProfile ifd in directories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ImageFrame<TPixel> frame = this.DecodeFrame<TPixel>(ifd, cancellationToken);
                frames.Add(frame);

                if (this.decodingMode is FrameDecodingMode.First)
                {
                    break;
                }
            }

            ImageMetadata metadata = TiffDecoderMetadataCreator.Create(frames, this.ignoreMetadata, reader.ByteOrder, reader.IsBigTiff, stream.Length);

            // TODO: Tiff frames can have different sizes.
            ImageFrame<TPixel> root = frames[0];
            this.Dimensions = root.Size();
            foreach (ImageFrame<TPixel> frame in frames)
            {
                if (frame.Size() != root.Size())
                {
                    TiffThrowHelper.ThrowNotSupported("Images with different sizes are not supported");
                }
            }

            return new Image<TPixel>(this.Configuration, metadata, frames);
        }
        catch
        {
            foreach (ImageFrame<TPixel> f in frames)
            {
                f.Dispose();
            }

            throw;
        }
        finally
        {
            this.bitReversedStream?.Dispose();
            this.bitReversedStream = null;
        }
    }

    /// <inheritdoc/>
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        this.inputStream = stream;
        DirectoryReader reader = this.CreateDirectoryReader(stream);
        IEnumerable<ExifProfile> directories = reader.Read();

        ExifProfile rootFrameExifProfile = directories.First();
        TiffDecoderOptionsParser.VerifyLayout(rootFrameExifProfile);
        var rootMetadata = TiffFrameMetadata.Parse(rootFrameExifProfile);
        if (rootMetadata.BitsPerPixel is null)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF BitsPerSample entry is invalid.");
        }

        ImageMetadata metadata = TiffDecoderMetadataCreator.Create(reader.ByteOrder, reader.IsBigTiff, rootFrameExifProfile);
        if (!this.ignoreMetadata)
        {
            var rootFrameMetadata = new ImageFrameMetadata { ExifProfile = rootFrameExifProfile };
            TiffDecoderMetadataCreator.SetFrameProfiles(rootFrameMetadata, rootMetadata.PhotometricInterpretation);
            TiffDecoderMetadataCreator.SetImageProfiles(metadata, rootFrameMetadata);
        }

        int width = GetImageWidth(rootFrameExifProfile);
        int height = GetImageHeight(rootFrameExifProfile);

        return new ImageInfo(new PixelTypeInfo((int)rootMetadata.BitsPerPixel), width, height, metadata);
    }

    // Directories that do not overlap hold at most the file in values, so a value as large as the file,
    // such as Photoshop layer data, stays within the budget. Each entry costs 128 bytes against the 12
    // it takes in the file, so the fixed part runs out first for a file of many tiny pages: about
    // 64 MiB / (116 * entries per page) pages, or about 48,000 pages of 12 entries. Overlapping or
    // shared directories are charged each time they are read (#430). The file part stops at 2 GiB, the
    // largest value the reader reads, so a stream that reports a huge length still has a bound.
    private DirectoryReader CreateDirectoryReader(BufferedReadStream stream)
        => new(stream, this.Configuration.MemoryAllocator, DirectoryValueBudgetBase + Math.Min(stream.Length, int.MaxValue));

    /// <summary>
    /// Decodes the image data from a specified IFD.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="tags">The IFD tags.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns> The tiff frame. </returns>
    private ImageFrame<TPixel> DecodeFrame<TPixel>(ExifProfile tags, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var imageFrameMetaData = new ImageFrameMetadata();
        if (!this.ignoreMetadata)
        {
            imageFrameMetaData.ExifProfile = tags;
        }

        TiffDecoderOptionsParser.VerifyLayout(tags);
        TiffDecoderOptionsParser.VerifySampleSize(tags);
        TiffFrameMetadata tiffFrameMetaData = imageFrameMetaData.GetTiffMetadata();
        TiffFrameMetadata.Parse(tiffFrameMetaData, tags);

        this.VerifyAndParse(tags, tiffFrameMetaData);
        this.CmykTransform = this.CreateCmykTransform(tags);

        int width = GetImageWidth(tags);
        int height = GetImageHeight(tags);
        int rowsPerStrip = GetRowsPerStrip(tags, height);

        var stripOffsetsArray = (Array)tags.GetValueInternal(ExifTag.StripOffsets).GetValue();
        var stripByteCountsArray = (Array)tags.GetValueInternal(ExifTag.StripByteCounts).GetValue();
        if (stripByteCountsArray.Length < stripOffsetsArray.Length)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF image has fewer StripByteCounts than StripOffsets.");
        }

        using IMemoryOwner<ulong> stripOffsetsMemory = this.ConvertNumbers(stripOffsetsArray, out Memory<ulong> stripOffsets);
        using IMemoryOwner<ulong> stripByteCountsMemory = this.ConvertNumbers(stripByteCountsArray, out Memory<ulong> stripByteCounts);

        if (this.CompressionType == TiffDecoderCompressionType.Jpeg
            && TiffDecoderOptionsParser.IsLost(tags, ExifTag.JPEGTables)
            && !JpegTiffCompression.HasTables(this.inputStream, stripOffsets.Span[0]))
        {
            TiffDecoderOptionsParser.VerifyReadable(tags, ExifTag.JPEGTables);
        }

        // The JPEG decoder converts the YCbCr samples of a DCT strip to RGB when there are no JPEGTables, but not those of a
        // lossless strip.
        if (this.CompressionType == TiffDecoderCompressionType.Jpeg
            && this.ColorType == TiffColorType.YCbCr
            && this.JpegTables is null
            && !JpegTiffCompression.IsLosslessStrip(this.Configuration, this.inputStream, stripOffsets.Span[0]))
        {
            this.ColorType = TiffColorType.Rgb;
        }

        if (this.ColorType is TiffColorType.YCbCr or TiffColorType.YCbCrPlanar)
        {
            TiffDecoderOptionsParser.VerifyYCbCrConversion(tags);
        }

        // Set the dimensions first, so that a failure to allocate the frame reports its real size.
        this.Dimensions = new Size(width, height);
        this.pixelMemoryBudget.Add<TPixel>(width, height);
        var frame = new ImageFrame<TPixel>(this.Configuration, width, height, imageFrameMetaData);

        try
        {
            // JPEG data has its own subsampling.
            if (this.ColorType is TiffColorType.YCbCr or TiffColorType.YCbCrPlanar
                && this.YcbcrSubSampling is null
                && this.CompressionType != TiffDecoderCompressionType.Jpeg)
            {
                bool isSubsampled = !this.IsStoredWithoutSubsampling(width, height, rowsPerStrip, stripOffsets.Span, stripByteCounts.Span);

                // The size of the strips can stand for an entry that cannot be read, but not if they are smaller than a block.
                if (isSubsampled || Math.Min(width, rowsPerStrip) < DefaultYcbcrSubsampling)
                {
                    TiffDecoderOptionsParser.VerifyReadable(tags, ExifTag.YCbCrSubsampling);
                }

                if (isSubsampled)
                {
                    this.YcbcrSubSampling = new[] { DefaultYcbcrSubsampling, DefaultYcbcrSubsampling };
                }
            }

            if (this.PlanarConfiguration == TiffPlanarConfiguration.Planar)
            {
                this.DecodeStripsPlanar(
                    frame,
                    rowsPerStrip,
                    stripOffsets,
                    stripByteCounts,
                    cancellationToken);
            }
            else
            {
                this.DecodeStripsChunky(
                    frame,
                    rowsPerStrip,
                    stripOffsets,
                    stripByteCounts,
                    cancellationToken);
            }
        }
        catch
        {
            frame.Dispose();
            throw;
        }

        if (this.CmykTransform is not null)
        {
            // The pixels now hold the target's colors, so the embedded profile no longer describes
            // them. The frame keeps the target instead, and the post-decode conversion finds nothing to do.
            tiffFrameMetaData.EmbeddedIccProfile = new IccProfile(tags.GetValue(ExifTag.IccProfile).Value);
            tags.RemoveValue(ExifTag.IccProfile);
            imageFrameMetaData.IccProfile = this.cmykTarget.CreateCopy();
        }

        return frame;
    }

    /// <summary>
    /// Builds the transform for CMYK samples from the frame's embedded profile, when the options ask
    /// for a conversion and the profile is a CMYK profile the engine can use.
    /// </summary>
    /// <param name="tags">The IFD tags.</param>
    /// <returns>The transform, or <see langword="null"/> to keep the CMYK-to-RGB formula.</returns>
    private IccColorTransform CreateCmykTransform(ExifProfile tags)
    {
        if (!DecoderColorProfileConversion.IsRequested(this.colorProfileOptions)
            || this.ColorType is not (TiffColorType.Cmyk8888 or TiffColorType.Cmyk16161616 or TiffColorType.Cmyk8888Planar or TiffColorType.Cmyk16161616Planar))
        {
            return null;
        }

        byte[] profileBytes = tags.GetValue(ExifTag.IccProfile)?.Value;
        if (profileBytes is null)
        {
            return null;
        }

        // Frames usually repeat the same profile, so they share its transform.
        this.cmykTarget ??= DecoderColorProfileConversion.GetTarget(this.colorProfileOptions);
        var source = new IccProfile(profileBytes);
        source.TakeUnsharedLength(ref this.remainingCmykProfileBytes);
        return this.CmykTransforms.GetOrCreate(
            source,
            profile => DecoderColorProfileConversion.TryCreateCmykTransform(this.colorProfileOptions, profile, out IccColorTransform transform, this.cmykTarget) ? transform : null);
    }

    private IMemoryOwner<ulong> ConvertNumbers(Array array, out Memory<ulong> converted)
    {
        if (array is Number[] numbers)
        {
            IMemoryOwner<ulong> memory = this.memoryAllocator.Allocate<ulong>(numbers.Length);
            converted = memory.Memory;
            Span<ulong> span = converted.Span;
            for (int i = 0; i < numbers.Length; i++)
            {
                span[i] = (uint)numbers[i];
            }

            return memory;
        }

        DebugGuard.IsTrue(array is ulong[], $"Expected {nameof(UInt64)} array.");
        converted = (ulong[])array;
        return null;
    }

    /// <summary>
    /// Calculates the size (in bytes) of one row of strip data using the determined color format.
    /// </summary>
    /// <param name="width">The width of the image.</param>
    /// <param name="plane">The index of the plane for planar image configuration (or -1 for chunky).</param>
    /// <returns>The size (in bytes) of one row.</returns>
    private long CalculateBytesPerRow(int width, int plane = -1)
    {
        DebugGuard.MustBeLessThanOrEqualTo(plane, 3, nameof(plane));

        int bitsPerPixel = 0;

        if (this.PlanarConfiguration == TiffPlanarConfiguration.Chunky)
        {
            DebugGuard.IsTrue(plane == -1, "Expected Chunky planar.");
            bitsPerPixel = this.BitsPerPixel;
        }
        else
        {
            switch (plane)
            {
                case 0:
                    bitsPerPixel = this.BitsPerSample.Channel0;
                    break;
                case 1:
                    bitsPerPixel = this.BitsPerSample.Channel1;
                    break;
                case 2:
                    bitsPerPixel = this.BitsPerSample.Channel2;
                    break;
                case 3:
                    bitsPerPixel = this.BitsPerSample.Channel3;
                    break;
                default:
                    TiffThrowHelper.ThrowNotSupported("More then 4 color channels are not supported");
                    break;
            }
        }

        return (((long)width * bitsPerPixel) + 7) / 8;
    }

    /// <summary>
    /// Calculates how many rows of a strip are decoded at a time. Uncompressed strips are read in bands of rows,
    /// so a large strip does not need one large buffer. Other strips are decoded whole.
    /// </summary>
    /// <param name="width">The width of the image.</param>
    /// <param name="rowsPerStrip">The number of rows per strip.</param>
    /// <param name="bytesPerRow">The size (in bytes) of one row in the largest strip buffer.</param>
    /// <returns>The number of rows decoded at a time.</returns>
    private int CalculateRowsPerBand(int width, int rowsPerStrip, long bytesPerRow)
    {
        int bufferLimit = this.memoryAllocator.SingleBufferAllocationLimitBytes;
        int rowsPerBand = rowsPerStrip;
        if (this.CanReadStripsInBands())
        {
            long bandBytes = Math.Min(MaxUncompressedBandBytes, bufferLimit);
            rowsPerBand = (int)Math.Clamp(bandBytes / Math.Max(bytesPerRow, 1), 1, rowsPerStrip);
        }

        long bufferBytes = bytesPerRow * rowsPerBand;
        if (bufferBytes > bufferLimit)
        {
            TiffThrowHelper.ThrowInvalidImageContentException($"Cannot decode TIFF strip data of {width}x{rowsPerBand} pixels. It needs a buffer of {bufferBytes} bytes, which exceeds the limit of {bufferLimit} bytes.");
        }

        return rowsPerBand;
    }

    /// <summary>
    /// Gets the size (in bytes) of the buffer for a band of rows of a strip, or of one plane of it. Subsampled YCbCr
    /// data covers whole subsampling blocks, and planar chroma is expanded in place to them, so a width or a number
    /// of rows that is not a multiple of the block size needs more bytes than the rows hold.
    /// </summary>
    /// <param name="bytesPerRow">The size (in bytes) of one row.</param>
    /// <param name="width">The width of the image.</param>
    /// <param name="rows">The number of rows in the band.</param>
    /// <returns>The size (in bytes) of the buffer.</returns>
    private int GetStripBufferBytes(long bytesPerRow, int width, int rows)
    {
        long bytes = bytesPerRow * rows;
        ushort[] subsampling = this.YcbcrSubSampling;
        if (this.ColorType is TiffColorType.YCbCr or TiffColorType.YCbCrPlanar && subsampling is not null)
        {
            int horizontal = subsampling[0];
            int vertical = subsampling[1];
            long blocks = (long)Numerics.DivideCeil((uint)width, (uint)horizontal) * Numerics.DivideCeil((uint)rows, (uint)vertical);
            int blockBytes = this.ColorType == TiffColorType.YCbCr ? (horizontal * vertical) + 2 : horizontal * vertical;
            bytes = Math.Max(bytes, blocks * blockBytes);
        }

        return (int)bytes;
    }

    /// <summary>
    /// Gets a value indicating whether YCbCr data without a YCbCrSubsampling entry is not subsampled. That breaks TIFF 6.0,
    /// but some files are so. The size of the strips, or of those of the Cb plane, shows it. Damage makes strips smaller, so
    /// one strip that holds a sample for each pixel is enough.
    /// </summary>
    private bool IsStoredWithoutSubsampling(int width, int height, int rowsPerStrip, ReadOnlySpan<ulong> stripOffsets, ReadOnlySpan<ulong> stripByteCounts)
    {
        // TIFF 6.0 does not allow subsampled data in strips that do not hold a whole block.
        if (width < DefaultYcbcrSubsampling || rowsPerStrip < DefaultYcbcrSubsampling)
        {
            return true;
        }

        int firstStrip = this.ColorType == TiffColorType.YCbCrPlanar ? stripOffsets.Length / this.BitsPerSample.Channels : 0;
        ulong fileLength = (ulong)this.inputStream.Length;
        int cutStrip = -1;
        int measured = 0;
        int top = 0;
        for (int i = firstStrip; i < stripOffsets.Length && top < height && measured < MaxMeasuredStrips; i++)
        {
            int rows = Math.Min(rowsPerStrip, height - top);
            top += rows;
            if (stripByteCounts[i] == 0)
            {
                continue;
            }

            if (stripByteCounts[i] > fileLength || stripOffsets[i] > fileLength - stripByteCounts[i])
            {
                cutStrip = cutStrip < 0 ? i : cutStrip;
                continue;
            }

            // The last strip can have fewer rows than the others, but the data of all of them. Use it only if it must do.
            if (rows < rowsPerStrip && (measured > 0 || rows < DefaultYcbcrSubsampling))
            {
                break;
            }

            if (this.HoldsASampleForEachPixel(width, rows, stripOffsets[i], stripByteCounts[i], isCut: false))
            {
                return true;
            }

            measured++;
        }

        if (measured > 0 || cutStrip < 0)
        {
            return measured == 0;
        }

        int cutRows = (int)Math.Min(rowsPerStrip, height - ((long)(cutStrip - firstStrip) * rowsPerStrip));
        return cutRows < DefaultYcbcrSubsampling || this.HoldsASampleForEachPixel(width, cutRows, stripOffsets[cutStrip], stripByteCounts[cutStrip], isCut: true);
    }

    /// <summary>
    /// Gets a value indicating whether the size of a strip of YCbCr data, or of a strip of the Cb plane, is the one of data
    /// that is not subsampled. The strip does not count towards the <see cref="StripReadLimit"/>, because it is decoded again
    /// for its pixels and counts then.
    /// </summary>
    private bool HoldsASampleForEachPixel(int width, int rows, ulong stripOffset, ulong stripByteCount, bool isCut)
    {
        bool planar = this.ColorType == TiffColorType.YCbCrPlanar;
        long bytesPerRow = this.CalculateBytesPerRow(width, planar ? 1 : -1);
        long fullBytes = bytesPerRow * rows;
        long blocks = (long)Numerics.DivideCeil((uint)width, DefaultYcbcrSubsampling) * Numerics.DivideCeil((uint)rows, DefaultYcbcrSubsampling);
        long subsampledBytes = planar ? blocks : blocks * ((DefaultYcbcrSubsampling * DefaultYcbcrSubsampling) + 2);
        if (this.CompressionType is not (TiffDecoderCompressionType.PackBits or TiffDecoderCompressionType.Lzw or TiffDecoderCompressionType.Deflate))
        {
            return IsNearestToFull((long)Math.Min(stripByteCount, long.MaxValue));
        }

        this.CalculateRowsPerBand(width, rows, bytesPerRow);
        using IMemoryOwner<byte> buffer = this.memoryAllocator.Allocate<byte>((int)fullBytes);
        using TiffBaseDecompressor decompressor = TiffDecompressorsFactory.Create(
            this.Configuration,
            this.CompressionType,
            this.memoryAllocator,
            this.PhotometricInterpretation,
            width,
            this.BitsPerPixel,
            this.ColorType,
            TiffPredictor.None,
            this.FaxCompressionOptions,
            this.JpegTables,
            this.BitsPerSample.Channels,
            this.BitsPerSample.Channel0,
            this.YcbcrSubSampling,
            this.FillOrder,
            this.byteOrder);

        Span<byte> data = buffer.GetSpan();
        decompressor.Decompress(this.GetStripStream(), stripOffset, stripByteCount, rows, data);
        if (!isCut)
        {
            return IsNearestToFull(decompressor.DecompressedByteCount);
        }

        // An error in a strip that is cut by the end of the file is ignored. The decompressor then reports too few bytes, but
        // the ones that it wrote are in the buffer, and the others are 0.
        Span<byte> rest = data.Slice((int)subsampledBytes);
        return decompressor.DecompressedByteCount > subsampledBytes || rest[0] != 0 || !rest.Slice(1).SequenceEqual(rest.Slice(0, rest.Length - 1));

        // A strip can be a little short, or have bytes after its rows.
        bool IsNearestToFull(long bytes) => Math.Abs(bytes - fullBytes) <= Math.Abs(bytes - subsampledBytes);
    }

    /// <summary>
    /// Gets a value indicating whether the data is subsampled YCbCr, which is stored in blocks of several rows.
    /// </summary>
    private bool IsSubsampled()
        => this.ColorType is TiffColorType.YCbCr or TiffColorType.YCbCrPlanar && this.YcbcrSubSampling is not null;

    /// <summary>
    /// Gets the number of rows that are stored together.
    /// </summary>
    private int GetRowsPerBlock() => this.IsSubsampled() ? this.YcbcrSubSampling[1] : 1;

    /// <summary>
    /// Gets the size (in bytes) of <see cref="GetRowsPerBlock"/> rows of a strip, or of one plane of it.
    /// </summary>
    /// <param name="bytesPerRow">The size (in bytes) of one row that is not subsampled.</param>
    /// <param name="width">The width of the image.</param>
    /// <param name="plane">The index of the plane for planar image configuration (or -1 for chunky).</param>
    /// <returns>The size (in bytes).</returns>
    private int GetBytesPerBlock(long bytesPerRow, int width, int plane = -1)
    {
        if (!this.IsSubsampled())
        {
            return (int)bytesPerRow;
        }

        int samplesPerBlock = this.YcbcrSubSampling[0] * this.YcbcrSubSampling[1];
        int bytes = plane switch
        {
            -1 => samplesPerBlock + 2,
            0 => samplesPerBlock,
            _ => 1,
        };

        return (int)Numerics.DivideCeil((uint)width, this.YcbcrSubSampling[0]) * bytes;
    }

    /// <summary>
    /// Gets a value indicating whether a strip can be read a band of rows at a time.
    /// This needs uncompressed data where every row has the same size, so YCbCr data is read whole.
    /// </summary>
    private bool CanReadStripsInBands()
        => this.CompressionType == TiffDecoderCompressionType.None
        && this.PhotometricInterpretation != TiffPhotometricInterpretation.YCbCr;

    /// <summary>
    /// Gets the stream to read the strips from. It undoes FillOrder 2, except for the CCITT decompressors, which do that
    /// themselves, and for JPEG data, whose bits other readers do not reverse either.
    /// </summary>
    private BufferedReadStream GetStripStream()
    {
        if (this.FillOrder != TiffFillOrder.LeastSignificantBitFirst
            || this.CompressionType is not (TiffDecoderCompressionType.None or TiffDecoderCompressionType.PackBits or TiffDecoderCompressionType.Lzw or TiffDecoderCompressionType.Deflate))
        {
            return this.inputStream;
        }

        if (this.bitReversedStream is null)
        {
            // BufferedReadStream cannot start at a position above int.MaxValue.
            this.inputStream.Position = 0;
            this.bitReversedStream = new BufferedReadStream(this.Configuration, new BitReversedStream(this.inputStream));
        }

        return this.bitReversedStream;
    }

    /// <summary>
    /// Decompresses a band of rows of a strip into the buffer.
    /// </summary>
    /// <param name="decompressor">The decompressor.</param>
    /// <param name="stripOffset">The byte offset of the strip.</param>
    /// <param name="stripByteCount">The size of the strip (in bytes).</param>
    /// <param name="bandTop">The first row of the band, relative to the top of the strip.</param>
    /// <param name="bandHeight">The number of rows in the band.</param>
    /// <param name="bytesPerRow">The size (in bytes) of one row.</param>
    /// <param name="buffer">The output buffer for uncompressed data.</param>
    private void DecompressBand(TiffBaseDecompressor decompressor, ulong stripOffset, ulong stripByteCount, int bandTop, int bandHeight, long bytesPerRow, Span<byte> buffer)
    {
        if (this.CanReadStripsInBands())
        {
            ulong skippedBytes = (ulong)(bandTop * bytesPerRow);
            ulong bandBytes = (ulong)(bandHeight * bytesPerRow);
            ulong streamLength = (ulong)this.inputStream.Length;

            // Measure the data left in the file from the strip offset before adding the band position,
            // so a malformed offset near the end of the 64-bit range cannot wrap around to the file start.
            ulong availableBytes = stripOffset < streamLength ? streamLength - stripOffset : 0;
            stripByteCount = stripByteCount > skippedBytes ? Math.Min(stripByteCount - skippedBytes, bandBytes) : 0;
            stripByteCount = availableBytes > skippedBytes ? Math.Min(stripByteCount, availableBytes - skippedBytes) : 0;
            stripOffset += skippedBytes;

            // Do not decode stale rows of the previous band when the strip, or the file, holds no data for this one.
            if (stripByteCount == 0)
            {
                buffer.Slice(0, (int)bandBytes).Clear();
                return;
            }
        }

        // The last strip can have fewer rows than the buffer, and a byte count larger than its data. In these codecs, nothing
        // in the data marks its end, so the decompressor would look for the other rows in the bytes after it. LZW has an end
        // marker, but earlier versions of the encoder could write it with the wrong width (#620). Subsampled rows share data.
        if (this.CompressionType is TiffDecoderCompressionType.PackBits or TiffDecoderCompressionType.HuffmanRle or TiffDecoderCompressionType.T4 or TiffDecoderCompressionType.Lzw
            && this.PhotometricInterpretation != TiffPhotometricInterpretation.YCbCr)
        {
            buffer = buffer.Slice(0, (int)(bandHeight * bytesPerRow));
        }

        decompressor.MeasureExactly = this.stripReadLimit.CountsMoreThanTheFile;
        decompressor.Decompress(this.GetStripStream(), stripOffset, stripByteCount, bandHeight, buffer);
        this.stripReadLimit.Add(decompressor.ExcessByteCount);
    }

    /// <summary>
    /// Decodes the image data for planar encoded pixel data.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="frame">The image frame to decode data into.</param>
    /// <param name="rowsPerStrip">The number of rows per strip of data.</param>
    /// <param name="stripOffsetsMemory">An array of byte offsets to each strip in the image.</param>
    /// <param name="stripByteCountsMemory">An array of the size of each strip (in bytes).</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    private void DecodeStripsPlanar<TPixel>(ImageFrame<TPixel> frame, int rowsPerStrip, ReadOnlyMemory<ulong> stripOffsetsMemory, ReadOnlyMemory<ulong> stripByteCountsMemory, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        ReadOnlySpan<ulong> stripOffsets = stripOffsetsMemory.Span;
        ReadOnlySpan<ulong> stripByteCounts = stripByteCountsMemory.Span;
        int stripsPerPixel = this.BitsPerSample.Channels;
        int stripsPerPlane = stripOffsets.Length / stripsPerPixel;
        if (stripsPerPlane == 0)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The planar TIFF image has fewer StripOffsets than planes.");
        }

        int bitsPerPixel = this.BitsPerPixel;

        Buffer2D<TPixel> pixels = frame.PixelBuffer;

        var stripBuffers = new IMemoryOwner<byte>[stripsPerPixel];
        Span<long> bytesPerRow = stackalloc long[stripsPerPixel];
        long maxBytesPerRow = 0;
        long totalBytesPerRow = 0;
        for (int planeIndex = 0; planeIndex < stripsPerPixel; planeIndex++)
        {
            bytesPerRow[planeIndex] = this.CalculateBytesPerRow(frame.Width, planeIndex);
            maxBytesPerRow = Math.Max(maxBytesPerRow, bytesPerRow[planeIndex]);
            totalBytesPerRow += bytesPerRow[planeIndex];
        }

        int rowsPerBand = this.CalculateRowsPerBand(frame.Width, rowsPerStrip, maxBytesPerRow);

        try
        {
            for (int planeIndex = 0; planeIndex < stripBuffers.Length; planeIndex++)
            {
                stripBuffers[planeIndex] = this.memoryAllocator.Allocate<byte>(this.GetStripBufferBytes(bytesPerRow[planeIndex], frame.Width, rowsPerBand), AllocationOptions.Clean);
            }

            using TiffBaseDecompressor decompressor = TiffDecompressorsFactory.Create(
                this.Configuration,
                this.CompressionType,
                this.memoryAllocator,
                this.HasPhotometricInterpretation ? this.PhotometricInterpretation : null,
                frame.Width,
                bitsPerPixel,
                this.ColorType,
                this.Predictor,
                this.FaxCompressionOptions,
                this.JpegTables,
                1,
                this.BitsPerSample.Channel0,
                this.YcbcrSubSampling,
                this.FillOrder,
                this.byteOrder);

            TiffBasePlanarColorDecoder<TPixel> colorDecoder = TiffColorDecoderFactory<TPixel>.CreatePlanar(
                this.Configuration,
                this.memoryAllocator,
                this.ColorType,
                this.BitsPerSample,
                this.ExtraSamplesType,
                this.ColorMap,
                this.ReferenceBlackAndWhite,
                this.YcbcrCoefficients,
                this.YcbcrSubSampling,
                this.byteOrder,
                this.CmykTransform);

            BlankRows<TPixel> blankRows = new(pixels, this.GetRowsPerBlock());
            Span<int> bytesPerBlock = stackalloc int[stripsPerPixel];
            for (int planeIndex = 0; planeIndex < stripsPerPixel; planeIndex++)
            {
                bytesPerBlock[planeIndex] = this.GetBytesPerBlock(bytesPerRow[planeIndex], frame.Width, planeIndex);
            }

            DecodedStrips decodedStrips = new(stripOffsetsMemory, stripByteCountsMemory, stripsPerPlane, stripsPerPixel, totalBytesPerRow * rowsPerStrip);
            for (int i = 0; i < stripsPerPlane; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Make sure we ignore any strips that are not needed for the image (if too many are present).
                long top = (long)rowsPerStrip * i;
                if (top >= frame.Height)
                {
                    break;
                }

                int stripTop = (int)top;
                int stripHeight = Math.Min(rowsPerStrip, frame.Height - stripTop);
                if (decodedStrips.TryFindOrAdd(i, out int decoded))
                {
                    CopyRows(pixels, decoded * rowsPerStrip, stripTop, stripHeight);
                    continue;
                }

                for (int bandTop = 0; bandTop < stripHeight; bandTop += rowsPerBand)
                {
                    int bandHeight = Math.Min(rowsPerBand, stripHeight - bandTop);
                    int stripIndex = i;
                    for (int planeIndex = 0; planeIndex < stripsPerPixel; planeIndex++)
                    {
                        this.DecompressBand(
                            decompressor,
                            stripOffsets[stripIndex],
                            stripByteCounts[stripIndex],
                            bandTop,
                            bandHeight,
                            bytesPerRow[planeIndex],
                            stripBuffers[planeIndex].GetSpan());

                        stripIndex += stripsPerPlane;
                    }

                    int rowsWithData = 0;
                    for (int planeIndex = 0; planeIndex < stripsPerPixel; planeIndex++)
                    {
                        rowsWithData = Math.Max(rowsWithData, blankRows.CountRowsWithData(stripBuffers[planeIndex].GetSpan(), bytesPerBlock[planeIndex], bandHeight));
                    }

                    int rowsToConvert = blankRows.GetRowsToConvert(rowsWithData, bandHeight);
                    if (rowsToConvert > 0)
                    {
                        colorDecoder.Decode(stripBuffers, pixels, 0, stripTop + bandTop, frame.Width, rowsToConvert);
                    }

                    blankRows.Fill(stripTop + bandTop, rowsWithData, bandHeight);
                }
            }
        }
        finally
        {
            foreach (IMemoryOwner<byte> buf in stripBuffers)
            {
                buf?.Dispose();
            }
        }
    }

    /// <summary>
    /// Decodes the image data for chunky encoded pixel data.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="frame">The image frame to decode data into.</param>
    /// <param name="rowsPerStrip">The rows per strip.</param>
    /// <param name="stripOffsetsMemory">The strip offsets.</param>
    /// <param name="stripByteCountsMemory">The strip byte counts.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    private void DecodeStripsChunky<TPixel>(ImageFrame<TPixel> frame, int rowsPerStrip, ReadOnlyMemory<ulong> stripOffsetsMemory, ReadOnlyMemory<ulong> stripByteCountsMemory, CancellationToken cancellationToken)
       where TPixel : unmanaged, IPixel<TPixel>
    {
        ReadOnlySpan<ulong> stripOffsets = stripOffsetsMemory.Span;
        ReadOnlySpan<ulong> stripByteCounts = stripByteCountsMemory.Span;
        long bytesPerRow = this.CalculateBytesPerRow(frame.Width);
        int rowsPerBand = this.CalculateRowsPerBand(frame.Width, rowsPerStrip, bytesPerRow);
        int bitsPerPixel = this.BitsPerPixel;

        using IMemoryOwner<byte> stripBuffer = this.memoryAllocator.Allocate<byte>(this.GetStripBufferBytes(bytesPerRow, frame.Width, rowsPerBand), AllocationOptions.Clean);
        Span<byte> stripBufferSpan = stripBuffer.GetSpan();
        Buffer2D<TPixel> pixels = frame.PixelBuffer;

        using TiffBaseDecompressor decompressor = TiffDecompressorsFactory.Create(
            this.Configuration,
            this.CompressionType,
            this.memoryAllocator,
            this.HasPhotometricInterpretation ? this.PhotometricInterpretation : null,
            frame.Width,
            bitsPerPixel,
            this.ColorType,
            this.Predictor,
            this.FaxCompressionOptions,
            this.JpegTables,
            this.BitsPerSample.Channels,
            this.BitsPerSample.Channel0,
            this.YcbcrSubSampling,
            this.FillOrder,
            this.byteOrder);

        TiffBaseColorDecoder<TPixel> colorDecoder = TiffColorDecoderFactory<TPixel>.Create(
            this.Configuration,
            this.memoryAllocator,
            this.ColorType,
            this.BitsPerSample,
            this.ExtraSamplesType,
            this.ColorMap,
            this.ReferenceBlackAndWhite,
            this.YcbcrCoefficients,
            this.YcbcrSubSampling,
            this.byteOrder,
            this.CmykTransform);

        BlankRows<TPixel> blankRows = new(pixels, this.GetRowsPerBlock());
        int bytesPerBlock = this.GetBytesPerBlock(bytesPerRow, frame.Width);
        DecodedStrips decodedStrips = new(stripOffsetsMemory, stripByteCountsMemory, stripOffsets.Length, 1, bytesPerRow * rowsPerStrip);
        for (int stripIndex = 0; stripIndex < stripOffsets.Length; stripIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Make sure we ignore any strips that are not needed for the image (if too many are present).
            long top = (long)rowsPerStrip * stripIndex;
            if (top >= frame.Height)
            {
                break;
            }

            int stripTop = (int)top;
            int stripHeight = Math.Min(rowsPerStrip, frame.Height - stripTop);
            if (decodedStrips.TryFindOrAdd(stripIndex, out int decoded))
            {
                CopyRows(pixels, decoded * rowsPerStrip, stripTop, stripHeight);
                continue;
            }

            for (int bandTop = 0; bandTop < stripHeight; bandTop += rowsPerBand)
            {
                int bandHeight = Math.Min(rowsPerBand, stripHeight - bandTop);
                this.DecompressBand(
                    decompressor,
                    stripOffsets[stripIndex],
                    stripByteCounts[stripIndex],
                    bandTop,
                    bandHeight,
                    bytesPerRow,
                    stripBufferSpan);

                int rowsWithData = blankRows.CountRowsWithData(stripBufferSpan, bytesPerBlock, bandHeight);
                int rowsToConvert = blankRows.GetRowsToConvert(rowsWithData, bandHeight);
                if (rowsToConvert > 0)
                {
                    colorDecoder.Decode(stripBufferSpan, pixels, 0, stripTop + bandTop, frame.Width, rowsToConvert);
                }

                blankRows.Fill(stripTop + bandTop, rowsWithData, bandHeight);
            }
        }
    }

    /// <summary>
    /// Copies decoded rows down the image.
    /// </summary>
    private static void CopyRows<TPixel>(Buffer2D<TPixel> pixels, int sourceTop, int top, int height)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        for (int y = 0; y < height; y++)
        {
            pixels.DangerousGetRowSpan(sourceTop + y).CopyTo(pixels.DangerousGetRowSpan(top + y));
        }
    }

    /// <summary>
    /// Gets the number of rows per strip, limited to the image height.
    /// </summary>
    /// <param name="exifProfile">The image frame exif profile.</param>
    /// <param name="height">The image height.</param>
    /// <returns>The number of rows per strip.</returns>
    private static int GetRowsPerStrip(ExifProfile exifProfile, int height)
    {
        // A missing RowsPerStrip, or one larger than the height, means that the entire image is one strip.
        IExifValue<Number> rowsPerStrip = exifProfile.GetValue(ExifTag.RowsPerStrip);
        if (rowsPerStrip == null)
        {
            return height;
        }

        int rows = (int)rowsPerStrip.Value;
        if (rows <= 0)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF RowsPerStrip value must be greater than zero.");
        }

        return Math.Min(rows, height);
    }

    /// <summary>
    /// Gets the width of the image frame.
    /// </summary>
    /// <param name="exifProfile">The image frame exif profile.</param>
    /// <returns>The image width.</returns>
    private static int GetImageWidth(ExifProfile exifProfile)
    {
        IExifValue<Number> width = exifProfile.GetValue(ExifTag.ImageWidth);
        if (width == null)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF image frame is missing the ImageWidth");
        }

        DebugGuard.MustBeLessThanOrEqualTo((ulong)width.Value, (ulong)int.MaxValue, nameof(ExifTag.ImageWidth));

        if ((int)width.Value <= 0)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF ImageWidth must be greater than zero.");
        }

        return (int)width.Value;
    }

    /// <summary>
    /// Gets the height of the image frame.
    /// </summary>
    /// <param name="exifProfile">The image frame exif profile.</param>
    /// <returns>The image height.</returns>
    private static int GetImageHeight(ExifProfile exifProfile)
    {
        IExifValue<Number> height = exifProfile.GetValue(ExifTag.ImageLength);
        if (height == null)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF image frame is missing the ImageLength");
        }

        if ((int)height.Value <= 0)
        {
            TiffThrowHelper.ThrowInvalidImageContentException("The TIFF ImageLength must be greater than zero.");
        }

        return (int)height.Value;
    }
}
