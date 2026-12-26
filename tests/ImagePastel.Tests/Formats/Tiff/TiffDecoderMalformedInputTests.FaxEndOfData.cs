// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Formats.Tiff.Constants;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Tiff;

/// <content>
/// Group 4 strips that share a long run of 0 bits after their last row.
/// </content>
public partial class TiffDecoderMalformedInputTests
{
    // The decoder must read all of the 0 bits to know that no row follows, so they count toward the limit.
    [Fact]
    public void Decode_Group4StripsWithMissingRowsShareLongPadding_ThrowsInvalidImageContentException()
    {
        const int stripCount = 50;
        byte[] strip = new byte[StripLimitPadding];

        // A white row of 4 pixels.
        strip[0] = 0x80;
        TiffPage page = TiffPage.Create(4, stripCount * 2, new ushort[] { 1 }, TiffPhotometricInterpretation.WhiteIsZero, false, 2, new[] { strip });
        page.Compression = TiffCompression.CcittGroup4Fax;
        page.RepeatStrip(stripCount);

        // A strip with the byte count of the one before is not decoded again.
        for (int i = 0; i < stripCount; i++)
        {
            page.StripByteCounts[i] -= (uint)i;
        }

        InvalidImageContentException ex = Assert.Throws<InvalidImageContentException>(() => Decode<L8>(BuildTiff(page)));

        Assert.StartsWith("The TIFF strips hold more than ", ex.Message);
    }
}
