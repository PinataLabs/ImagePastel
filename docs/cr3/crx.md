# The lossless CRX image: rules and their sources

CRX is the codec of the raw image in a CR3 file. This page lists every rule and constant that the decoder uses, and where each one comes from. The comments in `CrxHeaders.cs`, `CrxPlaneDecoder.cs` and `CrxBitReader.cs` cite the entries by number. The container is described in [`research.md`](research.md), and [ADR 0008](../adr/0008-cr3-from-public-docs-preview-first.md) says which sources are allowed.

Only the lossless form is covered: `CMP1` with no wavelet levels. A C-RAW image uses the same codec with a wavelet and a quantiser, and its rules are not known here.

## How the rules were found

No source of a decoder was read. A rule comes from one of three places, and each entry says which:

- **Document.** A standard, a patent or the prose of the `canon_cr3` readme, with the place in it.
- **Samples.** The bits of camera files, compared with a reference mosaic in which every pixel is known.
- **Synthetic.** A file that our own encoder made, read by LibRaw's program. This shows that the two agree, not what a camera writes.

The reference mosaics are the output of `unprocessed_raw` from LibRaw 0.22.3, run as a program. `build/cr3-corpus.py` makes them and writes their SHA-256 to `tests/Images/Input/Cr3/Expected`.

To check a rule from samples, change it in the code and run `Cr3MosaicTests`. The hash of `eos-r6-raw`, which is in the repository, then no longer matches. The value of c in entry 14 is an exception, because it has no effect. Entry 21 has no constant in the code, and entries 25 to 27 need the samples and files that they name.

When the author of the first experiments saw "41 zeros, 21 bits" in the data (entries 10 and 11), the numbers were already familiar from memory, so `build/cr3-escape.py` repeats that experiment from the bits alone.

### Documents

| Name here | Document |
|---|---|
| T.87 | [ITU-T T.87 (06/1998)](https://www.itu.int/rec/T-REC-T.87-199806-I/en), JPEG-LS. A free download |
| LOCO-I | Weinberger, Seroussi, Sapiro, "The LOCO-I Lossless Image Compression Algorithm", IEEE Transactions on Image Processing 9(8), 2000 ([copy](https://www.sfu.ca/~jiel/courses/861/ref/LOCOI.pdf)) |
| US 2016/0323602 | [Canon, application of US 9,942,569](https://patents.google.com/patent/US20160323602A1/en) |
| US 10,609,393 | [Canon, US 10,609,393 B2](https://patents.google.com/patent/US10609393B2/en) |
| readme | Laurent Clévy, [`canon_cr3` readme](https://github.com/lclevy/canon_cr3/blob/master/readme.md), prose and tables only |

## Structure

The image is the sample of the raw track: a chain of headers, then the coded planes in the order of their headers. All fields are big-endian.

| # | Rule | Value | Source |
|---|---|---|---|
| 1 | Header chain | For each tile a header `FF01`, then for each of its four planes a header `FF02` and one `FF03`. A header is a 16-bit marker, a 16-bit length of 8, the 32-bit length of the coded data, and a 32-bit field | Document: readme, "CRX codec structures". Samples: the plane lengths add up to the tile length, and the headers and tiles to the track, in all files |
| 2 | The 32-bit fields | `FF01`: the tile number in the high 16 bits. `FF02`: the plane number in the top 4 bits, then `0x08000000`. `FF03`: the low 19 bits are the number of padding bytes at the end of the plane, and the bits above hold 4 | Document: readme, the same tables, for the counters and the padding. The readme gives the tile counter 4 bits. Samples: the second tile has `0x00010000`, and the other bits are the same in every lossless file. The last code of a plane ends in the last byte before the padding, in every plane |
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
| 26 | J for 13 to 27 | 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11 | Document: as entry 25. Synthetic: checked against LibRaw |
| 27 | J for 28 to 31 | 12, 13, 14, 15 | Document: as entry 25. No file checks these |
| 28 | Run index | 0 at the start of a plane. Plus one, up to 31, after a whole step, and minus one, down to 0, after the rest is read. It carries over rows | Document: T.87, code segments A.15 and A.16. Samples: it does not change when no run starts |
| 29 | A run to the end of the row | The last 1 can stand for fewer than 2^J samples. The index then stays, and no code of a sample follows | Document: T.87, code segment A.16, and step 18 of F.1. Samples |
| 30 | Sample after a run | Predicted from b, with the mapping of entry 8 | Samples: a fails, and so does a mapping that leaves out the value 0 |
| 31 | K after that sample | By entries 17 to 20, as after any other | Samples: a K that stays, or an estimate of S alone, fails |

US 10,609,393 prints the array J more than once. Paragraph 0123 has all 32 values. Another print of it has 31, with three 3s in place of four. The first experiments saw only the short one, and their author added the fourth 3 from memory of JPEG-LS. T.87 prints four.

## What no camera file reaches

The eight lossless samples do not show whether a camera follows these rules:

- J for the run index 13 and up. Indexes 13 to 27 agree with LibRaw on synthetic files. Indexes 28 to 31 have only the documents and a round trip through our own encoder.
- K above 13. `powershot-sx70-hs-raw` reaches 13. A synthetic file of noise reaches 14 and agrees with LibRaw.
- Another bit depth than 14. The offset, the escape and the largest K could depend on it.
- More than one row of tiles, or more than two tiles in a row.

## What is refused

A form without evidence gives `NotSupportedException`. The decoder does not guess at it:

- C-RAW, which has wavelet levels.
- A field of entry 2 or 4 with another value. That covers other codec versions, an extended `CMP1` header and the flags that no file sets.
- Encoding type 3, the frame of a RAW burst. `Cr3Container` refuses it for `Identify` too.
- Another bit depth than 14.
- Another CFA layout than RGGB. The small raw image in some files has GRBG, but it is not the one that is decoded.
- More than two tiles, more than one row of tiles, tiles of unequal size, and tiles with an odd width or height.

Data that contradicts itself gives `InvalidImageContentException`: lengths that do not add up, more than 41 zeros, a run past the end of its row, a sample outside 14 bits, a plane that ends too early, and a plane with bytes left over.
