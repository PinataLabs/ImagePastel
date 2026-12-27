# CR2 sample corpus

Canon CR2 files and the values that CR2 tests compare against. No reference decoder runs in tests or in CI: the tests read the JSON under `Expected/`, which `build/cr2-corpus.py` wrote from pinned tools.

`source.json` is the manifest. It lists all 23 samples, committed or fetched, with their camera, variant, tier, URL, SHA-256, licence, author, header facts and notes. The tests read it as theory data.

## Licence

Every sample is CC0 1.0 (public domain), released by its contributor on [raw.pixls.us](https://raw.pixls.us/). Files that raw.pixls.us imported from rawsamples.ch are CC BY-NC-SA 4.0 and are not used, committed or fetched. raw.pixls.us requires unmodified camera files. The author column is the file's own `Artist` tag where it has one.

## Tiers

- **Committed.** The 6 smallest samples that cover each layout, 53.2 MiB in all, stored in this folder under Git LFS (`*.cr2` in `.gitattributes`). They run on every leg.
- **Fetched.** The other 17, 349.8 MiB, are downloaded from raw.pixls.us by the test project into `tests/Images/External/Cr2/.cache/<sha256>/`, which Git ignores. Each download is checked against the SHA-256 in `source.json` before it lands in the cache. The tests that need them skip, unless `CR2_CORPUS=1`, in which case they download and a missing or mismatching file fails. The `cr2-corpus` CI job sets it and caches the folder by the hashes of `source.json` and the Kodak manifest.

## Samples

Slices is the raw IFD's `0xC640` tag: the number of first-width slices, the first width, and the last width. Components, bits and sampling come from the lossless JPEG frame header (SOF3) of the raw image. Sizes are MiB. All values were read from the files by `build/cr2-corpus.py --check-header`.

| Id | Camera | Variant | Tier | MiB | Slices | Comp. | Bits | Sampling | raw.pixls.us id | Author |
|---|---|---|---|---|---|---|---|---|---|---|
| `eos-20d` | Canon EOS 20D | RAW | Committed | 7.1 | none | 2 | 12 | 1x1 | 1018 | Not stated in the file |
| `eos-350d` | Canon EOS Digital Rebel XT (EOS 350D) | RAW | Committed | 7.1 | [1, 1758, 1758] | 2 | 12 | 1x1 | 1230 | Not stated in the file |
| `eos-1000d` | Canon EOS 1000D | RAW | Committed | 10.5 | [1, 1964, 1984] | 2 | 12 | 1x1 | 1616 | Not stated in the file |
| `eos-40d` | Canon EOS 40D | RAW | Committed | 10.4 | [1, 1952, 1992] | 2 | 14 | 1x1 | 2101 | Not stated in the file |
| `eos-40d-sraw2` | Canon EOS 40D | sRAW (sraw2) | Committed | 5.5 | [3, 976, 960] | 3 | 15 | 2x1 | 2102 | Not stated in the file |
| `eos-50d-mraw` | Canon EOS 50D | mRAW (sraw1) | Committed | 12.5 | [7, 1254, 1254] | 3 | 15 | 2x2 | 1793 | Krzysztof Karczewski |
| `eos-450d` | Canon EOS 450D | RAW | Fetched | 16.8 | [2, 1440, 1432] | 2 | 14 | 1x1 | 1353 | Not stated in the file |
| `eos-50d` | Canon EOS 50D | RAW | Fetched | 20.9 | [2, 1616, 1600] | 4 | 14 | 1x1 | 1792 | Krzysztof Karczewski |
| `eos-50d-sraw2` | Canon EOS 50D | sRAW (sraw2) | Fetched | 9.3 | [3, 1440, 432] | 3 | 15 | 2x1 | 1794 | Krzysztof Karczewski |
| `eos-1d-mark-iii` | Canon EOS-1D Mark III | RAW | Fetched | 13.6 | [1, 1992, 1992] | 2 | 14 | 1x1 | 2037 | Not stated in the file |
| `eos-5d-mark-iii` | Canon EOS 5D Mark III | RAW | Fetched | 24.8 | [1, 2960, 2960] | 2 | 14 | 1x1 | 771 | Simon Harhues |
| `eos-5d-mark-iii-sraw2` | Canon EOS 5D Mark III | sRAW (sraw2) | Fetched | 11.8 | [3, 1440, 1440] | 3 | 15 | 2x1 | 773 | Simon Harhues |
| `eos-7d-mark-ii` | Canon EOS 7D Mark II | RAW | Fetched | 21.1 | [1, 2784, 2784] | 2 | 14 | 1x1 | 1064 | goued120 |
| `eos-800d` | Canon EOS 800D | RAW | Fetched | 25.6 | [0, 6288, 6288] | 2 | 14 | 1x1 | 1599 | Morten Broens-Pedersen |
| `eos-5d-mark-iv` | Canon EOS 5D Mark IV | RAW | Fetched | 32.3 | [1, 3440, 3440] | 4 | 14 | 1x1 | 983 | Lothar Kimmeringer |
| `eos-5d-mark-iv-dpr` | Canon EOS 5D Mark IV | RAW + Dual Pixel RAW | Fetched | 59.1 | [1, 3440, 3440] | 4 | 14 | 1x1 | 980 | Lothar Kimmeringer |
| `powershot-g12` | Canon PowerShot G12 | RAW | Fetched | 10.2 | [1, 1848, 1896] | 2 | 12 | 1x1 | 1767 | Not stated in the file |
| `eos-7d-sraw2` | Canon EOS 7D | sRAW (sraw2) | Fetched | 10.6 | [5, 864, 864] | 3 | 15 | 2x1 | 129 | Kees Guequierre |
| `eos-60d-sraw2` | Canon EOS 60D | sRAW (sraw2) | Fetched | 11.4 | [5, 864, 864] | 3 | 15 | 2x1 | 995 | Carlo Vaccari |
| `eos-7d-mark-ii-mraw` | Canon EOS 7D Mark II | mRAW (sraw1) | Fetched | 14.1 | [5, 2052, 2052] | 3 | 15 | 2x2 | 1065 | goued120 |
| `eos-5ds-sraw2` | Canon EOS 5DS | sRAW (sraw2) | Fetched | 27.7 | [5, 1440, 1440] | 3 | 15 | 2x1 | 2085 | Not stated in the file |
| `eos-5d-mark-iv-mraw` | Canon EOS 5D Mark IV | mRAW (sraw1) | Fetched | 21.1 | [7, 1890, 1890] | 3 | 15 | 2x2 | 982 | Lothar Kimmeringer |
| `eos-6d-mark-ii-sraw2` | Canon EOS 6D Mark II | sRAW (sraw2) | Fetched | 19.6 | [3, 1560, 1560] | 3 | 15 | 2x1 | 1623 | Not stated in the file |

The six samples from `eos-7d-sraw2` on each show how one more ColorData version stores its colours (7, 9, 11, 12, 13 and 15).

The research catalogue was wrong on these points, and `source.json` carries the corrected values:

- The 40D's last slice is 1992, not 1972. The two slice widths add up to the 3944-wide frame; 1972 is half the frame width in the SOF3 header.
- The 50D and 5D Mark IV RAW files code 4 components, not 2.
- The 800D has a `0xC640` tag, naming a single slice. Only the 20D has none.
- The 5D Mark IV Dual Pixel RAW file has a second lossless JPEG image (a second raw IFD) with the same geometry as the first. `losslessImages` is 2 for it and 1 for every other sample.
- sRAW and mRAW files code 15-bit samples whatever the camera's RAW depth, with 3 components. The sRAW samples are 4:2:2 (2x1), the mRAW samples are 4:2:0 (2x2). The 50D mRAW frame is 3344 wide. LibRaw's image is the left 3272 columns, and the camera's own area (`SensorInfo`) the left 3267. The frames of the 7D Mark II and 5D Mark IV mRAW samples have another shape than their images: 2736x4104 for 4104x2736, and 2520x6720 for 5040x3360.

For every non-sRAW sample, the mosaic's width times height equals the SOF3 samples per line, times lines, times components: the mosaic is the whole coded frame.

## Snapshots

`Snapshots/<id>.png` is our own developed image of each sample with the default options, box-downscaled 8x, as a 16-bit PNG under Git LFS. `Cr2DevelopedImageTests` compares against them. After a change that alters development on purpose, set `CR2_CORPUS=1` and `CR2_REGENERATE_SNAPSHOTS=1`, run those tests, and commit the new files with the reason.

The same tests compare each image with Magick.NET's development of the file, cropped to the camera's active area: its image is LibRaw's larger area, not rotated by the Exif orientation. Two of its defaults are undone first, because Magick.NET cannot turn them off: the BT.709 curve becomes the sRGB curve, and the image is divided by `autoMaximumScale`.

For some sRAW and mRAW samples LibRaw's area is a little larger than the camera's own too, and `autoMaximumScale` is 1 to 1.25.

## sRAW and mRAW

`SRaw/fit-report.json` holds the fit of how these files store their colours: `build/cr2-sraw.py` writes it and `build/cr2-sraw.md` explains it.

## What `unprocessed_raw` writes

Found by running LibRaw 0.22.3's `unprocessed_raw` on the samples (see the margin and size checks in `build/cr2-corpus.py`):

- **Whole sensor, no crop.** It writes the full raw frame, masked borders included. Its dimensions equal the SOF3 area (for the 20D, 3596x2360, where the active area is 3522x2348 at left 74, top 12). The tool prints the active area as "Image size" and "Margins"; the script records it as `activeArea`.
- **Black is not subtracted.** The masked columns to the left of the active area sit at the black level (mean 128 on the 20D, 256 on the 1000D, 1024 on the 40D and 1D Mark III, 2048 on the 5D Mark III and 7D Mark II, 512 on the 800D). Values are the camera's stored samples, not scaled.
- **Not every border photosite is black.** The first rows of the sensor are not: on the 40D, rows 0 to 2 have means near 8200, 3265 and 1049, and the 350D, 1000D, 450D, 50D and 1D Mark III have such rows too, some at the bottom as well. The columns next to the active area receive light: the camera's own area (`SensorInfo`) starts 10 to 20 columns inside the lit area (column 40 against 30 on the 40D). The decoder measures the black level on the rows of the active area, in the columns to its left, and takes the median of the column means.
- **The 1D Mark III is written two photosites earlier.** Its lossless JPEG stores two samples before the sensor's first photosite. The tool leaves them out, so each row starts two samples later in the file than in its output, and the last two photosites of its output are zero. No other sample has this.
- **16-bit big-endian PGM (P5), maxval 65535.** This is the PGM format's byte order, most significant byte first. Values stay in the sensor's bit depth (a 14-bit camera never exceeds 16383). The script converts the samples to **little-endian** 16-bit before hashing, so `mosaic.sha256` is the SHA-256 of `width * height * 2` bytes in row-major order with no header, which a decoder's `ushort` buffer can hash directly.
- **Bayer only.** It refuses sRAW and mRAW files with "Only Bayer-pattern RAW files supported". Those ten samples have `mosaic: null` and the tool's message in `mosaicSkippedReason`. Their exiftool JSON and preview hash are recorded as for the others. The tool prints their image area before it refuses them, and the script records it as `imageArea`. `dcraw_emu -dsrawrgb2` writes their stored YCbCr values, which `build/cr2-sraw.py` uses.
- For the Dual Pixel RAW file it writes image 0, the tool's `-s` default.

## Expected values

`Expected/<id>.json`, one per sample:

| Key | Value |
|---|---|
| `tools` | LibRaw and exiftool versions that wrote the file |
| `mosaic.width`, `height`, `activeArea` | Frame size and active area, in photosites |
| `mosaic.minimum`, `maximum` | Smallest and largest sample |
| `mosaic.sha256` | Described above |
| `imageArea` | For an sRAW or mRAW sample, which has no `mosaic`: the area of LibRaw's image in the stored image |
| `mosaic.spots` | `x`, `y`, `value` at the frame corners, in the left and top masked borders, and at the active area's corner, opposite corner and centre |
| `autoMaximumScale` | How much brighter `dcraw_emu` makes the file by default than with `-c 0`. LibRaw lowers its maximum to the highest sample of the file when that is above 75% of the maximum. |
| `previewSha256` | SHA-256 of `exiftool -b -PreviewImage` |
| `exif` | `exiftool -j -G1 -a`, without the `System:` and `ExifTool:` groups, which describe the machine that ran it |

## Regenerating

```
python build/cr2-corpus.py                  # all expected JSON, from scratch
python build/cr2-corpus.py --check-header   # header table only, no tools
python build/cr2-corpus.py --only eos-20d   # one sample
```

Run it on Windows, with Python 3 and `git lfs pull` done. It downloads the tools to `%TEMP%\cr2-tools` (or `--tools-dir`, or `CR2_TOOLS_DIR`), outside the repository, and the fetched samples into the test cache. Every download is checked against a pinned SHA-256. The script fails if a file's header disagrees with `source.json`. A second run writes identical files.

| Tool | Version | Archive | SHA-256 |
|---|---|---|---|
| LibRaw (`unprocessed_raw`, `dcraw_emu`) | 0.22.3, Win64 build | `LibRaw-0.22.3-Win64.zip` | `4e2213a0b10e32199a30b9114a61376cdb40f94df861262b4a6dca659701276b` |
| exiftool | 13.67 | `exiftool-13.67_64.zip` | `659efe69bd57751854193c1a05d40f09489db82d9b8157ae95754a0c2ff0d182` |

exiftool's hash is the one on https://exiftool.org/checksums.txt. libraw.org publishes none, so LibRaw's is the hash of the archive as first downloaded. The tools are run as programs only. The LibRaw archive holds its source, so the script extracts only `bin/`; ADR 0005 forbids reading that source.

When a slice adds or changes a sample, edit `source.json`, rerun the script and commit the new JSON.
