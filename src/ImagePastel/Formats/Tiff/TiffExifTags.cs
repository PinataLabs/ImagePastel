// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using PinataLabs.ImagePastel.Metadata.Profiles.Exif;

namespace PinataLabs.ImagePastel.Formats.Tiff;

/// <summary>
/// Tells which entries of the Exif of a TIFF frame can go into another file. The profile has every entry of the page's directory.
/// </summary>
internal static class TiffExifTags
{
    /// <summary>
    /// Gets a value indicating whether the entry can be copied to another file.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns><see langword="true"/> if the entry has a value that does not depend on the source file.</returns>
    public static bool CanCopy(IExifValue entry)
        => !IsImageDataTag(entry.Tag)
            && !IsDirectoryPointer(entry.Tag)
            && !IsProfileTag(entry.Tag)
            && !IsSourceCopy(entry.Tag)
            && HasCopyableDataType(entry)
            && ExifWriter.HasValue(entry);

    /// <summary>
    /// Gets a value indicating whether the tag has a meaning in a TIFF file only.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns><see langword="true"/> if the tag does not belong in a file of another format.</returns>
    public static bool IsTiffOnly(ExifTag tag)
        => (ExifTagValue)(ushort)tag is ExifTagValue.SubfileType
            or ExifTagValue.OldSubfileType
            or ExifTagValue.BadFaxLines
            or ExifTagValue.CleanFaxData
            or ExifTagValue.ConsecutiveBadFaxLines;

    /// <summary>
    /// Gets a value indicating whether the tag holds another copy of the metadata, or a copy or the name of the source file.
    /// No encoder writes such a tag, because it would keep what the caller removed or edited.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns><see langword="true"/> if the tag holds a copy of source data.</returns>
    public static bool IsSourceCopy(ExifTag tag)
        => (ushort)tag is

            // Decoders put XMP in an XmpProfile, which each encoder writes in the normal place of its format.
            (ushort)ExifTagValue.XMP

            // Thumbnail of the source image, with its own description, artist and copyright.
            or (>= 0x5012 and <= 0x5019) or (>= 0x501B and <= 0x503B)

            // AFCP IPTC.
            or 0x8568

            // LeafData, which has ICC profiles and a preview.
            or 0x8606

            // Photoshop image resources, which can have their own XMP, IPTC and thumbnail, and layers.
            or (ushort)ExifTagValue.Photoshop
            or (ushort)ExifTagValue.ImageSourceData

            // HasselbladRawImage and HasselbladExif.
            or 0xB4C3
            or 0xC51B

            // DNGPrivateData, which can have the maker note.
            or 0xC634

            // OriginalFileName, OriginalRawFileName, OriginalRawFileData and RawFile.
            or 0xC573
            or 0xC68B
            or 0xC68C
            or 0xFE4C

            // AsShotICCProfile and CurrentICCProfile.
            or 0xC68F
            or 0xC691

            // JUMBF: the C2PA manifest, signed for the source file.
            or 0xCD41;

    /// <summary>
    /// Gets the directory of a TIFF file that the tag belongs in.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns>
    /// <see cref="ExifParts.ExifTags"/> or <see cref="ExifParts.GpsTags"/> for a tag of the Exif or the GPS directory,
    /// and <see cref="ExifParts.IfdTags"/> for every other tag, private tags included.
    /// </returns>
    public static ExifParts GetDirectory(ExifTag tag)
    {
        ExifParts part = ExifTags.GetPart(tag);
        if (part != ExifParts.None)
        {
            return part;
        }

        // Tags of later Exif versions, which ExifTagValue does not have.
        return (ushort)tag switch
        {
            // GPSHPositioningError.
            0x001F => ExifParts.GpsTags,

            // LearningOptOutIn, DevelopmentType to NoiseReduction, ImageTitle to MetadataEditingSoftware, the CompositeImage tags and Gamma.
            0x9287 or (>= 0xA40D and <= 0xA412) or (>= 0xA436 and <= 0xA43C) or (>= 0xA460 and <= 0xA462) or 0xA500 => ExifParts.ExifTags,
            _ => ExifParts.IfdTags
        };
    }

    /// <summary>
    /// Gets a value indicating whether the tag describes how the image data is laid out or encoded.
    /// Such a tag is only right for the file it comes from.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns><see langword="true"/> if the tag describes the image data.</returns>
    private static bool IsImageDataTag(ExifTag tag)
    {
        switch ((ExifTagValue)(ushort)tag)
        {
            // Image structure (TIFF 6.0 sections 3 to 8 and 18 to 19).
            case ExifTagValue.ImageWidth:
            case ExifTagValue.ImageLength:
            case ExifTagValue.BitsPerSample:
            case ExifTagValue.Compression:
            case ExifTagValue.PhotometricInterpretation:
            case ExifTagValue.FillOrder:
            case ExifTagValue.StripOffsets:
            case ExifTagValue.SamplesPerPixel:
            case ExifTagValue.RowsPerStrip:
            case ExifTagValue.StripByteCounts:
            case ExifTagValue.StripRowCounts:
            case ExifTagValue.MinSampleValue:
            case ExifTagValue.MaxSampleValue:
            case ExifTagValue.PlanarConfiguration:
            case ExifTagValue.FreeOffsets:
            case ExifTagValue.FreeByteCounts:
            case ExifTagValue.Predictor:
            case ExifTagValue.ColorMap:
            case ExifTagValue.Indexed:
            case ExifTagValue.ExtraSamples:
            case ExifTagValue.SampleFormat:
            case ExifTagValue.SMinSampleValue:
            case ExifTagValue.SMaxSampleValue:
            case ExifTagValue.Decode:

            // Tiles (section 15).
            case ExifTagValue.TileWidth:
            case ExifTagValue.TileLength:
            case ExifTagValue.TileOffsets:
            case ExifTagValue.TileByteCounts:

            // Compression options (sections 11 and 22, TIFF Technical Note 2, TIFF-FX).
            case ExifTagValue.T4Options:
            case ExifTagValue.T6Options:
            case ExifTagValue.T82ptions:
            case ExifTagValue.JPEGTables:
            case ExifTagValue.JPEGProc:
            case ExifTagValue.JPEGInterchangeFormat:
            case ExifTagValue.JPEGInterchangeFormatLength:
            case ExifTagValue.JPEGRestartInterval:
            case ExifTagValue.JPEGLosslessPredictors:
            case ExifTagValue.JPEGPointTransforms:
            case ExifTagValue.JPEGQTables:
            case ExifTagValue.JPEGDCTables:
            case ExifTagValue.JPEGACTables:

            // YCbCr and CMYK sample encoding (sections 16 and 21).
            case ExifTagValue.YCbCrCoefficients:
            case ExifTagValue.YCbCrSubsampling:
            case ExifTagValue.YCbCrPositioning:
            case ExifTagValue.ReferenceBlackWhite:
            case ExifTagValue.InkSet:
            case ExifTagValue.InkNames:
            case ExifTagValue.NumberOfInks:
            case ExifTagValue.DotRange:

            // Color filter array samples (TIFF/EP) and TIFF-FX fax profiles, coding methods and layers.
            case ExifTagValue.CFARepeatPatternDim:
            case ExifTagValue.CFAPattern2:
            case ExifTagValue.FaxProfile:
            case ExifTagValue.CodingMethods:
            case ExifTagValue.VersionYear:
            case ExifTagValue.ModeNumber:
            case ExifTagValue.DefaultImageColor:
            case ExifTagValue.ImageLayer:

            // Their number of values depends on BitsPerSample.
            case ExifTagValue.GrayResponseUnit:
            case ExifTagValue.GrayResponseCurve:
            case ExifTagValue.TransferFunction:
            case ExifTagValue.TransferRange:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the tag is the offset of a directory.
    /// The offset is only valid in the source file.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns><see langword="true"/> if the tag points to a directory.</returns>
    private static bool IsDirectoryPointer(ExifTag tag)
        => (ExifTagValue)(ushort)tag is ExifTagValue.SubIFDOffset
            or ExifTagValue.GPSIFDOffset
            or ExifTagValue.SubIFDs
            or ExifTagValue.InteroperabilityIFD
            or ExifTagValue.GlobalParametersIFD;

    /// <summary>
    /// Gets a value indicating whether the tag holds an IPTC or ICC profile.
    /// A decoded frame has these tags in its Exif as well as its own profiles. Only those profiles are written,
    /// so that a profile the caller removed stays out of the file.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns><see langword="true"/> if the tag holds a profile.</returns>
    private static bool IsProfileTag(ExifTag tag)
        => (ExifTagValue)(ushort)tag is ExifTagValue.IPTC
            or ExifTagValue.IccProfile;

    /// <summary>
    /// Gets a value indicating whether the field type can be written to a TIFF file.
    /// The BigTIFF types Long8, SignedLong8 and Ifd8 are not TIFF 6.0 types, and IFD offsets would point into the source file.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns><see langword="true"/> if the entry can be copied with its field type.</returns>
    private static bool HasCopyableDataType(IExifValue entry)
        => entry.DataType is not (ExifDataType.Ifd or ExifDataType.Long8 or ExifDataType.SignedLong8 or ExifDataType.Ifd8);
}
