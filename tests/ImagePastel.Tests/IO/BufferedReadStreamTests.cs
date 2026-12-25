// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using PinataLabs.ImagePastel.Formats.Bmp;
using PinataLabs.ImagePastel.IO;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Memory;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.IO;

public class BufferedReadStreamTests
{
    private readonly Configuration configuration;

    public BufferedReadStreamTests()
    {
        this.configuration = Configuration.CreateDefaultInstance();
    }

    public static readonly TheoryData<int> BufferSizes =
        new TheoryData<int>()
        {
            1, 2, 4, 8,
            16, 97, 503,
            719, 1024,
            8096, 64768
        };

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanReadSingleByteFromOrigin(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 3))
        {
            byte[] expected = stream.ToArray();
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                Assert.Equal(expected[0], reader.ReadByte());

                // We've read a whole chunk but increment by 1 in our reader.
                Assert.True(stream.Position >= bufferSize);
                Assert.Equal(1, reader.Position);
            }

            // Position of the stream should be reset on disposal.
            Assert.Equal(1, stream.Position);
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanReadSingleByteFromOffset(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 3))
        {
            byte[] expected = stream.ToArray();
            int offset = expected.Length / 2;
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                reader.Position = offset;

                Assert.Equal(expected[offset], reader.ReadByte());

                // We've read a whole chunk but increment by 1 in our reader.
                Assert.Equal(bufferSize + offset, stream.Position);
                Assert.Equal(offset + 1, reader.Position);
            }

            Assert.Equal(offset + 1, stream.Position);
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanReadSubsequentSingleByteCorrectly(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 3))
        {
            byte[] expected = stream.ToArray();
            int i;
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                for (i = 0; i < expected.Length; i++)
                {
                    Assert.Equal(expected[i], reader.ReadByte());
                    Assert.Equal(i + 1, reader.Position);

                    if (i < bufferSize)
                    {
                        Assert.Equal(stream.Position, bufferSize);
                    }
                    else if (i >= bufferSize && i < bufferSize * 2)
                    {
                        // We should have advanced to the second chunk now.
                        Assert.Equal(stream.Position, bufferSize * 2);
                    }
                    else
                    {
                        // We should have advanced to the third chunk now.
                        Assert.Equal(stream.Position, bufferSize * 3);
                    }
                }
            }

            Assert.Equal(i, stream.Position);
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanReadMultipleBytesFromOrigin(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 3))
        {
            var buffer = new byte[2];
            byte[] expected = stream.ToArray();
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                Assert.Equal(2, reader.Read(buffer, 0, 2));
                Assert.Equal(expected[0], buffer[0]);
                Assert.Equal(expected[1], buffer[1]);

                // We've read a whole chunk but increment by the buffer length in our reader.
                Assert.True(stream.Position >= bufferSize);
                Assert.Equal(buffer.Length, reader.Position);
            }
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanReadSubsequentMultipleByteCorrectly(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 3))
        {
            const int increment = 2;
            var buffer = new byte[2];
            byte[] expected = stream.ToArray();
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                for (int i = 0, o = 0; i < expected.Length / increment; i++, o += increment)
                {
                    // Check values are correct.
                    Assert.Equal(increment, reader.Read(buffer, 0, increment));
                    Assert.Equal(expected[o], buffer[0]);
                    Assert.Equal(expected[o + 1], buffer[1]);
                    Assert.Equal(o + increment, reader.Position);

                    // These tests ensure that we are correctly reading
                    // our buffer in chunks of the given size.
                    int offset = i * increment;

                    // First chunk.
                    if (offset < bufferSize)
                    {
                        // We've read an entire chunk once and are
                        // now reading from that chunk.
                        Assert.True(stream.Position >= bufferSize);
                        continue;
                    }

                    // Second chunk
                    if (offset < bufferSize * 2)
                    {
                        Assert.True(stream.Position > bufferSize);

                        // Odd buffer size with even increments can
                        // jump to the third chunk on final read.
                        Assert.True(stream.Position <= bufferSize * 3);
                        continue;
                    }

                    // Third chunk
                    Assert.True(stream.Position > bufferSize * 2);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanReadSubsequentMultipleByteSpanCorrectly(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 3))
        {
            const int increment = 2;
            Span<byte> buffer = new byte[2];
            byte[] expected = stream.ToArray();
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                for (int i = 0, o = 0; i < expected.Length / increment; i++, o += increment)
                {
                    // Check values are correct.
                    Assert.Equal(increment, reader.Read(buffer, 0, increment));
                    Assert.Equal(expected[o], buffer[0]);
                    Assert.Equal(expected[o + 1], buffer[1]);
                    Assert.Equal(o + increment, reader.Position);

                    // These tests ensure that we are correctly reading
                    // our buffer in chunks of the given size.
                    int offset = i * increment;

                    // First chunk.
                    if (offset < bufferSize)
                    {
                        // We've read an entire chunk once and are
                        // now reading from that chunk.
                        Assert.True(stream.Position >= bufferSize);
                        continue;
                    }

                    // Second chunk
                    if (offset < bufferSize * 2)
                    {
                        Assert.True(stream.Position > bufferSize);

                        // Odd buffer size with even increments can
                        // jump to the third chunk on final read.
                        Assert.True(stream.Position <= bufferSize * 3);
                        continue;
                    }

                    // Third chunk
                    Assert.True(stream.Position > bufferSize * 2);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanSkip(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 4))
        {
            byte[] expected = stream.ToArray();
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                int skip = 1;
                int plusOne = 1;
                int skip2 = bufferSize;

                // Skip
                reader.Skip(skip);
                Assert.Equal(skip, reader.Position);
                Assert.Equal(stream.Position, reader.Position);

                // Read
                Assert.Equal(expected[skip], reader.ReadByte());

                // Skip Again
                reader.Skip(skip2);

                // First Skip + First Read + Second Skip
                int position = skip + plusOne + skip2;

                Assert.Equal(position, reader.Position);
                Assert.Equal(stream.Position, reader.Position);
                Assert.Equal(expected[position], reader.ReadByte());
            }
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamReadsSmallStream(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;

        // Create a stream smaller than the default buffer length
        using (MemoryStream stream = this.CreateTestStream(Math.Max(1, bufferSize / 4)))
        {
            byte[] expected = stream.ToArray();
            int offset = expected.Length / 2;
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                reader.Position = offset;

                Assert.Equal(expected[offset], reader.ReadByte());

                // We've read a whole length of the stream but increment by 1 in our reader.
                Assert.Equal(Math.Max(1, bufferSize / 4), stream.Position);
                Assert.Equal(offset + 1, reader.Position);
            }

            Assert.Equal(offset + 1, stream.Position);
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamReadsCanReadAllAsSingleByteFromOrigin(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 3))
        {
            byte[] expected = stream.ToArray();
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                for (int i = 0; i < expected.Length; i++)
                {
                    Assert.Equal(expected[i], reader.ReadByte());
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamReadsZerosWhenTheStreamEndsBeforeItsLength(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        byte[] data = new byte[bufferSize + (bufferSize / 2)];
        data.AsSpan().Fill(0xA7);
        byte[] expected = new byte[bufferSize * 2];
        data.CopyTo(expected, 0);

        using (var reader = new BufferedReadStream(this.configuration, new ShortStream(data, expected.Length)))
        {
            byte[] actual = new byte[expected.Length];
            for (int i = 0; i < actual.Length; i++)
            {
                actual[i] = (byte)reader.ReadByte();
            }

            Assert.Equal(expected, actual);
        }

        using (var reader = new BufferedReadStream(this.configuration, new ShortStream(data, expected.Length)))
        {
            byte[] actual = new byte[expected.Length];
            Assert.Equal(bufferSize, reader.Read(actual, 0, bufferSize));
            Assert.Equal(bufferSize, reader.Read(actual, bufferSize, bufferSize));

            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamClearsWhatALargeReadMissesWhenTheStreamEndsBeforeItsLength(int bufferSize)
    {
        // The stream has one byte and promises all but the last byte of a read that is too large for the buffer.
        this.configuration.StreamProcessingBufferSize = bufferSize;
        int count = bufferSize + 2;
        byte[] data = { 7 };
        byte[] expected = new byte[count];
        expected[0] = 7;
        expected[count - 1] = 0xA7;

        using (var reader = new BufferedReadStream(this.configuration, new ShortStream(data, count - 1)))
        {
            byte[] actual = new byte[count + 2];
            actual.AsSpan().Fill(0xA7);

            Assert.Equal(1, reader.Read(actual, 1, count));
            Assert.Equal(expected, actual[1..(count + 1)]);
            Assert.Equal(0xA7, actual[0]);
            Assert.Equal(0xA7, actual[count + 1]);
            Assert.Equal(1, reader.Position);
        }

        using (var reader = new BufferedReadStream(this.configuration, new ShortStream(data, count - 1)))
        {
            byte[] actual = new byte[count];
            actual.AsSpan().Fill(0xA7);

            Assert.Equal(1, reader.Read(actual.AsSpan()));
            Assert.Equal(expected, actual);
            Assert.Equal(1, reader.Position);
        }
    }

    [Fact]
    public void LoadFromAStreamThatEndsBeforeItsLengthDoesNotShowOldBufferContent()
    {
        // The rows are larger than the buffer, and the stream ends after the headers.
        using var source = new Image<Rgb24>(40, 4, new Rgb24(9, 9, 9));
        using var encoded = new MemoryStream();
        source.SaveAsBmp(encoded, new BmpEncoder { BitsPerPixel = BmpBitsPerPixel.Pixel24 });
        byte[] headers = encoded.ToArray()[..^(120 * 4)];
        this.configuration.StreamProcessingBufferSize = 16;
        this.configuration.MemoryAllocator = new TestMemoryAllocator(0xA7);

        using Image<Rgb24> image = Image.Load<Rgb24>(this.configuration, new ShortStream(headers, encoded.Length));

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                Assert.Equal(default, image[x, y]);
            }
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamThrowsOnNegativePosition(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize))
        {
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => reader.Position = -stream.Length);
            }
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanSetPositionToEnd(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 2))
        {
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                reader.Position = reader.Length;
            }
        }
    }

    [Theory]
    [MemberData(nameof(BufferSizes))]
    public void BufferedStreamCanSetPositionPastTheEnd(int bufferSize)
    {
        this.configuration.StreamProcessingBufferSize = bufferSize;
        using (MemoryStream stream = this.CreateTestStream(bufferSize * 2))
        {
            using (var reader = new BufferedReadStream(this.configuration, stream))
            {
                reader.Position = reader.Length + 1;
                Assert.Equal(stream.Length + 1, stream.Position);
            }
        }
    }

    [Fact]
    public void BufferedStreamReadsAfterSeekingForwardAndBackAgain()
    {
        // The position moves out of the buffer and then a little back, with no read in between.
        int bufferSize = this.configuration.StreamProcessingBufferSize;
        using MemoryStream stream = this.CreateTestStream(bufferSize * 4);
        byte[] expected = stream.ToArray();
        using var reader = new BufferedReadStream(this.configuration, stream);
        reader.ReadByte();

        reader.Position = bufferSize * 3;
        reader.Position -= 10;

        Assert.Equal(expected[(bufferSize * 3) - 10], reader.ReadByte());
    }

    [Fact]
    public void BufferedStreamReadsAfterLargeReadAndSeekingBack()
    {
        // A read that is larger than the buffer does not fill it.
        int bufferSize = this.configuration.StreamProcessingBufferSize;
        using MemoryStream stream = this.CreateTestStream(bufferSize * 4);
        byte[] expected = stream.ToArray();
        using var reader = new BufferedReadStream(this.configuration, stream);
        reader.ReadByte();

        Assert.Equal(bufferSize * 2, reader.Read(new byte[bufferSize * 2], 0, bufferSize * 2));
        reader.Position -= 10;

        Assert.Equal(expected[(bufferSize * 2) + 1 - 10], reader.ReadByte());
    }

    private MemoryStream CreateTestStream(int length)
    {
        var buffer = new byte[length];
        var random = new Random();
        random.NextBytes(buffer);

        return new EvilStream(buffer);
    }

    // Simulates a stream that can only return 1 byte at a time per read instruction.
    // See https://github.com/SixLabors/ImageSharp/issues/1268
    private class EvilStream : MemoryStream
    {
        public EvilStream(byte[] buffer)
            : base(buffer)
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return base.Read(buffer, offset, 1);
        }
    }

    // Reports a length that is larger than its data, as a file that is cut while it is read.
    private class ShortStream : MemoryStream
    {
        private readonly long length;

        public ShortStream(byte[] buffer, long length)
            : base(buffer)
        {
            this.length = length;
        }

        public override long Length => this.length;
    }
}
