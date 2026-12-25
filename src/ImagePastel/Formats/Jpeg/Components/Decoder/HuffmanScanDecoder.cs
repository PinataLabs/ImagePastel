// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.ImagePastel.IO;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// Decodes the Huffman encoded spectral scan.
/// Originally ported from <see href="https://github.com/t0rakka/mango"/>
/// with additional fixes for both performance and common encoding errors.
/// </summary>
internal class HuffmanScanDecoder : IJpegScanDecoder
{
    private readonly BufferedReadStream stream;

    /// <summary>
    /// <see cref="JpegFrame"/> instance containing decoding-related information.
    /// </summary>
    private JpegFrame frame;

    /// <summary>
    /// Shortcut for <see cref="frame"/>.Components.
    /// </summary>
    private JpegComponent[] components;

    /// <summary>
    /// Number of component in the current scan.
    /// </summary>
    private int scanComponentCount;

    /// <summary>
    /// The reset interval determined by RST markers.
    /// </summary>
    private int restartInterval;

    /// <summary>
    /// How many mcu's are left to do.
    /// </summary>
    private int todo;

    /// <summary>
    /// The End-Of-Block countdown for ending the sequence prematurely when the remaining coefficients are zero.
    /// </summary>
    private int eobrun;

    private long masksRead;

    /// <summary>
    /// The DC Huffman tables.
    /// </summary>
    private readonly HuffmanTable[] dcHuffmanTables;

    /// <summary>
    /// The AC Huffman tables
    /// </summary>
    private readonly HuffmanTable[] acHuffmanTables;

    private HuffmanScanBuffer scanBuffer;

    private readonly SpectralConverter spectralConverter;

    private readonly CancellationToken cancellationToken;

    /// <summary>
    /// Initializes a new instance of the <see cref="HuffmanScanDecoder"/> class.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="converter">Spectral to pixel converter.</param>
    /// <param name="cancellationToken">The token to monitor cancellation.</param>
    public HuffmanScanDecoder(
        BufferedReadStream stream,
        SpectralConverter converter,
        CancellationToken cancellationToken)
    {
        this.stream = stream;
        this.spectralConverter = converter;
        this.cancellationToken = cancellationToken;

        // TODO: this is actually a variable value depending on component count
        const int maxTables = 4;
        this.dcHuffmanTables = new HuffmanTable[maxTables];
        this.acHuffmanTables = new HuffmanTable[maxTables];
    }

    /// <inheritdoc/>
    public JpegFrameTypes AcceptedFrameTypes => JpegFrameTypes.Dct;

    /// <summary>
    /// Sets reset interval determined by RST markers.
    /// </summary>
    public int ResetInterval
    {
        set => this.restartInterval = value;
    }

    /// <summary>
    /// Gets how many blocks the scans of whole images have read or written so far, which is what their time depends on.
    /// </summary>
    internal long BlockVisits { get; private set; }

    /// <summary>
    /// Gets how many masks the scans have read so far to find the blocks to visit.
    /// </summary>
    internal long MasksRead => this.masksRead;

    // The spectral selection start.
    public int SpectralStart { get; set; }

    // The spectral selection end.
    public int SpectralEnd { get; set; }

    // The successive approximation high bit end.
    public int SuccessiveHigh { get; set; }

    // The successive approximation low bit end.
    public int SuccessiveLow { get; set; }

    /// <summary>
    /// Decodes the entropy coded data.
    /// </summary>
    /// <param name="scanComponentCount">Component count in the current scan.</param>
    public void ParseEntropyCodedData(int scanComponentCount)
    {
        this.cancellationToken.ThrowIfCancellationRequested();

        this.scanComponentCount = scanComponentCount;

        this.scanBuffer = new HuffmanScanBuffer(this.stream);

        // Each scan starts a new restart interval, even when the previous one ended inside an interval.
        this.todo = this.restartInterval;
        this.Reset();

        bool fullScan = this.frame.Progressive || this.frame.MultiScan;
        this.frame.AllocateComponents(fullScan);

        if (this.frame.Progressive)
        {
            this.CheckProgressiveData();
        }

        if (fullScan)
        {
            this.ParseScanOfWholeImage();
        }
        else
        {
            this.ParseBaselineData();
        }

        if (this.scanBuffer.HasBadMarker())
        {
            this.stream.Position = this.scanBuffer.MarkerPosition;
        }
    }

    public void InjectFrameData(JpegFrame frame, IRawJpegData jpegData)
    {
        this.frame = frame;
        this.components = frame.Components;

        this.spectralConverter.InjectFrameData(frame, jpegData);
    }

    /// <summary>
    /// Decodes the only scan of a sequential frame, which converts each MCU row before it decodes the next.
    /// </summary>
    private void ParseBaselineData()
    {
        if (this.frame.ComponentCount == 1)
        {
            this.ParseBaselineDataSingleComponent();
        }
        else
        {
            this.ParseBaselineDataInterleaved();
        }

        this.spectralConverter.CommitConversion();
    }

    private void ParseBaselineDataInterleaved()
    {
        int mcu = 0;
        int mcusPerColumn = this.frame.McusPerColumn;
        int mcusPerLine = this.frame.McusPerLine;
        ref HuffmanScanBuffer buffer = ref this.scanBuffer;

        for (int j = 0; j < mcusPerColumn; j++)
        {
            this.cancellationToken.ThrowIfCancellationRequested();

            // decode from binary to spectral
            for (int i = 0; i < mcusPerLine; i++)
            {
                // Scan an interleaved mcu... process components in order
                int mcuCol = mcu % mcusPerLine;
                for (int k = 0; k < this.scanComponentCount; k++)
                {
                    int order = this.frame.ComponentOrder[k];
                    JpegComponent component = this.components[order];

                    ref HuffmanTable dcHuffmanTable = ref this.dcHuffmanTables[component.DCHuffmanTableId];
                    ref HuffmanTable acHuffmanTable = ref this.acHuffmanTables[component.ACHuffmanTableId];

                    int h = component.HorizontalSamplingFactor;
                    int v = component.VerticalSamplingFactor;

                    // Scan out an mcu's worth of this component; that's just determined
                    // by the basic H and V specified for the component
                    for (int y = 0; y < v; y++)
                    {
                        Span<Block8x8> blockSpan = component.SpectralBlocks.DangerousGetRowSpan(y);
                        ref Block8x8 blockRef = ref MemoryMarshal.GetReference(blockSpan);

                        for (int x = 0; x < h; x++)
                        {
                            if (buffer.IsExhausted)
                            {
                                if (this.FindRestartAfterData())
                                {
                                    continue;
                                }

                                // It is very likely that some spectral data was decoded before we've encountered 'end of scan'
                                // so we need to decode what's left and return (or maybe throw?)
                                this.spectralConverter.ConvertStrideBaseline();
                                return;
                            }

                            int blockCol = (mcuCol * h) + x;

                            this.DecodeBlockBaseline(
                                component,
                                ref Unsafe.Add(ref blockRef, blockCol),
                                ref dcHuffmanTable,
                                ref acHuffmanTable);
                        }
                    }
                }

                // After all interleaved components, that's an interleaved MCU,
                // so now count down the restart interval
                mcu++;
                this.HandleRestart();
            }

            // Convert from spectral to actual pixels via given converter
            this.spectralConverter.ConvertStrideBaseline();
        }
    }

    private void ParseBaselineDataSingleComponent()
    {
        JpegComponent component = this.frame.Components[0];
        int mcuLines = this.frame.McusPerColumn;
        int w = component.WidthInBlocks;
        int h = component.SamplingFactors.Height;
        ref HuffmanTable dcHuffmanTable = ref this.dcHuffmanTables[component.DCHuffmanTableId];
        ref HuffmanTable acHuffmanTable = ref this.acHuffmanTables[component.ACHuffmanTableId];

        ref HuffmanScanBuffer buffer = ref this.scanBuffer;

        for (int i = 0; i < mcuLines; i++)
        {
            this.cancellationToken.ThrowIfCancellationRequested();

            // decode from binary to spectral
            for (int j = 0; j < h; j++)
            {
                Span<Block8x8> blockSpan = component.SpectralBlocks.DangerousGetRowSpan(j);
                ref Block8x8 blockRef = ref MemoryMarshal.GetReference(blockSpan);

                for (int k = 0; k < w; k++)
                {
                    if (!buffer.IsExhausted)
                    {
                        this.DecodeBlockBaseline(
                            component,
                            ref Unsafe.Add(ref blockRef, k),
                            ref dcHuffmanTable,
                            ref acHuffmanTable);
                    }
                    else if (!this.FindRestartAfterData())
                    {
                        // It is very likely that some spectral data was decoded before we've encountered 'end of scan'
                        // so we need to decode what's left and return (or maybe throw?)
                        this.spectralConverter.ConvertStrideBaseline();
                        return;
                    }

                    this.HandleRestart();
                }
            }

            // Convert from spectral to actual pixels via given converter
            this.spectralConverter.ConvertStrideBaseline();
        }
    }

    private void CheckProgressiveData()
    {
        // Validate successive scan parameters.
        // Logic has been adapted from libjpeg.
        // See Table B.3 – Scan header parameter size and values. itu-t81.pdf
        bool invalid = false;
        if (this.SpectralStart == 0)
        {
            if (this.SpectralEnd != 0)
            {
                invalid = true;
            }
        }
        else
        {
            // Need not check Ss/Se < 0 since they came from unsigned bytes.
            if (this.SpectralEnd < this.SpectralStart || this.SpectralEnd > 63)
            {
                invalid = true;
            }

            // AC scans may have only one component.
            if (this.scanComponentCount != 1)
            {
                invalid = true;
            }
        }

        if (this.SuccessiveHigh != 0)
        {
            // Successive approximation refinement scan: must have Al = Ah-1.
            if (this.SuccessiveHigh - 1 != this.SuccessiveLow)
            {
                invalid = true;
            }
        }

        // TODO: How does this affect 12bit jpegs.
        // According to libjpeg the range covers 8bit only?
        if (this.SuccessiveLow > 13)
        {
            invalid = true;
        }

        if (invalid)
        {
            JpegThrowHelper.ThrowBadProgressiveScan(this.SpectralStart, this.SpectralEnd, this.SuccessiveHigh, this.SuccessiveLow);
        }
    }

    /// <summary>
    /// Decodes a scan into buffers that hold the whole image. A frame can have any number of these scans, and each can
    /// be a few bytes long, so the time a scan takes must depend on its data and not on the size of the frame.
    /// </summary>
    private void ParseScanOfWholeImage()
    {
        if (this.frame.Progressive && this.SpectralStart != 0)
        {
            if (this.SuccessiveHigh == 0)
            {
                this.ParseProgressiveDataAC();
            }
            else
            {
                this.ParseProgressiveDataACRefined();
            }
        }
        else if (!this.HasNoTables() || !this.TryParseScanWithoutTables())
        {
            if (this.scanComponentCount == 1)
            {
                this.ParseDataNonInterleaved();
            }
            else
            {
                this.ParseDataInterleaved();
            }
        }
    }

    /// <summary>
    /// Whether every symbol of a scan with DC coefficients uses a table that no DHT segment has defined, so that the
    /// scan takes no bits from its data.
    /// </summary>
    private bool HasNoTables()
    {
        if (this.frame.Progressive && this.SuccessiveHigh != 0)
        {
            // This scan has one plain bit per block.
            return false;
        }

        for (int k = 0; k < this.scanComponentCount; k++)
        {
            JpegComponent component = this.components[this.frame.ComponentOrder[k]];
            if (this.dcHuffmanTables[component.DCHuffmanTableId].IsDefined
                || (!this.frame.Progressive && this.acHuffmanTables[component.ACHuffmanTableId].IsDefined))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Decodes a scan for which <see cref="HasNoTables"/> holds. It gives every block a DC coefficient of 0.
    /// </summary>
    /// <returns>
    /// False when the file ends with this scan. The end of the file can stop the scan early, so it must be decoded
    /// block by block, which happens for one scan of a file at most.
    /// </returns>
    private bool TryParseScanWithoutTables()
    {
        long start = this.stream.Position;
        do
        {
            if (!this.scanBuffer.FindNextMarker() || this.stream.Position >= this.stream.Length)
            {
                this.stream.Position = start;
                this.scanBuffer.Reset();
                return false;
            }
        }
        while (this.scanBuffer.HasRestartMarker() || this.scanBuffer.HasReservedMarker());

        for (int k = 0; k < this.scanComponentCount; k++)
        {
            JpegComponent component = this.components[this.frame.ComponentOrder[k]];
            CoefficientMap map = component.GetCoefficientMap();
            int width = component.WidthInBlocks;
            int count = width * component.HeightInBlocks;
            for (int index = map.FindNext(0, count, CoefficientMap.DC, ref this.masksRead); index < count; index = map.FindNext(index + 1, count, CoefficientMap.DC, ref this.masksRead))
            {
                this.BlockVisits++;
                int row = Math.DivRem(index, width, out int column);
                component.SpectralBlocks.DangerousGetRowSpan(row)[column][0] = 0;
                map[index] &= ~CoefficientMap.DC;
            }
        }

        return true;
    }

    private void ParseDataInterleaved()
    {
        int mcusPerLine = this.frame.McusPerLine;
        int count = mcusPerLine * this.frame.McusPerColumn;

        for (int mcu = 0; mcu < count;)
        {
            this.cancellationToken.ThrowIfCancellationRequested();

            int mcuRow = Math.DivRem(mcu, mcusPerLine, out int start);
            int column = start;
            while (column < mcusPerLine && this.TryDecodeMcu(mcuRow, column))
            {
                column++;
                this.HandleRestart();
            }

            // The MCU that the data ended in can have some of its blocks.
            this.MarkWrittenDC(mcuRow, start, Math.Min(column + 1, mcusPerLine));
            mcu += column - start;

            if (column < mcusPerLine)
            {
                if (!this.FindRestartAfterData())
                {
                    return;
                }

                mcu += this.SkipInterval(count - mcu);
            }
        }
    }

    /// <summary>
    /// Marks the DC coefficients of the interleaved MCUs from <paramref name="start"/> up to <paramref name="end"/> in a row.
    /// </summary>
    private void MarkWrittenDC(int mcuRow, int start, int end)
    {
        for (int k = 0; k < this.scanComponentCount; k++)
        {
            JpegComponent component = this.components[this.frame.ComponentOrder[k]];
            CoefficientMap written = component.GetCoefficientMap();
            int width = component.WidthInBlocks;
            int firstColumn = start * component.HorizontalSamplingFactor;
            int endColumn = Math.Min(end * component.HorizontalSamplingFactor, width);
            int firstRow = mcuRow * component.VerticalSamplingFactor;
            int endRow = Math.Min(firstRow + component.VerticalSamplingFactor, component.HeightInBlocks);
            for (int row = firstRow; row < endRow; row++)
            {
                written.Mark((row * width) + firstColumn, (row * width) + endColumn, CoefficientMap.DC);
                this.BlockVisits += endColumn - firstColumn;
            }
        }
    }

    /// <summary>
    /// Decodes the blocks of an interleaved MCU.
    /// </summary>
    /// <returns>False when the data ended before the last block, which leaves the rest of the blocks as they are.</returns>
    private bool TryDecodeMcu(int mcuRow, int mcuColumn)
    {
        ref HuffmanScanBuffer buffer = ref this.scanBuffer;
        bool progressive = this.frame.Progressive;

        for (int k = 0; k < this.scanComponentCount; k++)
        {
            JpegComponent component = this.components[this.frame.ComponentOrder[k]];
            ref HuffmanTable dcHuffmanTable = ref this.dcHuffmanTables[component.DCHuffmanTableId];
            ref HuffmanTable acHuffmanTable = ref this.acHuffmanTables[component.ACHuffmanTableId];

            int h = component.HorizontalSamplingFactor;
            int v = component.VerticalSamplingFactor;

            // Scan out an mcu's worth of this component; that's just determined
            // by the basic H and V specified for the component
            for (int y = 0; y < v; y++)
            {
                Span<Block8x8> rowSpan = component.SpectralBlocks.DangerousGetRowSpan((mcuRow * v) + y);
                ref Block8x8 rowRef = ref MemoryMarshal.GetReference(rowSpan);

                for (int x = 0; x < h; x++)
                {
                    if (buffer.IsExhausted)
                    {
                        return false;
                    }

                    ref Block8x8 block = ref Unsafe.Add(ref rowRef, (mcuColumn * h) + x);
                    if (progressive)
                    {
                        this.DecodeBlockProgressiveDC(component, ref block, ref dcHuffmanTable);
                    }
                    else
                    {
                        this.DecodeBlockBaseline(component, ref block, ref dcHuffmanTable, ref acHuffmanTable);
                    }
                }
            }
        }

        return true;
    }

    private void ParseDataNonInterleaved()
    {
        JpegComponent component = this.components[this.frame.ComponentOrder[0]];
        ref HuffmanTable dcHuffmanTable = ref this.dcHuffmanTables[component.DCHuffmanTableId];
        ref HuffmanTable acHuffmanTable = ref this.acHuffmanTables[component.ACHuffmanTableId];
        ref HuffmanScanBuffer buffer = ref this.scanBuffer;
        CoefficientMap written = component.GetCoefficientMap();
        bool progressive = this.frame.Progressive;

        int width = component.WidthInBlocks;
        int count = width * component.HeightInBlocks;
        for (int index = 0; index < count;)
        {
            this.cancellationToken.ThrowIfCancellationRequested();

            int row = Math.DivRem(index, width, out int start);
            int column = start;
            ref Block8x8 rowRef = ref MemoryMarshal.GetReference(component.SpectralBlocks.DangerousGetRowSpan(row));

            for (; column < width && !buffer.IsExhausted; column++)
            {
                ref Block8x8 block = ref Unsafe.Add(ref rowRef, column);
                if (progressive)
                {
                    this.DecodeBlockProgressiveDC(component, ref block, ref dcHuffmanTable);
                }
                else
                {
                    this.DecodeBlockBaseline(component, ref block, ref dcHuffmanTable, ref acHuffmanTable);
                }

                this.HandleRestart();
            }

            int decoded = column - start;
            written.Mark(index, index + decoded, CoefficientMap.DC);
            this.BlockVisits += decoded;
            index += decoded;

            if (column < width)
            {
                if (!this.FindRestartAfterData())
                {
                    return;
                }

                index += this.SkipInterval(count - index);
            }
        }
    }

    private void ParseProgressiveDataAC()
    {
        JpegComponent component = this.components[this.frame.ComponentOrder[0]];
        ref HuffmanTable acHuffmanTable = ref this.acHuffmanTables[component.ACHuffmanTableId];
        if (!acHuffmanTable.IsDefined)
        {
            // Every block is an end of band, so nothing changes.
            return;
        }

        ref HuffmanScanBuffer buffer = ref this.scanBuffer;
        CoefficientMap map = component.GetCoefficientMap();
        int width = component.WidthInBlocks;
        int count = width * component.HeightInBlocks;
        for (int index = 0; index < count;)
        {
            this.cancellationToken.ThrowIfCancellationRequested();

            int row = Math.DivRem(index, width, out int start);
            int rowStart = index - start;
            ref Block8x8 rowRef = ref MemoryMarshal.GetReference(component.SpectralBlocks.DangerousGetRowSpan(row));

            while (index < rowStart + width)
            {
                int first = index;
                for (; index < rowStart + width && this.eobrun == 0 && !buffer.IsExhausted; index++)
                {
                    this.DecodeBlockProgressiveAC(ref Unsafe.Add(ref rowRef, index - rowStart), ref acHuffmanTable);
                    this.HandleRestart();
                }

                // Which of the coefficients are not zero is left to the refinement scans, if there are any.
                map.Mark(first, index, CoefficientMap.AC);
                this.BlockVisits += index - first;

                if (buffer.IsExhausted)
                {
                    if (!this.FindRestartAfterData())
                    {
                        return;
                    }

                    index += this.SkipInterval(count - index);
                }
                else if (this.eobrun > 0)
                {
                    // An end-of-band run changes no block.
                    int run = this.LimitToInterval(Math.Min(this.eobrun, count - index));
                    this.eobrun -= run;
                    index += run;
                    this.HandleRestart(run);
                }
            }
        }
    }

    private void ParseProgressiveDataACRefined()
    {
        JpegComponent component = this.components[this.frame.ComponentOrder[0]];
        ref HuffmanTable acHuffmanTable = ref this.acHuffmanTables[component.ACHuffmanTableId];
        ref HuffmanScanBuffer buffer = ref this.scanBuffer;
        CoefficientMap map = component.GetCoefficientMap();
        ulong band = (ulong.MaxValue << this.SpectralStart) & (ulong.MaxValue >> (63 - this.SpectralEnd));
        bool hasTable = acHuffmanTable.IsDefined;

        // The next block with a coefficient in the band, for a scan without a table. A restart interval can end long
        // before that block, so it is kept until the scan has passed it.
        int next = -1;

        int width = component.WidthInBlocks;
        int count = width * component.HeightInBlocks;
        for (int index = 0; index < count;)
        {
            this.cancellationToken.ThrowIfCancellationRequested();

            int row = Math.DivRem(index, width, out int start);
            int rowStart = index - start;
            ref Block8x8 rowRef = ref MemoryMarshal.GetReference(component.SpectralBlocks.DangerousGetRowSpan(row));

            while (index < rowStart + width)
            {
                if (buffer.IsExhausted)
                {
                    if (!this.FindRestartAfterData())
                    {
                        return;
                    }

                    index += this.SkipInterval(count - index);
                    continue;
                }

                if (!hasTable)
                {
                    if (next < index)
                    {
                        next = map.FindNext(index, count, band, ref this.masksRead);
                    }

                    if (next == count)
                    {
                        return;
                    }

                    if (next > index)
                    {
                        index += this.SkipWithoutTable(next - index);
                        continue;
                    }
                }
                else if (this.eobrun > 0)
                {
                    // An end-of-band run has a bit for each coefficient that is not zero already, and no others.
                    int run = this.LimitToInterval(Math.Min(this.eobrun, count - index));
                    int skipped = map.FindNext(index, index + run, band, ref this.masksRead) - index;
                    if (skipped > 0)
                    {
                        this.eobrun -= skipped;
                        index += skipped;
                        this.HandleRestart(skipped);
                        continue;
                    }
                }

                ref Block8x8 block = ref Unsafe.Add(ref rowRef, index - rowStart);
                ulong nonZero = map[index];
                if (nonZero >= CoefficientMap.AC)
                {
                    // A first scan has set all the bits, or no coefficient is zero.
                    nonZero = GetNonZeroCoefficients(ref block);
                }

                map[index] = this.DecodeBlockProgressiveACRefined(ref block, ref acHuffmanTable, nonZero);
                this.BlockVisits++;
                index++;
                this.HandleRestart();
            }
        }
    }

    /// <summary>
    /// Steps over blocks that a refinement scan without a Huffman table does not change. The scan takes a bit for each
    /// coefficient that is not zero already, and no others.
    /// </summary>
    /// <returns>The number of blocks.</returns>
    private int SkipWithoutTable(int unchangedBlocks)
    {
        // Decoding a symbol fills the buffer, even when it takes no bits.
        this.scanBuffer.CheckBits();

        // The data can end here, and the next block then ends the scan or the interval.
        int skipped = this.scanBuffer.IsExhausted ? 1 : this.LimitToInterval(unchangedBlocks);
        int intervals = 0;
        if (this.restartInterval > 0
            && this.scanBuffer.HasBadMarker()
            && !this.scanBuffer.HasReservedMarker()
            && !this.scanBuffer.HasReadPastData
            && this.stream.Position < this.stream.Length)
        {
            // HandleRestart starts every next interval at this same marker, so they all pass like this one.
            intervals = (unchangedBlocks - skipped) / this.restartInterval;
        }

        this.HandleRestart(skipped);
        return skipped + (intervals * this.restartInterval);
    }

    private void DecodeBlockBaseline(
        JpegComponent component,
        ref Block8x8 block,
        ref HuffmanTable dcTable,
        ref HuffmanTable acTable)
    {
        ref short blockDataRef = ref Unsafe.As<Block8x8, short>(ref block);
        ref HuffmanScanBuffer buffer = ref this.scanBuffer;

        // DC
        int t = buffer.DecodeHuffman(ref dcTable);
        if (t != 0)
        {
            t = buffer.Receive(t);
        }

        t += component.DcPredictor;
        component.DcPredictor = t;
        blockDataRef = (short)t;

        // AC
        for (int i = 1; i < 64;)
        {
            int s = buffer.DecodeHuffman(ref acTable);

            int r = s >> 4;
            s &= 15;

            if (s != 0)
            {
                i += r;
                s = buffer.Receive(s);
                Unsafe.Add(ref blockDataRef, ZigZag.TransposingOrder[i++]) = (short)s;
            }
            else
            {
                if (r == 0)
                {
                    break;
                }

                i += 16;
            }
        }
    }

    private void DecodeBlockProgressiveDC(JpegComponent component, ref Block8x8 block, ref HuffmanTable dcTable)
    {
        ref short blockDataRef = ref Unsafe.As<Block8x8, short>(ref block);
        ref HuffmanScanBuffer buffer = ref this.scanBuffer;

        if (this.SuccessiveHigh == 0)
        {
            // First scan for DC coefficient, must be first
            int s = buffer.DecodeHuffman(ref dcTable);
            if (s != 0)
            {
                s = buffer.Receive(s);
            }

            s += component.DcPredictor;
            component.DcPredictor = s;
            blockDataRef = (short)(s << this.SuccessiveLow);
        }
        else
        {
            // Refinement scan for DC coefficient
            buffer.CheckBits();
            blockDataRef |= (short)(buffer.GetBits(1) << this.SuccessiveLow);
        }
    }

    /// <summary>
    /// Decodes a block of the first scan of an AC band (either spectral selection, or first pass of successive
    /// approximation) that is not part of an end-of-band run.
    /// </summary>
    private void DecodeBlockProgressiveAC(ref Block8x8 block, ref HuffmanTable acTable)
    {
        ref short blockDataRef = ref Unsafe.As<Block8x8, short>(ref block);
        ref HuffmanScanBuffer buffer = ref this.scanBuffer;
        int end = this.SpectralEnd;
        int low = this.SuccessiveLow;

        for (int i = this.SpectralStart; i <= end; ++i)
        {
            int s = buffer.DecodeHuffman(ref acTable);
            int r = s >> 4;
            s &= 15;

            i += r;

            if (s != 0)
            {
                s = buffer.Receive(s);
                Unsafe.Add(ref blockDataRef, ZigZag.TransposingOrder[i]) = (short)(s << low);
            }
            else
            {
                if (r != 15)
                {
                    this.eobrun = 1 << r;
                    if (r != 0)
                    {
                        buffer.CheckBits();
                        this.eobrun += buffer.GetBits(r);
                    }

                    --this.eobrun;
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Finds the coefficients of a block that are not zero, as a mask of a <see cref="CoefficientMap"/>.
    /// </summary>
    private static ulong GetNonZeroCoefficients(ref Block8x8 block)
    {
        ref short blockDataRef = ref Unsafe.As<Block8x8, short>(ref block);
        ulong nonZero = 0;
        for (int k = 63; k >= 0; k--)
        {
            // Without a branch, because the zeros of a block are hard to predict.
            int value = Unsafe.Add(ref blockDataRef, ZigZag.TransposingOrder[k]);
            nonZero = (nonZero << 1) | ((uint)(value | -value) >> 31);
        }

        return nonZero;
    }

    /// <summary>
    /// Decodes a block of a refinement scan of an AC band.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="acTable">The Huffman table.</param>
    /// <param name="nonZero">The coefficients that are not zero, as in a <see cref="CoefficientMap"/>.</param>
    /// <returns>The coefficients that are not zero after the scan.</returns>
    private ulong DecodeBlockProgressiveACRefined(ref Block8x8 block, ref HuffmanTable acTable, ulong nonZero)
    {
        ref short blockDataRef = ref Unsafe.As<Block8x8, short>(ref block);
        ref HuffmanScanBuffer buffer = ref this.scanBuffer;
        int start = this.SpectralStart;
        int end = this.SpectralEnd;

        int p1 = 1 << this.SuccessiveLow;
        int m1 = (-1) << this.SuccessiveLow;

        int k = start;

        if (this.eobrun == 0)
        {
            for (; k <= end; k++)
            {
                int s = buffer.DecodeHuffman(ref acTable);
                int r = s >> 4;
                s &= 15;

                if (s != 0)
                {
                    buffer.CheckBits();
                    if (buffer.GetBits(1) != 0)
                    {
                        s = p1;
                    }
                    else
                    {
                        s = m1;
                    }
                }
                else
                {
                    if (r != 15)
                    {
                        this.eobrun = 1 << r;

                        if (r != 0)
                        {
                            buffer.CheckBits();
                            this.eobrun += buffer.GetBits(r);
                        }

                        break;
                    }
                }

                do
                {
                    ref short coef = ref Unsafe.Add(ref blockDataRef, ZigZag.TransposingOrder[k]);
                    if (coef != 0)
                    {
                        buffer.CheckBits();
                        if (buffer.GetBits(1) != 0)
                        {
                            if ((coef & p1) == 0)
                            {
                                coef += (short)(coef >= 0 ? p1 : m1);
                            }
                        }
                    }
                    else
                    {
                        if (--r < 0)
                        {
                            break;
                        }
                    }

                    k++;
                }
                while (k <= end);

                if ((s != 0) && (k < 64))
                {
                    Unsafe.Add(ref blockDataRef, ZigZag.TransposingOrder[k]) = (short)s;
                    nonZero |= 1UL << k;
                }
            }
        }

        if (this.eobrun > 0)
        {
            for (ulong rest = (nonZero & (ulong.MaxValue >> (63 - end))) >> k; rest != 0; rest >>= 1, k++)
            {
                if ((rest & 1) == 0)
                {
                    continue;
                }

                buffer.CheckBits();
                if (buffer.GetBits(1) != 0)
                {
                    ref short coef = ref Unsafe.Add(ref blockDataRef, ZigZag.TransposingOrder[k]);
                    if ((coef & p1) == 0)
                    {
                        coef += (short)(coef >= 0 ? p1 : m1);
                    }
                }
            }

            --this.eobrun;
        }

        return nonZero;
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    private void Reset()
    {
        for (int i = 0; i < this.components.Length; i++)
        {
            this.components[i].DcPredictor = 0;
        }

        this.eobrun = 0;
        this.scanBuffer.Reset();
    }

    /// <summary>
    /// Finds the marker ending the current restart interval.
    /// </summary>
    /// <returns>False when the stream ends first.</returns>
    private bool FindIntervalEnd()
    {
        // Imperfect producers write extraneous bytes before the marker, which FindNextMarker skips. Those can include
        // FF xx pairs with a reserved code (ITU T.81 Table B.1), which cannot end a scan, so skip them too and resync
        // at the next marker, as libjpeg does.
        while (this.scanBuffer.Marker == JpegConstants.Markers.XFF || this.scanBuffer.HasReservedMarker())
        {
            if (!this.scanBuffer.FindNextMarker())
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether the scan goes on at a restart marker after its data ran out inside a restart interval. The caller then
    /// leaves the remaining blocks of the interval as they are, and <see cref="HandleRestart"/> resumes at the marker.
    /// </summary>
    private bool FindRestartAfterData()
        => this.restartInterval > 0
        && this.FindIntervalEnd()
        && this.scanBuffer.HasRestartMarker()
        && this.stream.Position < this.stream.Length;

    /// <summary>
    /// Leaves the rest of the restart interval as it is, after <see cref="FindRestartAfterData"/> found the next one.
    /// </summary>
    /// <param name="remaining">The number of MCUs from the current one to the end of the scan.</param>
    /// <returns>The number of MCUs skipped.</returns>
    private int SkipInterval(int remaining)
    {
        int skipped = this.LimitToInterval(remaining);
        this.HandleRestart(skipped);
        return skipped;
    }

    // The count is not positive when the file ended while the decoder looked for a restart marker. None follows then.
    private int LimitToInterval(int mcus) => this.restartInterval > 0 && this.todo > 0 ? Math.Min(mcus, this.todo) : mcus;

    [MethodImpl(InliningOptions.ShortMethod)]
    private bool HandleRestart(int mcus = 1)
    {
        if (this.restartInterval > 0 && (this.todo -= mcus) == 0)
        {
            if (!this.FindIntervalEnd())
            {
                return false;
            }

            this.todo = this.restartInterval;

            if (this.scanBuffer.HasRestartMarker())
            {
                this.Reset();
                return true;
            }

            if (this.scanBuffer.HasBadMarker())
            {
                if (this.scanBuffer.HasReadPastData)
                {
                    // The data already ended inside this interval, so none is left for the next one. Resuming at the
                    // marker again would never end the scan when an interval is too short to exhaust the buffer.
                    this.scanBuffer.EndData();
                    return false;
                }

                this.stream.Position = this.scanBuffer.MarkerPosition;
                this.Reset();
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Build the huffman table using code lengths and code values.
    /// </summary>
    /// <param name="tableClass">Table class.</param>
    /// <param name="index">Table index.</param>
    /// <param name="codeLengths">Code lengths.</param>
    /// <param name="values">Code values.</param>
    /// <param name="workspace">The provided spare workspace memory, can be dirty.</param>
    [MethodImpl(InliningOptions.ShortMethod)]
    public void BuildHuffmanTable(HuffmanTableClass tableClass, int index, ReadOnlySpan<byte> codeLengths, ReadOnlySpan<byte> values, Span<uint> workspace)
    {
        HuffmanTable[] tables = tableClass == HuffmanTableClass.Dc ? this.dcHuffmanTables : this.acHuffmanTables;
        tables[index] = new HuffmanTable(codeLengths, values, workspace);
    }

    /// <summary>
    /// Copies the Huffman tables and the restart interval of another decoder.
    /// </summary>
    /// <param name="source">The decoder to copy from.</param>
    public void CopyTablesFrom(HuffmanScanDecoder source)
    {
        source.dcHuffmanTables.CopyTo(this.dcHuffmanTables, 0);
        source.acHuffmanTables.CopyTo(this.acHuffmanTables, 0);
        this.restartInterval = source.restartInterval;
    }
}
