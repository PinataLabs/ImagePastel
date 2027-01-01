# The CRX image: rules and their sources

CRX is the codec of the raw image in a CR3 file. This page lists every rule and constant that the decoder uses, and where each one comes from. The comments in the `Crx*.cs` files cite the entries by number. The container is described in [`research.md`](research.md), and [ADR 0008](../adr/0008-cr3-from-public-docs-preview-first.md) says which sources are allowed.

The codec has a lossless form and a lossy one, C-RAW. Entries 1 to 31 are the lossless form, where `CMP1` has no wavelet levels. Entries 32 to 66 are [C-RAW](#c-raw), which uses the same codes with a wavelet and a quantiser. It has two versions, `0x100` and `0x200`.

## How the rules were found

No source of a decoder was read. A rule comes from one of three places, and each entry says which:

- **Document.** A standard, a patent or the prose of the `canon_cr3` readme, with the place in it.
- **Samples.** The bits of camera files, compared with a reference mosaic in which every pixel is known.
- **Synthetic.** A file that our own encoder made, read by LibRaw's program. This shows that the two agree, not what a camera writes.

The reference mosaics are the output of `unprocessed_raw` from LibRaw 0.22.3, run as a program. `build/cr3-corpus.py` makes them and writes their SHA-256 to `tests/Images/Input/Cr3/Expected`.

To check a rule from samples, change it in the code and run `Cr3MosaicTests`. The hash of `eos-r6-raw`, which is in the repository, then no longer matches. The value of c in entry 14 is an exception, because it has no effect. Entry 21 has no constant in the code, and entries 25 to 27 need the samples and files that they name. For C-RAW, `Cr3MosaicTests` does the same with `eos-r6-craw` and `eos-r-craw`, and `CRawDecoderTests` has synthetic images for what those two do not reach. [Below](#what-no-camera-file-reaches) is what has no evidence from a camera.

When the author of the first experiments saw "41 zeros, 21 bits" in the data (entries 10 and 11), the numbers were already familiar from memory, so `build/cr3-escape.py` repeats that experiment from the bits alone. Three values of C-RAW were familiar in the same way: the six numbers of entry 50, the largest K in entry 48, and "23 zeros, 8 bits" in entry 54. Each was measured by an experiment that does not assume it, and the entry says how.

### Documents

| Name here | Document |
|---|---|
| T.87 | [ITU-T T.87 (06/1998)](https://www.itu.int/rec/T-REC-T.87-199806-I/en), JPEG-LS. A free download |
| LOCO-I | Weinberger, Seroussi, Sapiro, "The LOCO-I Lossless Image Compression Algorithm", IEEE Transactions on Image Processing 9(8), 2000 ([copy](https://www.sfu.ca/~jiel/courses/861/ref/LOCOI.pdf)) |
| US 2016/0323602 | [Canon, application of US 9,942,569](https://patents.google.com/patent/US20160323602A1/en) |
| US 10,609,393 | [Canon, US 10,609,393 B2](https://patents.google.com/patent/US10609393B2/en) |
| US 10,776,956 | [Canon, US 10,776,956 B2](https://patents.google.com/patent/US10776956B2/en) |
| US 10,951,891 | [Canon, US 10,951,891 B2](https://patents.google.com/patent/US10951891B2/en) |
| US 11,140,392 | [Canon, US 11,140,392 B2](https://patents.google.com/patent/US11140392B2/en) |
| T.800 | [ITU-T T.800 (11/2015)](https://www.itu.int/rec/T-REC-T.800/en), JPEG 2000. A free download |
| readme | Laurent Clévy, [`canon_cr3` readme](https://github.com/lclevy/canon_cr3/blob/master/readme.md), prose and tables only |

## Structure

The image is the sample of the raw track: a chain of headers, then the coded planes in the order of their headers. All fields are big-endian.

| # | Rule | Value | Source |
|---|---|---|---|
| 1 | Header chain | For each tile a header `FF01`, then for each of its four planes a header `FF02` and one `FF03`. A header is a 16-bit marker, a 16-bit length of 8, the 32-bit length of the coded data, and a 32-bit field | Document: readme, "CRX codec structures". Samples: the plane lengths add up to the tile length, and the headers and tiles to the track, in all files |
| 2 | The 32-bit fields | `FF01`: the tile number in the high 16 bits. `FF02`: the plane number in the top 4 bits, then `0x08000000`. `FF03`: the low 19 bits are the number of padding bytes at the end of the plane, and the bits above hold 4, which entry 34 explains | Document: readme, the same tables, for the counters and the padding. The readme gives the tile counter 4 bits. Samples: the second tile has `0x00010000`, and the other bits are the same in every lossless file. The last code of a plane ends in the last byte before the padding, in every plane |
| 3 | Length of all headers | `0x70` for one tile and `0xD8` for two: 108 bytes a tile, padded with zeros to a multiple of 8 | Document: readme, "CMP1", which has the length at byte 28 of the payload. Samples: the padding |
| 4 | Fields of `CMP1` that say which codec it is | Bytes 0 to 7 are `FF000030 01000000`, byte 27 is 0, bytes 32 to 35 are 0, and bytes 36 to 51 are four times `01010000`. No wavelet levels means one subband a plane | Document: readme, "CMP1", for the version, the levels and the names of some fields. Samples: the values are the same in every lossless file |
| 5 | Planes | Plane p has the rows with `row & 1 = p >> 1` and the columns with `column & 1 = p & 1`. In an RGGB file that is R, G, G, B | Samples: the first code of each plane gives the pixel at that place (`build/cr3-escape.py` prints it) |
| 6 | Tiles | One or two, side by side, with the full height. Each plane of each tile is coded alone | Samples: the first code of the second tile is again relative to the offset of entry 7 |
| 7 | Offset | Samples are coded relative to 2^13 = 8192 for 14 bits | Samples: `build/cr3-escape.py`, first code of each plane |

## Codes

| # | Rule | Value | Source |
|---|---|---|---|
| 8 | Sign | A difference d is coded as the symbol S = 2d for d >= 0, and S = -2d - 1 for d < 0 | Document: US 2016/0323602, paragraphs 0058 to 0060. Equation (6) of US 10,609,393 is printed without the -1, but its text says that an odd symbol is a negative difference |
| 9 | Golomb-Rice code | S >> K zeros, a one, then the low K bits of S | Document: US 2016/0323602, paragraphs 0061 and 0062 |
| 10 | Escape: zeros | A code of 41 zeros and a one is an escape | Samples: see [below](#the-escape-code) |
| 11 | Escape: value | 21 bits after the one, which hold S | Samples: see [below](#the-escape-code) |

### The escape code

No document that we found describes this code. `build/cr3-escape.py` reads it from the bits. It knows the value S of every code beforehand, from the reference mosaic.

```
python build/cr3-escape.py eos-r6-raw eos-r-raw
```

1. **First code of each plane.** It needs no adaptive rule: the pixel gives S by entries 7 and 8. The script counts the zeros before the first one, and tries each width from 1 to 32 for the bits that follow. Only a width of 21 gives S, in every plane. There are 42 zeros. The first of them is the flag of entry 24, which says that no run starts here.
2. **All codes.** The script walks through each plane and compares the number of zeros with S >> K. The two are equal for every code with S >> K up to 40. For every larger S >> K there are 41 zeros, whatever S >> K is, and again only a width of 21 gives S.

The output for the eight lossless samples, from all their codes:

| Sample | Planes | Most zeros of a plain code | Escapes | Zeros | Width |
|---|---|---|---|---|---|
| `eos-r6-raw` | 4 | 40 | 125 | 41 | 21 |
| `eos-m50-raw` | 8 | 40 | 56 | 41 | 21 |
| `powershot-sx70-hs-raw` | 8 | 40 | 1312 | 41 | 21 |
| `eos-r-raw` | 8 | 40 | 161 | 41 | 21 |
| `eos-r8-hdr-raw` | 4 | 40 | 144 | 41 | 21 |
| `eos-r5-dpr-raw` | 4 | 40 | 158 | 41 | 21 |
| `eos-1d-x-mark-iii-raw` | 4 | 40 | 460 | 41 | 21 |
| `eos-r5-mark-ii-raw` | 4 | 40 | 106 | 41 | 21 |

What a longer row of zeros means is not known. No file has one, and the decoder rejects it as damaged data.

## Prediction and the parameter K

The neighbours of a sample are a (left), b (above), c (above left) and d (above right), all in the same plane.

| # | Rule | Value | Source |
|---|---|---|---|
| 12 | Prediction | min(a, b) if c >= max(a, b); max(a, b) if c <= min(a, b); otherwise a + b - c | Document: T.87, A.4.1, code segment A.5; LOCO-I, equation (1). US 2016/0323602, paragraph 0053, names it for this codec |
| 13 | First row | The row above it is the offset of entry 7 everywhere | Samples: so the prediction is a, and a first row can start with a run. Document: T.87, A.2.1, has a row of zeros there |
| 14 | First column | a = c = b | Samples: 0, d and the end of the row above fail for a. Document: T.87, A.2.1, has a = b too. Arithmetic for c: with a = b, entry 12 gives b for every c, and entry 22 does not use c, so its value has no effect |
| 15 | K at the start of a plane | 0 | Samples: K is 2 after the first escape, and entry 17 raises it by 2 at most |
| 16 | K over rows | It carries over | Samples |
| 17 | Next K, from an estimate e | K - 1 if e < 2^(K-1). Otherwise, by e >> K: 0 to 2 gives K, 3 to 5 gives K + 1, and 6 or more gives K + 2 | Samples: read from the bits as pairs of a K and the next K. Each threshold moved by one fails. Document: US 2016/0323602, paragraphs 0079 to 0083, has the steps of one: K moves towards the range that codes the symbol with the fewest bits. For S below 32768 and K up to 14 that rule gives the same thresholds as here. The step of two rests on the samples alone |
| 18 | Estimate e | (S >> 1) + abs(d - b) | Samples: seven other forms fail. Among them is the mean of S and the symbol of d - b, as US 2016/0323602, paragraphs 0075 to 0077, has it |
| 19 | Estimate in the first row | S | Samples |
| 20 | Estimate in the last column | S | Samples: the estimate of entry 18 fails with b, a, c or 0 in place of the missing d |
| 21 | Largest K | No limit is needed. A sample of 14 bits makes e at most 32767, and K = 15 needs e >= 49152 | Arithmetic from entries 8, 17 and 18. The decoder rejects a sample outside 14 bits, which is what keeps K to 14 |

## Runs

| # | Rule | Value | Source |
|---|---|---|---|
| 22 | Where a run can start | Where a = b = d. c does not matter | Samples: a decoder that also needs c = b fails. T.87, A.3, and US 10,609,393, paragraph 0047, do need it |
| 23 | Last column | No run starts there | Samples. Document: US 10,609,393, paragraph 0046, forces prediction where a neighbour is outside the right edge |
| 24 | Code of a run | One bit, 0 for no run. After a 1, the length less one is coded: a 1 for each whole step of 2^J samples, then a 0 and the rest in J bits | Document: T.87, A.7.1.2, code segments A.15 and A.16, for the steps and the rest. Samples: the bit before them, which T.87 does not have |
| 25 | J for the run index 0 to 12 | 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3 | Document: T.87, A.2.1, item 3; US 10,609,393, paragraph 0123. Samples: `eos-r8-hdr-raw` reaches index 12 |
| 26 | J for 13 to 27 | 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11 | Document: as entry 25. Samples: the C-RAW files, whose bands have longer runs. Each value changed by one fails |
| 27 | J for 28 to 31 | 12, 13, 14, 15 | Document: as entry 25. No file checks these |
| 28 | Run index | 0 at the start of a plane. Plus one, up to 31, after a whole step, and minus one, down to 0, after the rest is read. It carries over rows | Document: T.87, code segments A.15 and A.16. Samples: it does not change when no run starts |
| 29 | A run to the end of the row | The last 1 can stand for fewer than 2^J samples. The index then stays, and no code of a sample follows | Document: T.87, code segment A.16, and step 18 of F.1. Samples |
| 30 | Sample after a run | Predicted from b, with the mapping of entry 8 | Samples: a fails, and so does a mapping that leaves out the value 0 |
| 31 | K after that sample | By entries 17 to 20, as after any other | Samples: a K that stays, or an estimate of S alone, fails |

US 10,609,393 prints the array J more than once. Paragraph 0123 has all 32 values. Another print of it has 31, with three 3s in place of four. The first experiments saw only the short one, and their author added the fourth 3 from memory of JPEG-LS. T.87 prints four.

## C-RAW

The experiments used the nine C-RAW samples, which have 18 images with a reference: the raw image of each file, the second image of the dual pixel file, and the small raw image of the other eight. LibRaw decodes only the largest image of a file, so the references of the small images come from a copy of the file in which the large track names the small image. All 18 mosaics equal their references.

The 5/3 wavelet has an exact inverse. So the forward transform of a reference mosaic gives the coefficients after they are multiplied by their steps, and it gives them for all bands. The experiments compare these with the bits.

### Headers

| # | Rule | Value | Source |
|---|---|---|---|
| 32 | Fields of `CMP1` | Three wavelet levels. Bytes 0 to 7 are `FF000030 01000000` for version `0x100` and `FF100030 02000000` for `0x200`. Byte 27 is `80` in a `0x100` image with two tiles, and 0 in the others. The other fields are as in entry 4 | Document: readme, "CMP1", as entry 4. Samples: the values are the same in every file |
| 33 | Bands | Ten for each plane, in the order LL3, HL3, LH3, HH3, HL2, LH2, HH2, HL1, LH1, HH1. The first letter is the horizontal filter | Document: US 2016/0323602, step S510. Samples: the lengths add up, and no band decodes to its last byte with the size of another |
| 34 | Headers of version `0x100` | As entries 1 to 3, with ten `FF03` a plane. In their 32-bit field the top 4 bits are the number of the band, the next 9 the quantiser parameter QP, and the low 19 the padding. So the 4 of entry 2 is the QP of step 1 | Document: readme, for the padding. Samples: QP 4, 16, 22, 26 and 32 against the steps that the references give |
| 35 | Headers of version `0x200` | `FF11` in place of `FF01`, with a length of 16: the 32-bit length of the tile, the tile number and `4000`, the 32-bit length of the quantiser map without its padding, the 16-bit padding, and 16 zero bits. `FF12` is as `FF02`. `FF13` in place of `FF03`, with a length of 16: the 32-bit length of the band, its number in 4 bits and the step scale in 28, the 32-bit step offset, the 16-bit padding, and 16 zero bits. The map lies in front of the first plane | Samples: the lengths add up in every file. Document: US 10,776,956, FIG. 10C to 10E, has the map's length, and a scale and an offset for each band |

### Sizes of the bands

| # | Rule | Value | Source |
|---|---|---|---|
| 36 | No tile beside it | Of n samples, the low band has n / 2 rounded up, and the high band n / 2 rounded down. This is also the rule for rows | Document: T.800, F.3.3. Samples: in a search of 24 sizes, only this one ends in the last byte |
| 37 | Tile with one to its right | The finest level has one column more than the plane. In a level of n columns, all bands have n / 2, rounded up. If that is even and there is a coarser level, LH and the coarser level get one more column | Samples: the same search, in four files. Document: US 11,140,392 has the idea, a coefficient of the next tile, but not these sizes. All samples have planes of an even width |
| 38 | Tile with one to its left | The HL and HH bands have one more column, in front | Document: US 11,140,392, the high coefficient of the tile to the left. Samples: the same search |

### Coding of the bands

| # | Rule | Value | Source |
|---|---|---|---|
| 39 | LL3 | As a lossless plane, entries 8 to 31, but the row above the first is 0 in place of the offset | Samples: the decoded band equals the forward transform of the reference |
| 40 | Other bands | No prediction: the symbol of entry 8 is the value itself | Document: US 2016/0323602, second embodiment. Samples: the prediction of its first embodiment fails |
| 41 | Where a run can start | Where a = b = d = 0, and not in the last column | Samples: a = b = d of any value fails, and so does a = 0 alone |
| 42 | Value after the flag of entry 24 | It is not 0, so it is coded as S - 1. This is so after a run and also where the flag says that there is none | Samples: read from known coefficients. Coding S fails |
| 43 | Next K | Entry 17, with the coded symbol as the estimate. After a run flag that is S - 1 | Document: US 2016/0323602, steps S1205 and S1206. Samples: S in place of S - 1 fails |
| 44 | Correction of K | Plus 1 if Kd - K > 1 | Document: US 2016/0323602, step S1207. Samples: a difference of 1 or of 3, no correction, and a raise to Kd - 1 all fail |
| 45 | Kd | K after the coefficient d (above right) was read, correction included | Samples: the K that d was read with, as the patent words it, fails |
| 46 | Kd of a column in a run | 0 | Samples: the K that stays over the run fails, and so does the Kd of the row above |
| 47 | First row, last column | No correction | Samples: a correction in the last column with the K above it fails |
| 48 | Largest K | 15, in all bands | **Not confirmed by cameras.** Synthetic: with noise of 19 bits in our encoder, LibRaw reads the file only with the limit 15, and not with 13, 14, 16, 17 or none. Cameras reach 14, and 13 fails for them. Document: US 2016/0323602 says that K is "generally about 0 to 15" and takes four bits |

### Steps

| # | Rule | Value | Source |
|---|---|---|---|
| 49 | Coefficient | The value times the step, with nothing added | Samples: the forward transform of the references lies exactly on these multiples |
| 50 | Step of a QP | (m << (QP / 6)) >> 6, with m = 40, 45, 51, 57, 64, 72 for QP mod 6 = 0 to 5 | Document: US 10,951,891, text of FIG. 4, says that a QP higher by six doubles the step. Synthetic: one coefficient in an image that LibRaw reads gives its step in the pixels, here for each QP from 0 to 79, with no assumption about the table. Samples: they fix 40, 45 and 51. **57, 64 and 72 are not confirmed by cameras**, whose steps allow also 56, 65 and 73. The steps of H.264 and powers of two rounded down fail |
| 51 | QP 0 to 3 in version `0x100` | Step 0 | **Not confirmed by cameras.** Synthetic: as entry 50. The decoder refuses them, and a QP above 79 |
| 52 | Size of the quantiser map | One value for four columns and one row of the finest level: W / 4 rounded up by H, where W and H are half of the plane's width and height, rounded up. All planes and bands use it | Document: US 10,776,956, second embodiment with M = 1. Samples: the steps that the references give are constant in blocks of this size, and not in 8 x 1 or 4 x 2 |
| 53 | Coding of the map | As LL3, but without runs | Samples: all ten maps end in their last byte. The predictions a and b fail, and so does a K from S alone. Document: US 10,776,956 names the same kind of coding |
| 54 | Escape in the map | 23 zeros and a one, then 8 bits that hold S | Samples: the first code of each map needs no adaptive rule, and in six maps the references give the first QP. Each width from 1 to 32 was tried for the bits after the one, and only 8 gives S = 2 (QP - 4). **Codes of 15 to 22 zeros are not confirmed by cameras**, which reach 14. LibRaw reads them as plain codes in synthetic files |
| 55 | Value in the map | QP - 4. The row above the first is 0 | Samples: as entry 54 |
| 56 | QP of level 2 | The mean of the map's rows 2y and 2y + 1, rounded down. The columns follow from entry 52 | Document: US 10,776,956, equation 6. Samples: the first row alone, rounding up, and a mean of steps fail |
| 57 | QP of level 3 | The mean of four rows, rounded down | Document: as entry 56. **Not confirmed by cameras**: their step scale is 0 in this level, so the QP has no effect. Synthetic: LibRaw agrees |
| 58 | Row past the end of the map | The last row again | Samples: `eos-r6-craw` and `eos-1d-x-mark-iii-craw`, whose maps have an odd number of rows. 0 fails |
| 59 | Step in version `0x200` | ((step of entry 50 x scale) >> 3) + offset | Document: US 10,776,956, equation 5, for the form. Samples: the shift, and the step of entry 50 rounded first. They have the scale 0, 4, 8 or 16. **The offset is not confirmed by cameras**: it is 1 where the scale is 0, and 0 elsewhere, which entry 60 would also give without it. Synthetic: LibRaw agrees with scales and offsets up to 65535 |
| 60 | Smallest step in version `0x200` | 1 | **Not confirmed by cameras.** Synthetic: LibRaw does not use a lower step. The lowest QP in a camera's map is 26 |

### Wavelet and output

| # | Rule | Value | Source |
|---|---|---|---|
| 61 | Inverse 5/3 | First x[2n] = y[2n] - ((y[2n-1] + y[2n+1] + 2) >> 2), then x[2n+1] = y[2n+1] + ((x[2n] + x[2n+2]) >> 1) | Document: T.800, equations (F-5) and (F-6). Samples: each rounding changed by one fails |
| 62 | Order | Horizontal, then vertical | Document: T.800, F.3.2. Samples: in the other order the steps of entry 49 do not appear |
| 63 | Border of the image | Symmetric: y[-1] = y[1] | Document: T.800, F.3.7. Samples |
| 64 | Border between tiles | The coefficients of entries 37 and 38 stand for the other tile | Document: US 11,140,392. Samples: a symmetric border fails in all five images with two tiles |
| 65 | Output | Plus the offset of entry 7, then limited to 0 and 16383 | Samples: the offset, and the upper limit in five images. **The lower limit is not confirmed by cameras**, whose samples do not reach it. Synthetic: LibRaw has it |
| 66 | Largest coefficient | The decoder rejects a coefficient above 2^22 after it is multiplied by its step | Our own limit, by arithmetic. The transform of 14-bit samples stays below 2^18. Three levels make a sum of at most 17 x 2^22, so 32 bits cannot overflow |

## What no camera file reaches

The 17 samples do not show whether a camera follows these rules:

- J for the run index 28 and up. It has only the documents and a round trip through our own encoder. The lossless samples stop at index 12, and the C-RAW samples at 27.
- K above 14. `powershot-sx70-hs-raw` reaches 13, and the C-RAW samples reach 14. A synthetic lossless file of noise reaches 14 and agrees with LibRaw, and entry 48 has the limit in C-RAW.
- The parts of entries 50, 51, 54, 57, 59, 60 and 65 that say so.
- Another bit depth than 14. The offset, the escape and the largest K could depend on it.
- More than one row of tiles, or more than two tiles in a row. In version `0x200`, more than one tile.
- C-RAW tiles side by side whose planes have an odd width.

## What is refused

A form without evidence gives `NotSupportedException`. The decoder does not guess at it:

- Another number of wavelet levels than 0 or 3.
- A field of entry 2, 4, 32, 34 or 35 with another value. That covers other codec versions, an extended `CMP1` header and the flags that no file sets.
- QP 0 to 3 and above 79 in version `0x100`, and a step scale or a step offset above 65535 in version `0x200`.
- Encoding type 3, the frame of a RAW burst. `Cr3Container` refuses it for `Identify` too.
- Another bit depth than 14.
- Another CFA layout than RGGB. The small raw image in some files has GRBG, but it is not the one that is decoded.
- More than two tiles, more than one row of tiles, tiles of unequal size, and tiles with an odd width or height.
- C-RAW of version `0x200` with two tiles, and of version `0x100` with two tiles whose width is not a multiple of 4.
- C-RAW tiles less than 10 pixels wide or high, which have bands without coefficients.

`Image.Load` also refuses every C-RAW file for now. Only the mosaic is decoded.

Data that contradicts itself gives `InvalidImageContentException`: lengths that do not add up, more than 41 zeros, a run past the end of its row, a sample outside 14 bits, a plane, band or map that ends too early or has bytes left over, a coefficient above the limit of entry 66, and a map with a QP outside 4 to 79.
