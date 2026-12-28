// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// One entry of an icon or cursor file, as its directory record and the header of its image describe it.
/// </summary>
internal readonly struct IconDirectoryEntry
{
    public IconDirectoryEntry(Size size, int bitsPerPixel, IconEntryEncoding encoding, Point hotspot, uint offset, uint length)
    {
        this.Size = size;
        this.BitsPerPixel = bitsPerPixel;
        this.Encoding = encoding;
        this.Hotspot = hotspot;
        this.Offset = offset;
        this.Length = length;
    }

    /// <summary>
    /// Gets the size in the header of the image, or the one in the directory if that header cannot be read.
    /// </summary>
    public Size Size { get; }

    /// <summary>
    /// Gets the colour depth, from the same place as <see cref="Size"/>. It is 0 if it is not known.
    /// </summary>
    public int BitsPerPixel { get; }

    /// <summary>
    /// Gets how the image is stored.
    /// </summary>
    public IconEntryEncoding Encoding { get; }

    /// <summary>
    /// Gets the hotspot of a cursor.
    /// </summary>
    public Point Hotspot { get; }

    /// <summary>
    /// Gets the position of the image, counted from the start of the file. It is not checked.
    /// </summary>
    public uint Offset { get; }

    /// <summary>
    /// Gets the length of the image in bytes. It is not checked.
    /// </summary>
    public uint Length { get; }

    /// <summary>
    /// Tells whether this entry is larger than another, or has the same number of pixels and a higher colour depth.
    /// </summary>
    /// <param name="other">The other entry.</param>
    /// <returns>True if this entry is the better one.</returns>
    public bool IsBetterThan(in IconDirectoryEntry other)
    {
        long area = (long)this.Size.Width * this.Size.Height;
        long otherArea = (long)other.Size.Width * other.Size.Height;
        return area != otherArea ? area > otherArea : this.BitsPerPixel > other.BitsPerPixel;
    }
}
