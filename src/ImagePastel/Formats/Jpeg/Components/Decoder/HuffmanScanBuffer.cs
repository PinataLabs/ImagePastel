// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System.Runtime.CompilerServices;
using PinataLabs.ImagePastel.IO;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;

/// <summary>
/// Used to buffer and track the bits read from the Huffman entropy encoded data.
/// </summary>
internal struct HuffmanScanBuffer
{
    private readonly BufferedReadStream stream;

    // The entropy encoded code buffer.
    private ulong data;

    // The number of valid bits left to read in the buffer.
    private int remainingBits;

    // Whether there is no more good data to pull from the stream for the current mcu.
    private bool badData;

    // How many times have we hit the eof.
    private int eofHitCount;

    // The number of bits in the buffer that did not come from entropy-coded data: the bits that stand in
    // for input after a marker or the end of the stream. They are always the last bits added.
    private long fillBits;

    public HuffmanScanBuffer(BufferedReadStream stream)
    {
        this.stream = stream;
        this.data = 0ul;
        this.remainingBits = 0;
        this.Marker = JpegConstants.Markers.XFF;
        this.MarkerPosition = 0;
        this.badData = false;
        this.NoData = false;
        this.eofHitCount = 0;
        this.fillBits = 0;
    }

    /// <summary>
    /// Gets the current, if any, marker in the input stream.
    /// </summary>
    public byte Marker { get; private set; }

    /// <summary>
    /// Gets the opening position of an identified marker.
    /// </summary>
    public long MarkerPosition { get; private set; }

    /// <summary>
    /// Gets a value indicating whether to continue reading the input stream.
    /// </summary>
    public bool NoData { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the decoder has consumed bits that were not in the entropy-coded
    /// data, which means the data ended before the decoder stopped reading.
    /// </summary>
    public readonly bool HasConsumedFillBits => this.fillBits > this.remainingBits;

    [MethodImpl(InliningOptions.ShortMethod)]
    public void CheckBits()
    {
        if (this.remainingBits < JpegConstants.Huffman.MinBits)
        {
            this.FillBuffer();
        }
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    public void Reset()
    {
        this.data = 0ul;
        this.remainingBits = 0;
        this.Marker = JpegConstants.Markers.XFF;
        this.MarkerPosition = 0;
        this.badData = false;
        this.NoData = false;
        this.fillBits = 0;
    }

    /// <summary>
    /// Whether a RST marker has been detected, I.E. One that is between RST0 and RST7
    /// </summary>
    [MethodImpl(InliningOptions.ShortMethod)]
    public bool HasRestartMarker() => HasRestart(this.Marker);

    /// <summary>
    /// Whether a bad marker has been detected, I.E. One that is not between RST0 and RST7
    /// </summary>
    [MethodImpl(InliningOptions.ShortMethod)]
    public bool HasBadMarker() => this.Marker != JpegConstants.Markers.XFF && !this.HasRestartMarker();

    /// <summary>
    /// Whether a marker with a reserved code has been detected, I.E. One below SOF0, which cannot appear in a valid scan.
    /// </summary>
    [MethodImpl(InliningOptions.ShortMethod)]
    public bool HasReservedMarker() => this.Marker < JpegConstants.Markers.SOF0;

    [MethodImpl(InliningOptions.AlwaysInline)]
    public void FillBuffer()
    {
        // Attempt to load at least the minimum number of required bits into the buffer.
        // We fail to do so only if we hit a marker or reach the end of the input stream.
        this.remainingBits += JpegConstants.Huffman.FetchBits;
        this.data = (this.data << JpegConstants.Huffman.FetchBits) | this.GetBytes();
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    public unsafe int DecodeHuffman(ref HuffmanTable h)
    {
        this.CheckBits();
        int index = this.PeekBits(JpegConstants.Huffman.LookupBits);
        int size = h.LookaheadSize[index];

        if (size < JpegConstants.Huffman.SlowBits)
        {
            this.remainingBits -= size;
            return h.LookaheadValue[index];
        }

        ulong x = this.data << (JpegConstants.Huffman.RegisterSize - this.remainingBits);
        while (x > h.MaxCode[size])
        {
            size++;
        }

        this.remainingBits -= size;

        return h.Values[(h.ValOffset[size] + (int)(x >> (JpegConstants.Huffman.RegisterSize - size))) & 0xFF];
    }

    /// <summary>
    /// Decodes one symbol like <see cref="DecodeHuffman"/>, but reports bits that match no code of the table.
    /// </summary>
    /// <param name="h">The table.</param>
    /// <returns>The symbol, or -1 when the next 16 bits do not start with a code of the table.</returns>
    [MethodImpl(InliningOptions.ShortMethod)]
    public unsafe int DecodeHuffmanOrInvalid(ref HuffmanTable h)
    {
        this.CheckBits();
        int index = this.PeekBits(JpegConstants.Huffman.LookupBits);
        int size = h.LookaheadSize[index];

        if (size < JpegConstants.Huffman.SlowBits)
        {
            this.remainingBits -= size;
            return h.LookaheadValue[index];
        }

        // MaxCode is 0 for a length that has no codes, and all-zero bits must not match such a length.
        ulong x = this.data << (JpegConstants.Huffman.RegisterSize - this.remainingBits);
        while (size <= 16 && (h.MaxCode[size] == 0 || x > h.MaxCode[size]))
        {
            size++;
        }

        if (size > 16)
        {
            return -1;
        }

        this.remainingBits -= size;

        return h.Values[(h.ValOffset[size] + (int)(x >> (JpegConstants.Huffman.RegisterSize - size))) & 0xFF];
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    public int Receive(int nbits)
    {
        this.CheckBits();
        return Extend(this.GetBits(nbits), nbits);
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    private static bool HasRestart(byte marker)
        => marker >= JpegConstants.Markers.RST0 && marker <= JpegConstants.Markers.RST7;

    [MethodImpl(InliningOptions.ShortMethod)]
    public int GetBits(int nbits) => (int)ExtractBits(this.data, this.remainingBits -= nbits, nbits);

    [MethodImpl(InliningOptions.ShortMethod)]
    public int PeekBits(int nbits) => (int)ExtractBits(this.data, this.remainingBits - nbits, nbits);

    [MethodImpl(InliningOptions.AlwaysInline)]
    private static ulong ExtractBits(ulong value, int offset, int size) => (value >> offset) & (ulong)((1 << size) - 1);

    [MethodImpl(InliningOptions.ShortMethod)]
    private static int Extend(int v, int nbits) => v - ((((v + v) >> nbits) - 1) & ((1 << nbits) - 1));

    [MethodImpl(InliningOptions.ShortMethod)]
    private ulong GetBytes()
    {
        ulong temp = 0;
        for (int i = 0; i < JpegConstants.Huffman.FetchLoop; i++)
        {
            int b = this.ReadStream();

            // Found a marker.
            if (b == JpegConstants.Markers.XFF)
            {
                int c = this.ReadStream();
                while (c == JpegConstants.Markers.XFF)
                {
                    // Loop here to discard any padding FF bytes on terminating marker,
                    // so that we can save a valid marker value.
                    c = this.ReadStream();
                }

                // We accept multiple FF bytes followed by a 0 as meaning a single FF data byte.
                // This data pattern is not valid according to the standard.
                if (c != 0)
                {
                    this.Marker = (byte)c;
                    this.badData = true;
                    this.MarkerPosition = this.stream.Position - 2;

                    // The marker's FF byte is added to the buffer below, and it is not data.
                    this.fillBits += 8;
                }
            }

            temp = (temp << 8) | (ulong)(long)b;
        }

        return temp;
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    public bool FindNextMarker()
    {
        while (true)
        {
            int b = this.stream.ReadByte();
            if (b == -1)
            {
                return false;
            }

            // Found a marker.
            if (b == JpegConstants.Markers.XFF)
            {
                while (b == JpegConstants.Markers.XFF)
                {
                    // Loop here to discard any padding FF bytes on terminating marker.
                    b = this.stream.ReadByte();
                    if (b == -1)
                    {
                        return false;
                    }
                }

                // Found a valid marker. Exit loop
                if (b != 0)
                {
                    this.Marker = (byte)b;
                    this.badData = true;
                    this.MarkerPosition = this.stream.Position - 2;
                    return true;
                }
            }
        }
    }

    [MethodImpl(InliningOptions.AlwaysInline)]
    private int ReadStream()
    {
        int value;
        if (this.badData)
        {
            value = 0;
            this.fillBits += 8;
        }
        else
        {
            value = this.stream.ReadByte();
            if (value == -1)
            {
                this.fillBits += 8;
            }
        }

        // We've encountered the end of the file stream which means there's no EOI marker or the marker has been read
        // during decoding of the SOS marker.
        // When reading individual bits 'badData' simply means we have hit a marker, When data is '0' and the stream is exhausted
        // we know we have hit the EOI and completed decoding the scan buffer.
        if (value == -1 || (this.badData && this.data == 0 && this.stream.Position >= this.stream.Length))
        {
            // We've hit the end of the file stream more times than allowed which means there's no EOI marker
            // in the image or the SOS marker has the wrong dimensions set.
            if (this.eofHitCount > JpegConstants.Huffman.FetchLoop)
            {
                this.badData = true;
                this.NoData = true;
                value = 0;
            }

            this.eofHitCount++;
        }

        return value;
    }
}
