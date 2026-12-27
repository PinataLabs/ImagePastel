# Canon CR2 reading: handoff spec

This is the destination of [Wayfinder map: Canon CR2 reading](https://github.com/PinataLabs/ImagePastel/issues/381). It holds a PRD and the ordered implementation slices. Raise one implementation issue per slice from the [slice table](#slices), and link the issue to its row.

Each decision below names the ticket that holds its detail. The ticket is the source of truth; this file only summarises it. Terms such as *raw mosaic*, *development*, *developed image*, *embedded preview*, *active area*, *CFA pattern*, *black level*, *white level*, *development parameters*, *camera RGB*, *demosaicing*, *camera colour matrix*, *as-shot white balance*, *lossless JPEG* and *pixel profile* are defined in [`GLOSSARY.md`](../../GLOSSARY.md).

## PRD

### Goal

A pure managed reader for Canon CR2 files in `src/ImagePastel/Formats/Cr2`, built on reusable raw-decoding blocks in `src/ImagePastel/Formats/Raw`, for `net10.0` and `netstandard2.1`, with no native dependency in the shipped library.

- `Image.Load` on a CR2 returns a **developed image** (`Rgb48`, sRGB). The **embedded preview** and the **raw mosaic** are opt-in.
- Every CR2 variant is in scope, including sRAW/mRAW and PowerShot CR2 files.
- **Lossless JPEG** (ITU T.81 process 14, SOF3) joins the existing JPEG decoder, so standalone lossless JPEG files load too.
- The building blocks stay reusable, so CR3, DNG, NEF and ARW can be added later as sibling containers.

Correctness comes first. There is no performance target.

### Source and licensing

- Written from public documentation only: ITU T.81, TIFF 6.0, the Adobe DNG specification, Laurent Clévy's CR2 notes (as restated by permitted sources), the exiftool Canon tag tables and published papers. See [ADR 0005](../adr/0005-cr2-decoder-from-public-docs-only.md).
- LibRaw, rawspeed and dcraw are copyleft. They may **run** as reference tools to produce expected values; their source, and data tables lifted from it, are never read.
- Camera colour matrices are fitted by us from the Apache-2.0 `rawtoaces-data` spectral sensitivities. Only the fitted numbers ship, attributed in `THIRD-PARTY-NOTICES.TXT`. Adobe DNG Converter matrices are not used.
- Never read SixLabors/ImageSharp upstream code (`CLAUDE.md`).

### Decisions

| Area | Decision | Detail |
|---|---|---|
| Documentation coverage | Public sources cover the container, slicing, `SensorInfo`, white balance, levels, crop and orientation. Remaining gaps are settled from sample files against reference output; colour matrices need their own data source. | [#382](https://github.com/PinataLabs/ImagePastel/issues/382) |
| Sample files | raw.pixls.us, CC0 only (rawsamples.ch imports are CC BY-NC-SA and excluded). 6 samples (53.2 MiB) committed under LFS; 17 (349.8 MiB) fetched by SHA-256. Fits the free LFS quota. | [#384](https://github.com/PinataLabs/ImagePastel/issues/384) |
| Reference tools | LibRaw `unprocessed_raw` for the mosaic, exiftool for metadata and preview, Magick.NET in-process for developed-image sanity. RawTherapee and darktable are not used. | [#385](https://github.com/PinataLabs/ImagePastel/issues/385) |
| Lossless JPEG | A separate `LosslessScanDecoder` beside `HuffmanScanDecoder`, sharing marker and Huffman parsing. All of process 14. Internal output: a scan-order `Buffer2D<ushort>` plus the frame header. Standalone files load as `L8`/`L16`/`Rgb24`/`Rgb48`. SOF7, SOF11 and SOF15 stay unsupported. | [#387](https://github.com/PinataLabs/ImagePastel/issues/387) |
| Architecture | `Formats/Raw` (internal, CR2-agnostic) holds the raw mosaic, development parameters, developer, demosaicing and colour matrix table. `Formats/Cr2` holds the container, MakerNote and public types. The container yields a whole-sensor `ushort` mosaic plus development parameters. Development runs full-frame in float32, one `Buffer2D<float>` per channel. sRAW enters after demosaicing as camera RGB. Active area = `SensorInfo`. No auto-orient. | [#388](https://github.com/PinataLabs/ImagePastel/issues/388) |
| Demosaicing | DLMMSE by default. Fast option: Hamilton-Adams until Malvar-He-Cutler's patent (US 7,502,505) expiry on 2027-01-25 is confirmed, then MHC. 2×2 Bayer in any phase. Mirror inside the active area; never read masked pixels. | [#386](https://github.com/PinataLabs/ImagePastel/issues/386), [#389](https://github.com/PinataLabs/ImagePastel/issues/389), [#400](https://github.com/PinataLabs/ImagePastel/issues/400) |
| Colour | One D65 camera colour matrix per model, fitted from `rawtoaces-data` and normalised to preserve white. Fallback: sensor sibling, then the Canon average, flagged in `Cr2Metadata.ColorMatrixSource`. As-shot white balance in camera space; Bradford adaptation for D50 spaces. Output spaces: sRGB (default, no pixel profile), linear sRGB, Display P3, Adobe RGB, ProPhoto RGB, Rec. 2020, camera RGB. Highlights clip by default; `Preserve` keeps values above 1.0. Exposure in EV, never auto-brightened. | [#383](https://github.com/PinataLabs/ImagePastel/issues/383), [#390](https://github.com/PinataLabs/ImagePastel/issues/390) |
| Testing | A `build/` script runs the pinned tools once and commits expected values (mosaic SHA-256 and spot pixels, exiftool JSON, preview SHA-256). No reference decoder runs in CI. Developed images: ΔE2000 sanity against Magick.NET plus a tight snapshot of our own output. Development maths on synthetic mosaics. | [#391](https://github.com/PinataLabs/ImagePastel/issues/391) |
| Hostile input | 2^28-pixel mosaic cap from headers. Structural checks throw `InvalidImageContentException`. Truncated CR2 strips throw; truncated standalone lossless JPEG zero-pads, as JPEG does. Unknown `ColorData` falls back to D65 white balance, flagged. Only `InvalidImageContentException`, `InvalidMemoryOperationException` and `OperationCanceledException` escape, and `NotSupportedException` for an sRAW or mRAW file that S1 cannot decode. | [#392](https://github.com/PinataLabs/ImagePastel/issues/392) |
| Public API | `Cr2Format`, `Cr2Decoder` (`Target`: Developed / EmbeddedPreview / RawMosaic; `Development`: `RawDevelopmentOptions`; `IgnoreMetadata`), `Cr2Metadata` (`BlackLevels` is `Vector4?` and `WhiteLevel` is `int?`: null unless the target reads the raw image data, and for an sRAW or mRAW file those of its luminance; `Identify` stays cheap and reports the chosen target's dimensions), `GetCr2Metadata()`. No encoder. No `ColorProfileConversion`. Public names spell `Color`. | [#393](https://github.com/PinataLabs/ImagePastel/issues/393) |

### Out of scope

- CR3, NEF, ARW and DNG decoders. They are later efforts that reuse `Formats/Raw` and `LosslessScanDecoder`.
- Writing CR2, and lossless JPEG encoding.
- Creative adjustments: tone curves, noise reduction, sharpening, highlight reconstruction.
- Our own colour-chart calibration of Canon bodies.
- SIMD and banded (strip-wise) development. The architecture leaves seams for both (lossless prediction, demosaicing, the colour matrix stage); they are later performance work, not slices here.

## Delivery

### Merge strategy

Merge each slice to `main` on its own. CR2 types, and the public option types in `Formats/Raw`, stay `internal` until the release slice **P1**. Tests reach internal types through the existing `InternalsVisibleTo`.

- **L2** makes standalone lossless JPEG loadable through the existing public `JpegDecoder`. Its only public additions are the new `JpegMetadata` properties.
- **P1** makes the CR2 surface public: `Cr2Format`, `Cr2Decoder`, `Cr2DecodeTarget`, `Cr2Metadata` and its enums, `Cr2ImageFormatDetector`, `Cr2ConfigurationModule`, `GetCr2Metadata()`, and in `PinataLabs.ImagePastel.Formats.Raw` the types `RawDevelopmentOptions`, `RawOutputColorSpace`, `RawWhiteBalance`, `RawHighlightMode` and `RawDemosaicQuality`. `Cr2ConfigurationModule` joins `Configuration.CreateDefaultInstance()` after `TiffConfigurationModule`: a CR2 header is a TIFF header too, and the module places its detector ahead of the TIFF detector, so the order of the two modules does not matter ([#428](https://github.com/PinataLabs/ImagePastel/issues/428)). `ICr2DecoderOptions` and every codec type stay `internal`.

### Order

1. **T1**, then **L1**, **C1** and **C2** in order. **L2** can run any time after L1.
2. **T2**, then **R1**, **R2** and **R3**, then the release slice **P1**. R1 needs C1's raw mosaic type.
3. After P1: **S1** (sRAW/mRAW) and **R4** (MHC, not before 2027-01-26). S1 has landed: an sRAW or mRAW file develops when the layout of its colours is known. If it is not, the `Developed` target throws `NotSupportedException`. The `RawMosaic` target throws it for every such file.
4. **F1** comes last.

### Re-estimation after L1

There is no C++ source to count, so the sizes below are rough C# estimates. The agent-hour column borrows JXL's measured rate (about 0.24 hours per 1,000 C# lines). After L1, record its real C# lines and agent hours here and rescale the later rows before raising their issues.

**L1 actual** ([#421](https://github.com/PinataLabs/ImagePastel/pull/421)): 1,208 C# lines (762 in `src`, 446 in tests) against the 1.2K estimate, in 0.43 agent hours of implementation wall-clock, not counting review. That is about 0.36 hours per 1,000 C# lines, 1.5 times the JXL rate. The line estimates held, so the rows after L1 keep their sizes and their hours are rescaled at 0.36 hours per 1,000 lines.

### Release gates for P1

P1 does not merge until both are recorded in its issue:

1. **DLMMSE patent check:** a manual inventor search on Google Patents (`inventor:"Xiaolin Wu" demosaic*`, and the same for Lei Zhang) finds no live patent covering DLMMSE. [#400](https://github.com/PinataLabs/ImagePastel/issues/400) found none by name and keyword, with medium confidence.
2. **Matrix provenance:** [Ask rawtoaces-data maintainers how the Canon spectral curves were produced](https://github.com/PinataLabs/ImagePastel/issues/401) is answered. If the curves were derived from Adobe DNG Converter matrices, P1 stops and the colour decision ([#390](https://github.com/PinataLabs/ImagePastel/issues/390)) is reopened. P1 does not ship without a colour matrix.

### Rules for every slice

- **Expected values, not reference tools:** CI never runs LibRaw or exiftool. Tests compare against the JSON committed by the T1 script. When a slice changes the sample set, it re-runs the script with the pinned tool versions and commits the new JSON.
- **Bounds:** the slice implements the [#392](https://github.com/PinataLabs/ImagePastel/issues/392) checks for everything it parses, and tests show that broken input raises only the allowed exceptions.
- **Documentation only:** every format fact in code cites its public source (document and section, or the sample file that settled it). No copyleft raw-decoder source is read ([ADR 0005](../adr/0005-cr2-decoder-from-public-docs-only.md)).
- **Data tiers:** committed-tier tests run on every leg. Tests that need fetched samples or the Kodak set skip unless `CR2_CORPUS=1`, and run in the `cr2-corpus` job.
- **Developed-image tolerance:** downscale ours and Magick.NET's output 8× and require mean ΔE2000 ≤ 4 and 95th percentile ≤ 8. Snapshots of our own output are compared tightly; a slice that changes development on purpose regenerates them and says why.

## Slices

### Test infrastructure

| # | Ships | Done-check | C# (est.) | Agent hours (est.) |
|---|---|---|---|---|
| T1 ([#403](https://github.com/PinataLabs/ImagePastel/issues/403)) | `*.cr2` LFS pattern; `tests/Images/Input/Cr2/` with the 6 committed CC0 samples, a README with per-file credits, and `source.json` (URL + SHA-256 for the 11 fetched files); SHA-256 fetch cache in `tests/Images/External/Cr2/.cache` behind `CR2_CORPUS=1`; `cr2-corpus` Linux CI job skeleton, cached by `source.json`'s hash, on every push and PR; the `build/` regeneration script running pinned LibRaw `unprocessed_raw` and exiftool | Expected JSON committed for all 17 samples. A header dump of each sample confirms its slice layout, component count and bit depth (correcting `source.json` notes where the catalogue was wrong). What `unprocessed_raw` writes (black subtraction, crop, byte order) is recorded in the README. | ≈ 0.4K | ≈ 0.1 |
| T2 ([#404](https://github.com/PinataLabs/ImagePastel/issues/404)) | Kodak set fetch by SHA-256 and a PSNR helper; ΔE2000 comparer with 8× box downscale; snapshot comparer for 16-bit PNGs; a Magick.NET CR2 helper pinned to no auto-brightening, as-shot white balance and sRGB output | Self-test: Magick.NET's output compared with itself scores ΔE 0; a test-only bilinear demosaic of Kodak lands near its published PSNR | ≈ 0.5K | ≈ 0.1 |

### Lossless JPEG

| # | Ships | Done-check | C# (est.) | Agent hours (est.) |
|---|---|---|---|---|
| L1 ([#405](https://github.com/PinataLabs/ImagePastel/issues/405)) | `LosslessScanDecoder` under `Formats/Jpeg/Components/Decoder/Lossless/`: SOF3 in `ParseStream` (precision 2–16 for SOF3 only), `HuffmanTable` extended for difference category 16, predictors 1–7, point transform, restart intervals, interleaved components with any sampling factors, non-interleaved multi-scan files. Internal output: scan-order `Buffer2D<ushort>` plus frame header. Huffman, restart and size bounds. Test images generated with libjpeg-turbo 3.x `cjpeg -lossless <psv>,<pt>` in `tests/Images/Input/Jpg/lossless/`, with their source PNM/PGM and the generating commands | Every test image decodes bit-exact against its source: every predictor, several `Pt`, precisions 2/8/12/16, restarts, multi-component. Record C# lines and hours for the re-estimation. | 1,208 (actual) | 0.43 (actual) |
| L2 ([#406](https://github.com/PinataLabs/ImagePastel/issues/406)) | Standalone lossless JPEG through `Image.Load`: 1 component → `L8` (P ≤ 8) or `L16`; 3 components → `Rgb24`/`Rgb48` with no colour transform unless an Adobe/JFIF YCbCr marker routes through the existing converters; other precisions scaled to full range. `JpegMetadata` gains lossless, precision and predictor. Truncated scans zero-pad as baseline JPEG does | The test images load through `Image.Load` and match their sources after scaling. Corrupted copies throw only the allowed exceptions. | ≈ 0.4K | ≈ 0.15 |

### CR2 container

| # | Ships | Done-check | C# (est.) | Agent hours (est.) |
|---|---|---|---|---|
| C1 ([#407](https://github.com/PinataLabs/ImagePastel/issues/407)) | `Cr2ImageFormatDetector` (12 bytes: `II*\0`, `CR` at 8–9, major version 2), which takes precedence over TIFF whatever the registration order, with a test pinning it. CR2 container over `DirectoryReader`: raw IFD, raw strip, `0xC640` slices, `SensorInfo` (MakerNote `0x00E0`) for sensor size and active area, black level per CFA position from the masked border, white level, CFA pattern. The raw mosaic type in `Formats/Raw`. `Identify`. Internal `RawMosaic` target. The container bounds and the 2^28 cap. Truncated raw strips throw | Our whole-sensor mosaic matches the expected SHA-256 and spot pixels for every non-sRAW sample (committed tier on every leg, fetched tier in `cr2-corpus`). Each bound in [#392](https://github.com/PinataLabs/ImagePastel/issues/392) that C1 owns has a broken-file test. | ≈ 1.0K | ≈ 0.35 |
| C2 ([#408](https://github.com/PinataLabs/ImagePastel/issues/408)) | Canon MakerNote reader (bounds-checked, ≤ 1 MiB): `ColorData` versions giving the as-shot white balance, with an unknown version counting as missing (`WhiteBalanceSource = Fallback`). `Cr2Metadata` (all fields from [#393](https://github.com/PinataLabs/ImagePastel/issues/393); `BlackLevels` and `WhiteLevel` are null unless the target reads the raw mosaic, so they are null after `Identify` and with `EmbeddedPreview`, per the amendment in #393 and [#434](https://github.com/PinataLabs/ImagePastel/issues/434)), `ExifProfile` and XMP, `IgnoreMetadata`. Internal `EmbeddedPreview` target decoded by the JPEG decoder | For all 17 samples, white balance multipliers, `SensorInfo`, levels, orientation and key Exif fields match the exiftool JSON. Extracted preview bytes match their SHA-256 exactly. | ≈ 0.8K | ≈ 0.3 |

### Development

| # | Ships | Done-check | C# (est.) | Agent hours (est.) |
|---|---|---|---|---|
| R1 ([#409](https://github.com/PinataLabs/ImagePastel/issues/409)) | The developer in `Formats/Raw`: `Develop` (mosaic) running black/white levels, white balance (as-shot, daylight, custom), exposure, demosaicing, the colour matrix stage, highlights (Clip, Preserve), output transfer and the seven output spaces with their pixel profiles via `IccProfileFactory` (ProPhoto through `CreateRgb`), Bradford adaptation for D50. The demosaicing seam with **Hamilton-Adams** as its first implementation, mirroring inside the active area. Full-frame float32, one `Buffer2D<float>` per channel. Cancellation per row band. Internal `RawDevelopmentOptions` | Synthetic-mosaic tests pass exactly for levels, white balance, exposure, matrix, clipping, Bradford and edge mirroring. Hamilton-Adams beats bilinear on Kodak. Each committed non-sRAW sample develops to camera RGB without error. | ≈ 1.2K | ≈ 0.45 |
| R2 ([#410](https://github.com/PinataLabs/ImagePastel/issues/410)) | DLMMSE (Zhang–Wu 2005) as `RawDemosaicQuality.Quality`, the default | Kodak mean PSNR within about 0.5 dB of the published 41.89 dB. Every committed non-sRAW sample develops without error. | ≈ 0.5K | ≈ 0.2 |
| R3 ([#411](https://github.com/PinataLabs/ImagePastel/issues/411)) | The camera colour matrix table: an offline fitting tool (least squares from `rawtoaces-data` sensitivities, CIE 1931 CMFs and its training patches, normalised to preserve white under D65) with its command committed; fitted matrices for the 12 CR2 bodies and the PowerShot S90; a sensor-sibling list taken from documentation with each entry cited; the Canon average; `ColorMatrixSource` set accordingly; the `THIRD-PARTY-NOTICES.TXT` entry | Each fitted matrix reproduces its training patches within a ΔE2000 limit that this slice records. A model with no table entry and no sibling develops with `CanonAverage`. | ≈ 0.6K | ≈ 0.2 |
| P1 ([#412](https://github.com/PinataLabs/ImagePastel/issues/412)) | **Release.** The public surface listed under [Merge strategy](#merge-strategy); `Cr2ConfigurationModule` in the default configuration after TIFF; `Image.Load` defaults to `Developed` as `Rgb48`. sRAW/mRAW throw `NotSupportedException` until S1 | Every non-sRAW sample passes the ΔE sanity check against Magick.NET and matches its committed 8× snapshot. Both [release gates](#release-gates-for-p1) are recorded in the issue. | ≈ 0.3K | ≈ 0.1 |
| S1 ([#413](https://github.com/PinataLabs/ImagePastel/issues/413)) | sRAW/mRAW: YCbCr → camera RGB in `Formats/Cr2`, entering development through the second (camera-RGB) entry point after demosaicing. The exact conversion and scaling are fitted against reference output from the sample files, citing the public sources used. `build/cr2-sraw.md` holds the fit. `Cr2SRawLayout` has one row per ColorData version with a sample: 3, 6, 7, 9 to 13 and 15, which are all the versions with an sRAW file on raw.pixls.us. For any other version (known: 2, the EOS-1D Mark III, and 4, the EOS-1Ds Mark III), or without ColorData, the `Developed` target throws `NotSupportedException`, whose message names `EmbeddedPreview`. A known version whose four levels are zero or cut off is a damaged file: `InvalidImageContentException` | The committed 40D sRAW2 and 50D mRAW samples, and the fetched sRAW samples in `cr2-corpus`, pass the ΔE sanity check and match their snapshots. `RawMosaic` on an sRAW file throws `NotSupportedException`. | ≈ 0.4K | ≈ 0.15 |
| R4 ([#414](https://github.com/PinataLabs/ImagePastel/issues/414)) | Malvar-He-Cutler replaces Hamilton-Adams as `RawDemosaicQuality.Fast`. Hamilton-Adams is deleted, leaving two implementations behind the seam. Not started before 2027-01-26 | US 7,502,505 shown expired on Google Patents, with the check date recorded in the issue. Kodak PSNR within about 0.5 dB of MHC's published figure on the same image set. | ≈ 0.2K | ≈ 0.05 |

### Hardening

| # | Ships | Done-check | C# (est.) | Agent hours (est.) |
|---|---|---|---|---|
| F1 ([#415](https://github.com/PinataLabs/ImagePastel/issues/415)) | A SharpFuzz harness (see the `dotnet-fuzzing` skill) with two targets, CR2 and standalone lossless JPEG, seeded with the committed samples and lossless test images. Oracle: only the allowed exceptions. Creates the harness project if JXL's F1 has not yet; shared either way. Runs locally or on demand, never in per-PR CI | One hour without a new failure. Any crashes found are fixed and committed as regression files in `tests/Images/Input/Cr2/issues/fuzz/` and `tests/Images/Input/Jpg/issues/fuzz/`. | ≈ 0.2K | ≈ 0.05 |

**F1 as built.** `tests/ImagePastel.Fuzz/fuzz.ps1` runs the harness. Its help describes seeding and `-Replay`, which runs saved inputs through the same oracle. Three targets are for this work:

- `cr2` takes a whole CR2 file. It decodes the file with each `Cr2DecodeTarget`, and with both demosaicing qualities, and identifies it.
- `cr2-fields` does the same, but its input is a list of bytes to overwrite in a small seed file. Most mutations of a whole file move data and break the offsets in the directories, so the container rejects the file. This target keeps the directories whole and gets damaged fields into the raw decoder and the development.
- `lossless-jpeg` decodes and identifies a standalone lossless JPEG with `JpegDecoder`.

Only `InvalidImageContentException` and `InvalidMemoryOperationException` may escape. `OperationCanceledException` may not, because the targets pass no token that can be cancelled. `lossless-jpeg` also accepts `NotSupportedException`. The CR2 targets accept it in two cases, and then the file must not decode. Both are for a raw image that `Cr2Metadata.RawKind` says is sRAW or mRAW: with `RawMosaic`, and with `Developed` when the layout of the colours is not known. `Cr2SRawLayouts` settles the second case with its own reading of the file's ColorData version, not from the exception. A known version must develop or be a damaged file. A file that decodes must also identify, with the same size, and the size must agree with the CR2 metadata.

The samples are too large to mutate, so `Cr2SeedGenerator` makes a seed of 4 to 8 KB from each: the camera's own directories, MakerNote and Huffman tables with a 32x24 crop of its raw mosaic and a small preview. The sRAW and mRAW seeds have synthetic samples. There is one for each ColorData version that develops, made from the committed EOS 40D and 50D files by changing the version and moving the four levels. The seeds of versions 10 and 13 have a frame of another shape than the image, as the EOS 6D, 70D and 5D Mark IV write it. Two have an active area without borders, because the conversion treats the last column and line on its own. The seed of version 2 is one that the decoder refuses. The generator checks that every other sRAW and mRAW seed develops. `fuzz.ps1` makes the seeds when it needs them, so they are not in git and cost no LFS quota. The allocator limit is 16 MB, or 128 MB for a replayed camera file, and the limit on managed memory is 2 GB, so a header that claims a huge image is rejected.
