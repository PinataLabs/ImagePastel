// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.Memory;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.Lossless;

/// <summary>
/// Decodes the scans of a Huffman-coded lossless JPEG frame (ITU T.81 Annex H, process 14) into a
/// <see cref="LosslessJpegFrame"/>.
/// </summary>
internal sealed class LosslessScanDecoder : IJpegScanDecoder
{
    // ITU T.81 B.2.3 and B.2.4.2: at most four components in a scan and four table destinations.
    private const int MaxTables = 4;

    private const int MaxScanComponents = 4;

    // ITU T.81 Table H.2: difference categories run from 0 to 16.
    private const int MaxDifferenceCategory = 16;

    private readonly MemoryAllocator allocator;

    private readonly BufferedReadStream stream;

    private readonly CancellationToken cancellationToken;

    private readonly HuffmanTable[] tables = new HuffmanTable[MaxTables];

    // The largest symbol of each table, or null while the table is undefined.
    private readonly int?[] tableMaxSymbols = new int?[MaxTables];

    private readonly ScanComponent[] scanComponents = new ScanComponent[MaxScanComponents];

    private LosslessPrediction prediction;

    private JpegFrame header;

    private LosslessJpegFrame frame;

    private HuffmanScanBuffer scanBuffer;

    private int restartInterval;

    // One bit per frame component that a scan has coded in full.
    private uint codedComponents;

    // Whether the entropy-coded data of a scan ended before the scan did.
    private bool truncated;

    private LosslessScanDecoder(MemoryAllocator allocator, BufferedReadStream stream, CancellationToken cancellationToken)
    {
        this.allocator = allocator;
        this.stream = stream;
        this.cancellationToken = cancellationToken;
    }

    /// <inheritdoc/>
    public JpegFrameTypes AcceptedFrameTypes => JpegFrameTypes.Lossless;

    /// <inheritdoc/>
    public int ResetInterval
    {
        set => this.restartInterval = value;
    }

    /// <inheritdoc/>
    public int SpectralStart { get; set; }

    /// <inheritdoc/>
    public int SpectralEnd { get; set; }

    /// <inheritdoc/>
    public int SuccessiveHigh { get; set; }

    /// <inheritdoc/>
    public int SuccessiveLow { get; set; }

    /// <summary>
    /// Reads a JPEG stream of tables, as the TIFF JPEGTables entry holds.
    /// </summary>
    /// <param name="configuration">The configuration that supplies the memory allocator.</param>
    /// <param name="jpegTables">The stream.</param>
    /// <returns>A decoder that holds the tables, for any number of calls to <see cref="DecodeFrame"/>.</returns>
    public static LosslessScanDecoder LoadTables(Configuration configuration, byte[] jpegTables)
    {
        var scanDecoder = new LosslessScanDecoder(configuration.MemoryAllocator, null, CancellationToken.None);
        using var decoder = new JpegDecoderCore(configuration, new JpegDecoder { IgnoreMetadata = true });
        decoder.LoadTables(jpegTables, scanDecoder);
        return scanDecoder;
    }

    /// <summary>
    /// Decodes a lossless JPEG stream, from its SOI marker, into its frame.
    /// </summary>
    /// <param name="configuration">The configuration that supplies the memory allocator.</param>
    /// <param name="stream">The stream, positioned at the SOI marker.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    /// <param name="tables">The result of <see cref="LoadTables"/> whose tables apply until the stream defines others, or null.</param>
    /// <param name="selectRows">The function that limits the frame, or null. See <see cref="JpegDecoderCore.SelectRows"/>.</param>
    /// <param name="prediction">Which samples of a component with more than one line in an MCU predict from each other.</param>
    /// <returns>The decoded frame. The caller disposes it.</returns>
    /// <exception cref="InvalidImageContentException">The stream is not a valid lossless JPEG.</exception>
    /// <exception cref="InvalidMemoryOperationException">The frame exceeds <see cref="LosslessJpegFrame.MaxSamples"/>.</exception>
    /// <exception cref="NotSupportedException">The frame uses differential or arithmetic coding.</exception>
    public static LosslessJpegFrame DecodeFrame(
        Configuration configuration,
        BufferedReadStream stream,
        CancellationToken cancellationToken,
        LosslessScanDecoder tables = null,
        Func<JpegFrame, int> selectRows = null,
        LosslessPrediction prediction = LosslessPrediction.ComponentLines)
    {
        var scanDecoder = new LosslessScanDecoder(configuration.MemoryAllocator, stream, cancellationToken) { prediction = prediction };
        using var decoder = new JpegDecoderCore(configuration, new JpegDecoder { IgnoreMetadata = true }) { SelectRows = selectRows };
        try
        {
            if (tables is not null)
            {
                tables.tables.CopyTo(scanDecoder.tables, 0);
                tables.tableMaxSymbols.CopyTo(scanDecoder.tableMaxSymbols, 0);
                scanDecoder.restartInterval = tables.restartInterval;
            }

            decoder.ParseStream(stream, scanDecoder, cancellationToken);

            LosslessJpegFrame frame = scanDecoder.frame;
            if (frame is not null)
            {
                frame.ReadCounts = decoder.ReadCounts;
                frame.IsComplete = !scanDecoder.truncated && scanDecoder.codedComponents == (1u << frame.Components.Length) - 1;
            }

            return frame;
        }
        catch
        {
            scanDecoder.frame?.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public void InjectFrameData(JpegFrame frame, IRawJpegData jpegData)
    {
        this.header = frame;
        this.frame = new LosslessJpegFrame(this.allocator, frame, this.prediction);
    }

    /// <inheritdoc/>
    public void BuildHuffmanTable(HuffmanTableClass tableClass, int index, ReadOnlySpan<byte> codeLengths, ReadOnlySpan<byte> values, Span<uint> workspace)
    {
        // ITU T.81 B.2.4.2: class 0 holds the lossless tables. A lossless scan never selects a class 1 (AC) table.
        if (tableClass != HuffmanTableClass.Dc)
        {
            return;
        }

        this.tables[index] = new HuffmanTable(codeLengths, values, workspace);

        int maxSymbol = 0;
        foreach (byte value in values)
        {
            maxSymbol = Math.Max(maxSymbol, value);
        }

        this.tableMaxSymbols[index] = maxSymbol;
    }

    /// <inheritdoc/>
    public void ParseEntropyCodedData(int scanComponentCount)
    {
        this.cancellationToken.ThrowIfCancellationRequested();

        // A lossless frame codes each component in exactly one scan (ITU T.81), so a scan of components that are all
        // coded already is skipped unread. Each scan passes over the whole frame, even when it has no data.
        uint scanMask = 0;
        for (int i = 0; i < scanComponentCount; i++)
        {
            scanMask |= 1u << this.header.ComponentOrder[i];
        }

        if ((scanMask & ~this.codedComponents) == 0)
        {
            return;
        }

        // ITU T.81 B.2.3.
        int predictor = this.SpectralStart;
        int pointTransform = this.SuccessiveLow;
        if (predictor is < 1 or > 7)
        {
            JpegThrowHelper.ThrowInvalidImageContentException($"Invalid lossless JPEG predictor: {predictor}.");
        }

        if (pointTransform >= this.frame.Precision)
        {
            JpegThrowHelper.ThrowInvalidImageContentException($"Invalid lossless JPEG point transform: {pointTransform}.");
        }

        // ITU T.81 A.2.2 and A.2.3: a single-component scan codes samples line by line, not by MCU.
        bool interleaved = scanComponentCount > 1;
        ReadOnlySpan<ScanComponent> scan = this.BindScanComponents(scanComponentCount, interleaved);

        int unitsPerLine = interleaved ? this.frame.McusPerLine : scan[0].Component.Width;
        int unitLines = interleaved ? this.frame.McusPerColumn : scan[0].Component.Height;

        // ITU T.81 H.1.1: the restart interval is a whole number of MCU rows.
        if (this.restartInterval % unitsPerLine != 0)
        {
            JpegThrowHelper.ThrowInvalidImageContentException(
                $"Lossless JPEG restart interval {this.restartInterval} is not a multiple of the {unitsPerLine} MCUs in a row.");
        }

        int linesPerInterval = this.restartInterval / unitsPerLine;

        // ITU T.81 H.1.2.1: the prediction at the start of the scan and of each restart interval.
        int initialPrediction = 1 << (this.frame.Precision - pointTransform - 1);

        this.scanBuffer = new HuffmanScanBuffer(this.stream);

        int unitLine = 0;
        for (; unitLine < unitLines; unitLine++)
        {
            this.cancellationToken.ThrowIfCancellationRequested();

            bool intervalStart = unitLine == 0;
            if (linesPerInterval > 0 && unitLine > 0 && unitLine % linesPerInterval == 0)
            {
                intervalStart = true;
                if (!this.ReadRestartMarker(unitLine / linesPerInterval))
                {
                    break;
                }
            }

            if (this.scanBuffer.IsExhausted)
            {
                if (this.scanBuffer.NoData || linesPerInterval == 0)
                {
                    break;
                }

                // The lines up to the next restart marker stay zero.
                continue;
            }

            // Every sample of an MCU row sits in one buffer row. A single-component scan fills one line of it at a time.
            int bufferRow = interleaved ? unitLine : scan[0].Component.McuRowOfLine(unitLine);
            int firstMcuLine = interleaved ? 0 : scan[0].Component.LineInMcu(unitLine);
            Span<ushort> row = this.frame.GetMcuRow(bufferRow);
            Span<ushort> rowAbove = this.frame.GetMcuRowAbove(bufferRow);
            var line = new UnitLine(unitsPerLine, firstMcuLine, intervalStart, predictor, initialPrediction);

            if (!this.DecodeUnitLine(scan, line, row, rowAbove))
            {
                // Reads past the end of the stream return fill bits, which need not form a code: the scan
                // is truncated. Anywhere else, the scan data is corrupt.
                bool truncated = this.scanBuffer.Marker == JpegConstants.Markers.XFF && this.stream.Position >= this.stream.Length;
                if (!truncated)
                {
                    JpegThrowHelper.ThrowInvalidImageContentException("Lossless JPEG scan has a Huffman code that is not in its table.");
                }

                break;
            }
        }

        if (unitLine < unitLines || this.scanBuffer.HasReadPastData)
        {
            this.truncated = true;
        }

        this.codedComponents |= scanMask;

        if (this.scanBuffer.HasBadMarker())
        {
            this.stream.Position = this.scanBuffer.MarkerPosition;
        }

        if (pointTransform > 0)
        {
            this.ApplyPointTransform(scan, interleaved, pointTransform);
        }
    }

    /// <summary>
    /// Resolves the components the scan header selected, and checks the Huffman table of each.
    /// </summary>
    private ReadOnlySpan<ScanComponent> BindScanComponents(int scanComponentCount, bool interleaved)
    {
        Span<ScanComponent> scan = this.scanComponents.AsSpan(0, scanComponentCount);
        for (int i = 0; i < scan.Length; i++)
        {
            int componentIndex = this.header.ComponentOrder[i];
            LosslessJpegComponent component = this.frame.Components[componentIndex];
            int tableIndex = this.header.Components[componentIndex].DCHuffmanTableId;
            if (this.tableMaxSymbols[tableIndex] is not { } maxSymbol)
            {
                JpegThrowHelper.ThrowInvalidImageContentException($"Lossless JPEG scan uses undefined Huffman table {tableIndex}.");
                return default;
            }

            if (maxSymbol > MaxDifferenceCategory)
            {
                JpegThrowHelper.ThrowInvalidImageContentException(
                    $"Lossless JPEG Huffman table {tableIndex} has difference category {maxSymbol}.");
            }

            scan[i] = new ScanComponent
            {
                Component = component,
                TableIndex = tableIndex,
                UnitWidth = interleaved ? component.HorizontalSamplingFactor : 1,
                UnitHeight = interleaved ? component.VerticalSamplingFactor : 1,
            };
        }

        return scan;
    }

    /// <summary>
    /// Decodes one line of the scan's coding units: one MCU row, or one line of a single component.
    /// </summary>
    /// <param name="scan">The components of the scan.</param>
    /// <param name="line">The line to decode.</param>
    /// <param name="row">The buffer row that holds the line.</param>
    /// <param name="rowAbove">The buffer row above it, or empty for the first row.</param>
    /// <returns>False when the scan data has a Huffman code that is not in its table.</returns>
    private bool DecodeUnitLine(ReadOnlySpan<ScanComponent> scan, in UnitLine line, Span<ushort> row, Span<ushort> rowAbove)
    {
        for (int unit = 0; unit < line.UnitCount; unit++)
        {
            // A line can hold many thousands of samples. The rest of it stays zero once the data has ended.
            if ((unit & 63) == 0 && this.scanBuffer.IsExhausted)
            {
                return true;
            }

            foreach (ref readonly ScanComponent c in scan)
            {
                LosslessJpegComponent component = c.Component;
                ref HuffmanTable table = ref this.tables[c.TableIndex];

                for (int dy = 0; dy < c.UnitHeight; dy++)
                {
                    // The line above is in this MCU row, or is the last line of the MCU row above.
                    int mcuLine = line.FirstMcuLine + dy;
                    int lineOffset = component.ColumnOffsetOfLine(mcuLine);
                    Span<ushort> above = mcuLine > 0 ? row : rowAbove;
                    int aboveOffset = component.ColumnOffsetOfLineAbove(mcuLine);
                    bool firstLine = line.IntervalStart && dy == 0;

                    for (int dx = 0; dx < c.UnitWidth; dx++)
                    {
                        int x = (unit * c.UnitWidth) + dx;
                        if (!this.TryDecodeDifference(ref table, out int difference))
                        {
                            return false;
                        }

                        // ITU T.81 H.1.2.1: the first line of a scan or restart interval predicts from Ra,
                        // and the first sample of every other line predicts from Rb.
                        int prediction;
                        if (x == 0)
                        {
                            prediction = firstLine ? line.InitialPrediction : above[component.SampleColumn(0, aboveOffset)];
                        }
                        else
                        {
                            int ra = row[component.SampleColumn(x - 1, lineOffset)];
                            prediction = firstLine
                                ? ra
                                : Predict(
                                    line.Predictor,
                                    ra,
                                    above[component.SampleColumn(x, aboveOffset)],
                                    above[component.SampleColumn(x - 1, aboveOffset)]);
                        }

                        // ITU T.81 H.1.2.1: the difference is added modulo 2^16.
                        row[component.SampleColumn(x, lineOffset)] = (ushort)(prediction + difference);
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// The predictors of ITU T.81 Table H.1, from the reconstructed samples to the left (Ra), above (Rb) and
    /// above left (Rc). They are calculated at full integer precision.
    /// </summary>
    [MethodImpl(InliningOptions.ShortMethod)]
    private static int Predict(int predictor, int ra, int rb, int rc)
        => predictor switch
        {
            1 => ra,
            2 => rb,
            3 => rc,
            4 => ra + rb - rc,
            5 => ra + ((rb - rc) >> 1),
            6 => rb + ((ra - rc) >> 1),
            _ => (ra + rb) >> 1,
        };

    /// <summary>
    /// Decodes one difference: a Huffman-coded category, then that many extra bits (ITU T.81 H.1.2.2).
    /// </summary>
    /// <param name="table">The Huffman table of the component.</param>
    /// <param name="difference">The decoded difference.</param>
    /// <returns>False when the next bits are not a code of the table.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    private bool TryDecodeDifference(ref HuffmanTable table, out int difference)
    {
        int category = this.scanBuffer.DecodeHuffmanOrInvalid(ref table);
        difference = category switch
        {
            <= 0 => 0,

            // ITU T.81 Table H.2: category 16 is the difference 32768 and has no extra bits.
            MaxDifferenceCategory => 32768,
            _ => this.scanBuffer.Receive(category),
        };

        return category >= 0;
    }

    /// <summary>
    /// Consumes the restart marker that ends an interval.
    /// </summary>
    /// <param name="interval">The number of the interval that starts after the marker, from 1.</param>
    /// <returns>False when the stream ended before the marker.</returns>
    private bool ReadRestartMarker(int interval)
    {
        if (this.scanBuffer.HasReadPastData)
        {
            this.truncated = true;
        }

        if (this.scanBuffer.Marker == JpegConstants.Markers.XFF && !this.scanBuffer.FindNextMarker())
        {
            return false;
        }

        // ITU T.81 B.2.1 and E.2.4: restart markers count RST0 to RST7 and then repeat.
        int expected = JpegConstants.Markers.RST0 + ((interval - 1) & 7);
        if (this.scanBuffer.Marker != expected)
        {
            JpegThrowHelper.ThrowInvalidImageContentException(
                $"Lossless JPEG scan expected restart marker {expected:X2} but found marker {this.scanBuffer.Marker:X2}.");
        }

        this.scanBuffer.Reset();
        return true;
    }

    /// <summary>
    /// Multiplies the samples of a scan by 2^Pt (ITU T.81 A.4 and H.2.2).
    /// </summary>
    private void ApplyPointTransform(ReadOnlySpan<ScanComponent> scan, bool interleaved, int pointTransform)
    {
        foreach (ref readonly ScanComponent c in scan)
        {
            LosslessJpegComponent component = c.Component;
            int width = interleaved ? component.PaddedWidth : component.Width;
            int height = interleaved ? this.frame.McusPerColumn * component.VerticalSamplingFactor : component.Height;

            for (int y = 0; y < height; y++)
            {
                Span<ushort> row = this.frame.GetMcuRow(component.McuRowOfLine(y));
                int lineOffset = component.ColumnOffsetOfLine(component.LineInMcu(y));
                for (int x = 0; x < width; x++)
                {
                    ref ushort sample = ref row[component.SampleColumn(x, lineOffset)];
                    sample = (ushort)(sample << pointTransform);
                }
            }
        }
    }

    /// <summary>
    /// One line of a scan's coding units and how to predict its samples.
    /// </summary>
    private readonly struct UnitLine
    {
        public UnitLine(int unitCount, int firstMcuLine, bool intervalStart, int predictor, int initialPrediction)
        {
            this.UnitCount = unitCount;
            this.FirstMcuLine = firstMcuLine;
            this.IntervalStart = intervalStart;
            this.Predictor = predictor;
            this.InitialPrediction = initialPrediction;
        }

        /// <summary>Gets the number of coding units on the line.</summary>
        public int UnitCount { get; }

        /// <summary>Gets the line of the MCU that a single-component scan is filling, or 0.</summary>
        public int FirstMcuLine { get; }

        /// <summary>Gets a value indicating whether the line starts the scan or a restart interval.</summary>
        public bool IntervalStart { get; }

        /// <summary>Gets the predictor of the scan, from 1 to 7.</summary>
        public int Predictor { get; }

        /// <summary>Gets the prediction of the first sample of the scan or restart interval.</summary>
        public int InitialPrediction { get; }
    }

    private struct ScanComponent
    {
        public LosslessJpegComponent Component;

        public int TableIndex;

        // The samples per line and the lines that one coding unit of the scan holds: the component's
        // sampling factors when the unit is an MCU, 1 by 1 when the unit is a single sample.
        public int UnitWidth;

        public int UnitHeight;
    }
}
