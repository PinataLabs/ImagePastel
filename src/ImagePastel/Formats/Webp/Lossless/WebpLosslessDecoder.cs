// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PinataLabs.ImagePastel.Formats.Webp.BitReader;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.PixelFormats;

namespace PinataLabs.ImagePastel.Formats.Webp.Lossless;

/// <summary>
/// Decoder for lossless webp images. This code is a port of libwebp, which can be found here: https://chromium.googlesource.com/webm/libwebp
/// </summary>
/// <remarks>
/// The lossless specification can be found here:
/// https://developers.google.com/speed/webp/docs/webp_lossless_bitstream_specification
/// </remarks>
internal sealed class WebpLosslessDecoder
{
    /// <summary>
    /// A bit reader for reading lossless webp streams.
    /// </summary>
    private readonly Vp8LBitReader bitReader;

    /// <summary>
    /// The global configuration.
    /// </summary>
    private readonly Configuration configuration;

    /// <summary>
    /// Used for allocating memory during processing operations.
    /// </summary>
    private readonly MemoryAllocator memoryAllocator;

    private static readonly int CodeToPlaneCodes = WebpLookupTables.CodeToPlane.Length;

    // Memory needed for lookup tables of one Huffman tree group. Red, blue, alpha and distance alphabets are constant (256 for red, blue and alpha, 40 for
    // distance) and lookup table sizes for them in worst case are 630 and 410 respectively. Size of green alphabet depends on color cache size and is equal
    // to 256 (green component values) + 24 (length prefix values) + color_cache_size (between 0 and 2048).
    // All values computed for 8-bit first level lookup with Mark Adler's tool:
    // http://www.hdfgroup.org/ftp/lib-external/zlib/zlib-1.2.5/examples/enough.c
    private const int FixedTableSize = (630 * 3) + 410;

    private static readonly int[] TableSize =
    {
        FixedTableSize + 654,
        FixedTableSize + 656,
        FixedTableSize + 658,
        FixedTableSize + 662,
        FixedTableSize + 670,
        FixedTableSize + 686,
        FixedTableSize + 718,
        FixedTableSize + 782,
        FixedTableSize + 912,
        FixedTableSize + 1168,
        FixedTableSize + 1680,
        FixedTableSize + 2704
    };

    private static readonly int NumCodeLengthCodes = CodeLengthCodeOrder.Length;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebpLosslessDecoder"/> class.
    /// </summary>
    /// <param name="bitReader">Bitreader to read from the stream.</param>
    /// <param name="memoryAllocator">Used for allocating memory during processing operations.</param>
    /// <param name="configuration">The configuration.</param>
    public WebpLosslessDecoder(Vp8LBitReader bitReader, MemoryAllocator memoryAllocator, Configuration configuration)
    {
        this.bitReader = bitReader;
        this.memoryAllocator = memoryAllocator;
        this.configuration = configuration;
    }

    // This uses C#'s compiler optimization to refer to assembly's static data directly.
    private static ReadOnlySpan<byte> CodeLengthCodeOrder => new byte[] { 17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

    // This uses C#'s compiler optimization to refer to assembly's static data directly.
    private static ReadOnlySpan<byte> LiteralMap => new byte[] { 0, 1, 1, 1, 0 };

    /// <summary>
    /// Decodes the image from the stream using the bitreader.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="pixels">The pixel buffer to store the decoded data.</param>
    /// <param name="width">The width of the image.</param>
    /// <param name="height">The height of the image.</param>
    public void Decode<TPixel>(Buffer2D<TPixel> pixels, int width, int height)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using (var decoder = new Vp8LDecoder(width, height))
        {
            this.DecodeImageStream(decoder, width, height, true);
            decoder.AllocatePixels(this.memoryAllocator, width * height);
            this.DecodeImageData(decoder, decoder.Pixels.Memory.Span);
            this.DecodePixelValues(decoder, pixels, width, height);
        }
    }

    public IMemoryOwner<uint> DecodeImageStream(Vp8LDecoder decoder, int xSize, int ySize, bool isLevel0)
    {
        int transformXSize = xSize;
        int transformYSize = ySize;
        int numberOfTransformsPresent = 0;
        if (isLevel0)
        {
            decoder.Transforms = new List<Vp8LTransform>(WebpConstants.MaxNumberOfTransforms);

            // Next bit indicates, if a transformation is present.
            while (this.bitReader.ReadBit())
            {
                if (numberOfTransformsPresent > WebpConstants.MaxNumberOfTransforms)
                {
                    WebpThrowHelper.ThrowImageFormatException($"The maximum number of transforms of {WebpConstants.MaxNumberOfTransforms} was exceeded");
                }

                this.ReadTransformation(transformXSize, transformYSize, decoder);
                if (decoder.Transforms[numberOfTransformsPresent].TransformType == Vp8LTransformType.ColorIndexingTransform)
                {
                    transformXSize = LosslessUtils.SubSampleSize(transformXSize, decoder.Transforms[numberOfTransformsPresent].Bits);
                }

                numberOfTransformsPresent++;
            }
        }
        else
        {
            decoder.Metadata = new Vp8LMetadata();
        }

        // Color cache.
        bool isColorCachePresent = this.bitReader.ReadBit();
        int colorCacheBits = 0;
        int colorCacheSize = 0;
        if (isColorCachePresent)
        {
            colorCacheBits = (int)this.bitReader.ReadValue(4);

            // Note: According to webpinfo color cache bits of 11 are valid, even though 10 is defined in the source code as maximum.
            // That is why 11 bits is also considered valid here.
            bool colorCacheBitsIsValid = colorCacheBits is >= 1 and <= WebpConstants.MaxColorCacheBits + 1;
            if (!colorCacheBitsIsValid)
            {
                WebpThrowHelper.ThrowImageFormatException("Invalid color cache bits found");
            }
        }

        // Read the Huffman codes (may recurse).
        this.ReadHuffmanCodes(decoder, transformXSize, transformYSize, colorCacheBits, isLevel0);
        decoder.Metadata.ColorCacheSize = colorCacheSize;

        // Finish setting up the color-cache.
        if (isColorCachePresent)
        {
            decoder.Metadata.ColorCache = new ColorCache();
            colorCacheSize = 1 << colorCacheBits;
            decoder.Metadata.ColorCacheSize = colorCacheSize;
            decoder.Metadata.ColorCache.Init(colorCacheBits);
        }
        else
        {
            // The metadata can still hold the cache of the entropy image or of a transform.
            decoder.Metadata.ColorCache = null;
            decoder.Metadata.ColorCacheSize = 0;
        }

        this.UpdateDecoder(decoder, transformXSize, transformYSize);
        if (isLevel0)
        {
            // level 0 complete.
            return null;
        }

        // Use the Huffman trees to decode the LZ77 encoded data.
        IMemoryOwner<uint> pixelData = this.memoryAllocator.Allocate<uint>(decoder.Width * decoder.Height, AllocationOptions.Clean);
        try
        {
            this.DecodeImageData(decoder, pixelData.GetSpan());
            return pixelData;
        }
        catch
        {
            pixelData.Dispose();
            throw;
        }
    }

    private void DecodePixelValues<TPixel>(Vp8LDecoder decoder, Buffer2D<TPixel> pixels, int width, int height)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Span<uint> pixelData = decoder.Pixels.GetSpan();

        // Apply reverse transformations, if any are present.
        ApplyInverseTransforms(decoder, pixelData);

        Span<byte> pixelDataAsBytes = MemoryMarshal.Cast<uint, byte>(pixelData);
        int bytesPerRow = width * 4;
        for (int y = 0; y < height; y++)
        {
            Span<byte> rowAsBytes = pixelDataAsBytes.Slice(y * bytesPerRow, bytesPerRow);
            Span<TPixel> pixelRow = pixels.DangerousGetRowSpan(y);
            PixelOperations<TPixel>.Instance.FromBgra32Bytes(
                this.configuration,
                rowAsBytes.Slice(0, bytesPerRow),
                pixelRow.Slice(0, width),
                width);
        }
    }

    public void DecodeImageData(Vp8LDecoder decoder, Span<uint> pixelData)
    {
        int lastPixel = 0;
        int width = decoder.Width;
        int height = decoder.Height;
        int row = lastPixel / width;
        int col = lastPixel % width;
        const int lenCodeLimit = WebpConstants.NumLiteralCodes + WebpConstants.NumLengthCodes;
        int colorCacheSize = decoder.Metadata.ColorCacheSize;
        ColorCache colorCache = decoder.Metadata.ColorCache;
        int colorCacheLimit = lenCodeLimit + colorCacheSize;
        int mask = decoder.Metadata.HuffmanMask;
        HTreeGroup hTreeGroup = GetHTreeGroupForPos(decoder.Metadata, col, row);

        int totalPixels = width * height;
        int decodedPixels = 0;
        int lastCached = decodedPixels;
        bool tryRun = false;
        while (decodedPixels < totalPixels)
        {
            if ((col & mask) == 0)
            {
                hTreeGroup = GetHTreeGroupForPos(decoder.Metadata, col, row);
                tryRun = this.CanDecodeRun(hTreeGroup);
            }

            this.bitReader.FillBitWindow();
            if (tryRun)
            {
                int run = this.DecodeRuns(decoder, pixelData, decodedPixels, col, row, ref lastCached);
                tryRun = run > 0 || hTreeGroup.CanUseNoBits;
                if (run > 0)
                {
                    decodedPixels += run;
                    col += run;
                    if (col >= width)
                    {
                        row += Math.DivRem(col, width, out col);
                    }

                    if ((col & mask) != 0)
                    {
                        hTreeGroup = GetHTreeGroupForPos(decoder.Metadata, col, row);
                        tryRun = this.CanDecodeRun(hTreeGroup);
                    }

                    continue;
                }
            }

            int code = (int)this.ReadSymbol(hTreeGroup.HTrees[HuffIndex.Green]);
            if (this.bitReader.IsEndOfStream())
            {
                break;
            }

            // Literal
            if (code < WebpConstants.NumLiteralCodes)
            {
                if (hTreeGroup.IsTrivialLiteral)
                {
                    pixelData[decodedPixels] = hTreeGroup.LiteralArb | ((uint)code << 8);
                }
                else
                {
                    uint red = this.ReadSymbol(hTreeGroup.HTrees[HuffIndex.Red]);
                    this.bitReader.FillBitWindow();
                    uint blue = this.ReadSymbol(hTreeGroup.HTrees[HuffIndex.Blue]);
                    uint alpha = this.ReadSymbol(hTreeGroup.HTrees[HuffIndex.Alpha]);
                    if (this.bitReader.IsEndOfStream())
                    {
                        break;
                    }

                    pixelData[decodedPixels] = (uint)(((byte)alpha << 24) | ((byte)red << 16) | ((byte)code << 8) | (byte)blue);
                }

                this.AdvanceByOne(ref col, ref row, width, colorCache, ref decodedPixels, pixelData, ref lastCached);
            }
            else if (code < lenCodeLimit)
            {
                // Backward reference is used.
                int lengthSym = code - WebpConstants.NumLiteralCodes;
                int length = this.GetCopyLength(lengthSym);
                uint distSymbol = this.ReadSymbol(hTreeGroup.HTrees[HuffIndex.Dist]);
                this.bitReader.FillBitWindow();
                int distCode = this.GetCopyDistance((int)distSymbol);
                int dist = PlaneCodeToDistance(width, distCode);
                if (this.bitReader.IsEndOfStream())
                {
                    break;
                }

                if (length > pixelData.Length - decodedPixels)
                {
                    WebpThrowHelper.ThrowInvalidImageContentException("A backward reference goes past the end of the image");
                }

                // With packed color indices the buffer is larger than the image, which must not take more pixels than it has.
                length = Math.Min(length, totalPixels - decodedPixels);
                CopyBlock(pixelData, decodedPixels, dist, length);
                decodedPixels += length;
                col += length;
                while (col >= width)
                {
                    col -= width;
                    row++;
                }

                if ((col & mask) != 0)
                {
                    hTreeGroup = GetHTreeGroupForPos(decoder.Metadata, col, row);
                    tryRun = this.CanDecodeRun(hTreeGroup);
                }

                if (colorCache != null)
                {
                    while (lastCached < decodedPixels)
                    {
                        colorCache.Insert(pixelData[lastCached]);
                        lastCached++;
                    }
                }
            }
            else if (code < colorCacheLimit)
            {
                // Color cache should be used.
                int key = code - lenCodeLimit;
                while (lastCached < decodedPixels)
                {
                    colorCache.Insert(pixelData[lastCached]);
                    lastCached++;
                }

                pixelData[decodedPixels] = colorCache.Lookup(key);
                this.AdvanceByOne(ref col, ref row, width, colorCache, ref decodedPixels, pixelData, ref lastCached);
            }
            else
            {
                WebpThrowHelper.ThrowImageFormatException("Webp parsing error");
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the same symbols can follow each other without new information from the bit stream.
    /// </summary>
    [MethodImpl(InliningOptions.ShortMethod)]
    private bool CanDecodeRun(HTreeGroup group) => group.CanUseNoBits || this.bitReader.OnlyZeroBitsLeft;

    /// <summary>
    /// Decodes symbols that repeat, each run of them in one step. Symbols repeat when they use no bits, or when only zero bits are left.
    /// This stops at the end of the row, or at a symbol that has to be decoded on its own.
    /// </summary>
    /// <typeparam name="T">The type of the pixels: <see cref="uint"/>, or <see cref="byte"/> when only the green values are decoded.</typeparam>
    /// <returns>The number of decoded pixels.</returns>
    [MethodImpl(InliningOptions.ColdPath)]
    private int DecodeRuns<T>(Vp8LDecoder decoder, Span<T> pixelData, int decodedPixels, int col, int row, ref int lastCached)
        where T : unmanaged
    {
        if (this.bitReader.IsEndOfStream())
        {
            return 0;
        }

        Vp8LMetadata metadata = decoder.Metadata;
        int bits = metadata.HuffmanSubSampleBits;
        ReadOnlySpan<uint> tiles = bits == 0
            ? default
            : metadata.HuffmanImage.GetSpan().Slice(metadata.HuffmanXSize * (row >> bits), metadata.HuffmanXSize);
        int width = decoder.Width;
        int pixelsLeft = (width * decoder.Height) - decodedPixels;
        int decoded = 0;
        while (col < width && decoded < pixelsLeft)
        {
            int tile = col >> bits;
            uint groupIndex = bits == 0 ? 0 : tiles[tile];
            HTreeGroup group = metadata.HTreeGroups[groupIndex];
            if (!this.CanDecodeRun(group) || !this.TryReadRepeatedSymbol(group, width, typeof(T) == typeof(byte), out RepeatedSymbol symbol))
            {
                break;
            }

            int pixelsInGroup = pixelsLeft - decoded;
            if (bits != 0)
            {
                do
                {
                    tile++;
                }
                while (tile < tiles.Length && tiles[tile] == groupIndex);

                pixelsInGroup = Math.Min(pixelsInGroup, Math.Min(tile << bits, width) - col);
            }

            int run = this.GetRunLength(symbol, decodedPixels + decoded, pixelsInGroup, pixelsLeft - decoded);
            if (run == 0)
            {
                break;
            }

            this.WriteRun(symbol, pixelData, decodedPixels + decoded, run, metadata.ColorCache, ref lastCached);
            decoded += run;
            col += run;
        }

        return decoded;
    }

    private void WriteRun<T>(in RepeatedSymbol symbol, Span<T> pixelData, int position, int run, ColorCache colorCache, ref int lastCached)
        where T : unmanaged
    {
        if (colorCache != null)
        {
            InsertPixels(colorCache, pixelData, lastCached, position);
        }

        if (symbol.IsBackwardReference)
        {
            CopyRun(pixelData, position, symbol.Distance, run);
        }
        else
        {
            uint literal = symbol.Code < WebpConstants.NumLiteralCodes
                ? symbol.Literal
                : colorCache.Lookup(symbol.Code - (WebpConstants.NumLiteralCodes + WebpConstants.NumLengthCodes));
            pixelData.Slice(position, run).Fill(Unsafe.As<uint, T>(ref literal));
        }

        if (colorCache != null)
        {
            // The last period of the run holds all its colors, so the pixels before it do not change the color cache.
            int period = symbol.IsBackwardReference ? Math.Min(symbol.Distance, run) : 1;
            lastCached = position + run;
            InsertPixels(colorCache, pixelData, lastCached - period, lastCached);
        }

        if (symbol.BitsUsed > 0)
        {
            this.bitReader.SkipZeroBits((long)symbol.BitsUsed * (run / symbol.Length));
        }
    }

    private static void InsertPixels<T>(ColorCache colorCache, Span<T> pixelData, int start, int end)
        where T : unmanaged
    {
        Span<uint> pixels = MemoryMarshal.Cast<T, uint>(pixelData.Slice(start, end - start));
        for (int i = 0; i < pixels.Length; i++)
        {
            colorCache.Insert(pixels[i]);
        }
    }

    /// <summary>
    /// Reads the next symbol without using its bits.
    /// </summary>
    /// <param name="group">The Huffman group.</param>
    /// <param name="width">The width of the image.</param>
    /// <param name="onlyGreen">Whether literals only have a green value, in the lowest byte.</param>
    /// <param name="symbol">The symbol.</param>
    /// <returns><see langword="true"/> if the same symbol follows for as long as the Huffman group is the same.</returns>
    private bool TryReadRepeatedSymbol(HTreeGroup group, int width, bool onlyGreen, out RepeatedSymbol symbol)
    {
        if (group.IsTrivialCode)
        {
            symbol = new RepeatedSymbol(0, onlyGreen ? group.LiteralArb >> 8 : group.LiteralArb, 1, 0, 0);
            return true;
        }

        bool onlyZeroBitsLeft = this.bitReader.OnlyZeroBitsLeft;
        ulong bits = onlyZeroBitsLeft ? 0 : this.bitReader.PrefetchBits();
        int bitsUsed = 0;
        int code = (int)PeekSymbol(group.HTrees[HuffIndex.Green], bits, ref bitsUsed);
        uint literal = 0;
        int length = 1;
        int distance = 0;
        if (code < WebpConstants.NumLiteralCodes)
        {
            literal = onlyGreen ? (uint)code : (uint)code << 8;
            if (!onlyGreen && (bitsUsed == 0 || onlyZeroBitsLeft))
            {
                uint red = PeekSymbol(group.HTrees[HuffIndex.Red], bits, ref bitsUsed);
                uint blue = PeekSymbol(group.HTrees[HuffIndex.Blue], bits, ref bitsUsed);
                uint alpha = PeekSymbol(group.HTrees[HuffIndex.Alpha], bits, ref bitsUsed);
                literal |= (alpha << 24) | (red << 16) | blue;
            }
        }
        else if (code < WebpConstants.NumLiteralCodes + WebpConstants.NumLengthCodes)
        {
            length = PeekZeroExtraBits(code - WebpConstants.NumLiteralCodes, ref bitsUsed);
            int distanceSymbol = (int)PeekSymbol(group.HTrees[HuffIndex.Dist], bits, ref bitsUsed);
            distance = PlaneCodeToDistance(width, PeekZeroExtraBits(distanceSymbol, ref bitsUsed));
        }

        symbol = new RepeatedSymbol(code, literal, length, distance, bitsUsed);
        return bitsUsed == 0 || onlyZeroBitsLeft;
    }

    /// <summary>
    /// Gets the number of pixels that a repeated symbol covers. Zero when the next symbol has to be decoded on its own.
    /// </summary>
    private int GetRunLength(in RepeatedSymbol symbol, int position, int pixelsInGroup, int pixelsLeft)
    {
        if (symbol.Distance > position)
        {
            return 0;
        }

        if (symbol.Length == 1 && symbol.BitsUsed == 0)
        {
            return pixelsInGroup;
        }

        // The last backward reference can go over the end of the group, but not over the end of the image.
        int symbols = Math.Min((pixelsInGroup + symbol.Length - 1) / symbol.Length, pixelsLeft / symbol.Length);
        if (symbol.BitsUsed > 0)
        {
            symbols = (int)Math.Min(symbols, this.bitReader.SafeZeroBits / symbol.BitsUsed);
        }

        return symbols * symbol.Length;
    }

    private static uint PeekSymbol(HuffmanCode[] table, ulong bits, ref int bitsUsed)
    {
        // The bits after the used ones only matter when they are all zero.
        int index = (int)(bits & HuffmanUtils.HuffmanTableMask);
        HuffmanCode code = table[index];
        if (code.BitsUsed > HuffmanUtils.HuffmanTableBits)
        {
            bitsUsed += HuffmanUtils.HuffmanTableBits;
            code = table[index + (int)code.Value];
        }

        bitsUsed += code.BitsUsed;
        return code.Value;
    }

    private static int PeekZeroExtraBits(int symbol, ref int bitsUsed)
    {
        if (symbol < 4)
        {
            return symbol + 1;
        }

        int extraBits = (symbol - 2) >> 1;
        bitsUsed += extraBits;
        return ((2 + (symbol & 1)) << extraBits) + 1;
    }

    private void AdvanceByOne(ref int col, ref int row, int width, ColorCache colorCache, ref int decodedPixels, Span<uint> pixelData, ref int lastCached)
    {
        col++;
        decodedPixels++;
        if (col >= width)
        {
            col = 0;
            row++;

            if (colorCache != null)
            {
                while (lastCached < decodedPixels)
                {
                    colorCache.Insert(pixelData[lastCached]);
                    lastCached++;
                }
            }
        }
    }

    private void ReadHuffmanCodes(Vp8LDecoder decoder, int xSize, int ySize, int colorCacheBits, bool allowRecursion)
    {
        int maxAlphabetSize = 0;
        int numHTreeGroups = 1;
        int numHTreeGroupsMax = 1;
        int[] usedGroups = null;

        // If the next bit is zero, there is only one meta Huffman code used everywhere in the image. No more data is stored.
        // If this bit is one, the image uses multiple meta Huffman codes. These meta Huffman codes are stored as an entropy image.
        if (allowRecursion && this.bitReader.ReadBit())
        {
            // Use meta Huffman codes.
            int huffmanPrecision = (int)(this.bitReader.ReadValue(3) + 2);
            int huffmanXSize = LosslessUtils.SubSampleSize(xSize, huffmanPrecision);
            int huffmanYSize = LosslessUtils.SubSampleSize(ySize, huffmanPrecision);
            int huffmanPixels = huffmanXSize * huffmanYSize;

            IMemoryOwner<uint> huffmanImage = this.DecodeImageStream(decoder, huffmanXSize, huffmanYSize, false);
            Span<uint> huffmanImageSpan = huffmanImage.GetSpan();
            decoder.Metadata.HuffmanSubSampleBits = huffmanPrecision;

            usedGroups = NumberUsedGroups(huffmanImageSpan.Slice(0, huffmanPixels), out numHTreeGroups);
            numHTreeGroupsMax = usedGroups.Length;
            decoder.Metadata.HuffmanImage = huffmanImage;
        }

        // Find maximum alphabet size for the hTree group.
        for (int j = 0; j < WebpConstants.HuffmanCodesPerMetaCode; j++)
        {
            int alphabetSize = WebpConstants.AlphabetSize[j];
            if (j == 0 && colorCacheBits > 0)
            {
                alphabetSize += 1 << colorCacheBits;
            }

            if (maxAlphabetSize < alphabetSize)
            {
                maxAlphabetSize = alphabetSize;
            }
        }

        var hTreeGroups = new HTreeGroup[numHTreeGroups];
        Span<HuffmanCode> huffmanTable = new HuffmanCode[TableSize[colorCacheBits]];
        var singleSymbolTables = new HuffmanCode[maxAlphabetSize][];
        int[] codeLengths = new int[maxAlphabetSize];
        int[] sortedSymbols = new int[maxAlphabetSize];

        // After the end of the data the same bits repeat, so the same position in them gives the same group.
        (HTreeGroup Group, int BitCount)[] repeatedGroups = null;
        for (int i = 0; i < numHTreeGroupsMax; i++)
        {
            // The codes of a group that the entropy image does not use still have to be read, but not kept.
            bool isUsed = usedGroups == null || usedGroups[i] != 0;
            HTreeGroup hTreeGroup;
            if (this.bitReader.RepeatsLastBits)
            {
                repeatedGroups ??= new (HTreeGroup Group, int BitCount)[Vp8LBitReader.RepeatedBitCount];
                int start = this.bitReader.BitPosition;
                ref (HTreeGroup Group, int BitCount) repeated = ref repeatedGroups[start % Vp8LBitReader.RepeatedBitCount];
                if (repeated.Group == null)
                {
                    repeated.Group = this.ReadHTreeGroup(colorCacheBits, true, huffmanTable, singleSymbolTables, codeLengths, sortedSymbols);
                    repeated.BitCount = this.bitReader.BitPosition - start;
                }
                else
                {
                    this.bitReader.AdvanceBitPosition(repeated.BitCount);
                }

                hTreeGroup = repeated.Group;
            }
            else
            {
                hTreeGroup = this.ReadHTreeGroup(colorCacheBits, isUsed, huffmanTable, singleSymbolTables, codeLengths, sortedSymbols);
            }

            if (isUsed)
            {
                hTreeGroups[usedGroups == null ? i : usedGroups[i] - 1] = hTreeGroup;
            }
        }

        decoder.Metadata.NumHTreeGroups = numHTreeGroups;
        decoder.Metadata.HTreeGroups = hTreeGroups;
    }

    /// <summary>
    /// Reads the Huffman codes of a group.
    /// </summary>
    /// <returns>The group, or <see langword="null"/> if it does not have to be kept.</returns>
    private HTreeGroup ReadHTreeGroup(
        int colorCacheBits,
        bool keep,
        Span<HuffmanCode> huffmanTable,
        HuffmanCode[][] singleSymbolTables,
        int[] codeLengths,
        int[] sortedSymbols)
    {
        HuffmanCode[][] hTrees = keep ? new HuffmanCode[WebpConstants.HuffmanCodesPerMetaCode][] : null;
        int totalSize = 0;
        bool isTrivialLiteral = true;
        for (int j = 0; j < WebpConstants.HuffmanCodesPerMetaCode; j++)
        {
            int alphabetSize = WebpConstants.AlphabetSize[j];
            if (j == 0 && colorCacheBits > 0)
            {
                alphabetSize += 1 << colorCacheBits;
            }

            int size = this.ReadHuffmanCode(alphabetSize, codeLengths, sortedSymbols, huffmanTable);
            if (size == 0)
            {
                WebpThrowHelper.ThrowImageFormatException("Huffman table size is zero");
            }

            HuffmanCode huffTableZero = huffmanTable[0];
            if (keep)
            {
                // A code without bits has a single symbol, so its table can be shared.
                hTrees[j] = huffTableZero.BitsUsed == 0
                    ? singleSymbolTables[huffTableZero.Value] ??= huffmanTable.Slice(0, size).ToArray()
                    : huffmanTable.Slice(0, size).ToArray();
            }

            if (isTrivialLiteral && LiteralMap[j] == 1)
            {
                isTrivialLiteral = huffTableZero.BitsUsed == 0;
            }

            totalSize += huffTableZero.BitsUsed;

            // An incomplete code does not fill its table, and the next code expects zeros there.
            huffmanTable.Slice(0, size).Clear();
        }

        if (!keep)
        {
            return null;
        }

        var hTreeGroup = new HTreeGroup(hTrees) { IsTrivialLiteral = isTrivialLiteral };
        if (isTrivialLiteral)
        {
            uint red = hTreeGroup.HTrees[HuffIndex.Red][0].Value;
            uint blue = hTreeGroup.HTrees[HuffIndex.Blue][0].Value;
            uint green = hTreeGroup.HTrees[HuffIndex.Green][0].Value;
            uint alpha = hTreeGroup.HTrees[HuffIndex.Alpha][0].Value;
            hTreeGroup.LiteralArb = (alpha << 24) | (red << 16) | blue;
            if (totalSize == 0 && green < WebpConstants.NumLiteralCodes)
            {
                hTreeGroup.IsTrivialCode = true;
                hTreeGroup.LiteralArb |= green << 8;
            }
        }

        hTreeGroup.CanUseNoBits = CanUseNoBits(hTrees);
        return hTreeGroup;
    }

    /// <summary>
    /// Replaces the pixels of the entropy image with the indices of their Huffman groups. Only the groups that are used get an index.
    /// </summary>
    /// <param name="huffmanImage">The pixels of the entropy image.</param>
    /// <param name="count">The number of used groups.</param>
    /// <returns>For each group of the bit stream, its index plus one, or zero if it is not used.</returns>
    private static int[] NumberUsedGroups(Span<uint> huffmanImage, out int count)
    {
        uint maxGroup = 0;
        for (int i = 0; i < huffmanImage.Length; i++)
        {
            // The huffman data is stored in red and green bytes.
            uint group = (huffmanImage[i] >> 8) & 0xffff;
            huffmanImage[i] = group;
            maxGroup = Math.Max(maxGroup, group);
        }

        int[] usedGroups = new int[maxGroup + 1];
        count = 0;
        for (int i = 0; i < huffmanImage.Length; i++)
        {
            ref int number = ref usedGroups[huffmanImage[i]];
            if (number == 0)
            {
                number = ++count;
            }

            huffmanImage[i] = (uint)(number - 1);
        }

        return usedGroups;
    }

    /// <summary>
    /// Gets a value indicating whether a symbol of the Huffman group can use no bits, not even for the values that come with it.
    /// </summary>
    private static bool CanUseNoBits(HuffmanCode[][] hTrees)
    {
        HuffmanCode[] green = hTrees[HuffIndex.Green];
        if (green[0].BitsUsed == 0 && green[0].Value >= WebpConstants.NumLiteralCodes)
        {
            // The first four length and distance symbols have no extra bits.
            uint lengthSymbol = green[0].Value - WebpConstants.NumLiteralCodes;
            return lengthSymbol >= WebpConstants.NumLengthCodes || (lengthSymbol < 4 && HasSymbolWithoutBits(hTrees[HuffIndex.Dist]));
        }

        return HasSymbolWithoutBits(green)
            && HasSymbolWithoutBits(hTrees[HuffIndex.Red])
            && HasSymbolWithoutBits(hTrees[HuffIndex.Blue])
            && HasSymbolWithoutBits(hTrees[HuffIndex.Alpha]);
    }

    /// <summary>
    /// Gets a value indicating whether the code has a single symbol, or is incomplete.
    /// The bits that an incomplete code does not define are read as the first symbol, without using them.
    /// </summary>
    private static bool HasSymbolWithoutBits(HuffmanCode[] table)
    {
        for (int i = 0; i < 1 << HuffmanUtils.HuffmanTableBits; i++)
        {
            if (table[i].BitsUsed == 0)
            {
                return true;
            }
        }

        return false;
    }

    private int ReadHuffmanCode(int alphabetSize, int[] codeLengths, int[] sortedSymbols, Span<HuffmanCode> table)
    {
        bool simpleCode = this.bitReader.ReadBit();
        if (simpleCode)
        {
            // (i) Simple Code Length Code.
            // This variant is used in the special case when only 1 or 2 Huffman code lengths are non-zero,
            // and are in the range of[0, 255]. All other Huffman code lengths are implicitly zeros.

            // Read symbols, codes & code lengths directly.
            uint numSymbols = this.bitReader.ReadValue(1) + 1;
            uint firstSymbolLenCode = this.bitReader.ReadValue(1);

            // The first code is either 1 bit or 8 bit code.
            uint symbol = this.bitReader.ReadValue(firstSymbolLenCode == 0 ? 1 : 8);

            // The second code (if present), is always 8 bit long.
            uint secondSymbol = numSymbols == 2 ? this.bitReader.ReadValue(8) : symbol;

            return BuildSimpleHuffmanTable(table, alphabetSize, symbol, secondSymbol);
        }
        else
        {
            codeLengths.AsSpan(0, alphabetSize).Clear();

            // (ii) Normal Code Length Code:
            // The code lengths of a Huffman code are read as follows: num_code_lengths specifies the number of code lengths;
            // the rest of the code lengths (according to the order in kCodeLengthCodeOrder) are zeros.
            int[] codeLengthCodeLengths = new int[NumCodeLengthCodes];
            uint numCodes = this.bitReader.ReadValue(4) + 4;
            if (numCodes > NumCodeLengthCodes)
            {
                WebpThrowHelper.ThrowImageFormatException("Bitstream error, numCodes has an invalid value");
            }

            for (int i = 0; i < numCodes; i++)
            {
                codeLengthCodeLengths[CodeLengthCodeOrder[i]] = (int)this.bitReader.ReadValue(3);
            }

            this.ReadHuffmanCodeLengths(table, codeLengthCodeLengths, alphabetSize, codeLengths, sortedSymbols);
        }

        return HuffmanUtils.BuildHuffmanTable(table, HuffmanUtils.HuffmanTableBits, codeLengths, alphabetSize, sortedSymbols);
    }

    /// <summary>
    /// Builds the table of a code with one symbol, which uses no bits, or two symbols, which use one bit.
    /// </summary>
    /// <returns>The size of the table, or zero if no symbol is in the alphabet.</returns>
    private static int BuildSimpleHuffmanTable(Span<HuffmanCode> table, int alphabetSize, uint symbol, uint secondSymbol)
    {
        uint first = Math.Min(symbol, secondSymbol);
        uint second = Math.Max(symbol, secondSymbol);
        if (first >= alphabetSize)
        {
            return 0;
        }

        if (second >= alphabetSize)
        {
            second = first;
        }

        const int size = 1 << HuffmanUtils.HuffmanTableBits;
        int bitsUsed = first == second ? 0 : 1;
        for (int i = 0; i < size; i += 2)
        {
            table[i] = new HuffmanCode { BitsUsed = bitsUsed, Value = first };
            table[i + 1] = new HuffmanCode { BitsUsed = bitsUsed, Value = second };
        }

        return size;
    }

    private void ReadHuffmanCodeLengths(Span<HuffmanCode> table, int[] codeLengthCodeLengths, int numSymbols, int[] codeLengths, int[] sortedSymbols)
    {
        int maxSymbol;
        int symbol = 0;
        int prevCodeLen = WebpConstants.DefaultCodeLength;
        int size = HuffmanUtils.BuildHuffmanTable(table, WebpConstants.LengthTableBits, codeLengthCodeLengths, NumCodeLengthCodes, sortedSymbols);
        if (size == 0)
        {
            WebpThrowHelper.ThrowImageFormatException("Error building huffman table");
        }

        if (this.bitReader.ReadBit())
        {
            int lengthNBits = 2 + (2 * (int)this.bitReader.ReadValue(3));
            maxSymbol = 2 + (int)this.bitReader.ReadValue(lengthNBits);
        }
        else
        {
            maxSymbol = numSymbols;
        }

        while (symbol < numSymbols)
        {
            if (maxSymbol-- == 0)
            {
                break;
            }

            this.bitReader.FillBitWindow();
            ulong prefetchBits = this.bitReader.PrefetchBits();
            int idx = (int)(prefetchBits & 127);
            HuffmanCode huffmanCode = table[idx];
            this.bitReader.AdvanceBitPosition(huffmanCode.BitsUsed);
            uint codeLen = huffmanCode.Value;
            if (codeLen < WebpConstants.CodeLengthLiterals)
            {
                codeLengths[symbol++] = (int)codeLen;
                if (codeLen != 0)
                {
                    prevCodeLen = (int)codeLen;
                }
            }
            else
            {
                bool usePrev = codeLen == WebpConstants.CodeLengthRepeatCode;
                uint slot = codeLen - WebpConstants.CodeLengthLiterals;
                int extraBits = WebpConstants.CodeLengthExtraBits[slot];
                int repeatOffset = WebpConstants.CodeLengthRepeatOffsets[slot];
                int repeat = (int)(this.bitReader.ReadValue(extraBits) + repeatOffset);
                if (symbol + repeat > numSymbols)
                {
                    return;
                }

                int length = usePrev ? prevCodeLen : 0;
                while (repeat-- > 0)
                {
                    codeLengths[symbol++] = length;
                }
            }
        }
    }

    /// <summary>
    /// Reads the transformations, if any are present.
    /// </summary>
    /// <param name="xSize">The width of the image.</param>
    /// <param name="ySize">The height of the image.</param>
    /// <param name="decoder">Vp8LDecoder where the transformations will be stored.</param>
    private void ReadTransformation(int xSize, int ySize, Vp8LDecoder decoder)
    {
        var transformType = (Vp8LTransformType)this.bitReader.ReadValue(2);
        var transform = new Vp8LTransform(transformType, xSize, ySize);

        // Each transform is allowed to be used only once.
        foreach (Vp8LTransform decoderTransform in decoder.Transforms)
        {
            if (decoderTransform.TransformType == transform.TransformType)
            {
                WebpThrowHelper.ThrowImageFormatException("Each transform can only be present once");
            }
        }

        switch (transformType)
        {
            case Vp8LTransformType.SubtractGreen:
                // There is no data associated with this transform.
                break;
            case Vp8LTransformType.ColorIndexingTransform:
                // The transform data contains color table size and the entries in the color table.
                // 8 bit value for color table size.
                uint numColors = this.bitReader.ReadValue(8) + 1;
                int bits = numColors > 16 ? 0
                                 : numColors > 4 ? 1
                                 : numColors > 2 ? 2
                                 : 3;
                transform.Bits = bits;
                using (IMemoryOwner<uint> colorMap = this.DecodeImageStream(decoder, (int)numColors, 1, false))
                {
                    int finalNumColors = 1 << (8 >> transform.Bits);
                    IMemoryOwner<uint> newColorMap = this.memoryAllocator.Allocate<uint>(finalNumColors, AllocationOptions.Clean);
                    LosslessUtils.ExpandColorMap((int)numColors, colorMap.GetSpan(), newColorMap.GetSpan());
                    transform.Data = newColorMap;
                }

                break;

            case Vp8LTransformType.PredictorTransform:
            case Vp8LTransformType.CrossColorTransform:
            {
                // The first 3 bits of prediction data define the block width and height in number of bits.
                transform.Bits = (int)this.bitReader.ReadValue(3) + 2;
                int blockWidth = LosslessUtils.SubSampleSize(transform.XSize, transform.Bits);
                int blockHeight = LosslessUtils.SubSampleSize(transform.YSize, transform.Bits);
                IMemoryOwner<uint> transformData = this.DecodeImageStream(decoder, blockWidth, blockHeight, false);
                transform.Data = transformData;
                break;
            }
        }

        decoder.Transforms.Add(transform);
    }

    /// <summary>
    /// A Webp lossless image can go through four different types of transformation before being entropy encoded.
    /// This will reverse the transformations, if any are present.
    /// </summary>
    /// <param name="decoder">The decoder holding the transformation infos.</param>
    /// <param name="pixelData">The pixel data to apply the transformation.</param>
    public static void ApplyInverseTransforms(Vp8LDecoder decoder, Span<uint> pixelData)
    {
        List<Vp8LTransform> transforms = decoder.Transforms;
        for (int i = transforms.Count - 1; i >= 0; i--)
        {
            Vp8LTransform transform = transforms[i];
            Vp8LTransformType transformType = transform.TransformType;
            switch (transformType)
            {
                case Vp8LTransformType.PredictorTransform:
                    LosslessUtils.PredictorInverseTransform(transform, pixelData);
                    break;
                case Vp8LTransformType.SubtractGreen:
                    LosslessUtils.AddGreenToBlueAndRed(pixelData);
                    break;
                case Vp8LTransformType.CrossColorTransform:
                    LosslessUtils.ColorSpaceInverseTransform(transform, pixelData);
                    break;
                case Vp8LTransformType.ColorIndexingTransform:
                    LosslessUtils.ColorIndexInverseTransform(transform, pixelData);
                    break;
            }
        }
    }

    /// <summary>
    /// The alpha channel of a lossy webp image can be compressed using the lossless webp compression.
    /// This method will undo the compression.
    /// </summary>
    /// <param name="dec">The alpha decoder.</param>
    public void DecodeAlphaData(AlphaDecoder dec)
    {
        Span<uint> pixelData = dec.Vp8LDec.Pixels.Memory.Span;
        Span<byte> data = MemoryMarshal.Cast<uint, byte>(pixelData);
        int row = 0;
        int col = 0;
        Vp8LDecoder vp8LDec = dec.Vp8LDec;
        int width = vp8LDec.Width;
        int height = vp8LDec.Height;
        Vp8LMetadata hdr = vp8LDec.Metadata;
        int pos = 0; // Current position.
        int end = width * height; // End of data.
        int last = end; // Last pixel to decode.
        int lastRow = height;
        const int lenCodeLimit = WebpConstants.NumLiteralCodes + WebpConstants.NumLengthCodes;
        int mask = hdr.HuffmanMask;
        HTreeGroup htreeGroup = pos < last ? GetHTreeGroupForPos(hdr, col, row) : null;
        bool tryRun = false;
        int lastCached = 0;
        while (!this.bitReader.Eos && pos < last)
        {
            // Only update when changing tile.
            if ((col & mask) == 0)
            {
                htreeGroup = GetHTreeGroupForPos(hdr, col, row);
                tryRun = this.CanDecodeRun(htreeGroup);
            }

            this.bitReader.FillBitWindow();
            if (tryRun)
            {
                int run = this.DecodeRuns(vp8LDec, data, pos, col, row, ref lastCached);
                tryRun = run > 0 || htreeGroup.CanUseNoBits;
                if (run > 0)
                {
                    pos += run;
                    col += run;
                    if (col >= width)
                    {
                        row += Math.DivRem(col, width, out col);
                    }

                    if (pos < last && (col & mask) != 0)
                    {
                        htreeGroup = GetHTreeGroupForPos(hdr, col, row);
                        tryRun = this.CanDecodeRun(htreeGroup);
                    }

                    continue;
                }
            }

            int code = (int)this.ReadSymbol(htreeGroup.HTrees[HuffIndex.Green]);
            if (code < WebpConstants.NumLiteralCodes)
            {
                // Literal
                data[pos] = (byte)code;
                ++pos;
                ++col;

                if (col >= width)
                {
                    col = 0;
                    ++row;
                    if (row <= lastRow && row % WebpConstants.NumArgbCacheRows == 0)
                    {
                        dec.ExtractPalettedAlphaRows(row);
                    }
                }
            }
            else if (code < lenCodeLimit)
            {
                // Backward reference
                int lengthSym = code - WebpConstants.NumLiteralCodes;
                int length = this.GetCopyLength(lengthSym);
                int distSymbol = (int)this.ReadSymbol(htreeGroup.HTrees[HuffIndex.Dist]);
                this.bitReader.FillBitWindow();
                int distCode = this.GetCopyDistance(distSymbol);
                int dist = PlaneCodeToDistance(width, distCode);
                if (pos >= dist && end - pos >= length)
                {
                    CopyBlock8B(data, pos, dist, length);
                }
                else
                {
                    WebpThrowHelper.ThrowImageFormatException("error while decoding alpha data");
                }

                pos += length;
                col += length;
                while (col >= width)
                {
                    col -= width;
                    ++row;
                    if (row <= lastRow && row % WebpConstants.NumArgbCacheRows == 0)
                    {
                        dec.ExtractPalettedAlphaRows(row);
                    }
                }

                if (pos < last && (col & mask) != 0)
                {
                    htreeGroup = GetHTreeGroupForPos(hdr, col, row);
                    tryRun = this.CanDecodeRun(htreeGroup);
                }
            }
            else
            {
                WebpThrowHelper.ThrowImageFormatException("bitstream error while parsing alpha data");
            }

            this.bitReader.Eos = this.bitReader.IsEndOfStream();
        }

        // Process the remaining rows corresponding to last row-block.
        dec.ExtractPalettedAlphaRows(row > lastRow ? lastRow : row);
    }

    private void UpdateDecoder(Vp8LDecoder decoder, int width, int height)
    {
        int numBits = decoder.Metadata.HuffmanSubSampleBits;
        decoder.Width = width;
        decoder.Height = height;
        decoder.Metadata.HuffmanXSize = LosslessUtils.SubSampleSize(width, numBits);
        decoder.Metadata.HuffmanMask = numBits == 0 ? ~0 : (1 << numBits) - 1;
    }

    /// <summary>
    /// Decodes the next Huffman code from the bit-stream.
    /// FillBitWindow() needs to be called at minimum every second call to ReadSymbol, in order to pre-fetch enough bits.
    /// </summary>
    private uint ReadSymbol(Span<HuffmanCode> table)
    {
        uint val = (uint)this.bitReader.PrefetchBits();
        Span<HuffmanCode> tableSpan = table.Slice((int)(val & HuffmanUtils.HuffmanTableMask));
        int nBits = tableSpan[0].BitsUsed - HuffmanUtils.HuffmanTableBits;
        if (nBits > 0)
        {
            this.bitReader.AdvanceBitPosition(HuffmanUtils.HuffmanTableBits);
            val = (uint)this.bitReader.PrefetchBits();
            tableSpan = tableSpan.Slice((int)tableSpan[0].Value);
            tableSpan = tableSpan.Slice((int)val & ((1 << nBits) - 1));
        }

        this.bitReader.AdvanceBitPosition(tableSpan[0].BitsUsed);

        return tableSpan[0].Value;
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    private int GetCopyLength(int lengthSymbol) =>
        this.GetCopyDistance(lengthSymbol); // Length and distance prefixes are encoded the same way.

    private int GetCopyDistance(int distanceSymbol)
    {
        if (distanceSymbol < 4)
        {
            return distanceSymbol + 1;
        }

        int extraBits = (distanceSymbol - 2) >> 1;
        int offset = (2 + (distanceSymbol & 1)) << extraBits;

        return (int)(offset + this.bitReader.ReadValue(extraBits) + 1);
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    private static HTreeGroup GetHTreeGroupForPos(Vp8LMetadata metadata, int x, int y)
    {
        uint metaIndex = GetMetaIndex(metadata.HuffmanImage, metadata.HuffmanXSize, metadata.HuffmanSubSampleBits, x, y);
        return metadata.HTreeGroups[metaIndex];
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    private static uint GetMetaIndex(IMemoryOwner<uint> huffmanImage, int xSize, int bits, int x, int y)
    {
        if (bits is 0)
        {
            return 0;
        }

        Span<uint> huffmanImageSpan = huffmanImage.GetSpan();
        return huffmanImageSpan[(xSize * (y >> bits)) + (x >> bits)];
    }

    private static int PlaneCodeToDistance(int xSize, int planeCode)
    {
        if (planeCode > CodeToPlaneCodes)
        {
            return planeCode - CodeToPlaneCodes;
        }

        int distCode = WebpLookupTables.CodeToPlane[planeCode - 1];
        int yOffset = distCode >> 4;
        int xOffset = 8 - (distCode & 0xf);
        int dist = (yOffset * xSize) + xOffset;

        // dist < 1 can happen if xSize is very small.
        return dist >= 1 ? dist : 1;
    }

    /// <summary>
    /// Copies pixels when a backward reference is used.
    /// Copy 'length' number of pixels (in scan-line order) from the sequence of pixels prior to them by 'dist' pixels.
    /// </summary>
    /// <param name="pixelData">The pixel data.</param>
    /// <param name="decodedPixels">The number of so far decoded pixels.</param>
    /// <param name="dist">The backward reference distance prior to the current decoded pixel.</param>
    /// <param name="length">The number of pixels to copy.</param>
    private static void CopyBlock(Span<uint> pixelData, int decodedPixels, int dist, int length)
    {
        int start = decodedPixels - dist;
        if (start < 0)
        {
            WebpThrowHelper.ThrowImageFormatException("webp image data seems to be invalid");
        }

        if (dist >= length)
        {
            // no overlap.
            Span<uint> src = pixelData.Slice(start, length);
            Span<uint> dest = pixelData.Slice(decodedPixels);
            src.CopyTo(dest);
        }
        else
        {
            // There is overlap between the backward reference distance and the pixels to copy.
            Span<uint> src = pixelData.Slice(start);
            Span<uint> dest = pixelData.Slice(decodedPixels);
            for (int i = 0; i < length; i++)
            {
                dest[i] = src[i];
            }
        }
    }

    /// <summary>
    /// Copies alpha values when a backward reference is used.
    /// Copy 'length' number of alpha values from the sequence of alpha values prior to them by 'dist'.
    /// </summary>
    /// <param name="data">The alpha values.</param>
    /// <param name="pos">The position of the so far decoded pixels.</param>
    /// <param name="dist">The backward reference distance prior to the current decoded pixel.</param>
    /// <param name="length">The number of pixels to copy.</param>
    private static void CopyBlock8B(Span<byte> data, int pos, int dist, int length)
    {
        if (dist >= length)
        {
            // no overlap.
            data.Slice(pos - dist, length).CopyTo(data.Slice(pos));
        }
        else
        {
            Span<byte> dst = data.Slice(pos);
            Span<byte> src = data.Slice(pos - dist);
            for (int i = 0; i < length; i++)
            {
                dst[i] = src[i];
            }
        }
    }

    /// <summary>
    /// Repeats the 'dist' values before the position until 'length' values are written.
    /// </summary>
    private static void CopyRun<T>(Span<T> data, int pos, int dist, int length)
        where T : unmanaged
    {
        Span<T> source = data.Slice(pos - dist, dist + length);
        int copied = 0;
        while (copied < length)
        {
            // The values written so far extend the source, and it still has the same period.
            int count = Math.Min(dist + copied, length - copied);
            source.Slice(0, count).CopyTo(source.Slice(dist + copied));
            copied += count;
        }
    }

    /// <summary>
    /// A literal, color cache index or backward reference that repeats.
    /// </summary>
    private readonly struct RepeatedSymbol
    {
        public RepeatedSymbol(int code, uint literal, int length, int distance, int bitsUsed)
        {
            this.Code = code;
            this.Literal = literal;
            this.Length = length;
            this.Distance = distance;
            this.BitsUsed = bitsUsed;
        }

        /// <summary>
        /// Gets the symbol of the green Huffman code.
        /// </summary>
        public int Code { get; }

        /// <summary>
        /// Gets the color of a literal.
        /// </summary>
        public uint Literal { get; }

        /// <summary>
        /// Gets the number of pixels the symbol covers.
        /// </summary>
        public int Length { get; }

        /// <summary>
        /// Gets the distance of a backward reference.
        /// </summary>
        public int Distance { get; }

        /// <summary>
        /// Gets the number of bits the symbol uses.
        /// </summary>
        public int BitsUsed { get; }

        public bool IsBackwardReference => this.Distance > 0;
    }
}
