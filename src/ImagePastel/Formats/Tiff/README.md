# ImageSharp TIFF codec

## References
- TIFF
  - [TIFF 6.0 Specification](http://partners.adobe.com/public/developer/en/tiff/TIFF6.pdf),(http://www.npes.org/pdf/TIFF-v6.pdf)
  - [TIFF Supplement 1](http://partners.adobe.com/public/developer/en/tiff/TIFFPM6.pdf)
  - [TIFF Supplement 2](http://partners.adobe.com/public/developer/en/tiff/TIFFphotoshop.pdf)
  - [TIFF Supplement 3](http://chriscox.org/TIFFTN3d1.pdf)
  - [TIFF-F/FX Extension (RFC2301)](http://www.ietf.org/rfc/rfc2301.txt)
  - [TIFF/EP Extension (Wikipedia)](https://en.wikipedia.org/wiki/TIFF/EP)
  - [Adobe TIFF Pages](http://partners.adobe.com/public/developer/tiff/index.html)
  - [Unofficial TIFF FAQ](http://www.awaresystems.be/imaging/tiff/faq.html)
  - [CCITT T.4 Compression](https://www.itu.int/rec/T-REC-T.4-198811-S/_page.print)
  - [CCITT T.6 Compression](https://www.itu.int/rec/T-REC-T.6/en)

- DNG
  - [Adobe DNG Pages](https://helpx.adobe.com/photoshop/digital-negative.html)

- Metadata (EXIF)
  - [EXIF 2.3 Specification](http://www.cipa.jp/std/documents/e/DC-008-2012_E.pdf)

- Metadata (XMP)
  - [Adobe XMP Pages](http://www.adobe.com/products/xmp.html)
  - [Adobe XMP Developer Center](http://www.adobe.com/devnet/xmp.html)

## Implementation Status

- The Decoder currently only supports decoding multiframe images, which have the same dimensions.
- Some compression formats are not yet supported. See the list below.

### Exceptions on broken input

`Image.Identify`, `Image.Load` and their async forms throw only these exceptions for a TIFF or BigTIFF file ([#430](https://github.com/PinataLabs/ImagePastel/issues/430)):

- `InvalidImageContentException` when the file is corrupt or contradicts itself.
- `NotSupportedException` when the file is well formed but uses a feature that the decoder does not implement.
- `InvalidMemoryOperationException` when the image is larger than the allocator allows.
- `OperationCanceledException` when the cancellation token is cancelled.

The line between the first two is this: a value that the TIFF specification does not define, or entries that disagree with each other, are corrupt. A value that the specification defines, or lets other specifications extend, but that the decoder does not implement, is unsupported.

Corrupt, so `InvalidImageContentException`:

- A bad header, no image file directory, or a directory chain that loops or points outside the file.
- A missing `StripOffsets` or `StripByteCounts`, or a missing `ColorMap` for a palette image.
- An entry that decides the pixels of the image but cannot be read, because of its type, its number of values, a value out of range, or a value past the end of the file. The exception names the entry. An entry that the image does not need, or whose value follows from the rest of the file, does not throw. These entries can throw:

  | Entry | When it decides the pixels |
  |---|---|
  | `ImageWidth`, `ImageLength`, `Compression`, `PhotometricInterpretation`, `StripOffsets`, `StripByteCounts` | always |
  | `BitsPerSample` | except with CCITT compression, which has 1 bit |
  | `RowsPerStrip` | with more than one strip, or more than one for each plane |
  | `StripRowCounts` | without `RowsPerStrip` |
  | `PlanarConfiguration` | with several samples and more strips than an image that is not planar has |
  | `SamplesPerPixel` | with `ExtraSamples`, if `BitsPerSample` does not have several values |
  | `ExtraSamples` | with a number of samples other than the number of color samples |
  | `SampleFormat` | with more than 1 bit per sample, except with JPEG compression |
  | `FillOrder` | except with JPEG, LZW and Deflate compression: the bits of JPEG data have a fixed order, and reversed LZW and Deflate data does not decode |
  | `Predictor` | with LZW and Deflate compression |
  | `T4Options` | with Group 3 compression |
  | `JPEGTables` | with JPEG compression, if the first strip does not have its own tables |
  | `ColorMap` | in a palette image |
  | `InkSet` | in a separated image |
  | `YCbCrSubsampling` | in a YCbCr image without JPEG compression, if the size of the strips does not show that the chroma has the full size |
  | `YCbCrCoefficients`, `ReferenceBlackWhite` | in a YCbCr image, unless the JPEG decoder converts the colors |

  `Image.Identify` does not read the strips, so it does not check `JPEGTables`, `YCbCrSubsampling`, `YCbCrCoefficients` and `ReferenceBlackWhite`.
- `SamplesPerPixel` of 0, a `BitsPerSample` count other than 1 or `SamplesPerPixel`, or a `BitsPerSample` of 0. A single `BitsPerSample` value applies to every sample.
- A number of samples that does not fit the `PhotometricInterpretation` and `ExtraSamples`, such as a grey image with four samples and no `ExtraSamples`, or fewer `ExtraSamples` values than samples after the color samples. Values beyond those samples are ignored.
- A value that TIFF 6.0 does not define: `Compression` 0, `PlanarConfiguration`, `FillOrder`, `Predictor` or `SampleFormat` outside the defined values, an `ExtraSamples` value above 2, a `YCbCrSubsampling` value other than 1, 2 or 4, or `T4Options` and `T6Options` bits that are not defined.
- The floating-point predictor on integer samples.
- Strip data that does not decode, such as a bad LZW code, deflate stream, PackBits run, CCITT code or JPEG stream, and a JPEG strip whose component count is not the number of samples per pixel. A CCITT strip whose data ends after a complete row is not corrupt, with or without an end marker: the missing rows are white runs. The same applies to the rest of a Group 3 row that an EOL ends early. A Group 3 row that is too long is cut at the image width, and the next row starts after the next EOL. It is corrupt if rows are missing and no EOL follows, or if the strip does not start with an EOL. A Group 3 strip can have fill, which is any number of 0 bits, before each EOL and after the data, whatever `T4Options` says. It can also have no EOL before its first row, or none at all. Each row then ends when it is full. A strip that holds only 0 bits is corrupt.
- Compressed strips that together hold more than 16 times the length of the file plus 4 MiB of bytes that give no pixels, over all pages. This can only happen when strips share data. Such bytes are CCITT runs of no pixels, fill bits and the rest of a Group 3 row that is too long, PackBits no-operation bytes, Deflate code tables, and JPEG tables and headers. Strips can share data that gives pixels any number of times, and a byte count can be larger than the data.

The decoder uses the default of `YCbCrCoefficients`, `ReferenceBlackWhite` and `SampleFormat`, the last not for 32-bit samples, if their value lies past the end of the file. A file that is cut short in its last values then still loads.

A number of any field type is read for a tag that expects SHORT, LONG, RATIONAL or SRATIONAL, if the tag can hold it exactly. For example, `ImageWidth` can be LONG8, BYTE or a RATIONAL of 16/1. A value that does not fit is never cut off or rounded. A RATIONAL is read for an SRATIONAL tag only if its numerator and its denominator are both at most 2147483647. A larger one is not reduced, because it can be a negative number that was stored with the unsigned type. A tag that has one value can repeat it, or have zeros after it. If the first `SamplesPerPixel` values of `Compression` are equal, the values after them do not count. Any other entry that cannot be read is ignored, and `ExifProfile.InvalidTags` lists its tag.

A tag that holds a block of bytes, such as XMP, IPTC or the ICC profile, can have any integer type. If every number fits in a byte, each number is one byte of the block. Otherwise the block is the bytes as they are in the file. There are two exceptions. LONG always holds four bytes of IPTC. `JPEGTables` of an integer type other than BYTE and UNDEFINED is read only if the type has 32 or 64 bits and every number fits in a byte, because the entry can change the colors of strips that have their own tables.

The tags of the Exif and GPS directories are in the `ExifProfile` of the frame. An entry there that cannot be read does not fail the image. A tag there that describes the image data, such as `BitsPerSample`, is not used and is in `InvalidTags`. For a tag that is in the main directory too, `GetValue` returns the value of the main directory.

Unsupported, so `NotSupportedException`:

- Tiled images, and frames of different sizes. An image with strips and without `TileWidth` is not tiled.
- A compression code other than none, CCITT 1D, Group 3, Group 4, LZW, JPEG, Deflate and PackBits, including old-style JPEG (6).
- Group 3 2D coding, and Group 4 uncompressed mode when `T6Options` allows it.
- A `PhotometricInterpretation` other than white-is-zero, black-is-zero, RGB, palette, CMYK and YCbCr, and a separated image with an `InkSet` other than CMYK or other than 4 inks.
- `SampleFormat` signed integer or undefined, and float CMYK.
- Float samples of 16 bits or more that are not 32-bit, such as 16-bit float, and float samples together with integer samples. Below 16 bits there are no float samples, so they are read as integers.
- More than 32 bits per sample, bits per sample that the color decoders do not handle, unequal bits per channel, YCbCr other than 8 bits per channel, and CMYK other than 8 or 16 bits.
- More than one extra sample, an extra sample of unspecified data, and a grey or palette image with an extra sample.
- The floating-point predictor on floating point samples, strips with `StripRowCounts` other than the rows that `RowsPerStrip` gives, `FillOrder` 2 with more than 1 bit per pixel, and JPEG compression of a separated image.
- A JPEG strip that uses a JPEG feature that the JPEG decoder does not implement, such as arithmetic coding.
- Planar YCbCr with JPEG compression and subsampled chroma. Chroma planes of the full size decode.
- Planar and palette images with JPEG compression, and lossless JPEG strips, when the image or the JPEG frame is not 8-bit.
- Chunky images with JPEG compression and four samples per pixel.
- A lossless JPEG strip after a DCT strip in a chunky YCbCr image without `JPEGTables`.

A strip that runs past the end of the file keeps what its codec decoded before the data ran out, for every compression, and the rest of the strip is 0. The decoder catches an `InvalidImageContentException` from inside such a strip, so a strip that is also corrupt keeps what decoded before the bad data, and the rest is 0. A JPEG strip whose component count is not the number of samples per pixel still throws. A codec can drop some bytes that the file holds: a PackBits literal run cut by the end of the file is dropped whole, so up to 128 bytes come out as 0. The result is the same on every run.

The CR2 decoder ([#392](https://github.com/PinataLabs/ImagePastel/issues/392)) has the same allowed exceptions but a narrower `NotSupportedException`: only sRAW and mRAW files throw it, and a JPEG the CR2 file holds that the JPEG decoder cannot read is invalid content. A truncated CR2 strip throws `InvalidImageContentException`; a truncated TIFF strip decodes as 0.

### Compression Formats

|                           |Encoder|Decoder|Comments                  |
|---------------------------|:-----:|:-----:|--------------------------|
|None                       |   Y   |   Y   |                          |
|Ccitt1D                    |   Y   |   Y   |                          |
|PackBits                   |   Y   |   Y   |                          |
|CcittGroup3Fax             |   Y   |   Y   |                          |
|CcittGroup4Fax             |   Y   |   Y   |                          |
|Lzw                        |   Y   |   Y   | Based on ImageSharp GIF LZW implementation - this code could be modified to be (i) shared, or (ii) optimised for each case |
|Old Jpeg                   |       |       | We should not even try to support this |
|Jpeg (Technote 2)          |   Y   |   Y   |                          |
|Deflate (Technote 2)       |   Y   |   Y   | Based on PNG Deflate.    |
|Old Deflate (Technote 2)   |       |   Y   |                          |

### Photometric Interpretation Formats

|                           |Encoder|Decoder|Comments                  |
|---------------------------|:-----:|:-----:|--------------------------|
|WhiteIsZero                |   Y   |   Y   | General + 1/4/8-bit optimised implementations |
|BlackIsZero                |   Y   |   Y   | General + 1/4/8-bit optimised implementations |
|Rgb (Chunky)               |   Y   |   Y   | General + Rgb888 optimised implementation |
|Rgb (Planar)               |       |   Y   | General implementation only |
|PaletteColor               |   Y   |   Y   | General implementation only |
|TransparencyMask           |       |       |                          |
|Separated (TIFF Extension) |       |   Y   | CMYK ink set only, 8 and 16-bit, chunky and planar. Converted to RGB with the same CMYK-to-RGB formula as the JPEG decoder. An embedded CMYK profile is exposed as `TiffMetadata.EmbeddedIccProfile` (not as the pixel profile), and is applied to the CMYK samples instead of the formula when `ColorProfileConversion` asks for a conversion. |
|YCbCr (TIFF Extension)     |       |   Y   |                          |
|CieLab (TIFF Extension)    |       |       |                          |
|IccLab (TechNote 1)        |       |       |                          |

### Baseline TIFF Tags

|                           |Encoder|Decoder|Comments                  |
|---------------------------|:-----:|:-----:|--------------------------|
|NewSubfileType             |       |       |                          |
|SubfileType                |       |       |                          |
|ImageWidth                 |   Y   |   Y   |                          |
|ImageLength                |   Y   |   Y   |                          |
|BitsPerSample              |   Y   |   Y   |                          |
|Compression                |   Y   |   Y   |                          |
|PhotometricInterpretation  |   Y   |   Y   |                          |
|Thresholding               |       |       |                          |
|CellWidth                  |       |       |                          |
|CellLength                 |       |       |                          |
|FillOrder                  |       |   Y   | 						   |
|ImageDescription           |   Y   |   Y   |                          |
|Make                       |   Y   |   Y   |                          |
|Model                      |   Y   |   Y   |                          |
|StripOffsets               |   Y   |   Y   |                          |
|Orientation                |       |   -   | Ignore. Many readers ignore this tag. |
|SamplesPerPixel            |   Y   |   -   | Currently ignored, as can be inferred from count of BitsPerSample. |
|RowsPerStrip               |   Y   |   Y   |                          |
|StripByteCounts            |   Y   |   Y   |                          |
|MinSampleValue             |       |       |                          |
|MaxSampleValue             |       |       |                          |
|XResolution                |   Y   |   Y   |                          |
|YResolution                |   Y   |   Y   |                          |
|PlanarConfiguration        |       |   Y   | Encoding support only chunky. |
|FreeOffsets                |       |       |                          |
|FreeByteCounts             |       |       |                          |
|GrayResponseUnit           |       |       |                          |
|GrayResponseCurve          |       |       |                          |
|ResolutionUnit             |   Y   |   Y   |                          |
|Software                   |   Y   |   Y   |                          |
|DateTime                   |   Y   |   Y   |                          |
|Artist                     |   Y   |   Y   |                          |
|HostComputer               |   Y   |   Y   |                          |
|ColorMap                   |   Y   |   Y   |                          |
|ExtraSamples               |       |   Y   | Unspecified alpha data is not supported. |
|Copyright                  |   Y   |   Y   |                          |

### Extension TIFF Tags

|                           |Encoder|Decoder|Comments                  |
|---------------------------|:-----:|:-----:|--------------------------|
|NewSubfileType             |       |       |                          |
|DocumentName               |   Y   |   Y   |                          |
|PageName                   |       |       |                          |
|XPosition                  |       |       |                          |
|YPosition                  |       |       |                          |
|T4Options                  |       |   Y   |                          |
|T6Options                  |       |       |                          |
|PageNumber                 |       |       |                          |
|TransferFunction           |       |       |                          |
|Predictor                  |   Y   |   Y   | only Horizontal          |
|WhitePoint                 |       |       |                          |
|PrimaryChromaticities      |       |       |                          |
|HalftoneHints              |       |       |                          |
|TileWidth                  |       |   -   |                          |
|TileLength                 |       |   -   |                          |
|TileOffsets                |       |   -   |                          |
|TileByteCounts             |       |   -   |                          |
|BadFaxLines                |       |       |                          |
|CleanFaxData               |       |       |                          |
|ConsecutiveBadFaxLines     |       |       |                          |
|SubIFDs                    |       |   -   |                          |
|InkSet                     |       |   Y   | Only 1 (CMYK), the default. Other ink sets throw `NotSupportedException`. |
|InkNames                   |       |       |                          |
|NumberOfInks               |       |   Y   | Only 4.                  |
|DotRange                   |       |       |                          |
|TargetPrinter              |       |       |                          |
|SampleFormat               |       |   -   |                          |
|SMinSampleValue            |       |       |                          |
|SMaxSampleValue            |       |       |                          |
|TransferRange              |       |       |                          |
|ClipPath                   |       |       |                          |
|XClipPathUnits             |       |       |                          |
|YClipPathUnits             |       |       |                          |
|Indexed                    |       |       |                          |
|JPEGTables                 |       |       |                          |
|OPIProxy                   |       |       |                          |
|GlobalParametersIFD        |       |       |                          |
|ProfileType                |       |       |                          |
|FaxProfile                 |       |       |                          |
|CodingMethods              |       |       |                          |
|VersionYear                |       |       |                          |
|ModeNumber                 |       |       |                          |
|Decode                     |       |       |                          |
|DefaultImageColor          |       |       |                          |
|JPEGProc                   |       |       |                          |
|JPEGInterchangeFormat      |       |       |                          |
|JPEGInterchangeFormatLength|       |       |                          |
|JPEGRestartInterval        |       |       |                          |
|JPEGLosslessPredictors     |       |       |                          |
|JPEGPointTransforms        |       |       |                          |
|JPEGQTables                |       |       |                          |
|JPEGDCTables               |       |       |                          |
|JPEGACTables               |       |       |                          |
|YCbCrCoefficients          |       |   Y   |                          |
|YCbCrSubSampling           |       |   Y   |                          |
|YCbCrPositioning           |       |       |                          |
|ReferenceBlackWhite        |       |   Y   |                          |
|StripRowCounts             |   -   |   -   | See RFC 2301 (File Format for Internet Fax). |
|XMP                        |   Y   |   Y   |                          |
|ImageID                    |       |       |                          |
|ImageLayer                 |       |       |                          |

### Private TIFF Tags

|                           |Encoder|Decoder|Comments                  |
|---------------------------|:-----:|:-----:|--------------------------|
|Wang Annotation            |       |       |                          |
|MD FileTag                 |       |       |                          |
|MD ScalePixel              |       |       |                          |
|MD ColorTable              |       |       |                          |
|MD LabName                 |       |       |                          |
|MD SampleInfo              |       |       |                          |
|MD PrepDate                |       |       |                          |
|MD PrepTime                |       |       |                          |
|MD FileUnits               |       |       |                          |
|ModelPixelScaleTag         |       |       |                          |
|IPTC                       |   Y   |   Y   |                          |
|INGR Packet Data Tag       |       |       |                          |
|INGR Flag Registers        |       |       |                          |
|IrasB Transformation Matrix|       |       |                          |
|ModelTiepointTag           |       |       |                          |
|ModelTransformationTag     |       |       |                          |
|Photoshop                  |       |       |                          |
|Exif IFD                   |       |   -   | 0x8769 SubExif           |
|ICC Profile                |   Y   |   Y   |                          |
|GeoKeyDirectoryTag         |       |       |                          |
|GeoDoubleParamsTag         |       |       |                          |
|GeoAsciiParamsTag          |       |       |                          |
|GPS IFD                    |       |       |                          |
|HylaFAX FaxRecvParams      |       |       |                          |
|HylaFAX FaxSubAddress      |       |       |                          |
|HylaFAX FaxRecvTime        |       |       |                          |
|ImageSourceData            |       |       |                          |
|Interoperability IFD       |       |       |                          |
|GDAL_METADATA              |       |       |                          |
|GDAL_NODATA                |       |       |                          |
|Oce Scanjob Description    |       |       |                          |
|Oce Application Selector   |       |       |                          |
|Oce Identification Number  |       |       |                          |
|Oce ImageLogic Characteristics|       |       |                          |
|DNGVersion                 |       |       |                          |
|DNGBackwardVersion         |       |       |                          |
|UniqueCameraModel          |       |       |                          |
|LocalizedCameraModel       |       |       |                          |
|CFAPlaneColor              |       |       |                          |
|CFALayout                  |       |       |                          |
|LinearizationTable         |       |       |                          |
|BlackLevelRepeatDim        |       |       |                          |
|BlackLevel                 |       |       |                          |
|BlackLevelDeltaH           |       |       |                          |
|BlackLevelDeltaV           |       |       |                          |
|WhiteLevel                 |       |       |                          |
|DefaultScale               |       |       |                          |
|DefaultCropOrigin          |       |       |                          |
|DefaultCropSize            |       |       |                          |
|ColorMatrix1               |       |       |                          |
|ColorMatrix2               |       |       |                          |
|CameraCalibration1         |       |       |                          |
|CameraCalibration2         |       |       |                          |
|ReductionMatrix1           |       |       |                          |
|ReductionMatrix2           |       |       |                          |
|AnalogBalance              |       |       |                          |
|AsShotNeutral              |       |       |                          |
|AsShotWhiteXY              |       |       |                          |
|BaselineExposure           |       |       |                          |
|BaselineNoise              |       |       |                          |
|BaselineSharpness          |       |       |                          |
|BayerGreenSplit            |       |       |                          |
|LinearResponseLimit        |       |       |                          |
|CameraSerialNumber         |       |       |                          |
|LensInfo                   |       |       |                          |
|ChromaBlurRadius           |       |       |                          |
|AntiAliasStrength          |       |       |                          |
|DNGPrivateData             |       |       |                          |
|MakerNoteSafety            |       |       |                          |
|CalibrationIlluminant1     |       |       |                          |
|CalibrationIlluminant2     |       |       |                          |
|BestQualityScale           |       |       |                          |
|Alias Layer Metadata       |       |       |                          |
