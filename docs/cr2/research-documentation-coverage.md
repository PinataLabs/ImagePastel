# Is public CR2 documentation enough to write a decoder without copyleft code?

Research for wayfinder ticket #382 (map #381). Licensing rules: ADR 0005 and `CLAUDE.md`. No LibRaw, rawspeed, dcraw or SixLabors/ImageSharp source was read. Only documentation pages and tag tables were read.

## Verdict

**Mostly yes, with two real dependencies on sample-file work.**

The container (TIFF/IFD layout), the lossless JPEG codec (ITU T.81 Annex H), slicing, sensor borders, white balance and the DNG-defined levels and crop semantics are covered by permitted sources. The gaps are where documentation is silent or where the exact numbers live only in tables: per-model black and white levels, per-model colour matrices, sRAW/mRAW YCbCr-to-RGB scaling, and CFA phase for a few bodies. Black levels, CFA phase and slice layout can be settled by inspecting sample files. Colour matrices cannot be derived from a sample file alone and need a data source with a clear licence (gap G2).

**Caveat on evidence.** Laurent Clévy's primary page (`lclevy.free.fr/cr2/`) timed out from the research environment on every attempt (IPv4 timeout, IPv6 refused), and the Wayback Machine was blocked. Claims attributed to Clévy below come from documentation that cites or restates his work: the `libcraw2` docs (`libcraw2_dev.md`, `user_manual.md`, `databases.md`, listing of `docs/`) and the libopenraw CR2 format page. They are **not verified against his page or his two PDF posters**. Re-check them before the lossless-JPEG slice is written (see Follow-ups). Only documentation was read, never `libcraw2` source.

## Source inventory

| Source | What it covers |
|---|---|
| Clévy, CR2 notes + posters (`cr2_poster.pdf`, `cr2_lossless.pdf` in libcraw2 `docs/`) | File layout, tags, Canon's lossless JPEG variant, slice handling, sRAW/mRAW. Primary page unreachable here. |
| libcraw2 `docs/` (`cr2_database.txt`, `dng_info.txt`, `unknow_tags.txt`, `cameras.txt`), `databases.md`, `user_manual.md`, `libcraw2_dev.md` | Per-camera JPEG properties and slice values, sensor and black-mask borders, DNG-derived black/white levels and matrices. The repo is GPLv2: read its docs, never its code. Data files sit in a GPL repository; reuse terms are unclear. |
| libopenraw CR2 format page (docs only; project is LGPL, read as documentation) | Header, IFD3, `0xC640`, half-width JPEG note. |
| ITU T.81 (in repo: `src/ImagePastel/Formats/Jpeg/itu-t81.pdf`) | Annex H lossless mode: SOF3, predictors 1-7, point transform, Huffman-coded differences, restart intervals. |
| TIFF 6.0 (in repo: `src/ImagePastel/Formats/Tiff/TIFF-v6.pdf`) | IFD structure, field types, strips, `Orientation`. |
| Adobe DNG specification (cited for semantics; not re-fetched) | Meaning of `BlackLevel`, `WhiteLevel`, `ActiveArea`, `DefaultCropOrigin/Size`, `CFAPattern`, `ColorMatrix1/2`, `AsShotNeutral`, lossless JPEG compression (7). Gives semantics, not Canon's values. |
| ExifTool Canon tag table (`exiftool.org/TagNames/Canon.html`) | MakerNote tags: `SensorInfo` (0x00E0), `ColorData1..12` offsets and versions, `CameraSettings` (SRAWQuality), `CMP1`; many tags marked unknown (`?`). |

## Coverage by topic

| Topic | Covered by | Status |
|---|---|---|
| IFD layout | libopenraw/Clévy: TIFF header, `CR` at bytes 8-9, version 2.0 at 10-11, IFD3 offset at 12-15. IFD0 holds main image and Exif; IFD3 is the CFA. TIFF 6.0 for the rest. Existing repo TIFF IFD parsing applies. | Covered |
| Raw IFD | IFD3 holds the raw strip (StripOffsets/ByteCounts); the lossless JPEG stream is inside the strip. | Covered |
| Slicing `0xC640` | Three SHORTs. libopenraw: "1, x, y", x is the first slice's column count, y the second's; the meaning of the leading 1 is stated as unknown. libcraw2's manual prints values such as `[8,1296,1296]` (60D) and `[1,2784,2784]` (7D II). These fit "n slices of width w1, then one of width w2", but that reading is inferred, not stated by any source I could read. Output is reassembled slice by slice: top to bottom, then left to right. | Partly covered (G5) |
| Lossless JPEG variants | T.81 Annex H gives the codec. Canon specifics: raw uses original lossless JPEG (same as DNG); the JPEG width is half the sensor width because each sample holds 2 CFA values (2 components). libcraw2's database records `jpeg_bits`, `jpeg_wide`, `jpeg_high`, `jpeg_comp` (2, 3 or 4 components), `hsf`/`vsf` per model. | Covered by T.81 plus Clévy; variants to enumerate (G1) |
| Bit depths | libcraw2 database `jpeg_bits` per model (a 60D mraw sample reports 15 bits). Precision is also in every SOF3 header, so the decoder reads it. | Covered; header is authoritative |
| sRAW / mRAW | YCbCr, 3 components, sub-sampled (libcraw2 labels "YUV411/mraw/sraw1"). `SRAWQuality`: 1 = sRAW1 (mRAW), 2 = sRAW2 (sRAW). Non-standard Exif tags 0x4997 (sRAW WB ratio), 0x4998 (raw WB ratio), 0x4999 (JPEG HSF/VSF). libcraw2 says its YUV export can interpolate "matching dcraw", so no document defines the interpolation convention. | Layout covered; colour transform is a gap (G3) |
| Black levels / masked areas | `SensorInfo` (0x00E0): SensorWidth/Height, Left/Top/Right/BottomBorder, BlackMaskLeft/Top/Right/BottomBorder (strips used to compute the average black level). `ColorData` tables carry `PerChannelBlackLevel`, `AverageBlackLevel`, `NormalWhiteLevel`, `SpecularWhiteLevel`. DNG `BlackLevel` semantics from the DNG spec. | Covered structurally; per-model use is a gap (G4) |
| Sensor crop | `SensorInfo` borders define the active area; DNG `ActiveArea`/`DefaultCropOrigin/Size` give the semantics. libcraw2 notes a `vShift` flag: first sensor line starts `G2 B` instead of `R G1`. | Covered; CFA phase quirk is a gap (G6) |
| White balance | `ColorData` `WB_RGGBLevelsAsShot` and `ColorTempAsShot`. Offsets: ColorData1 25/29; ColorData2 34/38; ColorData3 63/67; ColorData4, 6, 7, 8 at 63/67 (ColorData4 via ColorCoefs at 63); ColorData9 71/75; ColorData10 85/89; ColorData11 and 12 105/109. `ColorDataVersion`: 1 (ColorData3), 2-9 (ColorData4), 10-11 (6, 7), 12-15 (8), 16-19 (9), 32-33 (10), 34/48 (11), 64-67 (12); ColorData1/2 carry no version. | Covered for recent bodies; older ones need checks (G7) |
| Colour matrices | Not in the MakerNote on older bodies. libcraw2's `dng_info.txt` was built by running Adobe DNG Converter on samples and reading `ColorMatrix2`, `BlackLevel`, `WhiteLevel` with ExifTool. | Gap (G2) |
| Orientation | Standard TIFF/Exif `Orientation` (0x0112) in IFD0, per TIFF 6.0. | Covered |

## Gaps and how to settle each

| # | Gap | Settle from samples plus reference tool output? |
|---|---|---|
| G1 | Full list of lossless JPEG variants Canon uses (1-4 components, bit depths 12/14/15/16, `hsf/vsf` combinations, Huffman table shapes, restart markers or point transforms). The database is per model; a decoder must be general. | Yes. Parse SOF3/DHT/SOS headers of a sample per body and compare decoded values with a reference tool's output (running LibRaw/dcraw as a black-box oracle is allowed by ADR 0005). |
| G2 | Per-camera colour matrices. Not derivable from a file; no documented formula. | **No**, not from samples alone. Options: (a) Adobe DNG Converter output on samples, reading `ColorMatrix1/2` with ExifTool (the method libcraw2 documents); (b) published measurements or academic data; (c) own calibration against chart shots. Needs a licence decision. The map already settles the fallback: unknown camera uses a fallback and is flagged. |
| G3 | sRAW/mRAW YCbCr to RGB: matrix, range offsets, chroma upsampling, scaling by the 0x4997 ratios. Not explained in the docs read. | Partly. Fit matrix and offsets by comparing reference RGB output with decoded YCbCr; sub-sampling is in the header. Late slice. |
| G4 | Per-model black and white levels: which of `PerChannelBlackLevel`, masked-area average, or `NormalWhiteLevel`/`SpecularWhiteLevel` is right for each model; ColorData1/2 expose none. | Largely yes. The masked area is in the file; check its average against reference output. White level can be checked against sample histograms and DNG Converter output. |
| G5 | Exact meaning of `0xC640` values (first SHORT unknown per libopenraw; Clévy's page unread). | Yes. Decode samples and check the values reproduce the image width. |
| G6 | CFA phase (RGGB vs GBRG after crop, the `vShift` case) and crop origin per model. | Yes. Compare against reference output on samples; DNG `ActiveArea` semantics fix the arithmetic. |
| G7 | ColorData layouts for old bodies (no version field) and the many `?` tags. | Yes for the needed fields (WB): verify against ExifTool's value per sample. Unknown tags stay unused. |
| G8 | libopenraw reports that Canon's own software modifies RAW files and other software may fail on them. | Partly: only with such converted samples. Likely out of normal scope. |

## Follow-ups worth a ticket

1. Read Clévy's page and both posters directly (unreachable from this environment) and re-check the slice and variant claims.
2. Decide the data source and licence for colour matrices (G2).
3. Plan the sample corpus: bodies covering each ColorData version, each component count, sRAW and mRAW.
4. Decide whether libcraw2's data files (GPL repo) may serve as reference data or only as hints.

## References

- Clévy, "Inside the Canon RAW format version 2": http://lclevy.free.fr/cr2/ (unreachable during research)
- libcraw2 docs only: https://github.com/lclevy/libcraw2
- libopenraw CR2: https://libopenraw.pages.freedesktop.org/formats/cr2 and https://wiki.freedesktop.org/libopenraw/Canon_CR2/
- ExifTool Canon tags: https://exiftool.org/TagNames/Canon.html
- ITU-T T.81 and TIFF 6.0: PDFs in the repo
- Adobe DNG specification
