// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Jp2;

/// <summary>A JP2 or JPX file's colour metadata and the position of its first codestream.</summary>
internal readonly struct Jp2File
{
    public Jp2File(Jpeg2000ColorMetadata colorMetadata, int codestreamOffset, int codestreamLength)
    {
        this.ColorMetadata = colorMetadata;
        this.CodestreamOffset = codestreamOffset;
        this.CodestreamLength = codestreamLength;
    }

    /// <summary>Gets the colour boxes of the JP2 header box.</summary>
    public Jpeg2000ColorMetadata ColorMetadata { get; }

    /// <summary>Gets the offset of the first contiguous codestream (<c>jp2c</c>) box's contents.</summary>
    public int CodestreamOffset { get; }

    /// <summary>Gets the length of that box's contents.</summary>
    public int CodestreamLength { get; }
}
