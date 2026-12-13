// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jpg;

[Trait("Format", "Jpg")]
public class HuffmanTableTests
{
    [Fact]
    public void HasCodesOfLength_IsTrueOnlyForTheLengthsTheTableUses()
    {
        // 2 codes of length 2, 3 of length 3 and 1 of length 16.
        byte[] codeLengths = new byte[17];
        codeLengths[2] = 2;
        codeLengths[3] = 3;
        codeLengths[16] = 1;
        byte[] values = { 0, 1, 2, 3, 4, 5 };

        var table = new HuffmanTable(codeLengths, values, new uint[256]);

        for (int length = 1; length <= 16; length++)
        {
            Assert.Equal(length is 2 or 3 or 16, table.HasCodesOfLength(length));
        }
    }
}
