# CR3 sample corpus

Canon CR3 files and the values that CR3 tests compare against. No reference tool runs in tests or in CI: the tests read the JSON under `Expected/`, which `build/cr3-corpus.py` wrote from a pinned ExifTool, a pinned LibRaw and its own dump of each file's boxes. Of LibRaw, the script runs two prebuilt programs and uses their output. The archive's source files are not extracted.

`source.json` is the manifest. It lists all 17 samples, committed or fetched, with their camera, variant, tier, URL, SHA-256, licence, author and notes.

## Licence

The [raw.pixls.us catalogue](https://raw.pixls.us/json/getrepository.php?set=all) marks every sample here CC0 1.0 (public domain). The author column is the file's own `Artist` tag where it has one.

## Tiers

- **Committed.** 4 files, 35.5 MiB, in this folder under Git LFS (`*.cr3` in `.gitattributes`).
- **Fetched.** The other 13, 255.1 MiB, are downloaded from raw.pixls.us into `tests/Images/External/Cr3/.cache/<sha256>/`, which Git ignores. Each download is checked against the SHA-256 in `source.json` before it lands in the cache.

The tests that need a fetched file that is not cached skip, unless `CR3_CORPUS=1`. With it they download the file, and a failed download or a hash that differs fails the test. Set `CR3_CORPUS_DIR` to keep the cache in another folder, for example one that several checkouts share. The `cr3-corpus` CI job sets `CR3_CORPUS=1` and caches the folder by the hash of `source.json`.

## Samples

"Raw image" is the size in the `CMP1` box of the full raw track and its number of tiles. "Active area" is `SensorInfo`'s, which is also the size of the full-size preview in every sample. ColorData is the version of tag `0x4001`. All samples are 14-bit. Sizes are MiB.

| Id | Camera | Variant | Tier | MiB | Raw image, tiles | Active area | ColorData | raw.pixls.us id | Licence | Author |
|---|---|---|---|---|---|---|---|---|---|---|
| `eos-r6-craw` | Canon EOS R6 | C-RAW | Committed | 5.03 | 3584x2386, 1 | 3408x2272 | 33 | [4659](https://raw.pixls.us/getfile.php/4659/nice/Canon%20-%20EOS%20R6%20-%203%3A2.CR3) | CC0 1.0 | Johannes Kimmel |
| `eos-r6-raw` | Canon EOS R6 | RAW | Committed | 9.36 | 3584x2386, 1 | 3408x2272 | 33 | [4661](https://raw.pixls.us/getfile.php/4661/nice/Canon%20-%20EOS%20R6%20-%203%3A2.CR3) | CC0 1.0 | Johannes Kimmel |
| `eos-r-craw` | Canon EOS R | C-RAW | Committed | 7.63 | 4352x2850, 2 | 4176x2784 | 17 | [4664](https://raw.pixls.us/getfile.php/4664/nice/Canon%20-%20EOS%20R%20-%203%3A2.CR3) | CC0 1.0 | Alex Esseling |
| `eos-r-raw` | Canon EOS R | RAW | Committed | 13.53 | 4352x2850, 2 | 4176x2784 | 17 | [4668](https://raw.pixls.us/getfile.php/4668/nice/Canon%20-%20EOS%20R%20-%203%3A2.CR3) | CC0 1.0 | Alex Esseling |
| `eos-m50-craw` | Canon EOS M50 | C-RAW | Fetched | 14.16 | 6288x4056, 2 | 6000x4000 | 16 | [4656](https://raw.pixls.us/getfile.php/4656/nice/Canon%20-%20EOS%20M50%20-%203%3A2.CR3) | CC0 1.0 | Not stated in the file |
| `eos-m50-raw` | Canon EOS M50 | RAW | Fetched | 27.04 | 6288x4056, 2 | 6000x4000 | 16 | [4657](https://raw.pixls.us/getfile.php/4657/nice/Canon%20-%20EOS%20M50%20-%203%3A2.CR3) | CC0 1.0 | Not stated in the file |
| `powershot-sx70-hs-raw` | Canon PowerShot SX70 HS | RAW | Fetched | 28.65 | 5344x3950, 2 | 5184x3888 | 18 | [3279](https://raw.pixls.us/getfile.php/3279/nice/Canon%20-%20PowerShot%20SX70%20HS%20-%20RAW%2C%201%3A1%20%281%3A1%29.CR3) | CC0 1.0 | Not stated in the file |
| `powershot-sx70-hs-craw` | Canon PowerShot SX70 HS | C-RAW | Fetched | 19.40 | 5344x3950, 2 | 5184x3888 | 18 | [3284](https://raw.pixls.us/getfile.php/3284/nice/Canon%20-%20PowerShot%20SX70%20HS%20-%20C-RAW%2C%201%3A1%20%281%3A1%29.CR3) | CC0 1.0 | Not stated in the file |
| `eos-r8-hdr-raw` | Canon EOS R8 | RAW, HDR PQ | Fetched | 27.45 | 6188x4120, 1 | 6000x4000 | 48 | [6585](https://raw.pixls.us/getfile.php/6585/nice/Canon%20-%20EOS%20R8%20-%203%3A2.CR3) | CC0 1.0 | Not stated in the file |
| `eos-r8-hdr-craw` | Canon EOS R8 | C-RAW, HDR PQ | Fetched | 13.93 | 6188x4120, 1 | 6000x4000 | 48 | [6587](https://raw.pixls.us/getfile.php/6587/nice/Canon%20-%20EOS%20R8%20-%203%3A2.CR3) | CC0 1.0 | Not stated in the file |
| `eos-r-dpr-craw` | Canon EOS R | C-RAW, Dual Pixel | Fetched | 27.70 | 6888x4546, 2 | 6720x4480 | 17 | [4611](https://raw.pixls.us/getfile.php/4611/nice/Canon%20-%20EOS%20R%20-%203%3A2.CR3) | CC0 1.0 | Alex Esseling |
| `eos-r5-dpr-raw` | Canon EOS R5 | RAW, Dual Pixel | Fetched | 29.03 | 5248x3510, 1 | 5088x3392 | 33 | [4691](https://raw.pixls.us/getfile.php/4691/nice/Canon%20-%20EOS%20R5%20-%20RAW%2C%201.6%20crop%2C%20dual-pixel%20%283%3A2%29.CR3) | CC0 1.0 | Benjamin Grimm-Lebsanft |
| `eos-1d-x-mark-iii-raw` | Canon EOS-1D X Mark III | RAW | Fetched | 20.30 | 5568x3708, 1 | 5472x3648 | 32 | [4655](https://raw.pixls.us/getfile.php/4655/nice/Canon%20-%20EOS-1D%20X%20Mark%20III%20-%203%3A2.CR3) | CC0 1.0 | Not stated in the file |
| `eos-1d-x-mark-iii-craw` | Canon EOS-1D X Mark III | C-RAW | Fetched | 9.70 | 5568x3708, 1 | 5472x3648 | 32 | [4654](https://raw.pixls.us/getfile.php/4654/nice/Canon%20-%20EOS-1D%20X%20Mark%20III%20-%203%3A2.CR3) | CC0 1.0 | Not stated in the file |
| `eos-r5-mark-ii-raw` | Canon EOS R5 Mark II | RAW | Fetched | 19.58 | 5376x3574, 1 | 5088x3392 | 64 | [7883](https://raw.pixls.us/getfile.php/7883/nice/Canon%20-%20EOS%20R5%20Mark%20II%20-%20RAW%20%283%3A2%29.CR3) | CC0 1.0 | Not stated in the file |
| `eos-r5-mark-ii-craw` | Canon EOS R5 Mark II | C-RAW | Fetched | 7.21 | 5376x3574, 1 | 5088x3392 | 64 | [7884](https://raw.pixls.us/getfile.php/7884/nice/Canon%20-%20EOS%20R5%20Mark%20II%20-%20CRAW%20%283%3A2%29.CR3) | CC0 1.0 | Not stated in the file |
| `powershot-v1-craw` | Canon PowerShot V1 | C-RAW | Fetched | 10.89 | 5928x3944, 1 | 5760x3840 | 65 | [8500](https://raw.pixls.us/getfile.php/8500/nice/Canon%20-%20PowerShot%20V1%20-%20CRAW%20%283%3A2%29.CR3) | CC0 1.0 | DAN.KIM |

`build/cr3-corpus.py --check-boxes` reads each variant from the boxes and fails if it differs from `source.json`: C-RAW has wavelet levels in `CMP1`, a Dual Pixel file has a second full-size raw track, and an HDR PQ file has `HEVC` where the others have `JPEG` in the first track.

The catalogue notes leave out or could mislead on these points:

- 6585 and 6587 (EOS R8) are noted "RAW Full Frame" and "CRAW Full Frame". Both are HDR PQ: the full-size picture, `PRVW` and `THMB` are HEVC.
- 4611 (EOS R) has no note. It is Dual Pixel C-RAW.
- 3279 and 3284 (PowerShot SX70 HS) are noted "1:1". The raw image and the previews are 4:3. The 1:1 crop is only in the metadata (`CroppedImageWidth`, `CroppedImageHeight`, `CroppedImageLeft`).

## Expected values

`Expected/<id>.json`, one per sample:

| Key | Value | Source |
|---|---|---|
| `tools` | ExifTool and LibRaw versions that wrote the file | |
| `activeArea` | `left`, `top`, `width`, `height` of `SensorInfo`'s borders, which are inclusive | ExifTool |
| `values` | Make, model, orientation, main exposure fields, `SensorInfo`, `ColorData` version, as-shot white balance in RGGB order, black levels, normal and specular white levels. Numbers, as `exiftool -n` gives them | ExifTool |
| `boxes` | Major brand, `CNCV`, each track with its codec, sample offset and length, `CMP1` and `IAD1`, the XMP box's length and hash, the `CMT` box lengths, and the `CTMD` records | Box dump |
| `previews` | `fullSize` (first track), `preview` (`PRVW`) and `thumbnail` (`THMB`): codec, size, length and SHA-256 | Box dump |
| `previews.*.exiftool` | The bytes of `JpgFromRaw`, `PreviewImage` or `ThumbnailImage`; null for HEVC, which ExifTool does not extract as a picture | ExifTool |
| `mosaic` | Width, height, smallest and largest sample, and the SHA-256 of the first full-size raw image. The hash is over the samples of the whole sensor, masked borders included, as 16-bit little-endian values, row by row | LibRaw's `unprocessed_raw` |
| `secondMosaic` | The same for the second full-size raw image. Only for the Dual Pixel C-RAW file | LibRaw's `unprocessed_raw` |
| `smallMosaic` | The same for the small raw image. Only for the other C-RAW files. LibRaw decodes the largest image only, so the script gives it a copy of the file in which the track of the large image names the small one | LibRaw's `unprocessed_raw` |
| `libRawDevelopment` | `area`: `left`, `top`, `width` and `height` of LibRaw's developed image in the sensor. `autoMaximumScale`: the factor by which LibRaw brightens the image to its own highest sample, 1 when it does not. Null for C-RAW, which the library does not develop | LibRaw's `unprocessed_raw` and `dcraw_emu` |
| `exif` | `exiftool -j -a -ee -G3:1`, without the `System` and `ExifTool` groups and the QuickTime dates, which depend on the machine | ExifTool |

The script checks that each `exiftool` extraction starts with the bytes the box's length field names. For `fullSize` they are identical. For `PRVW` and `THMB`, ExifTool also returns the few bytes that follow the JPEG inside the box, so `preview` and `thumbnail` have two hashes.

## Our own output

`developed-means.json` has the average color of each block of our developed images with the default options, in a grid 12 blocks wide: red, green and blue, 16 bits each, row by row. `Cr3DevelopedImageTests` compares against it. After a change that alters development on purpose, set `CR3_CORPUS=1` and `CR3_REGENERATE_MEANS=1`, run those tests, and commit the file with the reason.

## Regenerating

```
python build/cr3-corpus.py                  # all expected JSON, from scratch
python build/cr3-corpus.py --check-boxes    # variants and raw image table, no tool
python build/cr3-corpus.py --only eos-r-raw # one sample
```

Run it on Windows, with Python 3 and `git lfs pull` done. It downloads ExifTool and LibRaw to `%TEMP%\cr3-tools` (or `--tools-dir`, or `CR3_TOOLS_DIR`) and the fetched samples into the cache. The versions and archive hashes are in `build/corpus_tools.py`, which the CR2 script shares.

When a slice adds or changes a sample, edit `source.json`, rerun the script and commit the new JSON.
