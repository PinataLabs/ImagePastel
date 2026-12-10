# Reference raw decoders for CR2 tests and CI

Research for wayfinder ticket #385 (map #381). Question: which tools can produce reference output for CR2 tests, in-process or in an opt-in CI step, without bringing their code into the repo (ADR 0005).

Licensing rule applied: every source below is documentation, a download page, a package listing, or the output of running a tool. No LibRaw, rawspeed, dcraw, ImageMagick or ImageSharp source was read.

## Answer in one table

| Tool | Platforms | Raw mosaic access | Pinnable development settings | CI fetch route |
| --- | --- | --- | --- | --- |
| **Magick.NET 15.0.0** (already in `Directory.Packages.props`) | Windows, Linux, macOS via NuGet | No. Returns a developed 16-bit sRGB image only. | Partly, through `dng:` defines (see below). | Already restored by NuGet; nothing extra. |
| **LibRaw `dcraw_emu` / `raw-identify` / `unprocessed_raw`** | Windows x64 and macOS zips from the vendor; Linux builds from source or a distro package | Yes, via `unprocessed_raw` (and the library's `raw_image`); `dcraw_emu -D`/`-d` style flags are listed as handled by other samples | Yes: WB, brightness, output colour, gamma, highlight, demosaic, black level | Pin the release zip (Windows or macOS) or a distro package; build from the release tarball elsewhere |
| **RawTherapee `rawtherapee-cli`** | Windows, macOS, Linux | No documented mosaic output | Only through a `.pp3` profile; hard to make neutral | Installer or AppImage; heavy |
| **darktable-cli** | Windows, macOS, Linux | No documented mosaic output | Through XMP history or styles; scene-referred pipeline by default | Installer or package; heavy |
| **exiftool** | Windows (standalone exe), macOS pkg, any Perl | Metadata and embedded previews only, no pixels | Not applicable | Standalone zip or tarball |

## Recommendation

1. **Bit-exact comparison target (the raw mosaic): LibRaw's `unprocessed_raw` sample, run as an external tool.** It is the only candidate with a documented route to the undeveloped mosaic. Run it once per fixture and commit the result only if it is small, otherwise compare in an opt-in CI step.
2. **Developed-image cross-check: Magick.NET, in-process, tolerance-based.** It is already referenced, needs no extra install, and reads CR2 on every platform we build for. It cannot give the mosaic, and its auto-brightness default makes it a loose check unless `dng:no-auto-bright=true` is set. Use it for "does the developed image look like the reference", with a numeric tolerance, never bit-exact.
3. **Metadata cross-check: exiftool** for IFD0 / MakerNote facts (model, image size, WB levels, compression). Cheap to fetch, no pixel pipeline.
4. **Skip RawTherapee and darktable** as references. They are full editors with large dependency trees and no documented way to dump the mosaic. Their only value is a human eye check.
5. Keep all reference runs opt-in (an env var or a separate CI job), so the default `dotnet test` never depends on a native raw tool.

## Magick.NET

Verified by running a throwaway probe (not committed) against `Magick.NET-Q16-AnyCPU` 15.0.0 on `net10.0`, with a CC0 sample (Canon EOS 450D, `_MG_7191.CR2`, 17.6 MB, from raw.pixls.us).

- `MagickNET.SupportedFormats` reports `Cr2`, `Cr3` and `Dng` as readable, all through the DNG module (the same module name for the three).
- `new MagickImage("t.cr2")` returns 4290x2856, 16-bit, sRGB, 3 channels, with page geometry `4312x2876+22+18`. EXIF says the sensor image is 4272x2848, so ImageMagick's output size differs from the raw frame: it is a developed image, with its own crop and margins.
- There is no mosaic path. The result is already demosaiced, white-balanced and colour-converted.
- The local ImageMagick 7.1.2-34 CLI lists `CR2` and `DNG` as `(0.22.2-Release)`, which is the LibRaw version string. This shows ImageMagick's raw reading comes from LibRaw. I did not confirm that the Magick.NET native build uses the same LibRaw version; the format list and read result match.
- ImageMagick's own format table says CR2 and DNG "require explicit specifier" (`cr2:image.cr2`) in the CLI. Magick.NET read the file without one when the extension was `.cr2`.

Pinnable settings, found by experiment with the CLI (the documentation pages I could fetch did not list `dng:` defines, so treat these as observed, not documented):

| Define | Effect on the sample (mean of pixel values) |
| --- | --- |
| none | 0.402 |
| `dng:no-auto-bright=true` | 0.266 (auto-brightening is on by default) |
| `dng:output-color=0` | 0.413 (changes the output colour space) |
| `dng:interpolation-quality=0` | 0.402473 (changes demosaic slightly) |
| `dng:use-camera-wb=true`, `dng:use-auto-wb=true`, `dng:half-size=true` | no change here (camera WB probably already the default; half-size not honoured) |
| `dng:bogus=1` | no change (unknown defines are ignored silently) |

Because unknown defines are ignored silently, a misspelt define fails open. A test that relies on one must assert its effect.

Magick.NET sets these through `MagickReadSettings.SetDefine(MagickFormat.Dng, "no-auto-bright", "true")` style calls (Magick.NET's `Defines.md` documents `SetDefine` for read-time settings, with a JPEG example).

Sources:
- Magick.NET readme and defines: https://github.com/dlemstra/Magick.NET/blob/main/docs/Readme.md, https://github.com/dlemstra/Magick.NET/blob/main/docs/Defines.md
- ImageMagick format table (CR2, CRW, DNG rows): https://imagemagick.org/formats/
- Local probe and CLI runs, 2026-12-10.

## LibRaw

Sources: https://www.libraw.org/download, https://www.libraw.org/about, https://www.libraw.org/docs/Samples-LibRaw.html, https://www.libraw.org/docs/API-CXX.html, https://www.libraw.org/docs/API-datastruct.html.

- **Version and platforms.** Release 0.22.3 offers `LibRaw-0.22.3-Win64.zip` (64-bit binaries and sources, MSVC 2022), `LibRaw-0.22.3-macOS.zip` (ARM and Intel binaries), and source tarball/zip for Unix and Windows. There are no Linux binaries on the download page; build from source (or install a distro package).
- **Licence.** LGPL 2.1 or CDDL 1.0, at the user's choice. Running the binaries as external tools keeps ADR 0005's boundary: nothing is linked or copied.
- **Tools.** `raw-identify` (`-v` full metadata, `-u` unpack function name, `-u -f` masked area sizes, `-w` white balance tables stored in the file), `dcraw_emu` ("almost complete emulation of dcraw"), `simple_dcraw`, `half_mt`, `unprocessed_raw`. The sample page excludes `-D -d -E -i -v -e` from `dcraw_emu` and says other samples cover them.
- **Raw mosaic.** The API guide says unprocessed Bayer data is in `imgdata.rawdata.raw_image`; `COLOR(row, col)` gives the CFA colour index; `subtract_black()` and `adjust_to_raw_inset_crop()` affect black level and crop. For a command-line route, the samples page describes `unprocessed_raw` as the sample that extracts raw sensor data, and a maintainer comment describes setting `P1.colors=1` to dump one plane. Exact output format (PGM or PPM, bit depth, whether black is subtracted) is not on the pages fetched. **Verify by running `unprocessed_raw` on the sample before committing to it.**
- **Developed output settings** (`libraw_output_params_t`, with their dcraw switches): `use_camera_wb` (`-w`), `use_auto_wb` (`-a`), `user_mul[4]` (`-r`, fixed WB), `no_auto_bright` (`-W`), `output_bps` (`-4`; default 8), `output_color` (`-o`, 0 raw, 1 sRGB, 2 Adobe, 3 Wide, 4 ProPhoto, 5 XYZ, 6 ACES, 7 DCI-P3, 8 Rec.2020), `gamm[6]` (`-g`, default BT.709 power 2.222 slope 4.5), `highlight` (`-H`), `user_qual` (`-q`: 0 linear, 1 VNG, 2 PPG, 3 AHD, 4 DCB, 11 DHT, 12 modified AHD), `no_interpolation`, `half_size` (`-h`), `user_black` (`-k`), `user_sat` (`-S`), `adjust_maximum_thr` (`-c`, default 0.75), `bright` (`-b`). `dcraw_emu` also documents `-disinterp` (skip interpolation) and `-dsrawrgb1`/`-dsrawrgb2` (keep sRAW as YCbCr), which matter for the sRAW and mRAW slices.
- **Note for tests.** A community answer says `dcraw_emu` has no `-4` option, unlike dcraw; use `-6` for 16-bit and `-g 1 1` for linear gamma. Run `dcraw_emu` with no arguments to confirm the options of the pinned build.
- **CI fetch.** Pin the release by version and verify a SHA-256 recorded in the repo. Windows and macOS: download the zip. Linux: build the tarball, or `apt install libraw-bin` (the distro version then floats, so record it).

## RawTherapee

Source: https://rawpedia.pixls.us/command-line_options/.

`rawtherapee-cli -c <files>` (`-c` last). Output with `-o`, TIFF with `-t`, bit depth `-b16`/`-b8`, JPEG `-j[1-100]`, overwrite `-Y`, profiles with `-p file.pp3` (stackable), `-d` default profile, `-s`/`-S` sidecar. Settings are pinned only through a `.pp3` profile, and the page does not document a "no processing" profile or any mosaic dump. Windows, macOS and Linux builds exist. Not recommended.

## darktable-cli

Source: https://docs.darktable.org/usermanual/development/en/special-topics/program-invocation/darktable-cli/.

Runs headless. Input and output paths; `--out-ext`; `--style` (needs `--core --configdir`); XMP history input; `--core --conf plugins/imageio/format/tiff/bpp=16` for output depth; `--icc-type` for the output profile. Processing is controlled by the XMP history stack, so a pinned neutral result needs a hand-built XMP. No documented mosaic output. Not recommended.

## exiftool

Source: https://exiftool.org/.

Version 13.67 is current; the machine used here has 12.62. Windows standalone zip (`exiftool-13.67_64.zip`, bundles Perl), macOS `.pkg`, and the Perl tarball for Linux. CR2 is listed read/write. It extracts thumbnails and previews and prints numeric values with `-n`. Local run on the sample read `Compression: JPEG (old-style)`, `BitsPerSample: 8 8 8` (IFD0 preview), and `WB_RGGBLevelsAsShot: 2114 1024 1024 1515`. Good for metadata oracles and for comparing the embedded preview bytes; it never decodes the mosaic.

## Test samples

- raw.pixls.us is "used by darktable for regression testing of rawspeed". Uploaders release samples under CC0, though a "non-cc0" view exists, so check each file's licence. Source: https://raw.pixls.us/.
- Per-file URLs follow `https://raw.pixls.us/data/<Make>/<Model>/<file>`; example fetched: `https://raw.pixls.us/data/Canon/EOS%20450D/_MG_7191.CR2` (17,582,091 bytes). Bulk mirrors: `git clone https://raw.pixls.us/data.lfs.git` (Git LFS) or git-annex.
- The sample is too large to commit. Per `no-paid-github-budgets`, do not put raw files in LFS on this repo; fetch them in the opt-in CI step by URL with a pinned SHA-256.

## Open questions this surfaced

1. What exactly does `unprocessed_raw` write (format, black subtraction, which crop)? Needs a run on the pinned LibRaw build before a mosaic-comparison convention is fixed.
2. Which CR2 samples cover the variants in scope (old-style 450D, sRAW, mRAW, 5D-class slice layouts) with a CC0 licence and a small size?
3. Does the Magick.NET native build use the same LibRaw as the ImageMagick CLI? Only the format-list evidence matches so far.
4. Which opt-in switch gates reference runs, and where do the pinned tool versions and hashes live?
