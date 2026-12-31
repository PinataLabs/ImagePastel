# Can CR3 reading be added without copyleft code?

Research for the maintainer. Licensing rules: ADR 0005 and `CLAUDE.md`. Code citations are `file:line` at `origin/main` `5f9441b71`. The local checkout used for the research was 51 commits behind it and lacked the CR2 release.

Evidence tags: **[V]** verified by me (bytes, a tool run, or the page or code itself). **[S]** stated by the cited source, not checked. **[I]** my inference. Nothing here is a legal opinion.

No LibRaw, rawspeed, dcraw, other copyleft raw decoder or SixLabors/ImageSharp source was opened, and none of the `canon_cr3` scripts. No CRX constant in this note comes from memory.

## Verdict

> **Later result.** The rules of the lossless form are now known, from the documents below and from the samples. [`crx.md`](crx.md) lists them with their sources, and replaces what this note says about the lossless codec in this verdict and in section 1. The parts about C-RAW stand.

**Container, metadata and embedded previews: yes.** Permitted sources and the files themselves cover them.

**The raw image codec (CRX): not from published permitted sources alone.** They give the structure (headers, a 5/3 wavelet, adaptive Golomb-Rice coding with a run mode, per-segment quantisation). They do not give the discrete values and rules that bit-exact decoding needs: the escape code, the adaptation constants, the edge handling, the quantiser step table. **[V]** for what the documents I read contain; patents I could not fetch are listed under [Patents](#2-patents).

Black-box sample work can probably close the gap for **lossless RAW** and might not for **lossy C-RAW** **[I]**. Four Canon patents that describe parts of this codec show as active until 2036 to 2039.

**Recommendation.** Ship preview and metadata reading first. It needs no codec, no ADR change and no codec patent. Decide on the codec separately: a patent review, then a time-boxed lossless RAW spike from the permitted sources with a stop rule. Do not amend ADR 0005 to read LibRaw.

## 1. Can CRX be implemented from permitted sources?

### What the permitted sources are

| Source | What it gives | Licence or standing |
|---|---|---|
| Laurent Clévy, [`canon_cr3` readme](https://github.com/lclevy/canon_cr3/blob/master/readme.md) (version 16sep2026) | Container, `CMP1` fields, tile, plane and subband headers for codec "v1", hex dumps, one paragraph each on lossless and lossy coding | Repository `LICENSE` is **GPL-3.0**; I found no separate licence for the prose **[V]**. Prose only was read. Its codec sections contain header tables and hex dumps, no algorithm or pseudocode **[V]**. It credits the codec's reverse engineering to Alexey Danilchenko, whose decoder is LibRaw's, and `CMP1` bytes 10 to 36 to him **[S]** |
| [US 9,942,569](https://patents.google.com/patent/US20160323602A1/en) (Canon) | Wavelet, subband order, prediction, Golomb-Rice coding, how the Golomb parameter K is updated, run mode | Patent |
| [US 10,609,393](https://patents.google.com/patent/US10609393B2/en) (Canon) | Switching between JPEG-LS style run coding (MELCODE) and prediction | Patent |
| [US 10,776,956](https://patents.google.com/patent/US10776956B2/en) (Canon) | Lossy RAW: channel transform, 5/3 filter, quantisation parameters per segment of lines, header hierarchy with a QP block | Patent |
| [US 10,638,162](https://patents.google.com/patent/US10638162B2/en) (Canon) | Replacing over-budget subbands, which a decoder treats as zeros | Patent |
| [ExifTool Canon tags](https://exiftool.org/TagNames/Canon.html) | `CMP1` and `IAD1` field names, MakerNote and timed metadata | Documentation |
| ITU-T [T.87](https://www.itu.int/rec/T-REC-T.87) and T.800 | JPEG-LS run mode and median predictor; the reversible 5/3 lifting steps | Standards |

The patent points in detail, all **[V]** as text of the patents:

- US 9,942,569, description: three wavelet levels, ten subbands coded LL3 first; integer 5/3 filter; median edge detection (MED) prediction for LL, vertical for HL, horizontal for LH, none for HH (a second embodiment predicts LL only); prediction error mapped to `2d` or `-2d-1`; Golomb-Rice as zeros, a one, then K low bits; K moves by one according to the range of K that would give the shortest code for an estimated next symbol; a correction from the K above; run mode when the four neighbours are equal, "the same as that of JPEG-LS".
- US 10,609,393, description: run mode entry on zero local gradients, MELCODE with JPEG-LS termination, limited by position on the line.
- US 10,776,956, description: `QpSb = QpBs x alpha + beta` per channel and subband (Equation 5); `QpBs` coded the same way as the coefficients; headers `main_header`, `tile_header`, `qp_header`, `channel_header`, `sb_header`.

A patent describes embodiments, not the shipped bitstream. That CRX follows these ones is **[I]**, supported by Clévy citing the first, by the ten subbands per plane in the files **[V]**, and by the QP block found below.

### What the bytes add

- Lossless RAW has `CMP1` wavelet levels 0 and one subband per plane; C-RAW has 3 levels and ten **[V]**, on every file whose stream I dumped.
- All 110 Canon CR3 files in the raw.pixls.us catalogue have 14 stored bits and 4 planes in `CMP1` **[V]**.
- Lossless images have `CMP1` version `0x100`. C-RAW is `0x100` on the DIGIC 8 bodies and `0x200` on the 1D X III, R5, R6, R6 II, R7, R8, R50, R6 III, R5 II and V1 samples, with markers `ff11`/`ff12`/`ff13` **[V]**. Clévy's table says the version is always `0x100` ([readme, CMP1](https://github.com/lclevy/canon_cr3/blob/master/readme.md)), so it is out of date there.
- In the two `0x200` tiles checked, the tile header holds a number (10001 and 51262) that equals, after padding to 8 bytes, the tile size minus the four plane sizes **[V]**. That is a per-tile data block ahead of the planes, and matches the patent's `qp_data_size` **[I]**.

### Item by item

"Bit-exact" asks whether someone could write that part exactly from the documents. "Settle" is by sample files plus a reference tool's output, which ADR 0005 allows.

| Item | Best permitted source | Completeness | Bit-exact now? | How to settle, and how hard |
|---|---|---|---|---|
| Finding the coded image in the file | Clévy; bytes | Full | Yes | n/a |
| `CMP1` header | Clévy, ExifTool, bytes | Fields needed to decode are named | Yes for the fields seen | Extended header and encoding type 3 need files that use them |
| Tile, plane, subband headers, `0x100` | Clévy | Mostly. Trailing bit field only "likely" | Nearly | Easy: sizes must add up |
| Headers and tile data block, `0x200` | Clévy (markers, sizes); US 10,776,956 | Partial | No | Moderate to hard |
| Two-tile images (DIGIC 8 sensors) | Clévy: tile size only | How tiles join, above all under the wavelet, is missing | No | Moderate |
| Plane order, CFA mapping | Clévy (inferred from dumps) | Partial | Probably | Easy |
| Starting values, level offset, output clamp | None | Missing | No | Easy for lossless |
| Prediction per subband, edges | US 9,942,569 (two embodiments) | Which one CRX uses is unstated | No | Easy lossless, moderate lossy |
| Golomb-Rice code, long-code escape | US 9,942,569 (plain code only) | Escape and limits missing | No | Moderate |
| K adaptation | US 9,942,569 | Rule shape given; constants, start values and cap not | No | Moderate |
| Run mode | T.87; US 9,942,569; US 10,609,393 | Base algorithm full; CRX's departures unstated | No | Moderate |
| "Rounded bits", "supports partial" header flags | Clévy (names only) | Missing | No | Unknown; needs files that set them |
| 5/3 inverse wavelet, three levels | US patents; T.800 | Filter known; rounding and extension assumed equal to T.800 | Probably, within one tile | Moderate, visible only through final pixels |
| Subband sizes at odd sizes and tile edges | None for CRX | Missing | No | Moderate |
| Quantiser value to step size | US 10,776,956 gives only Equation 5 | **Missing** | No | **Hard**: solve from pixels |
| Coding of the QP block (`0x200`), QP fields (`0x100`) | US 10,776,956; Clévy (bit position) | Partial | No | Hard |
| Encoding type 3 (RAW burst) | None | Missing | No | Blocked: no CC0 sample |

### How hard the black-box work is

- **Lossless: moderate [I].** The reference mosaic gives the true value of every sample, so each prediction residual is known. The first wrong sample points at one rule, and a candidate rule can be checked against the actual bits. Each subband also states its size, which checks the whole entropy decode. The structure to search is small and close to JPEG-LS.
- **Lossy: hard, outcome uncertain [I].** The reference shows final pixels only, after dequantisation and three wavelet levels. One useful technique: edit a real file's subbands (for example zero all but one coefficient), run the reference tool on it, and read step sizes and rounding off the response. Running a tool is allowed. Bit-exactness is not guaranteed, and a tolerance-based result would be a weaker standard than CR2's mosaic SHA-256.

### Model memory is a contamination risk

An implementing agent may have seen LibRaw's decoder in training and could reproduce its constants without opening it. ADR 0005 does not cover this. A spike should record, for every constant, the patent paragraph or the sample experiment that produced it, and treat an unexplained constant as a defect. Whether that is enough is your call.

### Other implementations: none is usable as a source

| Project | Claimed licence | Provenance, from its own documents | Result |
|---|---|---|---|
| [kamenlevi/libcrx](https://github.com/kamenlevi/libcrx) | Apache-2.0 | README says "clean room", but `SPEC.md` says LibRaw and rawspeed source "is consulted to understand behaviour, never copied" **[V]** | Off limits |
| [visualcommons/rawshift](https://github.com/visualcommons/rawshift) | MPL-2.0 | Its CR3 reference document takes codec rules from LibRaw's `crx.cpp` **[V]** | Off limits |
| [inexin/Egami](https://github.com/inexin/Egami) (.NET) | MIT | `docs/references.md`: the CRX specification was written by a study-only session after reading LibRaw **[V]** | Off limits under ADR 0005 |
| [ybouane/flashraw](https://github.com/ybouane/flashraw) | MIT OR Apache-2.0 | No origin statement found in the README; its site did not answer | Unverified; do not read |

I read provenance statements and grepped for them, not codec source. A grep of the first two documents did print a few lines of LibRaw-derived behaviour; none is used here.

## 2. Patents

Status and expiry are as Google Patents showed them when fetched.

| Patent (application) | Priority | Status | Expected expiry | Subject | Independent claims, as listed on the page |
|---|---|---|---|---|---|
| [US 9,942,569 B2](https://patents.google.com/patent/US20160323602A1/en) (US 2016/0323602; family JP 6512927) | 2015-04-28 | Active | 2036-04-26 | K adaptation for wavelet coefficients | Encoding apparatus, method, program, in the published application US 2016/0323602. The granted claims were not read **[V]** |
| [US 10,609,393 B2](https://patents.google.com/patent/US10609393B2/en) | 2016-04-14 | Active | 2037-04-10 | Run mode selection | Encoding **[V]** |
| [US 10,776,956 B2](https://patents.google.com/patent/US10776956B2/en) (US 2018/0365863) | 2017-06-19 | Active | 2039-01-05 (adjusted) | Lossy RAW quantisation | Coding apparatus, method and program (1, 17, 19), and **decoding** apparatus, method and program (**15, 18, 20**) for data produced by the claim 1 coder **[V]** |
| [US 10,638,162 B2](https://patents.google.com/patent/US10638162B2/en) | 2015-10-23 | Active | 2036-12-05 (adjusted) | Code-amount control by subband | Coding method and apparatus **[V]** |

These patents are both the best description of the codec and the possible obstacle. Whether a decoder falls under any claim is a question for someone qualified, above all the decoding claims (15, 16, 18 and 20) of US 10,776,956 for C-RAW. The claims read in the other three cover encoding only **[V]**.

**Candidates not examined.** A Google Patents query (Canon, wavelet, RAW, Golomb) returned these by title; Google then refused automated fetches, so their content and status are unverified: US 10,491,854, US 10,951,891, US 11,082,698, US 11,140,392, US 11,508,036 (title mentions decoding raw images), US 10,771,785, US 11,336,896, US 10,360,660, US 10,778,994, US 2017/0155902. US 9,942,569 also cites JP 4732203 for the K update; not examined. The query is not a full patent search.

## 3. Container

A CR3 file is an ISO base media file (ISO/IEC 14496-12) with major brand `crx ` **[V]**. I could not verify whether that standard is free: iso.org refused the fetch, and search results suggest it is sold (current edition 8, 2026) **[S]**. The generic boxes needed are few (`ftyp`, `moov`, `uuid`, `trak` down to `stsd`, `stsz`, `co64`, `mdat`), and Clévy and the files describe their use.

Layout, dumped from two CC0 files (EOS RP and EOS R5 Mark II) **[V]**:

```
ftyp  'crx ' (compatible 'crx ', 'isom')
moov
  uuid 85c0b687-820f-11e0-8111-f4ce462b6a48     Canon
    CNCV  version string, e.g. CanonCR3_001/00.09.00/00.00.00
    CCTP  holds CCDT records, one per image track
    CTBO  offsets and sizes of the XMP uuid, preview uuid and mdat
    CMT1  TIFF: IFD0 (make, model, orientation)
    CMT2  TIFF: Exif IFD
    CMT3  TIFF: Canon MakerNote
    CMT4  TIFF: GPS
    THMB  small thumbnail
  mvhd
  trak  'vide'  CRAW sample entry with JPEG child: full-size JPEG
  trak  'vide'  CRAW with CMP1 and CDI1/IAD1: small raw image
  trak  'vide'  CRAW with CMP1 and CDI1/IAD1: full raw image
  trak  'meta'  CTMD: timed metadata
  (trak)        dual pixel files add a second full raw image
uuid be7acfcb-97a9-42e8-9c71-999491e3afac       XMP
uuid eaf42b5e-1c98-4b88-b9fb-b7dc406e4d16       PRVW, a 1620x1080 preview
mdat                                            the samples of every track
```

- `CMT1` to `CMT4` are four separate TIFF structures, each with its own header; offsets are relative to the start of that structure **[V]**.
- A track's data is at `co64`, its length in `stsz` **[V]**.
- `CTMD` records are little-endian: size, type, then payload. Types 7, 8 and 9 hold blocks of (size, tag, TIFF) **[V]**. Record layout: [Clévy, CTMD](https://github.com/lclevy/canon_cr3/blob/master/readme.md), [ExifTool CTMD tags](https://exiftool.org/TagNames/Canon.html).
- Field tables for `THMB`, `PRVW`, `CTBO`, `IAD1` and `CMP1` are in Clévy's readme **[S]**; the preview, track and offset fields matched the two files **[V]**.
- A `free` box can appear between top-level boxes, so walk the boxes and do not assume an order **[V]**.

| Decode target | Boxes needed |
|---|---|
| Embedded preview | `ftyp`, `moov`, first `trak` (full-size JPEG); `PRVW` or `THMB` for smaller ones. Exif from `CMT1`, `CMT2`, `CMT4` |
| Metadata | `CNCV`, `CMT1` to `CMT4`, track tables, XMP `uuid`; **`CTMD` for white balance and levels** |
| Raw mosaic | the full raw `trak` (`CMP1`, `IAD1`, `stsz`, `co64`), `mdat`, `CMT3` `SensorInfo`, `CTMD` `ColorData` |
| Developed image | as raw mosaic, plus the model (`CMT1`) and orientation |

## 4. Variants

The catalogue does not label most of these; I identified them from the box headers of all 110 Canon CR3 entries.

| Variant | Findings |
|---|---|
| RAW (lossless) | `CMP1` levels 0 **[V]** |
| C-RAW (lossy) | Levels 3; codec version `0x100` or `0x200` as above **[V]** |
| Dual pixel RAW | A fifth track with a second full-size raw image and the same `CMP1` **[V]**, on R, R5, R6 II, R7 and R8 samples. The first image is the normal picture. What the second holds is not documented ("delta?" in Clévy) **[S]** |
| RAW burst (`CSI_*.CR3`) | Several frames in one file, up to 70, encoding type 3 **[S]** ([Clévy](https://github.com/lclevy/canon_cr3/blob/master/readme.md), [ExifTool `CMP1`](https://exiftool.org/TagNames/Canon.html)). No sample in the catalogue **[V]**. Leave out until one exists |
| HDR PQ | R8 and R5 II samples, `CNCV` `CanonCR3_003`. The full-size image, `PRVW` and `THMB` are **HEVC, not JPEG** **[V]**. The raw tracks are still CRX. The repo has no HEVC decoder, so these files have no embedded preview we can decode |
| Bit depth | 14 in every sample **[V]**. Other depths are unconfirmed |
| CFA phase | Full raw image: RGGB in every sample. Small raw image on DIGIC 8 bodies: GRBG. `IAD1` crop offsets are even **[V]** |
| Tiles | Full image in two tiles on the DIGIC 8 samples, including EOS R crop mode, except the EOS RP crop-mode files (4032 wide); one tile on the others **[V]** |
| `CRM` movies | Same codec in a video file, brand version `CanonCRM0001` **[S]** (Clévy). Out of scope: it is video, and this is a still image library |

Cameras: the catalogue has CR3 files for the EOS R, RP, R3, R5, R5 II, R6, R6 II, R6 III, R7, R8, R10, R50, R50 V, R100, 1D X III, 90D, 200D II, 250D, 850D, Rebel SL3, M50, M50 II, Kiss M, M6 II, M200 and PowerShot SX70 HS, G5 X II, G7 X III and V1 **[V]**. Clévy's [camera table](https://github.com/lclevy/canon_cr3/blob/master/readme.md) adds the R1, R5 C, C50, R6 V and R8 II **[S]**.

## 5. Metadata for development

| Datum | CR3 location | Differs from CR2 | What we have |
|---|---|---|---|
| Sensor size, active area | `CMT3` tag `0x00E0` `SensorInfo` **[V]** | Same tag and layout. The RP sample's borders give 3888x2592, the size of its JPEG | `CanonSensorInfo` parses it as is |
| White balance | `ColorData` (`0x4001`) inside **`CTMD` record type 8**, not in `CMT3` **[V]** on five bodies | CR2 has it in the MakerNote | Parser must reach `CTMD`; `Cr2ColorData` knows no CR3 version |
| Black level | `ColorData` `PerChannelBlackLevel` **[V]** | CR2 measures the masked border | `Cr2BlackLevel` could also work: the masked columns exist |
| White level | `ColorData` `NormalWhiteLevel`, `SpecularWhiteLevel` **[V]** | CR2 detects it from the samples, and so does CR3 ([`development.md`](development.md)) | `RawWhiteLevel` |
| Masked and decoder-valid areas | `IAD1` in `CDI1` | New. `IAD1`'s "active area" is larger than `SensorInfo`'s. In `GLOSSARY.md` terms, the **active area** stays `SensorInfo` | New |
| Orientation | `CMT1` tag `0x0112` **[V]** | Same tag, other container | TIFF reader |
| Model (for the colour matrix) | `CMT1` tag `0x0110` | Same | `Cr2ColorMatrices` |

`ColorData` layouts for CR3, from [ExifTool](https://exiftool.org/TagNames/Canon.html) **[S]**; indexes count 16-bit values:

| Table | Versions | As-shot WB | Black | Normal / specular white | Checked on a sample |
|---|---|---|---|---|---|
| ColorData9 | 16 to 19 (M50, R, RP, 250D, 90D, ...) | 71 | 329 | 796 / 797 | 16, 17, 18, 19 |
| ColorData10 | 32, 33 (1D X III, R5, R6) | 85 | 343 | 810 / 811 | 32, 33 |
| ColorData11 | 34, 48 (R3, R7, R10, R50, R6 II) | 105 | 363 | 640 / 641 | 34, 48 |
| ColorData12 | 64 to 67 (R1, R5 II, R50 V, R6 III, R8 II) | 105 | 383 | 660 / 661 | 64, 65, 66 |

The checked files gave black levels of 509 to 513, except 2047 on the EOS R3 file, and white balance levels with green 1024 **[V]**. Versions 19, 34 and 66 were checked on raw.pixls.us files 8470 (EOS M200), 5051 (EOS R3) and 8964 (EOS R6 Mark III), which are not in the corpus. No file has confirmed version 67. The R5 II, R6 III and V1 files also have a `CTMD` record of type 14, so skip unknown record types by their length **[V]**. Development uses neither white level: [`development.md`](development.md) has the check against reference output.

## 6. Colour matrices

`rawtoaces-data` at the commit we already pin (`e9b8503`, its head when checked) has spectral sensitivities for these CR3 bodies: **EOS R, RP, R5, R5 II (`R5m2`), R6, R6 II (`R6m2`), R10 and 200D II** (the 250D / Rebel SL3; `build/cr2-colour-matrices.md:49` already names it) **[V]**. The four files I opened say `wetadigital`, `lightsaber`, Apache-2.0, the same origin accepted in [#401](https://github.com/PinataLabs/ImagePastel/issues/401).

Every other CR3 body (M50, M50 II, M6 II, M200, 90D, 850D, R3, R7, R8, R50, R50 V, R100, R1, R6 III, 1D X III, the PowerShots) takes `CanonAverage`, flagged, unless a cited sensor sibling is listed (`Cr2ColorMatrices.cs:36`, `:64`) **[V]**. Exif names differ by market (Kiss M, Rebel SL3), so aliases are needed.

One catch: `CanonAverage` is the mean of **every** table entry (`Cr2ColorMatrixTable.cs:61`). Adding CR3 bodies changes how CR2 files without a matrix develop **[V]**. Either accept that and regenerate snapshots, or average the CR2 entries only. **Decided in [#690](https://github.com/PinataLabs/ImagePastel/issues/690):** each format has its own table and average, and CR2 output does not change. `build/cr2-colour-matrices.md` has the measurement.

## 7. Reuse

Paths are under `src/ImagePastel/`.

**As it is**

- `Formats/Raw`: `RawMosaic` (`RawMosaic.cs:23`), `RawDeveloper` (`RawDeveloper.cs:51`), both demosaicers, `RawWhiteLevel.Detect` (`RawWhiteLevel.cs:87`), colour maths, options and output spaces. I found no functional assumption of CR2; the mentions are in comments **[V]**. The public option types shipped with CR2.
- `CanonSensorInfo.Parse` (`Formats/Canon/CanonSensorInfo.cs:73`).
- `DirectoryReader` (`Formats/Tiff/Ifd/DirectoryReader.cs:37`) over a stream slice per `CMT` box; `ReadOnlyMemoryStream` in `Formats/Cr2`.
- `JpegDecoder` for the JPEG previews.

**Needs change**

| What | Where | Change |
|---|---|---|
| `CanonMakerNote` | `Formats/Cr2/CanonMakerNote.cs:42`, `:66` | Takes a CR2 first directory and reads values at file offsets. Add a way in from a standalone TIFF block (`CMT3`, `CTMD`); move to a shared Canon folder |
| `Cr2ColorData` | `Formats/Cr2/Cr2ColorData.cs:17`, `:116-122` | Add versions 16 to 19, 32 to 34, 48, 64 to 67 and indexes 85 and 105; read black and white levels |
| `Cr2ColorMatrices`, table, fit script | `Cr2ColorMatrices.cs:36`, `:64`; `Cr2ColorMatrixTable.cs:61`; `build/cr2-colour-matrices.py` | Add bodies and aliases, share between formats, decide the average |
| `Cr2BlackLevel` | `Cr2BlackLevel.cs:24` | Only if levels are measured instead of read |
| Configuration | `Configuration.cs:235` | Register a CR3 module |

**5/3 wavelet.** `ReversibleWavelet.SynthesizeRow` and `SynthesizeStrip` (`Formats/Jpeg2000/Transform/ReversibleWavelet.cs:16`, `:42`) and `WaveletLayout.Interleave` (`WaveletLayout.cs:24`) work on plain spans and can be called directly **[V]**. The driver `InverseWavelet<T, TSynthesis>.Run` takes a JPEG 2000 `TileComponent` (`InverseWavelet{T,TSynthesis}.cs:28`), so CR3 needs its own. Whether CRX rounds and extends edges as T.800 does is unverified.

**Not reusable.** `LosslessScanDecoder` (CRX is not lossless JPEG). The box parsers are private and tied to their formats and to in-memory files: `ParseBoxHeader` (`Formats/Jxl/JxlContainer.cs:403`), `TryReadBox` (`Formats/Jpeg2000/Jp2/Jp2FileReader.cs:337`).

**New.** A stream-based box reader and CR3 container, a detector, `CTMD` reading, merging `CMT1`, `CMT2` and `CMT4` into one `ExifProfile`, the CRX codec, and the public types (`Cr3Format`, `Cr3Decoder`, `Cr3Metadata`).

## 8. Samples and reference tools

### Samples

[raw.pixls.us](https://raw.pixls.us/) has 110 Canon CR3 files, all CC0, 2.6 GiB in total ([catalogue](https://raw.pixls.us/json/getrepository.php?set=all)) **[V]**. Sizes and SHA-256 are the catalogue's; the files marked * were downloaded and matched. Download URL: `https://raw.pixls.us/getfile.php/<id>/nice/<name>`.

Proposed committed set, 35.6 MiB:

| id | Body, variant | MiB | SHA-256 |
|---|---|---|---|
| 4659 * | R6, C-RAW `0x200`, crop, one tile | 5.03 | `74abb0a113d075ad9887a058082f40dd2a938c4813a08474d82356f11a027778` |
| 4661 * | R6, RAW, crop, one tile | 9.36 | `6156ee9cfd1a61e08719a8309095d05162891fd2adb8dd1505b31d4716dcee05` |
| 4664 | R, C-RAW `0x100`, two tiles | 7.63 | `90bbf397b592f9ce9799477df4affbdf0025578c07eac26f928696b0d40d5121` |
| 4668 | R, RAW, two tiles | 13.53 | `78ef0efef541c2618b9f95915e825726fc31b06f7d61149167f5af620f6b4c30` |

Proposed fetched set, 255 MiB:

| id | Body, variant | MiB | SHA-256 |
|---|---|---|---|
| 4656 * | M50, C-RAW `0x100` | 14.16 | `27a88fdae82516ba136e12c2cc9b934f25dbaaac24d64ab4e5517f8524463594` |
| 4657 * | M50, RAW | 27.04 | `1ba9ad6b51b315b88820eb0fe5fd7f52bc136ba37b1a5ca76825ebfe25b18058` |
| 3279 * | SX70 HS, RAW | 28.65 | `ca34fd5a464ddcca13ff66376da685630045e82050af3136570c7f804bc130c8` |
| 3284 * | SX70 HS, C-RAW | 19.40 | `fef71beb2df8bd94ccf2bd9783e8d696a59f71cce494f94aca4c122fed911e1a` |
| 6585 | R8, HDR PQ, RAW | 27.45 | `7d5c6dbb11ff7e6ee58715d90a20f5d801e8b103f4711ff6ea329ceafcef254c` |
| 6587 | R8, HDR PQ, C-RAW | 13.93 | `df33cf394573645ce03dea1b2e9f0b5cc2b7734e9e3391ee7114151414cf2812` |
| 4611 * | R, dual pixel C-RAW | 27.70 | `cfd118af4477ef37538eb953421572a7a5c80694e59764049223107cc0c9ae83` |
| 4691 | R5, dual pixel RAW, crop | 29.03 | `10a1116bd00e92314b09382b403f76706b1eeab3ce33234a6c75fe25ed289756` |
| 4655 * | 1D X III, RAW | 20.30 | `8f38b9de90eaebefcd54022fcbfdf38e05fb86831c4c976c8ac05c599e63535b` |
| 4654 * | 1D X III, C-RAW `0x200` | 9.70 | `e5755d1414a2dd51fb0120b272058f00b0199861646070c00304d927eb119560` |
| 7883 | R5 II, RAW | 19.58 | `9f88c0ff012924193b7f4497559d133dfe626766d600b5d67689156721739ead` |
| 7884 * | R5 II, C-RAW `0x200` | 7.21 | `6a597497776a6abbfab8fcf12d0086ac7a3f8afea2879d61accf6bbf48d357d7` |
| 8500 | V1, C-RAW `0x200` | 10.89 | `0a0abfd81b3a34fa513ac8ed24c809275160d65b07e892c2eb4353b77c535a31` |

Missing: RAW burst and `CRM`.

**Git LFS.** The free quota is 10 GiB of storage and 10 GiB of bandwidth a month ([GitHub docs](https://docs.github.com/en/billing/concepts/product-billing/git-lfs)) **[V]**. The LFS files in the local checkout total about 447 MiB **[V]**, so the committed set fits (about 483 MiB per full pull, roughly 21 uncached pulls a month against 22 now). Keep the larger set fetched by hash, as for CR2, and do not commit it.

### Reference tools

| Tool | CR3 support | Undeveloped mosaic? |
|---|---|---|
| LibRaw `unprocessed_raw` | Changelog shows CR3 parser work, and the 202611 snapshot adds V1, R6 III, C50 ([Changelog](https://github.com/LibRaw/LibRaw/blob/master/Changelog.txt)) **[S]** | Yes ([#385](https://github.com/PinataLabs/ImagePastel/issues/385)) **[S]**; not run here |
| ExifTool | Reads and writes CR3 ([exiftool.org](https://exiftool.org/)) **[S]** | No: metadata and previews. Also the source of expected preview bytes |
| Adobe DNG Converter | Unverified: Adobe's camera list refused the fetch. Clévy lists DNG Encoder 10.3 for CR3 **[S]** | A DNG holds a mosaic, so it would be a second, non-copyleft black box **[I]** |
| Magick.NET 15.0.0 (`Directory.Packages.props:38`) | Lists `Cr3` as readable through its DNG module; opened both samples **[V]** | No. It returned developed 16-bit sRGB: 3910x2612 (RP, camera JPEG 3888x2592) and 5118x3412 (R5 II, JPEG 5088x3392) **[V]**. Good for tolerance checks only |

## 9. Options and recommendation

| Route | What you get | Cost and risk | ADR 0005 |
|---|---|---|---|
| A. Preview and metadata only | `Image.Load` returns the camera's JPEG; Exif and white balance | Small. No codec patents. HDR PQ files have no decodable preview. CR3 would not mean what CR2 means here | Complies |
| B. Full decode from public documents plus black-box sample work | Lossless likely; C-RAW uncertain | Open-ended experiments; patents to 2039; model-memory risk | Complies |
| C. Amend ADR 0005 to port or read LibRaw | Fastest route to a complete decoder | A port is a derived work, so those files take LibRaw's terms. LibRaw offers LGPL-2.1 or CDDL; CDDL is file-level, so the package would no longer be Apache-2.0 only. Reading `canon_cr3` scripts raises the same issue under GPL-3.0. The patents stay | **Conflicts** |
| D. Clean-room split: one party reads source and writes a specification, another implements | Complete decoder, possibly Apache-2.0 | Needs a legal view. A model trained on the source weakens the separation. This is what Egami did | **Conflicts**: the ADR forbids reading the source while building the decoder, and this is that, at one remove |
| E. Ask a rights holder | Permission or a permissive licence: LibRaw and Danilchenko for the decoder or a specification; Clévy for the prose; Canon for a specification or patent licence | Cheap to ask, answer uncertain. It does not settle patents unless Canon answers | Complies once granted; record it in an ADR |

**Recommended: A now, then B as a gated spike.** Ask Clévy about the prose licence in parallel (E). Reject C. Do not use D without legal advice. A is useful alone and is the first half of every other route.

One point on A: returning the embedded preview by default would differ from CR2, whose `Image.Load` develops. Make the CR3 default target throw `NotSupportedException` until raw decoding exists, or name the preview default as a decision (below).

## Slices

Merge each on its own; keep types `internal` until a release slice, as CR2 did.

| # | Ships | Done-check |
|---|---|---|
| T1 | `*.cr3` under LFS, the committed set, a hash-checked fetch list, a regeneration script for ExifTool JSON, preview SHA-256 and LibRaw mosaic SHA-256 | Expected values committed for all 17 files; CI runs no reference tool |
| C1 | Box reader, `Cr3ImageFormatDetector`, container, `Identify` | Dimensions match ExifTool for every sample; truncated and malformed boxes raise only the allowed exceptions |
| C2 | `CMT1` to `CMT4` and `CTMD`, shared Canon MakerNote and `ColorData`, `Cr3Metadata` | Exif, white balance, `SensorInfo` and levels match ExifTool |
| C3 | Embedded preview target | Extracted bytes match ExifTool's SHA-256; HDR PQ files fail with a clear message |
| F1 | Fuzz target for the container | One hour with no new failure. **Release point for route A** |
| X0 | Maintainer's patent decision, recorded in an issue | Go or no-go for lossless, and separately for C-RAW |
| X1 | Spike: lossless RAW, one plane then all planes of the M50 sample (4657) | Mosaic equals the reference SHA-256, with every constant traced to a document or a recorded experiment. **Stop** if the time box runs out first; keep the experiment log |
| R1 | Lossless for every RAW sample: two tiles, crop, dual pixel first image | Mosaic SHA-256 matches on all of them |
| M1 | CR3 colour matrices and aliases | Matrices reproduce their training patches within the CR2 limit; CR2 behaviour change decided |
| R2 | Development and release of RAW; C-RAW throws `NotSupportedException` | Each RAW sample passes the CR2 developed-image tolerance against Magick.NET |
| X2 | Spike: C-RAW `0x100`, using edited files against the reference | Mosaic SHA-256 matches on 4656. **Stop** on the time box |
| R3 | C-RAW `0x200` | Matches on 4659, 4654 and 7884 |

## Decisions for the maintainer

1. Is preview-and-metadata CR3 support worth releasing by itself, and what does `Image.Load` do with a CR3 before raw decoding exists?
2. Patents: may we ship a decoder while these show as active? Separately for lossless and C-RAW. Get advice before X1 if the answer could be no.
3. Clévy's prose sits in a GPL-3.0 repository and draws on LibRaw-era reverse engineering. Is reading it for facts acceptable? ADR 0005 names his CR2 notes, not this. A new ADR for CR3 should say.
4. Do the Canon patents count as permitted sources? The new ADR should say.
5. Model memory: is per-constant provenance enough, or must the codec be written some other way?
6. Time box for X1 and X2, and is a C-RAW result that is close but not bit-exact acceptable? CR2's standard says no.
7. Keep ADR 0005 as it is (recommended), and ask any rights holder?
8. `CanonAverage`: include CR3 bodies or keep it CR2-only?
9. Public naming: separate `Cr3*` types, with shared Canon code internal (recommended).

## Not verified

- Whether CRX matches the patent embodiments, beyond the points checked in bytes.
- The granted claims of US 9,942,569; only its published application was read.
- The content and status of the candidate patents listed in section 2, and whether that list is complete. Google Patents refused further fetches; Justia did too.
- Whether ISO/IEC 14496-12 is free.
- Adobe DNG Converter's CR3 support; LibRaw's output on these files (not run).
- the meaning of the second dual pixel image; anything about RAW burst or `CRM` files.
- FlashRaw's provenance.

## How the byte checks were made

Own Python scripts (box walker, header dumps) and a small Magick.NET console probe, all outside the repository. Two samples (RP 4671, R5 II 7884) were fetched as planned. The catalogue server ignores HTTP range requests, so a header survey also downloaded about 48 further CC0 files in full before it was stopped; the rest were cut off after the headers. The extra full files were deleted afterwards.

## Sources

Repository

- `docs/adr/0005-cr2-decoder-from-public-docs-only.md`, `docs/adr/0006-jpeg2000-decoder-from-t800-with-openjpeg-as-oracle.md`, `docs/cr2/spec.md`, `GLOSSARY.md`, `build/cr2-colour-matrices.md`
- Issues [#382](https://github.com/PinataLabs/ImagePastel/issues/382), [#383](https://github.com/PinataLabs/ImagePastel/issues/383), [#384](https://github.com/PinataLabs/ImagePastel/issues/384), [#385](https://github.com/PinataLabs/ImagePastel/issues/385), [#386](https://github.com/PinataLabs/ImagePastel/issues/386), [#390](https://github.com/PinataLabs/ImagePastel/issues/390), [#401](https://github.com/PinataLabs/ImagePastel/issues/401)

Format and codec

- Clévy, canon_cr3 readme (prose only): https://github.com/lclevy/canon_cr3/blob/master/readme.md
- US 9,942,569: https://patents.google.com/patent/US20160323602A1/en
- US 10,609,393: https://patents.google.com/patent/US10609393B2/en
- US 10,776,956: https://patents.google.com/patent/US10776956B2/en
- US 10,638,162: https://patents.google.com/patent/US10638162B2/en
- ExifTool Canon tags: https://exiftool.org/TagNames/Canon.html
- ITU-T T.87: https://www.itu.int/rec/T-REC-T.87 (not fetched for this note; read later for [`crx.md`](crx.md)); T.800 as used by ADR 0006

Data and tools

- raw.pixls.us catalogue: https://raw.pixls.us/json/getrepository.php?set=all
- rawtoaces-data: https://github.com/AcademySoftwareFoundation/rawtoaces-data
- LibRaw changelog (release notes only): https://github.com/LibRaw/LibRaw/blob/master/Changelog.txt
- GitHub LFS billing: https://docs.github.com/en/billing/concepts/product-billing/git-lfs

Provenance checks only

- https://github.com/kamenlevi/libcrx, https://github.com/visualcommons/rawshift, https://github.com/inexin/Egami, https://github.com/ybouane/flashraw
