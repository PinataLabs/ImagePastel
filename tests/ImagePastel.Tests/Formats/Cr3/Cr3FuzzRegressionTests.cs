// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Cr3;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

[Trait("Format", "Cr3")]
public class Cr3FuzzRegressionTests
{
    // A block of 60 kB whose directories each point to the next, in place of CMT1. Checking them used one stack frame
    // for each, which overflowed the stack and ended the process.
    [Fact]
    public void Identify_Issue579StackOverflow_ThrowsInvalidImageContent()
        => AssertRejected(File.ReadAllBytes(Path.Combine(Cr3Corpus.DirectoryPath, "issues", "fuzz", "Issue579-StackOverflowException.cr3")));

    // Directories that overlap cost a few bytes of file each, but checking one costs as many steps as it has entries.
    [Fact]
    public void Identify_DirectoryWithManyPointersToLargeDirectories_ThrowsInvalidImageContent()
    {
        const int PointerCount = 20_000;
        const int Targets = 8 + 2 + (PointerCount * 12);
        byte[] block = new byte[1 << 20];
        "II*\0"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), PointerCount);

        // Read as a directory, this filler has 0x8080 entries of a type that no reader knows.
        block.AsSpan(Targets).Fill(0x80);
        for (int i = 0; i < PointerCount; i++)
        {
            Span<byte> entry = block.AsSpan(10 + (i * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, 0x8769);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], 4);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], 1);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], (uint)(Targets + i));
        }

        Cr3TestFile file = Cr3TestFile.Create();
        file.Canon.Child("CMT1").Fields = block;

        AssertRejected(file.ToArray());
    }

    private static void AssertRejected(byte[] file)
        => Assert.Throws<InvalidImageContentException>(
            () => new Cr3Decoder().Identify(Configuration.Default, new MemoryStream(file), CancellationToken.None));
}
