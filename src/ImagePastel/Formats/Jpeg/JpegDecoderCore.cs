// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Common.Helpers;
using PinataLabs.ImagePastel.Formats.Jpeg.Components;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Metadata;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;
using PinataLabs.ImagePastel.Metadata.Profiles.Iptc;
using PinataLabs.ImagePastel.Metadata.Profiles.Xmp;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Jpeg;

/// <summary>
/// Performs the jpeg decoding operation.
/// Originally ported from <see href="https://github.com/mozilla/pdf.js/blob/master/src/core/jpg.js"/>
/// with additional fixes for both performance and common encoding errors.
/// </summary>
internal sealed class JpegDecoderCore : IRawJpegData, IImageDecoderInternals
{
    /// <summary>
    /// A code has up to 16 bits, and up to 16 bits follow it.
    /// </summary>
    private const long MaxBytesPerSample = 4;

    /// <summary>
    /// The only supported precision
    /// </summary>
    private readonly byte[] supportedPrecisions = { 8, 12 };

    /// <summary>
    /// The buffer used to temporarily store bytes read from the stream.
    /// </summary>
    private readonly byte[] temp = new byte[2 * 16 * 4];

    /// <summary>
    /// The buffer used to read markers from the stream.
    /// </summary>
    private readonly byte[] markerBuffer = new byte[2];

    /// <summary>
    /// The options for converting from the embedded color profile.
    /// </summary>
    private readonly IColorProfileDecoderOptions colorProfileOptions;

    /// <summary>
    /// Whether a component stored at half resolution is interpolated, not repeated.
    /// </summary>
    private readonly bool smoothUpsampling;

    /// <summary>
    /// Whether the image has an EXIF marker.
    /// </summary>
    private bool hasExif;

    /// <summary>
    /// Contains exif data.
    /// </summary>
    private readonly JpegProfileSegments exifData = new();

    /// <summary>
    /// Whether the image has an ICC marker.
    /// </summary>
    private bool hasIcc;

    /// <summary>
    /// Contains ICC data.
    /// </summary>
    private readonly JpegProfileSegments iccData = new();

    /// <summary>
    /// The profile parsed from <see cref="iccData"/>, and the array it was parsed from (a later APP2
    /// segment replaces the array), so the frame header and the metadata share one parse.
    /// </summary>
    private (byte[] Data, IccProfile Profile) parsedIcc;

    /// <summary>
    /// The Photoshop image resource blocks of the last APP13 segment that starts with one, and of the segments
    /// that continue it.
    /// </summary>
    private JpegProfileSegments photoshopData;

    /// <summary>
    /// Whether the image has a IPTC data.
    /// </summary>
    private bool hasIptc;

    /// <summary>
    /// Contains IPTC data.
    /// </summary>
    private byte[] iptcData;

    /// <summary>
    /// Whether the image has a XMP data.
    /// </summary>
    private bool hasXmp;

    /// <summary>
    /// Contains XMP data.
    /// </summary>
    private readonly JpegProfileSegments xmpData = new();

    /// <summary>
    /// Contains information about the JFIF marker.
    /// </summary>
    private JFifMarker jFif;

    /// <summary>
    /// Whether the image has a JFIF marker. This is needed to determine, if the colorspace is YCbCr.
    /// </summary>
    private bool hasJFif;

    /// <summary>
    /// Contains information about the Adobe marker.
    /// </summary>
    private AdobeMarker adobe;

    /// <summary>
    /// Scan decoder.
    /// </summary>
    private IJpegScanDecoder scanDecoder;

    /// <summary>
    /// Whether a start of scan segment has been decoded.
    /// </summary>
    private bool hasScan;

    /// <summary>
    /// Whether fewer rows are decoded than the frame header claims.
    /// </summary>
    private bool hasFewerRows;

    private long entropyByteCount;

    private long skippedByteCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="JpegDecoderCore" /> class.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="options">The options.</param>
    public JpegDecoderCore(Configuration configuration, IJpegDecoderOptions options)
    {
        this.Configuration = configuration ?? Configuration.Default;
        this.IgnoreMetadata = options.IgnoreMetadata;
        this.colorProfileOptions = options;
        this.smoothUpsampling = options.SmoothUpsampling;
    }

    /// <inheritdoc />
    public Configuration Configuration { get; }

    /// <summary>
    /// Gets the frame
    /// </summary>
    public JpegFrame Frame { get; private set; }

    /// <summary>
    /// Gets or sets a callback for the component count of the first frame header, which runs before the decoder accepts or
    /// refuses the frame. It throws to refuse the frame itself.
    /// </summary>
    internal Action<int> ComponentCountRead { get; set; }

    /// <inheritdoc/>
    Size IImageDecoderInternals.Dimensions => this.Frame.PixelSize;

    /// <summary>
    /// Gets a value indicating whether the metadata should be ignored when the image is being decoded.
    /// </summary>
    public bool IgnoreMetadata { get; }

    /// <summary>
    /// Gets the <see cref="ImageMetadata"/> decoded by this decoder instance.
    /// </summary>
    public ImageMetadata Metadata { get; private set; }

    /// <inheritdoc/>
    public JpegColorSpace ColorSpace { get; private set; }

    /// <summary>
    /// Gets a value indicating whether an Adobe APP14 segment is in effect. An all-zero one counts as absent.
    /// </summary>
    private bool HasAdobe => !this.adobe.Equals(default);

    /// <summary>
    /// Gets the components.
    /// </summary>
    public JpegComponent[] Components => this.Frame.Components;

    /// <inheritdoc/>
    IJpegComponent[] IRawJpegData.Components => this.Components;

    /// <inheritdoc/>
    public Block8x8F[] QuantizationTables { get; private set; }

    /// <inheritdoc/>
    public IccColorTransform CmykTransform { get; private set; }

    /// <summary>
    /// Gets or sets a function that a container format uses to limit the frame it holds. It receives a frame of a kind that
    /// the decoder accepts, with the values of its header, before anything is allocated for it, and returns the most rows to
    /// decode. It throws for a frame that the container cannot hold.
    /// </summary>
    internal Func<JpegFrame, int> SelectRows { get; set; }

    /// <summary>
    /// Gets what is read of the stream so far.
    /// </summary>
    internal JpegReadCounts ReadCounts
        => new JpegReadCounts(Math.Min(this.entropyByteCount, MaxBytesPerSample * CountSamples(this.Frame)), this.skippedByteCount);

    /// <summary>
    /// Finds the next file marker within the byte stream, skipping any bytes before it one at a time.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="cancellationToken">The token to monitor cancellation while skipping bytes.</param>
    /// <returns>The <see cref="JpegFileMarker"/></returns>
    public static JpegFileMarker FindNextFileMarker(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int b = stream.ReadByte();
            if (b == -1)
            {
                return new JpegFileMarker(JpegConstants.Markers.EOI, stream.Length - 2);
            }

            if (b != JpegConstants.Markers.XFF)
            {
                continue;
            }

            // According to Section B.1.1.2:
            // "Any marker may optionally be preceded by any number of fill bytes, which are bytes assigned code 0xFF."
            do
            {
                b = stream.ReadByte();
                if (b == -1)
                {
                    return new JpegFileMarker(JpegConstants.Markers.EOI, stream.Length - 2);
                }
            }
            while (b == JpegConstants.Markers.XFF);

            // FF 00 is a stuffed data byte, not a marker.
            if (b != 0)
            {
                return new JpegFileMarker((byte)b, stream.Position - 2);
            }
        }
    }

    /// <inheritdoc/>
    public Image<TPixel> Decode<TPixel>(BufferedReadStream stream, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        long startPosition = stream.Position;
        using var spectralConverter = new SpectralConverter<TPixel>(this.Configuration, this.smoothUpsampling);

        var scanDecoder = new HuffmanScanDecoder(stream, spectralConverter, cancellationToken);

        this.ParseStream(stream, scanDecoder, cancellationToken);
        if (this.Frame is { Lossless: true })
        {
            return this.DecodeLossless<TPixel>(stream, startPosition, cancellationToken);
        }

        this.InitExifProfile();
        this.InitIccProfile();
        this.InitIptcProfile();
        this.InitXmpProfile();
        this.InitDerivedMetadataProperties();

        return new Image<TPixel>(
            this.Configuration,
            spectralConverter.GetPixelBuffer(cancellationToken),
            this.Metadata);
    }

    /// <summary>
    /// Decodes the stream to its interleaved 8-bit component samples, without converting them to pixels.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="maxSamples">The most samples the image may hold.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <returns>The samples and the Adobe marker's content.</returns>
    public JpegRawImage DecodeRaw(BufferedReadStream stream, long maxSamples, CancellationToken cancellationToken)
    {
        using var spectralConverter = new RawSpectralConverter(this.Configuration, maxSamples, this.smoothUpsampling);
        var scanDecoder = new HuffmanScanDecoder(stream, spectralConverter, cancellationToken);

        this.ParseStream(stream, scanDecoder, cancellationToken);
        if (this.Frame is { Lossless: true })
        {
            JpegThrowHelper.ThrowNotSupportedException("JpegRawDecoder does not decode lossless JPEG frames.");
        }

        byte[] samples = spectralConverter.GetSamples(cancellationToken);
        byte colorTransform = this.ColorSpace switch
        {
            JpegColorSpace.YCbCr => JpegConstants.Adobe.ColorTransformYCbCr,
            JpegColorSpace.Ycck => JpegConstants.Adobe.ColorTransformYcck,
            _ => JpegConstants.Adobe.ColorTransformUnknown,
        };
        return new JpegRawImage(
            spectralConverter.Width,
            spectralConverter.Height,
            spectralConverter.ComponentCount,
            samples,
            this.HasAdobe,
            this.adobe.ColorTransform,
            colorTransform);
    }

    /// <inheritdoc/>
    public IImageInfo Identify(BufferedReadStream stream, CancellationToken cancellationToken)
    {
        this.ParseStream(stream, scanDecoder: null, cancellationToken);
        this.InitExifProfile();
        this.InitIccProfile();
        this.InitIptcProfile();
        this.InitXmpProfile();
        this.InitDerivedMetadataProperties();

        if (this.Frame is null)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("No readable SOFn (Start Of Frame) marker found.");
        }

        Size pixelSize = this.Frame.PixelSize;
        return new ImageInfo(new PixelTypeInfo(this.Frame.BitsPerPixel), pixelSize.Width, pixelSize.Height, this.Metadata);
    }

    /// <summary>
    /// Sets the quantization tables that apply until the stream defines others.
    /// </summary>
    /// <param name="tables">The tables. They are copied.</param>
    internal void SetQuantizationTables(Block8x8F[] tables) => this.QuantizationTables = (Block8x8F[])tables.Clone();

    /// <summary>
    /// Load quantization and/or Huffman tables for subsequent use for jpeg's embedded in tiff's,
    /// so those tables do not need to be duplicated with segmented tiff's (tiff's with multiple strips).
    /// </summary>
    /// <param name="tableBytes">The table bytes.</param>
    /// <param name="scanDecoder">The scan decoder.</param>
    public void LoadTables(byte[] tableBytes, IJpegScanDecoder scanDecoder)
    {
        this.Metadata = new ImageMetadata();
        this.QuantizationTables = new Block8x8F[4];
        this.scanDecoder = scanDecoder;

        if (tableBytes.Length < 4)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("Not enough data to read marker");
        }

        using var ms = new MemoryStream(tableBytes);
        using var stream = new BufferedReadStream(this.Configuration, ms);

        // Check for the Start Of Image marker.
        int bytesRead = stream.Read(this.markerBuffer, 0, 2);
        var fileMarker = new JpegFileMarker(this.markerBuffer[1], 0);
        if (fileMarker.Marker != JpegConstants.Markers.SOI)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("Missing SOI marker.");
        }

        // Read next marker.
        bytesRead = stream.Read(this.markerBuffer, 0, 2);
        fileMarker = new JpegFileMarker(this.markerBuffer[1], (int)stream.Position - 2);

        while (fileMarker.Marker != JpegConstants.Markers.EOI)
        {
            if (!IsStandaloneMarker(fileMarker.Marker))
            {
                // Get the marker length.
                int markerContentByteSize = this.ReadUint16(stream) - 2;

                // Check whether stream actually has enought bytes to read
                // markerContentByteSize is always positive so we cast
                // to uint to avoid sign extension
                if (stream.RemainingBytes < (uint)markerContentByteSize)
                {
                    JpegThrowHelper.ThrowNotEnoughBytesForMarker(fileMarker.Marker);
                }

                switch (fileMarker.Marker)
                {
                    case JpegConstants.Markers.SOI:
                        break;
                    case JpegConstants.Markers.DHT:
                        this.ProcessDefineHuffmanTablesMarker(stream, markerContentByteSize);
                        break;
                    case JpegConstants.Markers.DQT:
                        this.ProcessDefineQuantizationTablesMarker(stream, markerContentByteSize);
                        break;
                    case JpegConstants.Markers.DRI:
                        this.ProcessDefineRestartIntervalMarker(stream, markerContentByteSize);
                        break;
                    case JpegConstants.Markers.EOI:
                        return;
                    default:
                        // Segments such as COM and APPn hold no tables.
                        stream.Skip(markerContentByteSize);
                        break;
                }
            }

            // Read next marker.
            bytesRead = stream.Read(this.markerBuffer, 0, 2);
            if (bytesRead != 2)
            {
                JpegThrowHelper.ThrowInvalidImageContentException("Not enough data to read marker");
            }

            fileMarker = new JpegFileMarker(this.markerBuffer[1], 0);
        }
    }

    /// <summary>
    /// Parses the input stream for file markers.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="scanDecoder">Scan decoder used exclusively to decode SOS marker.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    internal void ParseStream(BufferedReadStream stream, IJpegScanDecoder scanDecoder, CancellationToken cancellationToken)
    {
        bool metadataOnly = scanDecoder == null;
        JpegFrameTypes acceptedFrames = scanDecoder?.AcceptedFrameTypes ?? (JpegFrameTypes.Dct | JpegFrameTypes.Lossless);

        this.scanDecoder = scanDecoder;

        this.Metadata = new ImageMetadata();

        // Check for the Start Of Image marker.
        stream.Read(this.markerBuffer, 0, 2);
        var fileMarker = new JpegFileMarker(this.markerBuffer[1], 0);
        if (fileMarker.Marker != JpegConstants.Markers.SOI)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("Missing SOI marker.");
        }

        fileMarker = FindNextFileMarker(stream, cancellationToken);
        this.QuantizationTables ??= new Block8x8F[4];

        while (fileMarker.Marker != JpegConstants.Markers.EOI)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // After a scan, an FF xx pair with a reserved code (ITU T.81 Table B.1) is junk left after the last restart
            // interval and cannot start a segment, so skip it as HuffmanScanDecoder does between restart intervals.
            bool reservedAfterScan = this.hasScan && fileMarker.Marker < JpegConstants.Markers.SOF0;
            if (!IsStandaloneMarker(fileMarker.Marker) && !reservedAfterScan)
            {
                // Get the marker length.
                int markerContentByteSize = this.ReadUint16(stream) - 2;

                // Check whether stream actually has enought bytes to read
                // markerContentByteSize is always positive so we cast
                // to uint to avoid sign extension
                if (stream.RemainingBytes < (uint)markerContentByteSize)
                {
                    JpegThrowHelper.ThrowNotEnoughBytesForMarker(fileMarker.Marker);
                }

                if (this.ComponentCountRead is not null && this.Frame is null)
                {
                    this.ReportComponentCount(stream, fileMarker.Marker, markerContentByteSize);
                }

                switch (fileMarker.Marker)
                {
                    case JpegConstants.Markers.SOF0:
                    case JpegConstants.Markers.SOF1:
                    case JpegConstants.Markers.SOF2:
                        if ((acceptedFrames & JpegFrameTypes.Dct) == 0)
                        {
                            JpegThrowHelper.ThrowInvalidImageContentException("Expected a lossless JPEG frame (SOF3).");
                        }

                        this.ProcessStartOfFrameMarker(stream, markerContentByteSize, fileMarker, metadataOnly);
                        break;

                    case JpegConstants.Markers.SOF5:
                        JpegThrowHelper.ThrowNotSupportedException("Decoding jpeg files with differential sequential DCT is not supported.");
                        break;

                    case JpegConstants.Markers.SOF6:
                        JpegThrowHelper.ThrowNotSupportedException("Decoding jpeg files with differential progressive DCT is not supported.");
                        break;

                    case JpegConstants.Markers.SOF3 when (acceptedFrames & JpegFrameTypes.Lossless) != 0:
                        this.ProcessStartOfFrameMarker(stream, markerContentByteSize, fileMarker, metadataOnly);
                        break;

                    case JpegConstants.Markers.SOF3:
                        // The frame header and the markers up to the first scan are read here, as Identify does.
                        // The samples are decoded in a second pass, by DecodeLossless.
                        this.ProcessStartOfFrameMarker(stream, markerContentByteSize, fileMarker, metadataOnly);
                        metadataOnly = true;
                        break;

                    case JpegConstants.Markers.SOF7:
                        JpegThrowHelper.ThrowNotSupportedException("Decoding differential lossless jpeg files is not supported.");
                        break;

                    case JpegConstants.Markers.SOF9:
                    case JpegConstants.Markers.SOF10:
                    case JpegConstants.Markers.SOF11:
                    case JpegConstants.Markers.SOF13:
                    case JpegConstants.Markers.SOF14:
                    case JpegConstants.Markers.SOF15:
                        JpegThrowHelper.ThrowNotSupportedException("Decoding jpeg files with arithmetic coding is not supported.");
                        break;

                    case JpegConstants.Markers.SOS:
                        if (!metadataOnly)
                        {
                            this.ProcessStartOfScanMarker(stream, markerContentByteSize);
                            if (this.hasFewerRows && !this.Frame.Progressive && !this.Frame.MultiScan)
                            {
                                // The only scan is decoded, and the entropy-coded data of the other rows follows.
                                return;
                            }

                            break;
                        }
                        else
                        {
                            // It's highly unlikely that APPn related data will be found after the SOS marker
                            // We should have gathered everything we need by now.
                            if (this.Frame is { Lossless: true })
                            {
                                this.ProcessLosslessScanHeader(stream, markerContentByteSize);
                            }

                            return;
                        }

                    case JpegConstants.Markers.DHT:

                        if (metadataOnly)
                        {
                            SkipHuffmanTables(stream, markerContentByteSize);
                        }
                        else
                        {
                            this.ProcessDefineHuffmanTablesMarker(stream, markerContentByteSize);
                        }

                        break;

                    case JpegConstants.Markers.DQT:
                        this.ProcessDefineQuantizationTablesMarker(stream, markerContentByteSize);
                        break;

                    case JpegConstants.Markers.DRI:
                        if (metadataOnly)
                        {
                            stream.Skip(markerContentByteSize);
                        }
                        else
                        {
                            this.ProcessDefineRestartIntervalMarker(stream, markerContentByteSize);
                        }

                        break;

                    case JpegConstants.Markers.APP0:
                        this.ProcessApplicationHeaderMarker(stream, markerContentByteSize);
                        break;

                    case JpegConstants.Markers.APP1:
                        this.ProcessApp1Marker(stream, markerContentByteSize);
                        break;

                    case JpegConstants.Markers.APP2:
                        this.ProcessApp2Marker(stream, markerContentByteSize);
                        break;

                    case JpegConstants.Markers.APP3:
                    case JpegConstants.Markers.APP4:
                    case JpegConstants.Markers.APP5:
                    case JpegConstants.Markers.APP6:
                    case JpegConstants.Markers.APP7:
                    case JpegConstants.Markers.APP8:
                    case JpegConstants.Markers.APP9:
                    case JpegConstants.Markers.APP10:
                    case JpegConstants.Markers.APP11:
                    case JpegConstants.Markers.APP12:
                        this.SkipSegment(stream, markerContentByteSize);
                        break;

                    case JpegConstants.Markers.APP13:
                        this.ProcessApp13Marker(stream, markerContentByteSize);
                        break;

                    case JpegConstants.Markers.APP14:
                        this.ProcessApp14Marker(stream, markerContentByteSize);
                        break;

                    case JpegConstants.Markers.APP15:
                    case JpegConstants.Markers.COM:
                        this.SkipSegment(stream, markerContentByteSize);
                        break;

                    case JpegConstants.Markers.DAC:
                        JpegThrowHelper.ThrowNotSupportedException("Decoding jpeg files with arithmetic coding is not supported.");
                        break;
                }
            }

            // Read on.
            fileMarker = FindNextFileMarker(stream, cancellationToken);
        }

        // Without a scan the frame components never allocate their spectral blocks, so there is nothing to convert.
        if (!metadataOnly && !this.hasScan)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("No readable SOS (Start Of Scan) marker found.");
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Frame?.Dispose();

        // Set large fields to null.
        this.Frame = null;
        this.scanDecoder = null;
    }

    /// <summary>
    /// Returns the correct colorspace based on the image component count and the jpeg frame component id's.
    /// </summary>
    /// <param name="componentCount">The number of components.</param>
    /// <returns>The <see cref="JpegColorSpace"/></returns>
    private JpegColorSpace DeduceJpegColorSpace(byte componentCount)
    {
        if (componentCount == 1)
        {
            return JpegColorSpace.Grayscale;
        }

        if (componentCount == 3)
        {
            // We prioritize adobe marker over jfif marker, if somebody really encoded this image with redundant adobe marker,
            // then it's most likely an adobe jfif image.
            if (this.HasAdobe)
            {
                // YCCK and undefined transforms do not fit three components. Pillow and ImageMagick read them as YCbCr too.
                return this.adobe.ColorTransform == JpegConstants.Adobe.ColorTransformUnknown
                    ? JpegColorSpace.RGB
                    : JpegColorSpace.YCbCr;
            }

            if (this.hasJFif)
            {
                // JFIF implies YCbCr.
                return JpegColorSpace.YCbCr;
            }

            // Fallback to the id color deduction.
            // If the component Id's are R, G, B in ASCII the colorspace is RGB and not YCbCr.
            // See: https://docs.oracle.com/javase/7/docs/api/javax/imageio/metadata/doc-files/jpeg_metadata.html#color
            if (this.Components[2].Id == 66 && this.Components[1].Id == 71 && this.Components[0].Id == 82)
            {
                return JpegColorSpace.RGB;
            }

            // Any other ids, whether the JFIF 1-3 or e.g. 0-2, are assumed to be YCbCr, as libjpeg does.
            // Sampling factors say nothing about the colorspace: plenty of marker-less YCbCr images are not subsampled.
            return JpegColorSpace.YCbCr;
        }

        if (componentCount == 4)
        {
            // jfif images doesn't not support 4 component images, so we only check adobe.
            if (this.HasAdobe)
            {
                if (this.adobe.ColorTransform == JpegConstants.Adobe.ColorTransformYcck)
                {
                    return JpegColorSpace.Ycck;
                }

                if (this.adobe.ColorTransform == JpegConstants.Adobe.ColorTransformUnknown)
                {
                    return JpegColorSpace.Cmyk;
                }

                JpegThrowHelper.ThrowNotSupportedColorSpace();
            }

            // Fallback to cmyk as neither of cmyk nor ycck have 'special' component ids.
            return JpegColorSpace.Cmyk;
        }

        JpegThrowHelper.ThrowNotSupportedComponentCount(componentCount);
        return default;
    }

    /// <summary>
    /// Returns the jpeg color type based on the colorspace and subsampling used.
    /// </summary>
    /// <returns>Jpeg color type.</returns>
    private JpegColorType DeduceJpegColorType()
    {
        switch (this.ColorSpace)
        {
            case JpegColorSpace.Grayscale:
                return JpegColorType.Luminance;

            case JpegColorSpace.RGB:
                return JpegColorType.Rgb;

            case JpegColorSpace.YCbCr:
                if (this.Frame.Components[0].HorizontalSamplingFactor == 1 && this.Frame.Components[0].VerticalSamplingFactor == 1 &&
                    this.Frame.Components[1].HorizontalSamplingFactor == 1 && this.Frame.Components[1].VerticalSamplingFactor == 1 &&
                    this.Frame.Components[2].HorizontalSamplingFactor == 1 && this.Frame.Components[2].VerticalSamplingFactor == 1)
                {
                    return JpegColorType.YCbCrRatio444;
                }
                else if (this.Frame.Components[0].HorizontalSamplingFactor == 2 && this.Frame.Components[0].VerticalSamplingFactor == 2 &&
                    this.Frame.Components[1].HorizontalSamplingFactor == 1 && this.Frame.Components[1].VerticalSamplingFactor == 1 &&
                    this.Frame.Components[2].HorizontalSamplingFactor == 1 && this.Frame.Components[2].VerticalSamplingFactor == 1)
                {
                    return JpegColorType.YCbCrRatio420;
                }
                else if (this.Frame.Components[0].HorizontalSamplingFactor == 1 && this.Frame.Components[0].VerticalSamplingFactor == 1 &&
                    this.Frame.Components[1].HorizontalSamplingFactor == 1 && this.Frame.Components[1].VerticalSamplingFactor == 2 &&
                    this.Frame.Components[2].HorizontalSamplingFactor == 1 && this.Frame.Components[2].VerticalSamplingFactor == 2)
                {
                    return JpegColorType.YCbCrRatio422;
                }
                else if (this.Frame.Components[0].HorizontalSamplingFactor == 4 && this.Frame.Components[0].VerticalSamplingFactor == 1 &&
                         this.Frame.Components[1].HorizontalSamplingFactor == 1 && this.Frame.Components[1].VerticalSamplingFactor == 1 &&
                         this.Frame.Components[2].HorizontalSamplingFactor == 1 && this.Frame.Components[2].VerticalSamplingFactor == 1)
                {
                    return JpegColorType.YCbCrRatio411;
                }
                else if (this.Frame.Components[0].HorizontalSamplingFactor == 4 && this.Frame.Components[0].VerticalSamplingFactor == 2 &&
                         this.Frame.Components[1].HorizontalSamplingFactor == 1 && this.Frame.Components[1].VerticalSamplingFactor == 1 &&
                         this.Frame.Components[2].HorizontalSamplingFactor == 1 && this.Frame.Components[2].VerticalSamplingFactor == 1)
                {
                    return JpegColorType.YCbCrRatio410;
                }
                else
                {
                    return JpegColorType.YCbCrRatio420;
                }

            case JpegColorSpace.Cmyk:
                return JpegColorType.Cmyk;

            default:
                return JpegColorType.YCbCrRatio420;
        }
    }

    /// <summary>
    /// Initializes the EXIF profile.
    /// </summary>
    private void InitExifProfile()
    {
        if (this.hasExif)
        {
            this.Metadata.ExifProfile = new ExifProfile(this.exifData.ToArray());
        }
    }

    /// <summary>
    /// Initializes the ICC profile. A valid embedded profile is always exposed as
    /// <see cref="JpegMetadata.EmbeddedIccProfile"/>. It is also the pixel profile when it matches
    /// the decoded pixels: a gray profile for a grayscale JPEG, an RGB profile for a color one. A
    /// CMYK JPEG decodes to RGB through a formula, so no embedded profile describes its pixels. When
    /// the CMYK samples were converted through the profile, the pixel profile is the conversion's target.
    /// </summary>
    private void InitIccProfile()
    {
        if (!this.hasIcc)
        {
            return;
        }

        IccProfile profile = this.GetIccProfile();
        if (!profile.CheckIsValid())
        {
            return;
        }

        this.Metadata.GetJpegMetadata().EmbeddedIccProfile = profile;
        if (this.CmykTransform is not null)
        {
            this.Metadata.IccProfile = DecoderColorProfileConversion.GetConvertedProfile(this.colorProfileOptions);
        }
        else if (this.ColorSpace is JpegColorSpace.Grayscale or JpegColorSpace.RGB or JpegColorSpace.YCbCr
            && DecoderColorProfileConversion.CanBePixelProfile(profile, this.ColorSpace == JpegColorSpace.Grayscale))
        {
            this.Metadata.IccProfile = profile;
        }
    }

    /// <summary>
    /// Builds the transform for CMYK and YCCK samples from the embedded profile, when the options ask
    /// for a conversion and the profile is a CMYK profile the engine can use. The profile must come
    /// before the frame header, as it does in the files Adobe and libjpeg write.
    /// </summary>
    /// <returns>The transform, or <see langword="null"/> to keep the CMYK-to-RGB formula.</returns>
    private IccColorTransform CreateCmykTransform()
    {
        if (this.ColorSpace is not (JpegColorSpace.Cmyk or JpegColorSpace.Ycck) || !this.hasIcc)
        {
            return null;
        }

        IccProfile profile = this.GetIccProfile();
        if (!profile.CheckIsValid()
            || !DecoderColorProfileConversion.TryCreateCmykTransform(this.colorProfileOptions, profile, out IccColorTransform transform))
        {
            return null;
        }

        return transform;
    }

    private IccProfile GetIccProfile()
    {
        byte[] data = this.iccData.ToArray();
        if (!ReferenceEquals(this.parsedIcc.Data, data))
        {
            this.parsedIcc = (data, new IccProfile(data));
        }

        return this.parsedIcc.Profile;
    }

    /// <summary>
    /// Initializes the IPTC profile.
    /// </summary>
    private void InitIptcProfile()
    {
        this.ReadPhotoshopData();
        if (this.hasIptc)
        {
            var profile = new IptcProfile(this.iptcData);
            this.Metadata.IptcProfile = profile;
        }
    }

    /// <summary>
    /// Initializes the XMP profile.
    /// </summary>
    private void InitXmpProfile()
    {
        if (this.hasXmp)
        {
            var profile = new XmpProfile(this.xmpData.ToArray());
            this.Metadata.XmpProfile = profile;
        }
    }

    /// <summary>
    /// Assigns derived metadata properties to <see cref="Metadata"/>, eg. horizontal and vertical resolution if it has a JFIF header.
    /// </summary>
    private void InitDerivedMetadataProperties()
    {
        if (this.jFif.XDensity > 0 && this.jFif.YDensity > 0)
        {
            this.Metadata.HorizontalResolution = this.jFif.XDensity;
            this.Metadata.VerticalResolution = this.jFif.YDensity;
            this.Metadata.ResolutionUnits = this.jFif.DensityUnits;
        }
        else if (this.hasExif)
        {
            double horizontalValue = this.GetExifResolutionValue(ExifTag.XResolution);
            double verticalValue = this.GetExifResolutionValue(ExifTag.YResolution);

            if (horizontalValue > 0 && verticalValue > 0)
            {
                this.Metadata.HorizontalResolution = horizontalValue;
                this.Metadata.VerticalResolution = verticalValue;
                this.Metadata.ResolutionUnits = UnitConverter.ExifProfileToResolutionUnit(this.Metadata.ExifProfile);
            }
        }
    }

    private double GetExifResolutionValue(ExifTag<Rational> tag)
    {
        IExifValue<Rational> resolution = this.Metadata.ExifProfile.GetValue(tag);

        return resolution is null ? 0 : resolution.Value.ToDouble();
    }

    /// <summary>
    /// Processes the application header containing the JFIF identifier plus extra data.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    private void ProcessApplicationHeaderMarker(BufferedReadStream stream, int remaining)
    {
        this.hasJFif = true;

        // We can only decode JFif identifiers.
        // Some images contain multiple JFIF markers (Issue 1932) so we check to see
        // if it's already been read.
        if (remaining < JFifMarker.Length || (!this.jFif.Equals(default)))
        {
            // Skip the application header length
            stream.Skip(remaining);
            return;
        }

        stream.Read(this.temp, 0, JFifMarker.Length);
        remaining -= JFifMarker.Length;

        JFifMarker.TryParse(this.temp, out this.jFif);

        // TODO: thumbnail
        if (remaining > 0)
        {
            if (stream.Position + remaining >= stream.Length)
            {
                JpegThrowHelper.ThrowInvalidImageContentException("Bad App0 Marker length.");
            }

            stream.Skip(remaining);
        }
    }

    /// <summary>
    /// Processes the App1 marker retrieving any stored metadata.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    private void ProcessApp1Marker(BufferedReadStream stream, int remaining)
    {
        const int ExifMarkerLength = 6;
        const int XmpMarkerLength = 29;
        if (remaining < ExifMarkerLength || this.IgnoreMetadata)
        {
            // Skip the application header length.
            this.SkipSegment(stream, remaining);
            return;
        }

        if (stream.Position + remaining >= stream.Length)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("Bad App1 Marker length.");
        }

        // XMP marker is the longer then the EXIF marker, so first try read the EXIF marker bytes.
        stream.Read(this.temp, 0, ExifMarkerLength);
        remaining -= ExifMarkerLength;

        if (ProfileResolver.IsProfile(this.temp, ProfileResolver.ExifMarker))
        {
            this.hasExif = true;
            byte[] profile = new byte[remaining];
            stream.Read(profile, 0, remaining);

            // If the EXIF information exceeds 64K, it will be split over multiple APP1 markers.
            this.exifData.Add(profile);

            remaining = 0;
        }

        if (ProfileResolver.IsProfile(this.temp, ProfileResolver.XmpMarker.Slice(0, ExifMarkerLength)))
        {
            const int remainingXmpMarkerBytes = XmpMarkerLength - ExifMarkerLength;
            if (remaining < remainingXmpMarkerBytes || this.IgnoreMetadata)
            {
                // Skip the application header length.
                this.SkipSegment(stream, remaining);
                return;
            }

            stream.Read(this.temp, ExifMarkerLength, remainingXmpMarkerBytes);
            remaining -= remainingXmpMarkerBytes;
            if (ProfileResolver.IsProfile(this.temp, ProfileResolver.XmpMarker))
            {
                this.hasXmp = true;
                byte[] profile = new byte[remaining];
                stream.Read(profile, 0, remaining);

                // If the XMP information exceeds 64K, it will be split over multiple APP1 markers.
                this.xmpData.Add(profile);

                remaining = 0;
            }
        }

        // Skip over any remaining bytes of this header.
        stream.Skip(remaining);
    }

    /// <summary>
    /// Processes the App2 marker retrieving any stored ICC profile information
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    private void ProcessApp2Marker(BufferedReadStream stream, int remaining)
    {
        // Length is 14 though we only need to check 12.
        const int Icclength = 14;
        if (remaining < Icclength || this.IgnoreMetadata)
        {
            this.SkipSegment(stream, remaining);
            return;
        }

        byte[] identifier = new byte[Icclength];
        stream.Read(identifier, 0, Icclength);
        remaining -= Icclength; // We have read it by this point

        if (ProfileResolver.IsProfile(identifier, ProfileResolver.IccMarker))
        {
            this.hasIcc = true;
            byte[] profile = new byte[remaining];
            stream.Read(profile, 0, remaining);

            // If the ICC information exceeds 64K, it will be split over multiple APP2 markers
            this.iccData.Add(profile);
        }
        else
        {
            // Not an ICC profile we can handle. Skip the remaining bytes so we can carry on and ignore this.
            stream.Skip(remaining);
        }
    }

    /// <summary>
    /// Processes a App13 marker, which contains IPTC data stored with Adobe Photoshop.
    /// The tableBytes of an APP13 segment is formed by an identifier string followed by a sequence of resource data blocks.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    private void ProcessApp13Marker(BufferedReadStream stream, int remaining)
    {
        if (remaining < ProfileResolver.AdobePhotoshopApp13Marker.Length || this.IgnoreMetadata)
        {
            this.SkipSegment(stream, remaining);
            return;
        }

        stream.Read(this.temp, 0, ProfileResolver.AdobePhotoshopApp13Marker.Length);
        remaining -= ProfileResolver.AdobePhotoshopApp13Marker.Length;
        if (ProfileResolver.IsProfile(this.temp, ProfileResolver.AdobePhotoshopApp13Marker))
        {
            byte[] resourceBlockData = new byte[remaining];
            stream.Read(resourceBlockData, 0, remaining);

            // If the resource blocks exceed 64K, they will be split over multiple APP13 markers. Data that starts
            // with a block is not a continuation, because some writers add a second, complete segment.
            if (ProfileResolver.IsProfile(resourceBlockData, ProfileResolver.AdobeImageResourceBlockMarker))
            {
                this.ReadPhotoshopData();
                this.photoshopData = new JpegProfileSegments();
            }

            this.photoshopData?.Add(resourceBlockData);
        }
        else
        {
            // If the profile is unknown skip over the rest of it.
            stream.Skip(remaining);
        }
    }

    /// <summary>
    /// Takes the IPTC data from the collected Photoshop image resource blocks, if they hold any.
    /// </summary>
    private void ReadPhotoshopData()
    {
        if (this.photoshopData is null)
        {
            return;
        }

        ReadOnlySpan<byte> blockDataSpan = this.photoshopData.ToArray();
        this.photoshopData = null;

        // A block is the 8BIM marker, a two byte ID, the name, the data size in four bytes and the data.
        while (blockDataSpan.Length > 12 && ProfileResolver.IsProfile(blockDataSpan, ProfileResolver.AdobeImageResourceBlockMarker))
        {
            bool isIptc = ProfileResolver.IsProfile(blockDataSpan.Slice(4), ProfileResolver.AdobeIptcMarker);
            int resourceDataSizeIdx = 6 + ReadImageResourceNameLength(blockDataSpan.Slice(6));
            if (blockDataSpan.Length < resourceDataSizeIdx + 4)
            {
                break;
            }

            int resourceDataSize = BinaryPrimitives.ReadInt32BigEndian(blockDataSpan.Slice(resourceDataSizeIdx));
            blockDataSpan = blockDataSpan.Slice(resourceDataSizeIdx + 4);
            if (resourceDataSize < 0 || resourceDataSize > blockDataSpan.Length)
            {
                // Not enough data or the resource data size is wrong.
                break;
            }

            if (isIptc && resourceDataSize > 0)
            {
                this.hasIptc = true;
                this.iptcData = blockDataSpan.Slice(0, resourceDataSize).ToArray();
                break;
            }

            blockDataSpan = blockDataSpan.Slice(resourceDataSize);

            // Odd data has a pad byte that the data size does not count. Some writers may leave it out.
            if ((resourceDataSize & 1) != 0
                && blockDataSpan.Length > 0
                && !ProfileResolver.IsProfile(blockDataSpan, ProfileResolver.AdobeImageResourceBlockMarker))
            {
                blockDataSpan = blockDataSpan.Slice(1);
            }
        }
    }

    /// <summary>
    /// Reads the size of the adobe image resource block name: a Pascal string (padded to make size even).
    /// </summary>
    /// <param name="nameSpan">The span starting at the length byte of the name.</param>
    /// <returns>The size of the name, with its length byte and padding.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    private static int ReadImageResourceNameLength(ReadOnlySpan<byte> nameSpan) => (nameSpan[0] + 2) & ~1;

    /// <summary>
    /// Processes the application header containing the Adobe identifier
    /// which stores image encoding information for DCT filters.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    private void ProcessApp14Marker(BufferedReadStream stream, int remaining)
    {
        const int MarkerLength = AdobeMarker.Length;
        if (remaining < MarkerLength)
        {
            // Skip the application header length
            stream.Skip(remaining);
            return;
        }

        stream.Read(this.temp, 0, MarkerLength);
        remaining -= MarkerLength;

        // Other vendors use APP14 too. Their segments must not discard an Adobe segment before them.
        if (AdobeMarker.TryParse(this.temp, out AdobeMarker marker))
        {
            this.adobe = marker;
        }

        if (remaining > 0)
        {
            stream.Skip(remaining);
        }
    }

    /// <summary>
    /// Processes the Define Quantization Marker and tables. Specified in section B.2.4.1.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    /// <exception cref="ImageFormatException">
    /// Thrown if the tables do not match the header
    /// </exception>
    private void ProcessDefineQuantizationTablesMarker(BufferedReadStream stream, int remaining)
    {
        JpegMetadata jpegMetadata = this.Metadata.GetFormatMetadata(JpegFormat.Instance);

        while (remaining > 0)
        {
            // 1 byte: quantization table spec
            // bit 0..3: table index (0..3)
            // bit 4..7: table precision (0 = 8 bit, 1 = 16 bit)
            int quantizationTableSpec = stream.ReadByte();
            int tableIndex = quantizationTableSpec & 15;
            int tablePrecision = quantizationTableSpec >> 4;

            // Validate:
            if (tableIndex > 3)
            {
                JpegThrowHelper.ThrowBadQuantizationTableIndex(tableIndex);
            }

            remaining--;

            // Decoding single 8x8 table
            ref Block8x8F table = ref this.QuantizationTables[tableIndex];
            switch (tablePrecision)
            {
                // 8 bit values
                case 0:
                {
                    // Validate: 8 bit table needs exactly 64 bytes
                    if (remaining < 64)
                    {
                        JpegThrowHelper.ThrowBadMarker(nameof(JpegConstants.Markers.DQT), remaining);
                    }

                    stream.Read(this.temp, 0, 64);
                    remaining -= 64;

                    // Parsing quantization table & saving it in natural order
                    for (int j = 0; j < 64; j++)
                    {
                        table[ZigZag.ZigZagOrder[j]] = this.temp[j];
                    }

                    break;
                }

                // 16 bit values
                case 1:
                {
                    // Validate: 16 bit table needs exactly 128 bytes
                    if (remaining < 128)
                    {
                        JpegThrowHelper.ThrowBadMarker(nameof(JpegConstants.Markers.DQT), remaining);
                    }

                    stream.Read(this.temp, 0, 128);
                    remaining -= 128;

                    // Parsing quantization table & saving it in natural order
                    for (int j = 0; j < 64; j++)
                    {
                        table[ZigZag.ZigZagOrder[j]] = (this.temp[2 * j] << 8) | this.temp[(2 * j) + 1];
                    }

                    break;
                }

                // Unknown precision - error
                default:
                {
                    JpegThrowHelper.ThrowBadQuantizationTablePrecision(tablePrecision);
                    break;
                }
            }

            // Estimating quality, unless a scan already used the table that this one replaces
            bool replacesUsedTable = this.Frame != null
                && Array.Exists(this.Components, c => c.QuantizationTableIndex == tableIndex && c.QuantizationTable.HasValue);
            switch (tableIndex)
            {
                // luminance table
                case 0 when !replacesUsedTable:
                {
                    jpegMetadata.LuminanceQuality = Quantization.EstimateLuminanceQuality(ref table);
                    break;
                }

                // chrominance table
                case 1 when !replacesUsedTable:
                {
                    jpegMetadata.ChrominanceQuality = Quantization.EstimateChrominanceQuality(ref table);
                    break;
                }
            }

            // Adjusting table for IDCT step during decompression
            FastFloatingPointDCT.AdjustToIDCT(ref table);
        }
    }

    /// <summary>
    /// Decodes a lossless frame in a second pass over the stream, after <see cref="ParseStream"/> has read the
    /// frame header and the metadata in front of the first scan.
    /// </summary>
    private Image<TPixel> DecodeLossless<TPixel>(BufferedReadStream stream, long startPosition, CancellationToken cancellationToken)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        this.InitExifProfile();
        this.InitIccProfile();
        this.InitIptcProfile();
        this.InitXmpProfile();
        this.InitDerivedMetadataProperties();

        stream.Position = startPosition;
        using LosslessJpegFrame frame = LosslessScanDecoder.DecodeFrame(this.Configuration, stream, cancellationToken);
        Buffer2D<TPixel> pixels = LosslessJpegConverter.ToPixels<TPixel>(this.Configuration, frame, this.ColorSpace, cancellationToken);
        return new Image<TPixel>(this.Configuration, pixels, this.Metadata);
    }

    /// <summary>
    /// Chooses the colour space of a lossless frame. Unlike a DCT frame it has no component id convention:
    /// three components are RGB unless a marker says YCbCr. An Adobe marker overrides a JFIF one, as for DCT frames.
    /// </summary>
    private JpegColorSpace DeduceLosslessColorSpace(byte componentCount)
    {
        switch (componentCount)
        {
            case 0:
                JpegThrowHelper.ThrowInvalidImageContentException("The frame has no components.");
                return default;
            case 1:
                return JpegColorSpace.Grayscale;
            case 3:
                // Adobe TN 5116: transform 1 is YCbCr. JFIF 1.02: a JFIF file is YCbCr.
                bool yCbCr = !this.HasAdobe
                    ? this.hasJFif
                    : this.adobe.ColorTransform == JpegConstants.Adobe.ColorTransformYCbCr;
                return yCbCr ? JpegColorSpace.YCbCr : JpegColorSpace.RGB;
            default:
                JpegThrowHelper.ThrowNotSupportedComponentCount(componentCount);
                return default;
        }
    }

    /// <summary>
    /// Reads the predictor from the header of the first scan of a lossless frame, for the metadata.
    /// ITU T.81 B.2.3 gives the layout: the component count, two bytes per component, then the predictor.
    /// </summary>
    private void ProcessLosslessScanHeader(BufferedReadStream stream, int remaining)
    {
        int selectorsCount = stream.ReadByte();
        if (selectorsCount < 1 || selectorsCount > this.Frame.ComponentCount || remaining != 4 + (selectorsCount * 2))
        {
            JpegThrowHelper.ThrowBadMarker(nameof(JpegConstants.Markers.SOS), remaining);
        }

        stream.Skip(selectorsCount * 2);
        int predictor = stream.ReadByte();
        if (predictor is < 1 or > 7)
        {
            JpegThrowHelper.ThrowInvalidImageContentException($"Invalid lossless JPEG predictor: {predictor}.");
        }

        this.Metadata.GetJpegMetadata().Predictor = predictor;
    }

    /// <summary>
    /// Processes the Start of Frame marker. Specified in section B.2.2.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    /// <param name="frameMarker">The current frame marker.</param>
    /// <param name="metadataOnly">Whether to parse metadata only</param>
    private void ProcessStartOfFrameMarker(BufferedReadStream stream, int remaining, in JpegFileMarker frameMarker, bool metadataOnly)
    {
        if (this.Frame != null)
        {
            if (metadataOnly)
            {
                return;
            }

            JpegThrowHelper.ThrowInvalidImageContentException("Multiple SOF markers. Only single frame jpegs supported.");
        }

        // Read initial marker definitions
        const int length = 6;
        stream.Read(this.temp, 0, length);

        // 1 byte: Bits/sample precision
        byte precision = this.temp[0];

        bool lossless = frameMarker.Marker == JpegConstants.Markers.SOF3;
        if (lossless)
        {
            // ITU T.81 H.1.1: lossless precision is 2 to 16 bits.
            if (precision is < 2 or > 16)
            {
                JpegThrowHelper.ThrowInvalidImageContentException($"Invalid lossless JPEG precision: {precision}.");
            }
        }
        else if (Array.IndexOf(this.supportedPrecisions, precision) == -1)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("Only 8-Bit and 12-Bit precision supported.");
        }

        // 2 byte: Height
        int frameHeight = (this.temp[1] << 8) | this.temp[2];

        // 2 byte: Width
        int frameWidth = (this.temp[3] << 8) | this.temp[4];

        // Validate: width/height > 0 (they are upper-bounded by 2 byte max value so no need to check that)
        if (frameHeight == 0 || frameWidth == 0)
        {
            JpegThrowHelper.ThrowInvalidImageDimensions(frameWidth, frameHeight);
        }

        // 1 byte: Number of components
        byte componentCount = this.temp[5];

        // Validate: componentCount more than 4 can lead to a buffer overflow during stream
        // reading so we must limit it to 4
        // We do not support jpeg images with more than 4 components anyway
        if (componentCount > 4)
        {
            if (lossless)
            {
                JpegThrowHelper.ThrowInvalidImageContentException($"Lossless JPEG frames with {componentCount} components are not supported.");
            }

            JpegThrowHelper.ThrowNotSupportedComponentCount(componentCount);
        }

        this.Frame = new JpegFrame(frameMarker, precision, frameWidth, frameHeight, componentCount);
        if (this.SelectRows?.Invoke(this.Frame) is int rows && rows < frameHeight)
        {
            // The rows of a frame do not depend on the rows below them.
            this.Frame = new JpegFrame(frameMarker, precision, frameWidth, rows, componentCount);
            this.hasFewerRows = true;
        }

        remaining -= length;

        // Validate: remaining part must be equal to components * 3
        const int componentBytes = 3;
        if (remaining != componentCount * componentBytes)
        {
            JpegThrowHelper.ThrowBadMarker("SOFn", remaining);
        }

        // components*3 bytes: component data
        stream.Read(this.temp, 0, remaining);

        // No need to pool this. They max out at 4
        this.Frame.ComponentIds = new byte[componentCount];
        this.Frame.ComponentOrder = new byte[componentCount];
        this.Frame.Components = new JpegComponent[componentCount];

        int maxH = 0;
        int maxV = 0;
        int index = 0;
        for (int i = 0; i < componentCount; i++)
        {
            // 1 byte: component identifier
            byte componentId = this.temp[index];

            // 1 byte: component sampling factors
            byte hv = this.temp[index + 1];
            int h = (hv >> 4) & 15;
            int v = hv & 15;

            // Validate: 1-4 range
            if (Numerics.IsOutOfRange(h, 1, 4))
            {
                JpegThrowHelper.ThrowBadSampling(h);
            }

            // Validate: 1-4 range
            if (Numerics.IsOutOfRange(v, 1, 4))
            {
                JpegThrowHelper.ThrowBadSampling(v);
            }

            if (maxH < h)
            {
                maxH = h;
            }

            if (maxV < v)
            {
                maxV = v;
            }

            // 1 byte: quantization table destination selector
            byte quantTableIndex = this.temp[index + 2];

            // Validate: 0-3 range
            if (quantTableIndex > 3)
            {
                JpegThrowHelper.ThrowBadQuantizationTableIndex(quantTableIndex);
            }

            var component = new JpegComponent(this.Configuration.MemoryAllocator, this.Frame, componentId, h, v, quantTableIndex, i);

            this.Frame.Components[i] = component;
            this.Frame.ComponentIds[i] = componentId;

            index += componentBytes;
        }

        if (lossless)
        {
            if (this.scanDecoder is { } frameDecoder && (frameDecoder.AcceptedFrameTypes & JpegFrameTypes.Lossless) != 0)
            {
                this.scanDecoder.InjectFrameData(this.Frame, this);
                return;
            }

            this.ColorSpace = this.DeduceLosslessColorSpace(componentCount);
            JpegMetadata jpegMetadata = this.Metadata.GetJpegMetadata();
            jpegMetadata.ColorType = this.DeduceJpegColorType();
            jpegMetadata.Lossless = true;
            jpegMetadata.Precision = precision;
            return;
        }

        this.ColorSpace = this.DeduceJpegColorSpace(componentCount);
        JpegMetadata metadata = this.Metadata.GetJpegMetadata();
        metadata.ColorType = this.DeduceJpegColorType();
        metadata.Precision = precision;

        if (!metadataOnly)
        {
            this.Frame.Init(maxH, maxV);
            this.CmykTransform = this.CreateCmykTransform();
            this.scanDecoder.InjectFrameData(this.Frame, this);
        }
    }

    /// <summary>
    /// Processes a Define Huffman Table marker, and initializes a huffman
    /// struct from its contents. Specified in section B.2.4.2.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    private void ProcessDefineHuffmanTablesMarker(BufferedReadStream stream, int remaining)
    {
        const int codeLengthsByteSize = 17;
        const int codeValuesMaxByteSize = 256;
        const int totalBufferSize = codeLengthsByteSize + codeValuesMaxByteSize + HuffmanTable.WorkspaceByteSize;

        int length = remaining;
        using (IMemoryOwner<byte> buffer = this.Configuration.MemoryAllocator.Allocate<byte>(totalBufferSize))
        {
            Span<byte> bufferSpan = buffer.GetSpan();
            Span<byte> huffmanLegthsSpan = bufferSpan.Slice(0, codeLengthsByteSize);
            Span<byte> huffmanValuesSpan = bufferSpan.Slice(codeLengthsByteSize, codeValuesMaxByteSize);
            Span<uint> tableWorkspace = MemoryMarshal.Cast<byte, uint>(bufferSpan.Slice(codeLengthsByteSize + codeValuesMaxByteSize));

            // Up to two bytes after the last table are not part of the segment: SkipHuffmanTables does the same.
            while (length > 2)
            {
                byte huffmanTableSpec = (byte)stream.ReadByte();
                int tableType = huffmanTableSpec >> 4;
                int tableIndex = huffmanTableSpec & 15;

                // Types 0..1 DC..AC
                if (tableType > 1)
                {
                    JpegThrowHelper.ThrowInvalidImageContentException($"Bad huffman table type: {tableType}.");
                }

                // Max tables of each type
                if (tableIndex > 3)
                {
                    JpegThrowHelper.ThrowInvalidImageContentException($"Bad huffman table index: {tableIndex}.");
                }

                stream.Read(huffmanLegthsSpan, 1, 16);

                int codeLengthSum = 0;
                for (int j = 1; j < 17; j++)
                {
                    codeLengthSum += huffmanLegthsSpan[j];
                }

                length -= 17;

                if (codeLengthSum > 256 || codeLengthSum > length)
                {
                    JpegThrowHelper.ThrowInvalidImageContentException("Huffman table has excessive length.");
                }

                stream.Read(huffmanValuesSpan, 0, codeLengthSum);

                length -= codeLengthSum;

                this.scanDecoder.BuildHuffmanTable(
                    (HuffmanTableClass)tableType,
                    tableIndex,
                    huffmanLegthsSpan,
                    huffmanValuesSpan.Slice(0, codeLengthSum),
                    tableWorkspace);
            }
        }
    }

    /// <summary>
    /// Moves to where <see cref="ProcessDefineHuffmanTablesMarker"/> stops reading, so that Identify and Decode find the
    /// same markers after a segment whose length is wrong. Tables that Decode rejects are skipped by that length.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    private static void SkipHuffmanTables(BufferedReadStream stream, int remaining)
    {
        const int codeLengthsByteSize = 17;
        Span<byte> header = stackalloc byte[codeLengthsByteSize];
        while (remaining > 2)
        {
            if (remaining < codeLengthsByteSize)
            {
                stream.Skip(remaining);
                return;
            }

            stream.Read(header);
            remaining -= codeLengthsByteSize;

            int valuesLength = 0;
            foreach (byte count in header.Slice(1))
            {
                valuesLength += count;
            }

            valuesLength = Math.Min(valuesLength, remaining);
            stream.Skip(valuesLength);
            remaining -= valuesLength;
        }
    }

    /// <summary>
    /// Processes the DRI (Define Restart Interval Marker) Which specifies the interval between RSTn markers, in
    /// macroblocks
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="remaining">The remaining bytes in the segment block.</param>
    private void ProcessDefineRestartIntervalMarker(BufferedReadStream stream, int remaining)
    {
        if (remaining != 2)
        {
            JpegThrowHelper.ThrowBadMarker(nameof(JpegConstants.Markers.DRI), remaining);
        }

        this.scanDecoder.ResetInterval = this.ReadUint16(stream);
    }

    /// <summary>
    /// Processes the SOS (Start of scan marker).
    /// </summary>
    private void ProcessStartOfScanMarker(BufferedReadStream stream, int remaining)
    {
        if (this.Frame is null)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("No readable SOFn (Start Of Frame) marker found.");
        }

        bool firstScan = !this.hasScan;
        this.hasScan = true;

        // A sequential frame codes each component in exactly one scan (ITU T.81), and a first scan of every component
        // decodes the frame into buffers one MCU row high. Skip any later scan unread, as libjpeg does, and keep the
        // pixels of the first: the main loop steps over the entropy-coded data to the next marker (#451).
        if (!firstScan && !this.Frame.Progressive && !this.Frame.Lossless && !this.Frame.MultiScan)
        {
            stream.Skip(remaining);
            return;
        }

        // 1 byte: Number of components in scan
        int selectorsCount = stream.ReadByte();

        // Validate: 0 < count <= totalComponents
        if (selectorsCount == 0 || selectorsCount > this.Frame.ComponentCount)
        {
            // TODO: extract as separate method?
            JpegThrowHelper.ThrowInvalidImageContentException($"Invalid number of components in scan: {selectorsCount}.");
        }

        // Validate: marker must contain exactly (4 + selectorsCount*2) bytes
        int selectorsBytes = selectorsCount * 2;
        if (remaining != 4 + selectorsBytes)
        {
            JpegThrowHelper.ThrowBadMarker(nameof(JpegConstants.Markers.SOS), remaining);
        }

        // selectorsCount*2 bytes: component index + huffman tables indices
        stream.Read(this.temp, 0, selectorsBytes);

        // The first scan fixes the layout of the spectral buffers for the frame.
        if (firstScan)
        {
            this.Frame.MultiScan = this.Frame.ComponentCount != selectorsCount;
        }

        for (int i = 0; i < selectorsBytes; i += 2)
        {
            // 1 byte: Component id
            int componentSelectorId = this.temp[i];

            int componentIndex = -1;
            for (int j = 0; j < this.Frame.ComponentIds.Length; j++)
            {
                byte id = this.Frame.ComponentIds[j];
                if (componentSelectorId == id)
                {
                    componentIndex = j;
                    break;
                }
            }

            // Validate: must be found among registered components
            if (componentIndex == -1)
            {
                // TODO: extract as separate method?
                JpegThrowHelper.ThrowInvalidImageContentException($"Unknown component id in scan: {componentSelectorId}.");
            }

            this.Frame.ComponentOrder[i / 2] = (byte)componentIndex;

            JpegComponent component = this.Frame.Components[componentIndex];

            // 1 byte: Huffman table selectors.
            // 4 bits - dc
            // 4 bits - ac
            int tableSpec = this.temp[i + 1];
            int dcTableIndex = tableSpec >> 4;
            int acTableIndex = tableSpec & 15;

            // Validate: both must be < 4
            if (dcTableIndex >= 4 || acTableIndex >= 4)
            {
                // TODO: extract as separate method?
                JpegThrowHelper.ThrowInvalidImageContentException($"Invalid huffman table for component:{componentSelectorId}: dc={dcTableIndex}, ac={acTableIndex}");
            }

            // ITU T.81 B.2.2: the table may change once all scans of the component are complete, and the samples may
            // be converted after that. A table of zeros is one that no DQT segment has defined.
            Block8x8F quantizationTable = this.QuantizationTables[component.QuantizationTableIndex];
            if (component.QuantizationTable is null && !quantizationTable.Equals(default))
            {
                component.QuantizationTable = quantizationTable;
            }

            component.DCHuffmanTableId = dcTableIndex;
            component.ACHuffmanTableId = acTableIndex;
        }

        // 3 bytes: Progressive scan decoding data.
        int bytesRead = stream.Read(this.temp, 0, 3);
        if (bytesRead != 3)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("Not enough data to read progressive scan decoding data");
        }

        int spectralStart = this.temp[0];
        this.scanDecoder.SpectralStart = spectralStart;

        int spectralEnd = this.temp[1];
        this.scanDecoder.SpectralEnd = spectralEnd;

        int successiveApproximation = this.temp[2];
        this.scanDecoder.SuccessiveHigh = successiveApproximation >> 4;
        this.scanDecoder.SuccessiveLow = successiveApproximation & 15;

        long start = stream.Position;
        this.scanDecoder.ParseEntropyCodedData(selectorsCount);
        this.entropyByteCount += stream.Position - start;
    }

    /// <summary>
    /// Reports the component count when the marker starts a frame, and returns to the start of the segment.
    /// </summary>
    private void ReportComponentCount(BufferedReadStream stream, byte marker, int markerContentByteSize)
    {
        // SOF0 to SOF15, except DHT, JPG and DAC, which share the range.
        bool isFrame = marker is >= JpegConstants.Markers.SOF0 and <= JpegConstants.Markers.SOF15
            and not JpegConstants.Markers.DHT and not 0xC8 and not JpegConstants.Markers.DAC;

        // Precision, height and width come before the component count.
        const int length = 6;
        if (isFrame && markerContentByteSize >= length)
        {
            long position = stream.Position;
            stream.Read(this.temp, 0, length);
            stream.Position = position;
            this.ComponentCountRead(this.temp[5]);
        }
    }

    private static long CountSamples(JpegFrame frame)
    {
        long samples = 0;
        if (frame?.Components is not null)
        {
            foreach (JpegComponent component in frame.Components)
            {
                if (component is not null)
                {
                    // A lossless frame has no blocks.
                    samples += frame.Lossless ? (long)frame.PixelWidth * frame.PixelHeight : 64L * component.SizeInBlocks.Width * component.SizeInBlocks.Height;
                }
            }
        }

        return samples;
    }

    private void SkipSegment(BufferedReadStream stream, int length)
    {
        stream.Skip(length);
        this.skippedByteCount += length;
    }

    /// <summary>
    /// Gets a value indicating whether the marker stands alone, without a length field (RSTn and TEM, see ITU T.81 B.1.1.4).
    /// Stray ones between marker segments carry no data and are skipped.
    /// </summary>
    /// <param name="marker">The marker code.</param>
    /// <returns>Whether the marker has no length field.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    private static bool IsStandaloneMarker(byte marker)
        => marker == JpegConstants.Markers.TEM || (marker >= JpegConstants.Markers.RST0 && marker <= JpegConstants.Markers.RST7);

    /// <summary>
    /// Reads a <see cref="ushort"/> from the stream advancing it by two bytes
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <returns>The <see cref="ushort"/></returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    private ushort ReadUint16(BufferedReadStream stream)
    {
        int bytesRead = stream.Read(this.markerBuffer, 0, 2);
        if (bytesRead != 2)
        {
            JpegThrowHelper.ThrowInvalidImageContentException("jpeg stream does not contain enough data, could not read ushort.");
        }

        return BinaryPrimitives.ReadUInt16BigEndian(this.markerBuffer);
    }
}
