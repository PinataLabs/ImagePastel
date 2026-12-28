# PSD and PSB research for a reader with layer compositing

Research date: 2026-12-28. This file gives facts for the [implementation spec](spec.md). It contains no library code.

A second script, written apart from the first, repeated these checks: size, SHA-256, mode, depth, dimensions and resource 1057 of every psd-tools file in F.3 and F.4; `Lr16` and `Lr32`; the white planes and empty shapes of files without a real merged image; and the white matte on two files. All agreed. The compositing and effect numbers for 14 files were repeated with psd-tools only.

## How to read this file

Every claim carries one of these marks.

| Mark | Meaning |
|---|---|
| Spec link | The Adobe file format page, at the named section anchor. |
| `psd-tools`, `ag-psd`, `IM`, `PsdParser` link | Source at a pinned commit and line. |
| **Measured** | I decoded real files and compared numbers. Section F names the method. |
| **Inferred** | I concluded this. I did not see it stated or measure it directly. |

Terms used below: "merged image" is the flattened picture in the last section of the file. "Real" means Photoshop wrote true pixels there. "Coverage" and "alpha" are 0 to 1. Colours are 0 to 1 unless a table says otherwise. Errors are mean absolute error (MAE) on a 0 to 255 scale, written as `mean/max`.

### Short summary of results

1. In every Photoshop file I decoded with real merged data, that image was usable as stored. Read it first. Composite layers only when it is absent or when the caller asks.
2. A compositor that uses only stored pixels, masks and effect descriptors reproduces Photoshop's own merged image to MAE 0.5 or better on 318 of 338 MIT sample files that use only features it supports (median 0.077). On held-out ag-psd files the count is 54 of 59 (median 0.007). **Measured**, section F.
3. Photoshop always stores pixels for text layers and smart objects. It stores pixels for shape and fill layers **only when the file is 8-bit and has a real merged image**. In 16-bit files, 32-bit files and files saved without the merged image, shape and fill layers are empty. **Measured**, section C.
4. Inner shadow and inner glow have no implementation in psd-tools. I wrote both. They match Photoshop to 0.30/3 and 0.43/6 on the one sample layer of each. **Measured**, section E.
5. The mask channels do not mean what the spec suggests. Channel -2 is the user mask multiplied by the vector mask. Channel -3 is the user mask alone. **Measured**, exact to 0.0000, section C.

### Sources, commits and licences

| Source | Commit or hash | Licence | What it allows here |
|---|---|---|---|
| Adobe Photoshop File Formats Specification, November 2019 | HTML SHA-256 `d119f4f333d543d41d31cc7a6f1e35b9fb89db9bfcd9fe0c9a7d4485b29d214c` | Adobe copyright, see below | Read and implement. Do not copy its text wholesale. |
| [psd-tools](https://github.com/psd-tools/psd-tools) 1.29.0 | `ded000c953c9210bb21f7d5c574e1be10e6a8287` | MIT, (c) 2019 Kota Yamaguchi | Port with notice. Test files are MIT too: [psd-tools contributing.rst](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/docs/contributing.rst) requires every fixture to be licensable under MIT. |
| [PsdParser](https://github.com/manju-summoner/PsdParser) | `cfd3a03ebb0a33b189f03698b4ef29e3d3529807` | MIT, (c) 2022 manju summoner | Port with notice. |
| [ag-psd](https://github.com/Agamnentzar/ag-psd) | `677ed6e768e6f2b803323befc119130e95a9f2bb` | MIT, (c) 2016 Agamnentzar | Port code with notice. Its LICENSE **excludes image files**, so its samples are evidence only. Never commit them. |
| [ImageMagick](https://github.com/ImageMagick/ImageMagick) `coders/psd.c` | `29eb12125fb41678a141ffaea41e07256d4096ca` | ImageMagick License (similar to Apache 2.0) | If code is ported: include the licence, keep notices, state changes, credit ImageMagick Studio LLC, and carry the readable NOTICE content. |
| [Magick.NET](https://github.com/dlemstra/Magick.NET) Readme | `1d1b858ee90c1288a120e8371b1a3c4e273946f1` | Apache 2.0 | Read the Readme only. |
| [W3C Compositing and Blending Level 1](https://www.w3.org/TR/compositing-1/) | read 2026-12-28 | W3C document | Formulas. |
| [ISO 32000-1:2008 (PDF 1.7)](https://opensource.adobe.com/dc-acrobat-sdk-docs/pdfstandards/PDF32000_2008.pdf) | clause 11.3 and 11.4 | Adobe / ISO document | Formulas. |

I read no ImageSharp source, no ImageSharp-derived plugin, and no source of a copyleft project.

What the Adobe page says about its own use ([page top](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/)): copyright 1991-2019 Adobe, all rights reserved. The information is "for informational use only" and may change. It says the document "is provided for 3rd parties to read and write the Photoshop native file format". It grants no separate licence for the text itself. It also states that the PSDC cloud format is private. **Inferred**: implementing the format is the stated purpose of the page, and copying its tables into the repository is not covered.

## A. File structure

All integers are big-endian. "4/8" means 4 bytes in PSD (version 1) and 8 bytes in PSB (version 2).

### A.1 Five sections

| Order | Section | Layout |
|---|---|---|
| 1 | [File header](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_19840) | 26 bytes, below |
| 2 | [Colour mode data](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_71638) | 4-byte length, data |
| 3 | [Image resources](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_69883) | 4-byte length, resource blocks. Never 8 bytes. |
| 4 | [Layer and mask information](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_75067) | 4/8-byte length, data |
| 5 | [Image data](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_89817) | 2-byte compression, planes to the end |

Header:

| Offset | Size | Field | Values |
|---|---|---|---|
| 0 | 4 | Signature | `8BPS` |
| 4 | 2 | Version | 1 = PSD, 2 = PSB |
| 6 | 6 | Reserved | zero |
| 12 | 2 | Channels | 1 to 56 |
| 14 | 4 | Height | 1 to 30,000. PSB 1 to 300,000. |
| 18 | 4 | Width | same |
| 22 | 2 | Depth | 1, 8, 16, 32 |
| 24 | 2 | Colour mode | 0 Bitmap, 1 Grayscale, 2 Indexed, 3 RGB, 4 CMYK, 7 Multichannel, 8 Duotone, 9 Lab |

Colour mode data:

| Mode | Data |
|---|---|
| Indexed | 768 bytes: 256 red, 256 green, 256 blue. Planar, not interleaved. |
| Duotone | Undocumented bytes. The spec says to treat the image as grayscale. The sample has 524 bytes. |
| 32-bit files | 74, 110 or 112 bytes of tone-mapping data. **Measured. This contradicts the spec**, which says only indexed and duotone files have data. Skip it by length. |
| All others | Length 0. |

Mode and depth combinations found in 683 MIT files (**measured**):

| Mode | 1-bit | 8-bit | 16-bit | 32-bit |
|---|---|---|---|---|
| Bitmap | 3 | - | - | - |
| Grayscale | - | 27 | 8 | 1 |
| Indexed | - | 1 | - | - |
| RGB | - | 567 | 17 | 17 |
| CMYK | - | 28 | 7 | - |
| Multichannel | - | - | 1 | - |
| Duotone | - | 1 | - | - |
| Lab | - | 4 | 1 | - |

Bitmap and Indexed files have no layers ([ag-psd README_PSD.md](https://github.com/Agamnentzar/ag-psd/blob/677ed6e768e6f2b803323befc119130e95a9f2bb/README_PSD.md)). No sample contradicts this. Photoshop also drops the layer records of Multichannel documents ([psd-tools compositing.rst](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/docs/usage/compositing.rst)).

### A.2 Compression

| Code | Meaning | Merged image | Layer channel |
|---|---|---|---|
| 0 | Raw | Seen | Seen |
| 1 | PackBits RLE | Seen | Seen at 8-bit |
| 2 | ZIP, no prediction | Never seen | 3 channels in one ag-psd sample |
| 3 | ZIP with prediction | Never seen | Every compressed 16-bit and 32-bit layer channel |

Rules:

- Row bytes = `ceil(width * depth / 8)`. For depth 1, the first pixel is the high bit.
- Merged image: one compression code for all planes. Planes are stored one after another.
- Merged RLE: a table of `height * channels` row byte counts comes first, then the rows. Each count is 2 bytes in PSD and 4 bytes in PSB.
- Layer channel: each channel starts with its own 2-byte code. The RLE table then has `rows` counts of 2/4 bytes.
- The channel length in the layer record includes the 2-byte code. An empty channel has length 2. Some writers use length 0 with no code at all ([psd-tools layer_and_mask.py:338](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/psd/layer_and_mask.py#L338); PsdParser documents the same for ibisPaint).
- PackBits: control byte `n` as signed. 0 to 127 copies `n + 1` bytes. -127 to -1 repeats the next byte `1 - n` times. -128 does nothing ([IM psd.c:571](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L571)).
- psd.c does not decode a ZIP merged image. It uses the layers in that case ([IM psd.c:2399](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L2399)). **Inferred**: refuse or support codes 2 and 3 there; no sample can test it.

Prediction (code 3), after inflating ([psd-tools compression/__init__.py:511](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/compression/__init__.py#L511), [IM psd.c:1213](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L1213)):

| Depth | Undo step, per row |
|---|---|
| 8 | `b[i] += b[i-1]`, modulo 256 |
| 16 | `v[i] += v[i-1]` on big-endian 16-bit words, modulo 65536 |
| 32 | Add bytes across the whole row of `4 * width` bytes. The row is then 4 planes of `width` bytes: all first (most significant) bytes, then second, third, fourth. Sample `i` is `p0[i], p1[i], p2[i], p3[i]`, a big-endian IEEE float. |

**Measured**: with these rules the 32-bit and 16-bit code-3 samples (`32bit5x5.psd`, `16bit5x5.psd`) composite to the stored merged image with error 0.00/0.

### A.3 Layer and mask information

```
length            4/8   may be 0
  layer info
    length        4/8   rounded up to a multiple of 2 by the spec
    layer count   2     signed. Negative: see B.2
    layer records       one per layer, bottom layer first
    channel data        for each layer in order, for each channel in record order
    padding             0 to 3 zero bytes
  global layer mask info
    length        4
    data                usually empty
  additional layer information blocks, to the end of the section
```

Real files differ from the spec here:

| Topic | Spec | Files (**measured**) |
|---|---|---|
| Layer info padding | Multiple of 2 | 0 to 3 zero bytes seen. Always seek by the section length. |
| Global mask info | Always present | Can be missing. psd-tools treats it as missing when the next bytes are `8BIM` or `8B64` ([psd-tools layer_and_mask.py:1290](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/psd/layer_and_mask.py#L1290)). |
| Block length at document level | "Rounded up to an even byte count" | The stored length is the true length. The data is padded to a multiple of **4**. |
| Block length inside a layer | same text | Length is even. No extra padding. |
| Trailing bytes after the merged image | Not mentioned | Some embedded PSB files are padded to 1,048,576 bytes. Ignore trailing bytes. |

Where layers live (**measured** in all 861 files, no exception):

| Depth | Layer info section | Block that holds the layers |
|---|---|---|
| 8 | Holds the layers | none |
| 16 | Length 0 | document-level `Lr16` |
| 32 | Length 0 | document-level `Lr32` |

The data of `Lr16` and `Lr32` starts at the layer count. It has no inner length field. `Layr` is in the spec. I never saw it.

### A.4 Additional layer information blocks and 8-byte lengths

Block: signature 4 (`8BIM` or `8B64`), key 4, length 4/8, data.

In PSD every length is 4 bytes. In PSB these keys have 8-byte lengths. All other keys keep 4 bytes, even in PSB.

| Source | Keys |
|---|---|
| [Spec list](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_71546) | `LMsk` `Lr16` `Lr32` `Layr` `Mt16` `Mt32` `Mtrn` `Alph` `FMsk` `lnk2` `FEid` `FXid` `PxSD` |
| Not in the spec. Added by [psd-tools tagged_blocks.py:245](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/psd/tagged_blocks.py#L245) and [ag-psd helpers.ts:46](https://github.com/Agamnentzar/ag-psd/blob/677ed6e768e6f2b803323befc119130e95a9f2bb/src/helpers.ts#L46) | `lnk3` `lnkE` `FELS` `pths` `extd` `extn` `cinf` `artd` |
| Confirmed 8-byte in real PSB files (**measured**) | `FMsk` `Lr32` `lnkE` `cinf` `Mt32` `pths` (signature `8B64`), `LMsk` `Lr16` `lnk2` (signature `8BIM`) |
| Confirmed 4-byte in real PSB files (**measured**) | `Patt` `Pat2` `Pat3` `Txt2` `Anno` `GenI` |

**The signature does not tell you the length size.** `Lr16` and `lnk2` had 8-byte lengths with signature `8BIM`. Use the key list. If a new unknown key has signature `8B64`, 8 bytes is the better guess (**inferred**).

Other PSB changes: section length, layer info length and channel lengths become 8 bytes. RLE row counts become 4 bytes. Everything else is the same size.

### A.5 Known errors in reference parsers

| Parser | Error |
|---|---|
| [PsdParser](https://github.com/manju-summoner/PsdParser/tree/cfd3a03ebb0a33b189f03698b4ef29e3d3529807) | Reads flag `0x02` as "visible", as the spec text says. The real meaning is hidden. |
| PsdParser | Computes the end of the section with a 4-byte length in PSB. |
| PsdParser | Reads RLE counts as signed 16-bit. Counts above 32,767 fail. |
| PsdParser | Sizes channel -3 with the wrong rectangle. Reads mask parameters before the real mask fields. |
| PsdParser | No merged image, no ZIP, only 8-bit RGB and CMYK. |
| Spec | Lists mask parameters before the real mask fields. Files store them after (C.3). |

## B. Merged image

### B.1 Is it real?

| Signal | Meaning |
|---|---|
| Resource 1057, byte 4 (after the 4-byte version) = 1 | Real merged data |
| Same byte = 0 | Not real. The spec says to read the layers. |
| Resource 1057 missing | The writer is not Photoshop, or the resource was stripped. The merged image held real pixels in most such files. Treat it as real (**inferred**). |

**Measured**, all files with the flag 0:

- 58 of 61 hold planes that are entirely white (255, 65535 or 1.0 in every channel, including CMYK).
- 3 hold non-uniform data: `note.psd`, one ag-psd sample (both name Photoshop as writer), and one Autodesk SketchBook file. So flag 0 does not prove the image is blank. It only means "do not trust it".
- In the 683-file MIT set the flag is absent in 24 files and 0 in 19. It is 1 in the rest.

**A file with flag 1 can still have a merged image Photoshop did not draw.** Files edited by psd-tools keep the flag 1 and hold a stale image. The writer name in resource 1057 is then `psd-tools 1.26.0`. Six files in `clipping-alpha/` show this (MAE 90 to 106 against their layers).

Resource 1042 (effects visible) never occurs in the samples.

### B.2 Transparency or extra alpha channel?

The merged image has `channels` planes. The mode uses the first N: Bitmap, Grayscale, Indexed, Duotone 1; RGB and Lab 3; CMYK 4. Any plane after N is one of three things:

| Kind | How to recognise it |
|---|---|
| Transparency of the merged image | Layer count is negative, or a document-level `Mtrn`, `Mt16` or `Mt32` block exists. It is then the first extra plane. |
| Saved alpha channel (a selection) | Any other extra plane. |
| Spot colour channel | Resource 1077 kind = 2. |

psd-tools uses these rules plus alpha identifier 0 in resource 1053 ([psd-tools utils.py:313](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/utils.py#L313), [psd-tools utils.py:347](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/utils.py#L347)).

Examples (**measured**):

| File | Layer count | Channels | Alpha ids (1053) | Correct reading |
|---|---|---|---|---|
| `colormodes/4x4_8bit_rgba.psd` | positive | 4 | `[6]`, named "Alpha 1" | Opaque image plus a saved selection |
| `transparentbg.psd` (32-bit) | positive | 4 | `[0]`, plus an `Mt32` block | Transparent image |
| ids `[0, 10]` sample | negative | 5 | | Transparency, then a saved selection |
| `cmyk-alpha-spot.psd` | 0 | 6 | `[3, 2]` | One saved selection, one spot channel |

ImageMagick differs. With no layers it treats any extra channel as transparency ([IM psd.c:1853](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L1853)). That is wrong for saved selections.

### B.3 White matte and how to remove it

When the merged image has transparency, its colours are blended onto white. All values 0 to 1:

```
stored = colour * alpha + (1 - alpha)          what Photoshop writes
colour = (stored + alpha - 1) / alpha          for alpha > 0, clamp to 0..1
```

ImageMagick uses the same formula ([IM psd.c:308](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L308)), only in the sRGB colour space. psd-tools uses it for RGB and Grayscale ([psd-tools numpy_io.py:645](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/numpy_io.py#L645)). ImageMagick can switch it off with `-define psd:alpha-unblend=off`.

**Measured.** I composited layers to get the true colour, then compared it with the stored plane on pixels with alpha between 0.1 and 0.99:

| File | Partial pixels | Stored as is | White un-matte | Un-premultiply against black |
|---|---|---|---|---|
| `blend-modes/normal.psd` | 3,200 | 60.6 | **0.10** | 116.6 |
| `background-red-opacity-80.psd` | 496,302 | 33.9 | **0.00** | 42.4 |
| `opacity-fill.psd` | 1,024 | 93.3 | **0.00** | 170.0 |
| `vector-mask3.psd` | 25,600 | 122.7 | **0.00** | 170.0 |

Where alpha is 0, every Photoshop file stores pure white. No file has a pixel where `stored < 1 - alpha`.

When to apply it: only when B.2 says the plane is transparency. Never for saved selections.

| Mode | White matte status |
|---|---|
| RGB 8-bit | Proven on partial alpha |
| Grayscale 8-bit | Consistent. Few samples. |
| RGB 32-bit | Consistent: `stored >= 1 - alpha` holds and alpha 0 is white. Do the maths on the linear values as stored. |
| CMYK | Alpha 0 is white, stored as 255 in all four planes. **No sample has partial alpha.** Using the same formula on the stored (inverted) values is **inferred**. |
| Lab | No sample with transparency. Unverified. |

Precision: at alpha `a` the result carries an error of about `0.5 / a` levels. Low-alpha colours are poor. That loss is in the file.

`transparentbg-gimp.psb` (Photoshop writer, first made in GIMP) and files written by ag-psd or others may not follow the matte. Clamp the result.

### B.4 Polarity and encoding

| Mode | Stored value | Source |
|---|---|---|
| Bitmap | Bit set = black | [IM psd.c:571](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L571), [psd-tools numpy_io.py:570](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/numpy_io.py#L570) |
| Grayscale, Duotone | 0 = black. Duotone is read as grayscale and loses its inks. | Spec; sample error 0.31 |
| Indexed | Index into the planar palette. 1046 = number of colours used. 1047 = transparent index. | Spec. Samples: 1047 = 220 with 1046 = 221, and 22 with 23. |
| RGB 8, 16 | Gamma-encoded in the ICC profile space | Spec |
| RGB, Gray 32 | **Linear** float. Values above 1 are legal. | [ag-psd README_PSD.md](https://github.com/Agamnentzar/ag-psd/blob/677ed6e768e6f2b803323befc119130e95a9f2bb/README_PSD.md) |
| 32-bit profile | 17 of the 18 32-bit files in the psd-tools set embed a **linear** ICC profile, such as `sRGB IEC61966-2.1 (Linear RGB Profile)` with gamma 1.00. One has no profile. So the stored values are correct as they are when the profile stays with the pixels. | **Measured** |
| CMYK | **Inverted**: 0 = full ink, 255 = no ink. Merged and layer data both. | [IM psd.c:765](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L765). Blank CMYK files store 255. |
| Lab 8-bit | L: 0..255 is 0..100. a and b: value - 128. | [psd-tools paint.py:76](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/paint.py#L76) |
| Lab 16-bit | L: 0..65535 is 0..100. a and b: centre 32768. | **Inferred** from comparing the 8-bit and 16-bit samples of one picture. They agree within 1 level of 8-bit. |
| Multichannel | N ink planes, no fixed colour meaning | Spec. Polarity not verified. ImageMagick reads it like CMYK ink. |

16-bit values use the full 0..65535 range in files (**measured**: the maximum 65535 occurs).

### B.5 Image resources to read

Block: `8BIM`, id 2, Pascal name padded to even total, size 4, data padded to even ([spec section](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_46269)).

| Id | Content | Layout |
|---|---|---|
| 1005 | Resolution | 16 bytes: hRes 16.16 fixed (pixels per inch), hUnit 2, widthUnit 2, vRes 16.16, vUnit 2, heightUnit 2. Sample `012c0000 0001 0002 012c0000 0001 0002` = 300 ppi. |
| 1006 | Alpha names | Pascal strings, one after another |
| 1028 | IPTC | Raw IPTC record |
| 1033 | Thumbnail, Photoshop 4 | 28-byte header, JPEG with BGR order |
| 1036 | Thumbnail | 28-byte header, JPEG ([spec section](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_74450)) |
| 1037 | Global light angle | 4 bytes, degrees. Default 30 in the spec. Samples: 30, 90, 120, 132, -170. |
| 1039 | ICC profile | Raw profile |
| 1041 | ICC untagged | 1 byte. Set = the user removed the profile on purpose. |
| 1045 | Alpha names, Unicode | Unicode strings |
| 1046, 1047 | Indexed colour count, transparent index | 2 bytes each |
| 1049 | Global light altitude | 4 bytes |
| 1053 | Alpha identifiers | 4 bytes each |
| 1057 | Version info | 4 version, 1 has real merged data, Unicode writer, Unicode reader, 4 file version |
| 1058, 1059 | EXIF | Raw TIFF structure |
| 1060 | XMP | UTF-8 packet |
| 1077 | Display info | 4 version = 1, then per channel 13 bytes: colour space 2, colour 4 x 2, opacity 2 (0..100), kind 1 (0 alpha, 1 inverted alpha, 2 spot) |

## C. Layers

### C.1 Layer record

[Layer records](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_13084)

| Size | Field |
|---|---|
| 16 | Rectangle: top, left, bottom, right. Signed. May lie outside the canvas. |
| 2 | Channel count |
| 6/10 each | Channel id (signed 2), data length (4/8) |
| 4 | `8BIM` |
| 4 | Blend mode key |
| 1 | Opacity 0..255 |
| 1 | Clipping: 0 base, 1 clipped to the layer below |
| 1 | Flags |
| 1 | Filler |
| 4 | Length of the extra data that follows |
| var | Mask data, blending ranges, Pascal name padded to a multiple of 4, then additional blocks |

Channel ids: 0, 1, 2, 3 colour; -1 transparency; -2 mask; -3 user mask. Order in the record varies. Channel sizes: colour and -1 use the layer rectangle; -2 uses the first mask rectangle; -3 uses the second.

A layer with no channel -1 is the Photoshop "Background". It is opaque and bounded by its rectangle ([psd-tools composite.py](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/composite.py)).

Flags:

| Bit | Mask | Meaning | Note |
|---|---|---|---|
| 0 | 0x01 | Transparency protected | Ignore |
| 1 | 0x02 | **Hidden** | **The spec says "visible". It is wrong.** psd-tools and ImageMagick both read a set bit as hidden. `hidden-groups.psd` and `hidden-layer.psd` composite to 0.00/0 with that reading. |
| 3 | 0x08 | Bit 4 is valid | |
| 4 | 0x10 | "Pixel data irrelevant to appearance" | **Do not skip on this bit.** Every shape and fill layer has it set, also when its pixels are present and needed. |
| 5 | 0x20 | Undocumented | Seen on layers with effects. Ignore. |

### C.2 Which layers hold pixels

This is the non-goal boundary. **Measured** on 683 MIT files, layers written by Photoshop only:

| Layer kind | Blocks | 8-bit, real merged | 8-bit, not real | 16-bit | 32-bit |
|---|---|---|---|---|---|
| Text | `TySh` | 35 of 35 | 6 of 6 | no sample | 4 of 4 |
| Smart object | `SoLd` `SoLE` `PlLd` | 174 of 174 | 1 of 1 | no sample | no sample |
| Shape | `vmsk`/`vsms` with `SoCo`, `GdFl`, `PtFl` or `vscg` | 517 of 518 | **0 of 18** | no sample | **0 of 18** |
| Fill | `SoCo`, `GdFl`, `PtFl`, no path | 98 of 98 | **0 of 6** | **0 of 4** | **0 of 4** |
| Adjustment | `levl` `curv` `hue2` and others | never | never | never | never |
| Pixel layer with a vector mask | `vmsk` | always | always | - | always |

The one empty 8-bit shape has an empty rectangle of its own (`0,0,-1,0`), so it draws nothing.

What this means:

- Text layers and smart objects can be drawn as ordinary pixel layers. Never parse their data. The rendered error is 0.00 to 0.44 on the text samples.
- Shape and fill layers in an 8-bit file with a real merged image can also be drawn as pixel layers. Their pixels already include the path, the fill and the vector stroke (`vstk`).
- In every other file they are empty: rectangle all 0, channel length 2.
- **The files that need compositing most (merged image not real) are exactly the files where shapes and fills are empty.** A `SoCo` or `GdFl` layer without a path can be drawn from its descriptor. A shape with a path needs a vector rasteriser, which is a non-goal. The reader must report that, not skip it in silence.

**Inferred** reason: Photoshop writes these pixels as a compatibility cache for older 8-bit readers. The table shows the rule. The reason is a guess. A 16-bit file with a shape layer is not in the samples.

### C.3 Mask data

[Layer mask data](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_22582). The field order below is what files contain ([psd-tools layer_and_mask.py:952](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/psd/layer_and_mask.py#L952)). The spec puts parameters before the real mask fields.

| Size | Field | Present when |
|---|---|---|
| 4 | Length. 0 = no mask. | always |
| 16 | Rectangle for channel -2 | length > 0 |
| 1 | Default colour, 0 or 255, used outside the rectangle | length > 0 |
| 1 | Flags | length > 0 |
| 1 | Real flags | **a channel -3 exists** and length >= 36 |
| 1 | Real default colour | same |
| 16 | Real rectangle, for channel -3 | same |
| 1 | Parameter bits | flag 0x10 set |
| 1 | User mask density | parameter bit 0 |
| 8 | User mask feather, float64 | parameter bit 1 |
| 1 | Vector mask density | parameter bit 2 |
| 8 | Vector mask feather, float64 | parameter bit 3 |
| rest | Padding | to the stated length |

Do not decide by length alone. `mask-parameters-no-real-channel.psd` has length 36 and no channel -3; all its extra bytes are parameters. Lengths seen: 20, 28, 36, 40, 48, 56.

Flags:

| Bit | Mask | Meaning |
|---|---|---|
| 0 | 0x01 | Position relative to the layer. ImageMagick treats the rectangle as document coordinates unless this is set ([IM psd.c:2194](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L2194)). Seen on 2 group layers whose own rectangle is 0, so both readings agree. Not verified. |
| 1 | 0x02 | Mask disabled. Ignore the mask. |
| 2 | 0x04 | Invert. Obsolete. Never seen. |
| 3 | 0x08 | Channel -2 came from rendering other data. In practice, a vector mask takes part. |
| 4 | 0x10 | Parameters follow |

What the channels hold (**measured**, `mask-density-layervectormask.psd` against the same paths in `mask-density-vectormask.psd`):

| Case | Channel -2 | Channel -3 |
|---|---|---|
| User mask only | User mask | absent |
| Vector mask only | Rendered path | absent |
| Both | **Rendered path x user mask**, difference 0.0000 on 4 layers | **User mask only** |

Density and feather are never applied to the stored bytes.

Shape layers have the path in their pixels already. In 46 shape layers with flag 0x08, channel -1 equals channel -2 exactly in the 44 that have no channel -3. In the other 2, `channel -1 x channel -3 = channel -2` within 0.002.

So the rule is:

```
if there is no mask, or flag 0x02 is set:       coverage = 1
pixel layer, text, smart object, group:         coverage = channel -2
shape or fill layer that holds pixels:
    a channel -3 exists:                        coverage = channel -3
    no -3 and flag 0x08 is set:                 coverage = 1    (path is already in the pixels)
    otherwise:                                  coverage = channel -2
```

Outside the rectangle use the matching default colour. Applying -2 a second time to a shape only darkens its antialiased edge, so tests with loose limits will not catch that mistake.

Density `d` and feather `f`:

```
m  = blur(m, variance f*f)        three box passes, each about 2*f wide
m' = d * m + (1 - d)
```

Source: [psd-tools feather.py:44](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/feather.py#L44). **Measured**: psd-tools 0.04/1 to 0.17/1 for feather 4 to 48. A plain Gaussian with sigma `f` gives 0.10 to 0.74, max 4. At the canvas edge, repeat the edge pixel. When both masks have parameters, the path must be blurred alone, but its pixels are only stored multiplied by the user mask. psd-tools draws the path from vector data and still misses by 8.93/196 on `mask-feather-user-21-vector-10.psd`. Refuse that case. Density has the same problem: on `mask-density-layervectormask.psd` psd-tools misses by 9.05/62 and my compositor by 37.9/191. So refuse density or feather whenever a layer has both masks.

### C.4 Order, groups and clipping

- File order is bottom to top.
- Groups use `lsct` ([section divider setting](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_71546)): type 4 bytes, then `8BIM` and blend key if length >= 12, then sub-type 4 bytes if length >= 16. Lengths 4, 12 and 16 occur.
- Types: 0 other, 1 open group, 2 closed group, 3 hidden end marker. In file order the type 3 record comes **first**, then the children, then the type 1 or 2 record. The type 1 or 2 record carries the name, opacity, flags, mask and effects.
- `lsdk` has the same layout. ag-psd files use it for deeply nested groups (**inferred** purpose).
- **Take the group blend mode from `lsct`, not from the layer record.** In more than 300 groups `lsct` says `pass` while the record says `norm`. If `lsct` has length 4, use the record.
- Sub-type 1 is an animation scene group. Treat it as normal.
- A hidden group hides all children.
- Layers with clipping = 1 belong to the nearest layer below with clipping = 0, in the same group. The base can be a group. A hidden base hides its clipped layers.
- Damaged nesting occurs (`broken-groups.psd`). Close open groups at the end of the list.

### C.5 Keys that change compositing

| Key | Meaning | Data | Counts in samples | Recommendation |
|---|---|---|---|---|
| `iOpa` | Fill opacity | 1 byte 0..255 | 277 layers not 255 | **Handle.** Fades the paint, not the effects. See D.4. |
| `lsct`, `lsdk` | Groups | C.4 | many | **Handle** |
| `clbl` | Blend clipped layers as group. Default 1. | 1 byte | 0 in 65 layers | **Handle** both. See D.3. |
| `infx` | Blend interior effects as group. Default 0. | 1 byte | 1 in 21 | **Handle** both. See D.3. |
| `brst` | Channels that are **not** changed by this layer | list of 4-byte channel numbers | 1 layer | **Handle.** Restore those channels from the backdrop. Inner glow sample: 2.99/73 without it, 0.43/6 with it. |
| Blending ranges | "Blend if" | C.6 | 3 layers in ag-psd files | **Handle.** Simple. 24.8 without, 0.36/3 with. |
| `knko` | Knockout: 0 none, 1 shallow, 2 deep | 1 byte | 32 layers | Refuse at first. psd-tools does it with error 0.00 in 8 of 8 `transparency/knockout-deep-*` and `knockout-shallow-*` files, so it can be added later. |
| `tsly` | Transparency shapes layer. Default 1. | 1 byte | 0 in 80 layers (mostly tests) | Refuse 0 at first, or handle with [psd-tools composite.py:1486](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/composite.py#L1486). |
| `lmgm` | Layer mask hides effects: the mask is a final crossfade | 1 byte | 0 in 2 layers, 1 never seen | Refuse 1 together with effects. Untested. |
| `vmgm` | Vector mask hides effects | 1 byte | never | same |
| `artb`, `artd` | Artboard: a group that clips and has a background colour | descriptor | few | Refuse, or accept the merged image. Errors 10 to 67 without it. |
| `lspf` | Edit locks | 4 bytes | many | Ignore |
| `luni` | Unicode name | Unicode string | many | Read for the layer name |
| `lyid`, `lclr`, `shmd`, `fxrp`, `lnsr`, `lyvr`, `cust` | Editor data | - | many | Ignore |
| Adjustment keys | C.7 | - | 213 layers | Refuse |

### C.6 Blending ranges

[Layer blending ranges](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_21332): length 4, then 8 bytes per entry. The first entry is composite gray. The next ones are the channels. Each entry is 4 bytes source, then 4 bytes backdrop: `black0, black1, white0, white1`. Defaults are `00 00 FF FF`. Lengths 0, 40 and 48 occur.

```
ramp(v) = rise(v, black0, black1) * fall(v, white0, white1)
rise    = 0 below black0, 1 above black1, linear between
fall    = 1 below white0, 0 above white1, linear between
weight  = product over entries of ramp_source(layer value) * ramp_backdrop(backdrop value)
coverage = coverage * weight
```

Values are 0..255. For the gray entry use `0.30 R + 0.59 G + 0.11 B`. Skip the backdrop factor where the backdrop has no alpha. **Inferred** formula, then **measured** on the one distinct sample: 24.80/226 without, 0.36/3.1 with. That sample uses only a source white limit in the gray entry. The split points and the channel entries are not tested.

### C.7 Fill and adjustment layers

| Key | Content | Honest behaviour |
|---|---|---|
| `SoCo` | Version 4 (16), descriptor with `Clr `. Fills without limit; the user mask bounds it. | Draw from the descriptor. |
| `GdFl` | Version, descriptor with `Grad`, `Type`, `Angl`, `Scl `, `Algn`, `Ofst` | Use pixels when present. Else draw with the gradient code of E.7, or refuse. |
| `PtFl` | Version, descriptor with a pattern id. Pattern pixels are in document blocks `Patt`, `Pat2`, `Pat3`. | Use pixels when present. Else refuse. |
| `levl` `curv` `expA` `hue ` `hue2` `blnc` `brit` `CgEd` `blwh` `phfl` `mixr` `clrL` `nvrt` `post` `thrs` `grdm` `selc` `vibA` | Parameters only. Never pixels. | They change everything below them. Ignoring one gives a wrong picture. Refuse, or return the image with a clear warning list. |

My compositor skips adjustment layers. Its median error on the 54 files in `adjustments/` is 38 levels. Do not drop them in silence.

## D. Compositing maths

Notation: `Cb`, `ab` backdrop colour and alpha. `Cs`, `as` source colour and alpha. Colours are **not** premultiplied. `B` is the blend function.

### D.1 Basic equation

[W3C section 6 and 10](https://www.w3.org/TR/compositing-1/#generalformula) and ISO 32000-1 clause 11.3.3 give the same result:

```
ar      = ab + as - ab*as
ar * Cr = (1 - as) * ab * Cb  +  as * ((1 - ab) * Cs + ab * B(Cb, Cs))
```

Premultiplied interpolation, used below as `mix(X, Y, t)`:

```
a       = (1 - t) * aX + t * aY
a * C   = (1 - t) * aX * CX + t * aY * CY
```

### D.2 Blend modes

Separable modes work per channel. "Error" is the MAE/max of my compositor on the 64x64 file for that mode in `blend-modes/`, RGB 8-bit, against Photoshop's merged image. **Measured**. The big sheets `rgb-`, `gray-` and `cmyk-blend-modes.psd` score 0.17, 0.26 and 0.20 on average. At most 0.23 percent of their pixels are off by more than 8 levels, some by 255. I did not analyse those. Each single-mode file holds three overlapping layers in that mode on a transparent canvas.

| Key | Mode | B(Cb, Cs) | Formula source | Error |
|---|---|---|---|---|
| `norm` | Normal | `Cs` | W3C, PDF | 0.11 |
| `diss` | Dissolve | See below | - | fails |
| `dark` | Darken | `min(Cb, Cs)` | W3C, PDF | 0.09 |
| `mul ` | Multiply | `Cb * Cs` | W3C, PDF | 0.09 |
| `idiv` | Color Burn | `Cb = 1: 1`; `Cs = 0: 0`; else `1 - min(1, (1 - Cb) / Cs)` | W3C | 0.10/1 |
| `lbrn` | Linear Burn | `max(0, Cb + Cs - 1)` | [psd-tools blend.py:167](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L167) | 0.09/1 |
| `dkCl` | Darker Color | The whole pixel with the lower `Lum`. Not separable. | [psd-tools blend.py:449](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L449) | 0.11/1 |
| `lite` | Lighten | `max(Cb, Cs)` | W3C, PDF | 0.15/1 |
| `scrn` | Screen | `Cb + Cs - Cb * Cs` | W3C, PDF | 0.15 |
| `div ` | Color Dodge | `Cb = 0: 0`; `Cs = 1: 1`; else `min(1, Cb / (1 - Cs))` | W3C | 0.12 |
| `lddg` | Linear Dodge (Add) | `min(1, Cb + Cs)` | [psd-tools blend.py:162](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L162) | 0.15 |
| `lgCl` | Lighter Color | The whole pixel with the higher `Lum`. Not separable. | [psd-tools blend.py:458](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L458) | 0.11 |
| `over` | Overlay | `HardLight` with the arguments swapped: `HardLight(Cb'=Cs, Cs'=Cb)` | W3C, PDF | 0.11/2 |
| `sLit` | Soft Light | `Cs <= .5: Cb - (1 - 2Cs) * Cb * (1 - Cb)`; else `Cb + (2Cs - 1) * (D(Cb) - Cb)`. `D(x) = ((16x - 12)x + 4)x` for `x <= .25`, else `sqrt(x)`. | W3C, PDF | 0.18/2 |
| `hLit` | Hard Light | `Cs <= .5: 2 * Cb * Cs`; else `1 - 2(1 - Cb)(1 - Cs)` | W3C, PDF | 0.17/2 |
| `vLit` | Vivid Light | `Cs = 0: 0`; `Cs = 1: 1`; `Cs <= .5: ColorBurn(Cb, 2Cs)`; else `ColorDodge(Cb, 2Cs - 1)` | [psd-tools blend.py:201](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L201) | 0.11/1 |
| `lLit` | Linear Light | `clamp(Cb + 2Cs - 1)` | [psd-tools blend.py:226](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L226) | 0.28/2 |
| `pLit` | Pin Light | `Cs <= .5: min(Cb, 2Cs)`; else `max(Cb, 2Cs - 1)` | [psd-tools blend.py:241](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L241) | 0.12/1 |
| `hMix` | Hard Mix | `1` if `Cb + Cs > 1`, or if the sum is 1 and `Cb > .5`; else `0` | [psd-tools blend.py:273](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L273) | 0.10/1 |
| `diff` | Difference | `abs(Cb - Cs)` | W3C, PDF | 0.15/1 |
| `smud` | Exclusion | `Cb + Cs - 2 * Cb * Cs` | W3C, PDF | 0.15/1 |
| `fsub` | Subtract | `max(0, Cb - Cs)` | [psd-tools blend.py:268](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L268) | 0.11/1 |
| `fdiv` | Divide | `min(1, Cb / Cs)`; `Cs = 0`: 1 if `Cb > 0`, else 0 | [psd-tools blend.py:294](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L294) | 0.13/2 |
| `hue ` | Hue | `SetLum(SetSat(Cs, Sat(Cb)), Lum(Cb))` | W3C, PDF | 0.18/2 |
| `sat ` | Saturation | `SetLum(SetSat(Cb, Sat(Cs)), Lum(Cb))` | W3C, PDF | 0.20/2 |
| `colr` | Color | `SetLum(Cs, Lum(Cb))` | W3C, PDF | 0.21/3 |
| `lum ` | Luminosity | `SetLum(Cb, Lum(Cs))` | W3C, PDF | 0.19/2 |
| `pass` | Pass Through | Groups only. See D.3. | [psd-tools composite.py:1786](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/composite.py#L1786) | 0.11 |

Non-separable helpers ([W3C 10.2](https://www.w3.org/TR/compositing-1/#blendingnonseparable), PDF 11.3.5):

```
Lum(C)       = 0.3 R + 0.59 G + 0.11 B
Sat(C)       = max(C) - min(C)
SetLum(C, l) = ClipColor(C + (l - Lum(C)))
ClipColor(C) : L = Lum(C), n = min(C), x = max(C)
               if n < 0: C = L + (C - L) * L / (L - n)
               if x > 1: C = L + (C - L) * (1 - L) / (x - L)
SetSat(C, s) = (C - min) * s / (max - min), or 0 when max = min
```

Where Photoshop differs from other definitions:

| Mode | Difference |
|---|---|
| Color Dodge | For `Cb = 0, Cs = 1`, W3C gives 0. PDF gives 1. Photoshop matches W3C ([psd-tools blend.py:143](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L143)). |
| Color Burn | For `Cb = 1, Cs = 0`, W3C gives 1. PDF gives 0. Photoshop matches W3C. |
| Soft Light | No difference found. The W3C formula gives 0.18/2 on `soft-light.psd`. |
| Vivid Light | The ends `Cs = 0` and `Cs = 1` win over the backdrop. |
| Hard Mix | psd-tools notes the tie rule at a sum of exactly 1. |
| Dissolve | Each pixel is drawn fully or not at all, chosen by a random threshold against its coverage. The pattern is not public. psd-tools draws it as Normal. Error 74.36/192. Refuse, or draw as Normal with a warning. |

The five modes marked with a neutral value in D.4 treat fill opacity in their own way.

**CMYK.** Blend in the stored (inverted) values. They already act like additive light, which is what PDF 11.3.4 asks for. No conversion to RGB. For `hue `, `sat ` and `colr`, apply the RGB formula to the stored C, M, Y and take K from the backdrop. For `lum `, take K from the source. For `dkCl` and `lgCl`, compare `Lum(CMY) * K`. PDF 11.3.5 gives the K rule. `cmyk-blend-modes.psd` scores 0.20.

**Grayscale.** Photoshop does not offer the six colour modes there. psd-tools falls back to Normal ([psd-tools blend.py:660](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/blend.py#L660)).

**Lab.** Blend the stored channels directly. PDF forbids Lab as a blending space, so no formula source covers it. Lab samples use only Normal: 0.00 to 0.02. Other modes in Lab are unverified. Refuse them.

**16-bit.** Same formulas on `v / 65535`. Samples: 0.00 to 0.01 with Normal and Linear Dodge. The files with a gradient fill layer are worse, up to 4.0.

**32-bit.** Blend the stored linear values. Do not convert to gamma first. psd-tools does this and scores 0.00/0 on `lineardodge-flag0-fill128-32bit.psd`. Only Normal and Linear Dodge occur in the 32-bit samples. The white matte is also linear.

### D.3 Order of work for one layer

With this order, 318 of the 338 MIT files without a refused feature reach a MAE of 0.5 or better. F.1 lists the misses. Read it as "two pictures of the canvas, mixed by the layer's coverage".

```
shape = layer alpha * mask coverage * blend-if weight

outside = canvas                       what shows where the layer is not
inside  = canvas                       what shows where the layer is

1. drop shadows, then outer glow       painted on `outside`
                                       a shadow with layerConceals = false is painted on `inside` too
2. outer part of strokes               painted on `outside`
3. colour = layer pixels
   clbl = 1:  composite clipped layers onto `colour` with backdrop alpha 1
4. inside = over(inside, colour, coverage = fill opacity, layer blend mode)
5. clbl = 0 and infx = 0:  composite clipped layers onto `inside`
6. interior effects on `inside`, each with its own blend mode and opacity:
   pattern, gradient, colour overlay, satin, inner glow, inner shadow, inner part of strokes
7. clbl = 0 and infx = 1:  composite clipped layers onto `inside`
8. inside = mix(canvas, inside, layer opacity)
9. canvas = mix(outside, inside, shape)
10. brst: put back the excluded channels from the old canvas
```

Shadow, glow and outer stroke opacities are multiplied by the layer opacity. They are not multiplied by the fill opacity.

When `infx` = 1 and the layer blend mode is not Normal, paint the interior effects onto `colour` first (step 6 before step 4). The styled colour then goes through the layer blend mode as one source.

Evidence (**measured**). Each row removes one rule and counts the files that get worse by more than 0.5 out of 338:

| Rule removed | Files worse | Median error of those | Max |
|---|---|---|---|
| Effects | 74 | 16.6 | 54.0 |
| Clipping | 77 | 46.5 | 184.5 |
| Fill opacity | 109 | 4.1 | 112.2 |
| Special fill handling (D.4) | 70 | 1.9 | 13.7 |
| Masks | 36 | 25.6 | 159.4 |
| Pass-through groups (treated as isolated) | 4 | 11.7 | 20.0 |

The clip and effect order is exact: `clipping-grouped`, `clipping-independent`, `clipping-interior-grouped` and `clipping-interior-independent` (the four pairs of `clbl` and `infx`) all give 0.00/0.

With the default `clbl` = 1, `infx` = 0, a base layer's colour overlay **covers** its clipped layers. This surprises people. The files prove it.

**Isolated group** (any group blend mode except `pass`):

```
G = composite the children over a fully transparent canvas
treat G as a layer: colour = G colour, alpha = G alpha, with the group's mask, opacity, fill,
                    blend mode, effects and clipped layers
```

**Pass-through group**:

```
G      = composite the children over the current canvas (non-isolated)
t      = group mask * group opacity * group fill
canvas = mix(canvas, G, t)
```

[psd-tools composite.py:1786](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/composite.py#L1786). ISO 32000-1 clause 11.4.4 describes the same non-isolated result. At `t = 1` the group has no effect at all.

| Pass-through group with | Behaviour |
|---|---|
| Mask, opacity | Formula above. Proven. |
| Fill below 100 | Same formula. `passthrough_fill_blendmode.psd` still misses by 2.0/19 in both compositors. Unexplained. |
| Drop shadow or stroke on the group | psd-tools: draw the shadow from the group's own isolated coverage before the children, outer stroke after them. `drop-shadow-groups.psd` 0.12/10. |
| Clipped layers | psd-tools isolates the group for its colour. It scores 0.00 on `clipping-mask3`, `4` and `5` and 0.08 on `passthrough_clipping_mask_blendmode`. My compositor does not do this for effects and misses three of them by 20 to 28. |

### D.4 Opacity and fill opacity

- Opacity (record byte) fades the layer and all its effects.
- Fill opacity (`iOpa`) fades only the layer's own paint. Effects keep full strength.

For most modes, fill is a plain coverage factor. For the modes below, Photoshop first moves the source colour toward a neutral colour `n`:

```
S    = n + f * (Cs - n)
B'   = Cb + (B(Cb, S) - Cb) / f          then use coverage f in D.1
```

On an opaque backdrop this is simply `B(Cb, S)` at full strength.

| Mode | n | Status |
|---|---|---|
| Color Burn, Linear Burn | 1 | **Measured**, 0.17 to 0.18 or better |
| Color Dodge, Linear Dodge | 0 | **Measured**, same |
| Vivid Light | 0.5 | **Measured**, same |
| Linear Light, Hard Mix | 0.5 | **Unverified.** I remember these being listed with the five modes above, but found no primary source. psd-tools applies the rule to only those five ([psd-tools composite.py:121](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/composite.py#L121)), and no sample uses these modes with fill below 100. |
| Difference | 0 | **Unverified**, same reason |

With `tsly` = 0, psd-tools also multiplies `f` by the layer alpha for these modes ([psd-tools composite.py:994](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/composite.py#L994)). I did not implement it, and my error there is 0.5 to 2.2.

### D.5 Final step

The result of a compositor is colour plus alpha on a transparent canvas. To compare with the stored merged image, apply the white matte of B.3. A document with a Background layer is opaque.

## E. Layer effects

### E.1 Which block to read

| Key | Format | Where | Count in 683 MIT files |
|---|---|---|---|
| `lrFX` | Legacy binary, versions 0 and 2 | Photoshop 5+ | 497 layers, **never alone** |
| `lfx2` | Descriptor | Layers | 474 |
| `lfxs` | Descriptor | Group layers ([ag-psd additionalInfo.ts:4833](https://github.com/Agamnentzar/ag-psd/blob/677ed6e768e6f2b803323befc119130e95a9f2bb/src/additionalInfo.ts#L4833)) | 22 |
| `lmfx` | Descriptor, holds several effects of one type | Layers with multiple instances | 1 |

- `lfx2` and `lmfx` are never both present ([ag-psd additionalInfo.ts:6081](https://github.com/Agamnentzar/ag-psd/blob/677ed6e768e6f2b803323befc119130e95a9f2bb/src/additionalInfo.ts#L6081)). psd-tools takes the first that parses ([psd-tools effects.py:55](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/effects.py#L55)).
- When a descriptor block exists, ignore `lrFX`. **Recommendation**: do not parse `lrFX` at all. No sample needs it. Files last saved by Photoshop 5 to 5.5 would lose their effects (**inferred**). Its layout is below.
- Block layout of the other three: 4 bytes version (0), 4 bytes descriptor version (16), one descriptor.

`lrFX`: version 2 (0), count 2 (6 or 7), then per effect `8BIM`, key 4, size 4, version 4 (0 or 2), fields. A colour is 10 bytes: space 2, components 4 x 2. A blend mode is 8 bytes: signature 4, key 4.

| Key | Size | Fields after the version |
|---|---|---|
| `cmnS` [spec section](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_41831) | 7 | visible 1, unused 2 |
| `dsdw`, `isdw` [spec section](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_22203) | 41 or 51 | blur 4, intensity 4, angle 4, distance 4, colour 10, blend 8, enabled 1, use global angle 1, opacity 1, then native colour 10 |
| `oglw` [spec section](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_25738) | 32 or 42 | blur 4, intensity 4, colour 10, blend 8, enabled 1, opacity 1, version 2: native colour 10 |
| `iglw` [spec section](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_27692) | 33 or 43 | as `oglw`, version 2: invert 1, native colour 10 |
| `bevl` [spec section](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_31889) | 58 or 78 | angle 4, strength 4, blur 4, two blends 16, two colours 20, style 1, two opacities 2, enabled 1, use global angle 1, direction 1, version 2: two native colours 20 |
| `sofi` [spec section](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577409_70055) | 34 | blend, colour 10, opacity 1, enabled 1, native colour 10. The spec gives the blend 4 bytes, but only 8 bytes add up to 34 (**inferred**). |

### E.2 Switches and shared values

| Item | Rule |
|---|---|
| `masterFXSwitch` | false: draw no effect of this layer |
| `enab` per effect | Draw only when true. Ignore `present`; Photoshop draws an enabled effect whatever `present` says ([psd-tools effects.py:131](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/effects.py#L131)). |
| Lists | `dropShadowMulti`, `innerShadowMulti`, `solidFillMulti`, `gradientFillMulti`, `frameFXMulti` replace the single key (`DrSh`, `IrSh`, `SoFi`, `GrFl`, `FrFX`) when present, even when empty ([psd-tools effects.py:131](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/effects.py#L131)). The first entry is on top: my compositor draws the lists in reverse, and `double-stroke-effects.psd` gives 0.00/1. |
| `uglg` true | Use resource 1037 for the angle. False: use `lagl`. |
| `Scl ` at top level | **Do not apply it.** `layer_effects.psd` has 208.333 and 150 ppi. Sizes are right as stored: inner shadow 0.30 as stored, 6.41 when multiplied by 2.083. |
| Units | `#Pxl` sizes are pixels at any resolution. `#Prc` 0..100. `#Ang` degrees. |

### E.3 Descriptor format

[Descriptor structure](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/#50577411_21585). Types marked * are not in the spec and come from [psd-tools constants.py:435](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/constants.py#L435) and [psd-tools descriptor.py](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/psd/descriptor.py).

```
Descriptor : Unicode name, class id, item count 4, items
Item       : key id, type 4, value
Id         : length 4. If 0: a 4-byte code follows. Else: that many ASCII bytes.
Unicode    : length 4 in UTF-16 units, then big-endian UTF-16. Often ends with a 0 unit.
```

| Type | Value |
|---|---|
| `Objc`, `GlbO` | Descriptor |
| `VlLs` | Count 4, then per element: type 4, value |
| `doub` | float64 |
| `UntF` | Unit 4, float64. Units: `#Ang` `#Rsl` `#Rlt` `#Nne` `#Prc` `#Pxl` `#Pnt` `#Mlm` |
| `UnFl` * | Unit 4, count 4, float64 values |
| `TEXT` | Unicode string |
| `enum` | Id (type), id (value) |
| `long` | int32 |
| `comp` | int64 |
| `bool` | 1 byte |
| `type`, `GlbC` | Class: Unicode name, id |
| `alis`, `tdta`, `Pth ` * | Length 4, bytes |
| `ObAr` * | Item count 4, then a descriptor body whose values are arrays |
| `obj ` | Reference: count 4, then items: `prop` (name, class id, key id), `Clss` (name, class id), `Enmr` (name, class id, type id, value id), `rele` (name, class id, int32), `Idnt` int32, `indx` int32, `name` (name, class id, Unicode) |

There is no length per item. **An unknown type makes the rest of the descriptor unreadable.** Stop, keep the document, and drop that block with a warning.

**Enum values come in two spellings.** Older files write `Nrml`, `Mltp`. Photoshop 28 files write `normal`, `multiply` (**measured** in `effects-combined.psd`; also [ag-psd helpers.ts:64](https://github.com/Agamnentzar/ag-psd/blob/677ed6e768e6f2b803323befc119130e95a9f2bb/src/helpers.ts#L64)). The same file still writes the stroke position as `OutF`, so the two spellings mix within one descriptor. The table is from [psd-tools _descriptor.py:218](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/_descriptor.py#L218). Accept both:

| Mode | Short | Long | | Mode | Short | Long |
|---|---|---|---|---|---|---|
| Normal | `Nrml` | `normal` | | Hard Light | `HrdL` | `hardLight` |
| Dissolve | `Dslv` | `dissolve` | | Vivid Light | - | `vividLight` |
| Darken | `Drkn` | `darken` | | Linear Light | - | `linearLight` |
| Multiply | `Mltp` | `multiply` | | Pin Light | - | `pinLight` |
| Color Burn | `CBrn` | `colorBurn` | | Hard Mix | - | `hardMix` |
| Linear Burn | - | `linearBurn` | | Difference | `Dfrn` | `difference` |
| Lighten | `Lghn` | `lighten` | | Exclusion | `Xclu` | `exclusion` |
| Screen | `Scrn` | `screen` | | Subtract | - | `blendSubtraction` |
| Color Dodge | `CDdg` | `colorDodge` | | Divide | - | `blendDivide` |
| Linear Dodge | - | `linearDodge` | | Hue | `H   ` | `hue` |
| Overlay | `Ovrl` | `overlay` | | Saturation | `Strt` | `saturation` |
| Darker Color | - | `darkerColor` | | Lighter Color | - | `lighterColor` |
| Soft Light | `SftL` | `softLight` | | Color, Luminosity | `Clr `, `Lmns` | `color`, `luminosity` |

One sample also spells Linear Dodge `lddg`. Accept the layer keys of D.2 as a third spelling.

Colour classes: `RGBC` (`Rd  `, `Grn `, `Bl  `, 0..255 floats), `HSBC` (`H   ` angle, `Strt`, `Brgh` percent), `CMYC` (`Cyn `, `Mgnt`, `Ylw `, `Blck` percent), `LbCl` (`Lmnc`, `A   `, `B   `), `Grsc` (`Gry ` percent). An effect colour can be in another colour class than the document. **RGB colours in a CMYK or Lab document need a conversion that depends on the profile.** An RGB effect in an RGB document needs none.

### E.4 Keys per effect

All have `enab`, `present`, `Md  ` (mode), `Opct` (0..100).

| Effect | Key | Other keys |
|---|---|---|
| Drop shadow | `DrSh` | `Clr `, `uglg`, `lagl` angle, `Dstn` distance px, `Ckmt` spread, `blur` size px, `Nose` noise %, `AntA`, `TrnS` contour, `layerConceals` |
| Inner shadow | `IrSh` | same, without `layerConceals`. `Ckmt` is the choke. |
| Outer glow | `OrGl` | `Clr ` or `Grad`, `GlwT` technique (`SfBL` softer, `PrBL` precise), `Ckmt`, `blur`, `Nose`, `ShdN` jitter, `AntA`, `TrnS`, `Inpr` range % |
| Inner glow | `IrGl` | same plus `glwS` source (`SrcE` edge, `SrcC` centre) |
| Bevel and emboss | `ebbl` | `hglM` `hglC` `hglO` highlight, `sdwM` `sdwC` `sdwO` shadow, `bvlT`, `bvlS`, `uglg`, `lagl`, `Lald`, `srgR` depth, `blur`, `bvlD`, `Sftn`, `TrnS`, `useShape`, `useTexture` |
| Satin | `ChFX` | `Clr `, `AntA`, `Invr`, `lagl`, `Dstn`, `blur`, `MpgS` contour |
| Colour overlay | `SoFi` | `Clr ` |
| Gradient overlay | `GrFl` | `Grad`, `Angl`, `Type`, `Rvrs`, `Dthr`, `Algn`, `Scl `, `Ofst`, `gs99` interpolation |
| Pattern overlay | `patternFill` | `Ptrn` (name, id), `Scl `, `Algn`, `phase`, angle |
| Stroke | `FrFX` | `Styl` (`OutF`, `InsF`, `CtrF`), `PntT` (`SClr`, `GrFl`, `Ptrn`), `Sz  ` px, `Clr ` or gradient or pattern keys, `overprint` |

`Ckmt` is labelled `#Pxl` in files. It is a **percentage of the size**, 0..100 ([psd-tools effects.py:769](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/effects.py#L769)).

### E.5 Algorithms and accuracy

Common parts. `S` is the layer silhouette: the shape of D.3 on a canvas **larger than the document**. Grow it by size + distance + 2 px on every side.

```
offset:   dx = -distance * cos(angle)      dy = +distance * sin(angle)       (y points down)
grow:     g = size * spread / 100
          if g < 0.5: no growth
          else S' = dilate(min(1, S * 128), g)      Euclidean disc, 1 px soft edge
blur:     r = size - g
          Gaussian, sigma = 0.45 * r, cut off at r pixels
size limit: psd-tools clamps at 250 px. Do the same.
```

| Effect | Coverage before `Opct` |
|---|---|
| Drop shadow | `shift(blur(grow(S)), dx, dy)` |
| Inner shadow | `shift(blur(grow(1 - S)), dx, dy)` with 1 outside the canvas |
| Outer glow, softer | `min(1, blur(grow(S)) * 100 / range)` |
| Inner glow, softer, edge | `min(1, blur(grow(1 - S)) * 100 / range)` |
| Inner glow, centre | `1 -` the edge value |
| Glow, precise | `min(1, 0.5 * clamp(1 - max(dist - g, 0) / (size - g + 1)) * 100 / range)` with `dist` from the nearest covered pixel |
| Colour overlay | 1 |
| Stroke | Band in the signed distance to the edge of `S`: outside 0..size, inside -size..0, centre -size/2..size/2. `clamp(hi - d + 0.5) * clamp(d - lo + 0.5)` |

Stroke edge rule: on an antialiased pixel with coverage `a`, the distance is `0.5 - a`. Other pixels measure to the nearest such edge point, not to the 50 percent contour ([psd-tools effects.py:337](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/effects.py#L337)). A stroke on a **shape** layer follows the path, also where the fill is partly transparent: `effects/shape-stroke-raster-mask.psd` fails with 33.8 when the stroke follows the pixel alpha at 50 percent, and gives 0.10 in psd-tools.

Results. "Off" is the error with that effect disabled.

| Effect | Sample | Off | psd-tools | My formula | Grade |
|---|---|---|---|---|---|
| Colour overlay | `clipping-order/*overlay*` | 45.7 | 0.00/0 | 0.00/0 | Exact |
| Colour, gradient, pattern overlay with modes | `overlay-blend-mode/`, 48 files | - | 0.08 median, 0.16 worst | - | Exact within rounding |
| Stroke, solid | `inner-stroke-thin`, `-wide`, `inset-stroke-sizes`, `double-stroke-effects`, `stroke-width-*` | - | 0.00/0 to 0.00/1 | same | Exact on hard edges |
| Stroke, solid, soft edges | `antialiased-stroke-edge`, `feathered-stroke` | - | 0.13/104, 0.19/89 | 1.14, 6.78 | Good with the edge rule. Few pixels far off. |
| Gradient overlay, classic | `gradient-geometry/`, 10 files | - | 0.00 to 0.08, max 1 | - | Exact within rounding |
| Gradient overlay, "smooth" | `gradient-overlay-smooth` | - | 0.31/19 | - | Good, fitted |
| Drop shadow | `layer_effects`, `drop-shadow-opacity`, `-knockout` | 6.94/23 | 0.21 to 0.26, max 7 | same | Very good |
| Drop shadow with spread | `drop-shadow-spread`, `-plateau` | - | 0.85/124, 1.17/165 | 1.37, 1.17 | Fair at the edge |
| Inner shadow | `layer_effects` | 14.76/76 | not drawn | **0.30/3** | Very good, one layer |
| Inner glow, softer, edge | `layer_effects` | 21.13/116 | not drawn | **0.43/6** | Very good, one layer |
| Inner plus outer glow | ag-psd `effects/src.psd` | 9.84/116 | 7.63/99 | **0.78/10** | Good |
| Outer glow, softer | `outer-glow-softer*`, 5 files | - | 0.08 to 0.28, max 10 | same | Very good |
| Outer glow, precise | `outer-glow-precise-spread`, `-feathered` | - | 0.16/10, 3.15/19 | same | Good on hard edges, fair on soft |
| Inner glow, precise or centre | `effect-enums` | - | not drawn | not isolated | Unverified |
| Glow with a gradient colour | `layer_params` | - | not drawn | not drawn | Unverified |
| Pattern overlay | `pattern-overlay-rotation` | - | 0.09/18 | - | Good, but needs pattern decoding and resampling |
| Satin | `layer_effects`, one layer | - | not drawn | not tried | Unknown |
| Bevel and emboss | `layer_effects`, `effect-enums` | - | not drawn | not tried | Unknown |

The sigma factor was tested, not assumed (**measured** on `layer_effects.psd`):

| Sigma / size | Inner glow | Inner shadow | Drop shadow |
|---|---|---|---|
| 0.42 | 0.63/9 | 0.34/3 | 0.37/5 |
| **0.45** | **0.43/6** | **0.30/3** | **0.26/5** |
| 0.48 | 0.94/9 | 0.41/3 | 0.33/5 |

Facts to label:

- 0.45 and 128 are fitted constants from psd-tools ([psd-tools effects.py:560](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/effects.py#L560), [psd-tools effects.py:568](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/effects.py#L568)). They are not Adobe's numbers.
- "No growth below half a pixel" is my own rule. ag-psd's sample has spreads of 0.08 to 0.44 px. Growth there makes the drop shadow layer 6.0 instead of 2.6, the inner shadow layer 1.6 instead of 0.5 and the glow layer 6.2 instead of 0.8 (**measured**). **Inferred** cause: Photoshop rounds the growth to whole pixels.
- Regions in the ag-psd file overlap neighbours with satin and bevel. That explains the high maxima there.

Not applied by any reference: `TrnS` contour other than linear, `Nose` noise, `ShdN` jitter. Every solid shadow and glow sample uses the linear contour and zero noise, except one glow with 3 percent noise and 9 percent jitter. Refuse a contour whose points are not (0,0) and (255,255).

### E.6 Drawing order in the stack

From bottom to top:

`drop shadow, outer glow, layer pixels, pattern overlay, gradient overlay, colour overlay, satin, inner glow, inner shadow, stroke`

| Pair | Evidence |
|---|---|
| Shadow under glow under layer | `effects-combined.psd` 0.15/19 |
| Inner effects above colour overlay | `smart-complex-four-10.psd`: 4.56 with them above, 6.87 below, in my compositor. One file only. The rest of the error is a skipped adjustment layer. |
| Stroke on top | `effects-combined.psd` 0.15/19 (inside stroke). `stroke-composite.psd` still misses by 1.84/255 in psd-tools. Not analysed. |
| Pattern under gradient under colour | **Inferred** from the order of Photoshop's dialog. No visible layer in the MIT set has two overlay kinds enabled, so no sample can settle it. psd-tools uses another order: colour lowest, then pattern, then gradient on top ([psd-tools composite.py:252](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/composite.py#L252)). |
| Inner glow against inner shadow | **Inferred.** `smart-complex-four-10.psd` has both, in white Linear Dodge. Swapping them changes nothing (4.56 both ways). |
| Bevel, satin | **Inferred.** No test. |

### E.7 Gradients

[psd-tools paint.py:890](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/paint.py#L890), all fitted to Photoshop output there.

Geometry:

```
box    = the layer rectangle; a shape uses its path bounds; a fill with a black-default mask uses the mask rectangle
middle = box centre + Ofst percent of box size
dir    = (cos Angl, -sin Angl)
half   = 0.5 / max(|dir.x| / width, |dir.y| / height)
start  = floor(middle - dir * half)      end = floor(middle + dir * half)
Scl != 100:  reach = trunc(dir * half * Scl/100);  start, end = floor(middle) -/+ reach
sample position = the pixel's top left corner, not its centre
```

| `Type` | Position on the ramp |
|---|---|
| `Lnr ` | Projection on start to end |
| `Rdl ` | Distance from middle / length |
| `Angl` | Angle from the line / full turn |
| `Rflc` | Absolute projection from middle |
| `Dmnd` | Larger of the two axes at 45 degrees |
| `shapeburst` | Strokes only. Refuse. |

Ramp: `Grad` with `GrdF` = `CstS` (stops) or `ClNs` (noise, refuse). `Clrs` stops have `Lctn` 0..4096 and `Mdpn` 0..100. `Trns` stops give opacity. `Intr` 0..4096 is smoothness.

| Interpolation (`gs99` in overlays, `gradientsInterpolationMethod` in fills and strokes) | Rule |
|---|---|
| missing, or `Gcls` (classic) | sRGB values. `u' = (1 - k)u + k * u*u*(3 - 2u)`, `k = Intr / 4096 / 2` |
| `Perc` | Same, in OKLab |
| `Lnr ` | Same, in linear light |
| `Smoo` | Spline in OKLab, fitted. About 50 lines of code. |

psd-tools ignores `Mdpn`. I found no reference to it in its compositor. A gradient whose midpoints are not 50 is therefore **unverified**. `Dthr` dither is ignored too.

### E.8 Recommended basic set

The starting guess was: colour overlay, drop shadow, inner shadow, outer glow, inner glow, solid stroke, and possibly linear or radial gradient overlay. The measurements support it, with limits.

| Tier | Effects | Limits |
|---|---|---|
| 1 | Colour overlay; solid stroke; drop shadow; inner shadow; outer glow and inner glow, softer technique, solid colour, edge source | Linear contour, zero noise |
| 2 | Gradient overlay: linear, radial, angle, reflected, diamond with classic interpolation | Needs E.7. The geometry is exact in the tests. Same code draws `GdFl` fills. |
| Refuse | Bevel, satin, pattern overlay, gradient or pattern stroke, precise and centre glows, gradient glows, noise, jitter, custom contours | No proof, or needs pattern data |

Tier 1 covers these layers in the MIT set (enabled effects): drop shadow 120, solid and other strokes 109, colour overlay 95, outer glow 15, inner glow 3, inner shadow 2. Gradient overlay is 100, pattern overlay 43, bevel 12, satin 1. These are test files, so the counts do not show how common each effect is in real work.

## F. Test material and oracle

### F.1 Hypothesis: a file with real merged data is its own oracle

**It holds, with four conditions.**

1. Resource 1057 says real, **and** its writer name is `Adobe Photoshop`. Files edited by other tools can carry a stale image (B.1).
2. The comparison applies the white matte of B.3.
3. All layers use supported features. Section C.5 and C.7 list what must not occur.
4. The limit is a mean error, not equality. Photoshop's integer rounding differs by 1 level in most blended pixels.

Method. For each file: composite the visible layers in the document's own mode and depth, no ICC conversion. Matte on white. Compare with the stored planes. Clamp 32-bit values to 0..1. Report the MAE over all colour samples on a 0..255 scale, and the largest difference.

Three compositors:

| Name | What it is |
|---|---|
| psd-tools 1.29.0 | `psd_tools.composite.composite(psd)`, 644 files, no failures |
| mini | My own compositor, 330 lines of Python, written from the formulas in this file. Pixels and masks only. No vector drawing, no adjustments, no gradients or patterns. |
| magick 7.1.2-34 | `magick f.psd -delete 0 -background none -layers flatten`, RGB 8-bit files |

psd-tools against the stored merged image:

| Mode, depth | Files | MAE <= 0.5 | Median | 95th percentile |
|---|---|---|---|---|
| RGB 8 | 538 | 492 | 0.087 | 3.1 |
| RGB 16 | 17 | 17 | 0.001 | 0.006 |
| RGB 32 | 17 | 16 | 0.000 | 0.09 |
| CMYK 8 | 23 | 19 | 0.098 | 63.8 |
| CMYK 16 | 7 | 6 | 0.001 | 0.002 |
| Gray 8 | 27 | 26 | 0.148 | 0.44 |
| Gray 16, 32 | 9 | 7 | - | - |
| Lab 8, 16 | 5 | 4 | - | - |
| Duotone 8 | 1 | 1 | 0.31 | - |

A blank white page would score a median of 60 to 213, depending on the mode and depth. So the low numbers are not luck.

mini against the stored merged image:

| Set | Files | MAE <= 0.5 | Median |
|---|---|---|---|
| MIT set, files with no refused feature | 338 of 638 | 318 | 0.077 |
| psd-tools on the same 338 | 338 | 328 | 0.074 |
| ag-psd `src.psd` files by Photoshop, no refused feature (held out: I did not tune on them, except for blend-if and the half-pixel growth rule) | 59 of 68 | 54 | 0.007 |

magick against the stored merged image:

| Question | Result |
|---|---|
| Does `magick f.psd[0]` return the merged image? | Yes. With `-define psd:alpha-unblend=off` it is identical in 399 of 399 files. |
| Does flattening its layers match? | 65 of 399 within 0.5. Median error 20.0. psd-tools: 374 on the same files. |
| 113 more files | The flattened canvas had another size than the document, because layers reach outside it. |

Can the oracle fail? Yes. The table in D.3 shows what happens when one rule is removed.

Where the oracle is blind:

- A double-applied vector mask changes only edge pixels. MAE does not move. Check the maximum too.
- Large documents with small layers dilute errors. Compare inside the layer rectangle.
- Many small samples are one flat colour.

Files that both compositors miss, and why:

| File | Error | Cause |
|---|---|---|
| `blend-modes/group-divider-blend-mode.psd` | 250 | Synthetic file with truncated merged data |
| `clipping-alpha/*.psd` (6) | 90 to 106 | Merged image written by psd-tools, not Photoshop |
| `artboard-bgcolor.psd` | 67 | Artboard background not drawn |
| `blend-modes/dissolve.psd` | 74 | Dissolve |
| `advanced-blending.psd` | 56 | Artboard, `clbl` 0, `infx` 1, several overlays. Not analysed. |
| `mask-parameters-no-real-channel.psd` | 18 | Density and feather on both masks |
| `third-party-psds/cactus_top.psd` | 16 | Not written by Photoshop |
| ag-psd `strokes`, `multiple-strokes-test` | 3.6, 19.7 | Not analysed. Both compositors miss by the same amount. |
| `effects/stroke-effects.psd`, `stroke-composite.psd` | 3.1, 1.8 in psd-tools | Not analysed |
| ag-psd `float-color` | 2.3 in mine, 0.07 in psd-tools | A fault in my compositor, not in the rules |

### F.2 What ImageMagick and Magick.NET do

| Feature | `coders/psd.c` |
|---|---|
| Merged image, raw and RLE | Yes |
| White matte removal | Yes, sRGB only |
| 1057 = 0 | Builds the image by flattening layers |
| Layer pixels, opacity, blend key, hidden flag | Yes |
| Layer mask | Only when its flag byte is 0 to 2. A mask with parameters or a vector part is dropped in silence ([IM psd.c:1497](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L1497)). |
| Clipping, groups, group opacity, group blend mode | **No** |
| Fill opacity, knockout, blend-if, `clbl`, `infx` | **No** |
| Effects of any kind | **No** |
| Fill and adjustment layers, empty shape layers | **No**, dropped in silence |
| 32-bit linear light | Scaled and clamped only ([IM psd.c:995](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L995)) |
| Mask density and feather | **No** |

Magick.NET is a .NET wrapper for the ImageMagick library (its Readme, commit above). **Inferred**: it behaves the same, because it uses the same coder. I did not run it.

Use `magick` as an oracle for the merged image, resources and single layer pixels. Never use it for composites or effects.

### F.3 Proposed small set to commit

The final set is [`samples.tsv`](samples.tsv). It holds these 85 files and 18 more, and it maps each file to the slice that can composite it. Four choices below changed after a check of the features that each file uses: `300dpi.psd` (F.4) has 32-bit shapes without pixels, `vivid-flag0-fill128-cmyk.psd` uses `tsly` = 0, the special fill rule had no other sample, and only linear gradients were covered.

85 files from psd-tools, **3,303,369 bytes in total**. All MIT, commit `ded000c9`. Base URL:

`https://raw.githubusercontent.com/psd-tools/psd-tools/ded000c953c9210bb21f7d5c574e1be10e6a8287/tests/psd_files/`

Keep the psd-tools licence text next to them. These files are plain Git size. No LFS is needed for 3.3 MB, but that is the maintainer's choice.

If 3.3 MB is too much: `layer_effects.psd` is 735,149 bytes. It is the only MIT file with inner shadow, inner glow, satin and bevel on separate layers. The 27 blend mode files are about 860 KB.

Column "merged" and "layers" give the compression codes. "Error" is the psd-tools MAE, for use as a first test limit.

| File | Bytes | Type | Mode | Depth | Size | Merged | Layers | Real | Layer kinds | Error | SHA-256 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| `colormodes/100x20_1bit_bitmap_rle.psd` | 19008 | PSD | Bitmap | 1 | 100x20 | 1 | - | yes | no layers | - | 579787b33f69062b1cec82c3ddeeff1da33303f3379c96f516fdd07eab834fc6 |
| `colormodes/20x5_1bit_bitmap.psd` | 18555 | PSD | Bitmap | 1 | 20x5 | 0 | - | yes | no layers | - | edaf3b8cd5f621b4f35436778e91be2d487f76dc381caa1cc8bd17d325041f14 |
| `colormodes/4x4_8bit_index_color.psd` | 22084 | PSD | Indexed | 8 | 4x4 | 0 | - | yes | no layers | - | 1da88234b4c1d33ef2fed6a3a496f68e3c28c0bce420400917736e9b72f194cc |
| `colormodes/4x4_8bit_duotone.psd` | 21250 | PSD | Duotone | 8 | 4x4 | 0 | 0 | yes | 1 pixel, 1 fill GdFl | 0.31 | 4169c367a7e4698f55955901849c38b8bd284dd61f8ddcbef8bafa70e54bb19b |
| `colormodes/4x4_8bit_grayscale.psd` | 20688 | PSD | Gray | 8 | 4x4 | 0 | 0 | yes | 1 pixel, 1 fill GdFl | 0.44 | 2811614db8536c363ffd4b9c97baf8965b58fda5c894ffeffe1067d1287edacf |
| `colormodes/4x4_16bit_grayscale.psd` | 20734 | PSD | Gray | 16 | 4x4 | 0 | 3 | yes | 1 pixel, 1 fill GdFl | 3.99 | 5ee15880f77c1a0e2566864d8770a26efe3aa261245e360267973ebdd542a49c |
| `colormodes/4x4_32bit_grayscale.psd` | 20346 | PSD | Gray | 32 | 4x4 | 0 | - | yes | 1 pixel, 1 fill GdFl | 4.56 | f46c66327138fd85986ad514b9002c2cf0f4d654223e2ef6652a907b110ab8cd |
| `colormodes/4x4_8bit_lab.psd` | 20100 | PSD | Lab | 8 | 4x4 | 0 | 0 | yes | 1 pixel, 1 fill GdFl | 0.00 | 48e52730a29cf715f9df9be12d6730af9e8125d27c5293910fedd7d621cf03e9 |
| `colormodes/4x4_16bit_lab.psd` | 19170 | PSD | Lab | 16 | 4x4 | 0 | 3 | yes | 1 pixel, 1 fill GdFl | 2.58 | 35f1727b45b73eb6191a726937f336c8ef6515992bd4913c80e67f46dbc5f12b |
| `colormodes/4x4_16bit_multichannel.psd` | 18190 | PSD | Multichannel | 16 | 4x4 | 0 | - | yes | no layers | - | 36730fdab702fbbde8f8b96451d1099186a4443d02180119542ed50aab34c88d |
| `colormodes/4x4_8bit_rgba.psd` | 23780 | PSD | RGB | 8 | 4x4 | 0 | 0 | yes | 1 pixel, 1 fill GdFl | 0.15 | 1f87ed0f6bace7587c0ab3fb48ffe22a7796a42e11743b6a10c42a4d2bd56d0f |
| `colormodes/4x4_16bit_rgb.psd` | 23310 | PSD | RGB | 16 | 4x4 | 0 | 3 | yes | 1 pixel, 1 fill GdFl | 0.01 | 5ac6e33ce952a5a6daf86144bedf849d60fd0008513f94c57fc1973960249a9a |
| `16bit5x5.psd` | 22592 | PSD | RGB | 16 | 5x5 | 0 | 3 | yes | 3 pixel | 0.00 | c78689ea7b576f23bbd8b6b4f4993a365266c3ffc9aaa02cc20bef4a36a9d7a0 |
| `16bit5x5.psb` | 23482 | PSB | RGB | 16 | 5x5 | 0 | 3 | yes | 3 pixel | 0.00 | e0c9b37ffb5981aaedbeec2b2dfa3ad561b57e86e5e04758ed859ca819cd427c |
| `32bit5x5.psd` | 20012 | PSD | RGB | 32 | 5x5 | 0 | 3 | yes | 3 pixel | 0.00 | 66a4260e6bb8a60deff94031a66fa502c74870d75a723b4180aef02c35a97d0e |
| `1layer.psb` | 26636 | PSB | RGB | 8 | 101x55 | 1 | 1 | yes | 1 pixel | 0.00 | 85317ccdb7ec11a51f1983ad2055544a490839c01f8b313db8070c1b0f0b83f4 |
| `1layer.psd` | 6476 | PSD | RGB | 8 | 101x55 | 1 | 1 | no 1057 | 1 pixel | 0.00 | c2b457581d549f4bea2e5c34a04b68b2917f640bce0e958b6bca9c65be75174b |
| `transparentbg-gimp.psd` | 2912 | PSD | RGB | 8 | 40x40 | 1 | 1 | no 1057 | 1 pixel | 0.00 | 9c700d3e7ad0429ac3ea83a40bb02f364a3d4e7713e7d608e23a8e03014d3b9c |
| `fill-scaled-blend/vivid-flag0-fill128-cmyk.psd` | 29812 | PSD | CMYK | 8 | 32x32 | 1 | 0,1 | yes | 2 pixel | 0.09 | befbed101c30f6a027a4d15bbae5e58a2690fb428a03fba2775396db68f645c3 |
| `layers-minimal/pixel-layer.psd` | 24220 | PSD | RGB | 8 | 32x32 | 1 | 1 | no | 1 pixel | - | 5862b2f0cae962f73468cf32f4f1410fb785010201a074dba7102f83a15dfa00 |
| `layers-minimal/solid-color-fill.psd` | 22662 | PSD | RGB | 8 | 32x32 | 1 | - | no | 1 fill SoCo | - | e22eebb32a29bf05072882b2de9f15132da70b90417784439798432a69ee6267 |
| `layers-minimal/shape-layer.psd` | 24146 | PSD | RGB | 8 | 32x32 | 1 | - | no | 1 shape SoCo | - | 53f4791a888269f835a65e30fd29d2cc775490c35cdefe16987129e00bbd9a18 |
| `layers-minimal/type-layer.psd` | 43944 | PSD | RGB | 8 | 32x32 | 1 | 1 | no | 1 text | - | b24e6f4c7277dd499ebb20c88ac06698f4563e75bfeb6aa6cb0d2466140fd81f |
| `layers-minimal/smartobject-layer.psd` | 26144 | PSD | RGB | 8 | 32x32 | 1 | 1 | no | 1 smart object | - | f451b816bb5292564eaad9a29eb7543c3b2ad6b5dc35d1babc0a4c799502ee01 |
| `blend-modes/normal.psd` | 30830 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.11 | ad44357d551d7f59d496843f2260bf0e9645fcf63068d3535432383a0299292d |
| `blend-modes/multiply.psd` | 31452 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.09 | f0e16879b2cd78e7fa859ea00a22abfc601cb84347d9f854e055d3ed0ffd59a5 |
| `blend-modes/screen.psd` | 31869 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.15 | 2786c78df04ff6724a112ca3eb2a9ba7468a4dcb3d5e8ab804c8e13711556195 |
| `blend-modes/overlay.psd` | 31673 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.11 | 21cc256ef3fa5806bfa45c7a69c92e2a2e78a03e9d12025ba8cfa76b07941362 |
| `blend-modes/darken.psd` | 31456 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.09 | 83a49ce3fa585ec40dc6a89dc007546eb90a19c934ecb3c4ba4c6a0793f7b495 |
| `blend-modes/lighten.psd` | 31959 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.15 | 4fc0432c1a154cddc0a70f558281cf5034caf561d61b91a0409e6bdc89c613d8 |
| `blend-modes/color-dodge.psd` | 31807 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.12 | 0b320de07d9285ce6d718f1f99d762c96c6216a9f13582f6f2cd5c8a1dae6408 |
| `blend-modes/color-burn.psd` | 31788 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.10 | 3a234f7b9664c07e2cb554fb92f464987e299d56aca8713519689afc2b7cde60 |
| `blend-modes/linear-dodge.psd` | 31952 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.15 | 1fd41e7c186f999d736dba2bd2d09624bcf307e15bd6dc03461b2194546ee06b |
| `blend-modes/linear-burn.psd` | 31550 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.09 | c9dab0d70793b22dbb73ebbdb71c25f771e483f50a0c55193f9ea6f544342558 |
| `blend-modes/soft-light.psd` | 31712 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.18 | 3e68729590ac9e5031bd870301e7df2ada3490297d3d372d97015c09aa114a8c |
| `blend-modes/hard-light.psd` | 31797 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.17 | b45a66ad68a902a715c0db39eb1754f1c98b091245c50620eae800f3a2030d01 |
| `blend-modes/vivid-light.psd` | 31730 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.11 | e350f2bf3f0b756a3ba61eb6e62f8ff747561da095ca09d54e212835ed23161e |
| `blend-modes/linear-light.psd` | 31723 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.28 | 28ee78b412a63832317bdff2400844ab10a91cb4c4f28d52ef3695428a730b9e |
| `blend-modes/pin-light.psd` | 31789 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.12 | c7e2b0aa5b3ca3eaed159b3783a2958053a25b27edf0a06922a826e59e231d9b |
| `blend-modes/hard-mix.psd` | 31796 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.10 | 574ac1260e30c3f8d6b2975ba98674b5e052f7838c3c0cd880299f8879ef7e74 |
| `blend-modes/difference.psd` | 31952 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.15 | a4c341a91a074b97efb15463c9c1133d6827367b6985ee0c1eefcba8425eca41 |
| `blend-modes/exclusion.psd` | 31959 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.15 | 9f9e7f72b28ea2a1179051e55995485c073a63627d880ef453e5fc7e0ffb9dcc |
| `blend-modes/subtract.psd` | 31692 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.11 | 863638e0769d2bab51ce97f19184063cde4457bc5a8fa4c9024311f6251d8def |
| `blend-modes/divide.psd` | 31678 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.13 | 59cccb4099dea57d63733fd675536f0a85af59986093b625734734e82f86de1f |
| `blend-modes/hue.psd` | 31871 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.18 | e70d0ae7d708ef3b0bbb62ad03f0c3d00268a0d15c5a4bb0c0c2ccba0a78f924 |
| `blend-modes/saturation.psd` | 31719 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.20 | b60e973294894556eef9e0bb65798e6ddfee3d71bd0389fef4813692b0e415f2 |
| `blend-modes/color.psd` | 31843 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.21 | 8f9bc703572cadffcb2d0be9b3e54d98c26998008693bde6de42f6da542a00f2 |
| `blend-modes/luminosity.psd` | 31873 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.19 | bbb36bfc321189dde7212605681907bc627a38a7fc6a97d7a3bb90004173605a |
| `blend-modes/darker-color.psd` | 31752 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.11 | 8a1a674394804c907478f67d6a410e12d4d44833d7804c5cbb78ad6f835f33d5 |
| `blend-modes/lighter-color.psd` | 31741 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 shape SoCo | 0.11 | 5ff8eddc32b369cbe24470727b01560174bc1a31a48cd90da766c29c79533823 |
| `blend-modes/pass-through.psd` | 33882 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 6 group/divider, 3 shape SoCo | 0.11 | b7b95e85a67d79c46e84757b0ddf84e5f0dd3229fce994507cabe176db6d82f0 |
| `opacity-fill.psd` | 23424 | PSD | RGB | 8 | 32x32 | 1 | 1 | yes | 1 fill SoCo | 0.22 | b3568a8c6491d2da4b9e2aa8c6842b443c09b51aca6ffe44bcbfcc2ae17189ef |
| `semi-transparent-layers.psd` | 37746 | PSD | RGB | 8 | 100x100 | 1 | 1 | yes | 3 pixel, 2 group/divider | 0.00 | 2d190efddf648408ad0115852f8a029eec44de10bd29f6ff222aaa574cc31bc1 |
| `hidden-groups.psd` | 33178 | PSD | RGB | 8 | 100x200 | 1 | 1 | yes | 2 pixel, 4 group/divider, 1 shape SoCo | 0.00 | 57ebb0195f61309c9c73fddec6a9c44ce931ccb3f165f8a78c73861a1fe3862d |
| `hidden-layer.psd` | 29810 | PSD | RGB | 8 | 100x150 | 1 | 1 | yes | 1 pixel, 2 shape SoCo | 0.00 | 3aaadd20b5ff9d5e778239ee734c9c2bf57fc56bccc82c1b003c3719df46dba0 |
| `passthrough_blendmodes1.psd` | 36162 | PSD | RGB | 8 | 32x32 | 1 | 0,1 | yes | 1 fill SoCo, 4 pixel, 6 group/divider | 0.21 | a9297d5920b230136e66b8cdc5b6f23b3780f55e2075010f938c9ca0ee7d0599 |
| `passthrough_clipping_mask_blendmode.psd` | 31050 | PSD | RGB | 8 | 32x32 | 1 | 0,1 | yes | 1 fill SoCo, 4 group/divider, 3 pixel | 0.08 | 27b434d10abcf08c7836ae0511437a3928cb9dd208e731c153d2d078508154e3 |
| `clipping-order/clipping-grouped.psd` | 11896 | PSD | RGB | 8 | 64x64 | 1 | 1 | no 1057 | 2 pixel | 0.00 | 057fd52866d86f315cd593fac900edfea7f71bda86865403b62a6c57106e5c74 |
| `clipping-order/clipping-independent.psd` | 11896 | PSD | RGB | 8 | 64x64 | 1 | 1 | no 1057 | 2 pixel | 0.00 | 02858999d1cf27bb834eb736389a0c920c5408fabcf0917759b322090d3c0345 |
| `clipping-order/clipping-interior-grouped.psd` | 11896 | PSD | RGB | 8 | 64x64 | 1 | 1 | no 1057 | 2 pixel | 0.00 | 24c9c00902e529350a5404bd6988741621b4a96801a44ff9ca101944595a8b5a |
| `clipping-order/clipping-interior-independent.psd` | 12856 | PSD | RGB | 8 | 64x64 | 1 | 1 | no 1057 | 2 pixel | 0.00 | b71da302278a530019b7cc915f00a6f313a0a1834caae0c85e2a3e05b2a2d824 |
| `clipping-order/clipping-grouped-multiply-base.psd` | 33354 | PSD | RGB | 8 | 64x64 | 1 | 1 | yes | 3 pixel | 0.00 | d4cf7db0869d38e6d76a3b62fae418a38ad4d6a4472a957b215b168998082ee3 |
| `mask-density-layermask.psd` | 33132 | PSD | RGB | 8 | 32x32 | 1 | 1 | yes | 1 pixel, 4 shape SoCo | 0.07 | 7f4240b160a541a0aded458ffc83aaeb9c8d59306342f6065ec9cc0d41be21ec |
| `mask-density-vectormask.psd` | 27768 | PSD | RGB | 8 | 32x32 | 1 | 1 | yes | 1 pixel, 4 pixel + vector mask | 0.02 | efcce23eeca979a32c9a954b76a9f2948c656b7c48ec1b86606525949796364c |
| `masks3.psd` | 28634 | PSD | RGB | 8 | 32x32 | 1 | 0,1 | yes | 1 pixel, 2 group/divider, 1 shape GdFl | 0.15 | 00519ff3184b2f426258163b60437cc722dfdcd596a198f85ddd45c17b22fcd5 |
| `mask.psd` | 72905 | PSD | RGB | 8 | 100x150 | 1 | 1 | yes | 2 pixel, 1 shape SoCo | 0.00 | a6928c0e306022d474876e61f4b1dc5b7c1ed1e1cb422e6e72511da0a6aae90b |
| `masks/mask-feather-4.psd` | 69750 | PSD | RGB | 8 | 400x300 | 1 | 1 | yes | 2 pixel | 0.04 | 3f555bd3290a8dff5b610d52a538183f7ccaff9cf8fd270b2bebf5aca55c718c |
| `transparency/clip-opacity.psd` | 29440 | PSD | RGB | 8 | 32x32 | 0 | 0,1 | yes | 2 pixel | 0.26 | 01cdafadb5828ac23dd9b5ed4d308c00509f36f64da5760002b7e7f7e3d235d9 |
| `effects/drop-shadow-stroke-outer.psd` | 37012 | PSD | RGB | 8 | 100x100 | 1 | 1 | yes | 1 pixel, 1 shape vscg | 0.00 | 381afd8032311fc9db0c02c08529a905f9fc5c3129a94e824ab3953150efddaf |
| `effects/effects-combined.psd` | 43629 | PSD | RGB | 8 | 200x100 | 1 | 1 | yes | 3 pixel | 0.16 | 70ffa3cc3101e355b1b49317f4ca76d526fb0c8398866b8571dbf3246d17c62f |
| `effects/drop-shadow-stroke-effect.psd` | 39650 | PSD | RGB | 8 | 200x200 | 1 | 1 | yes | 2 pixel | 0.05 | ea69b8ab73b479b24b54396728d72c911c7e6ce8a8092e2a8a176a64a4f8db65 |
| `effects/outer-glow-softer.psd` | 44628 | PSD | RGB | 8 | 160x160 | 1 | 1 | yes | 2 pixel | 0.16 | 6647da67ea5ce79a5c097cc86b5fc7ac6cf5c40288cff175ac39a5ad37c58910 |
| `effects/outer-glow-feathered.psd` | 54168 | PSD | RGB | 8 | 160x160 | 1 | 1 | yes | 2 pixel | 0.14 | abc38671805af39d992184750f23f78d79fa7700df244ebfb99f36d0e757ee85 |
| `effects/outer-glow-softer-spread.psd` | 41580 | PSD | RGB | 8 | 160x160 | 1 | 1 | yes | 2 pixel | 0.25 | 91147487169950deb84ca4c0c639d4875700f4260a6dfddb5e6503f451dd99f1 |
| `effects/double-stroke-effects.psd` | 32528 | PSD | RGB | 8 | 32x32 | 1 | 1 | yes | 1 pixel, 1 shape vscg | 0.00 | f7c0631ead3370a97aa445f610665796d14475528acc1184e276dd5d3f47ca3e |
| `effects/center-stroke-sizes.psd` | 57550 | PSD | RGB | 8 | 192x48 | 1 | 1 | yes | 6 pixel | 0.05 | 9ecadbb3216d4a5c2cd1df273b215635445afe7798dd0af204cf8d9d70f1eebc |
| `effects/inset-stroke-sizes.psd` | 55420 | PSD | RGB | 8 | 192x48 | 1 | 1 | yes | 6 pixel | 0.00 | 341a20b123b85ca0a9bdae0df3d74d8831341371c774081a4638856a1821f7ea |
| `effects/stroke-effect-transparent-shape.psd` | 31776 | PSD | RGB | 8 | 32x32 | 1 | 1 | yes | 1 pixel, 1 shape SoCo | 0.00 | bd6514a680c05740ec8392d7ca624a2a6a90e8bddfdb65a698fc184980344af1 |
| `effects/group-stroke-off-canvas.psd` | 38698 | PSD | RGB | 8 | 96x32 | 1 | 1 | yes | 4 pixel, 4 group/divider | 0.01 | 62c699af1abd88422787aad0014e923b4ac1aa7e10d460f0ef485cb6310dd379 |
| `masks/mask-fill-canvas-edge-shadow-45.psd` | 67708 | PSD | RGB | 8 | 400x300 | 1 | 1 | yes | 1 pixel, 1 fill SoCo | 0.19 | 0fe70922d81094bc46c32f65428359538f8af62112a3f894ed3fa86bea2aa5d1 |
| `clipping-order/smart-partial-both.psd` | 17308 | PSD | RGB | 8 | 64x64 | 1 | 1 | no 1057 | 1 smart object, 1 pixel | 0.14 | b94c1b2d8a68440ede760fee0d2ee46b900ec0ada85456f95b9176e0d73dd063 |
| `gradient-geometry/pixel-90-base.psd` | 30234 | PSD | RGB | 8 | 192x160 | 1 | 1 | yes | 1 pixel | 0.02 | ea28da8a272868a192a71b31cee755593e898e44e3cba792f5ffd1763a8511ad |
| `gradient-geometry/pixel-90-multistop.psd` | 30664 | PSD | RGB | 8 | 192x160 | 1 | 1 | yes | 1 pixel | 0.02 | 9bf129449fa98db02ed4f9eb4776232a47180152c67c889e3517d8cc057db674 |
| `gradient-geometry/shape-90-alpha-color.psd` | 31672 | PSD | RGB | 8 | 192x160 | 1 | 1 | yes | 1 shape SoCo | 0.02 | 1032fe79a8f410c9dc17b52e0e890775d0ee5b540bd9092abe4644d739f182e0 |
| `layer_effects.psd` | 735149 | PSD | RGB | 8 | 800x640 | 1 | 1 | yes | 1 pixel, 11 text | 5.11 | 6ab41ce6e17b3287c703dc4cf4d898506ffc1bd9babf20d0f1de5ef6df1d2e1e |

Notes on use:

- The four `colormodes` files at 16 and 32 bits hold an empty `GdFl` layer. They test merged reading, and native gradient fill later. psd-tools itself misses by 2.6 to 4.6 on the 16-bit gray, 32-bit gray and 16-bit Lab ones.
- `layers-minimal/*` are the "not real" cases. `solid-color-fill` and `shape-layer` hold no pixels. `type-layer` and `smartobject-layer` do.
- `layer_effects.psd` also has bevel, satin, gradient and pattern layers. Compare per layer rectangle.

### F.4 Optional set, fetched by hash

23 files, 16,717,481 bytes. Do not commit. psd-tools files use the base URL above. PsdParser files use

`https://raw.githubusercontent.com/manju-summoner/PsdParser/cfd3a03ebb0a33b189f03698b4ef29e3d3529807/PsdParser.Test/TestData/`

| File | Bytes | Type | Mode | Depth | Size | Merged | Layers | Real | Layer kinds | Error | SHA-256 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| `blend-modes/rgb-blend-modes.psd` | 1870147 | PSD | RGB | 8 | 530x512 | 1 | 1 | yes | 112 group/divider, 54 shape GdFl, 54 smart object | 0.17 | 3005b561711e23fb17681e36d49c5200b48a89eed8e87b7fffe6c5fce95d3b0e |
| `blend-modes/gray-blend-modes.psd` | 1252775 | PSD | Gray | 8 | 530x512 | 1 | 0,1 | yes | 112 group/divider, 54 shape GdFl, 54 smart object | 0.26 | 28ac78b43922a11106a058a0c8368576083f4c57016e6e775bea3a9e9d2a046d |
| `blend-modes/cmyk-blend-modes.psd` | 2330703 | PSD | CMYK | 8 | 530x512 | 1 | 0,1 | yes | 112 group/divider, 54 shape GdFl, 54 smart object | 0.20 | 6032d73dd7a02f2a24d748fc74a79848279ccbe113c2fca143e653bfd5da6cc9 |
| `colormodes/4x4_8bit_cmyk.psd` | 577446 | PSD | CMYK | 8 | 4x4 | 0 | 0 | yes | 1 pixel, 1 fill GdFl | 0.13 | 1b662e547d5edc6e10e9a84a03434988c6133795f8b416a03004afa9dd0334fa |
| `colormodes/4x4_16bit_cmyk.psd` | 577422 | PSD | CMYK | 16 | 4x4 | 0 | 3 | yes | 1 pixel, 1 fill GdFl | 1.43 | 4b25f12981dd2d435ba2669e3e771198c76765d3934a6cf57c069e0ad009cf6e |
| `cmyk-spot.psd` | 402214 | PSD | CMYK | 8 | 640x637 | 1 | - | yes | no layers | - | d5164efc0221f84cd3cc9573db3d8a4805691e04e67b738b4160c042a7b9fb9d |
| `cmyk-alpha-spot.psd` | 2286497 | PSD | CMYK | 8 | 3300x5100 | 1 | - | yes | no layers | - | 3f868555748e87a357890f2f20afa150f5820a460d73d3d0c1d2c52b14ebea0b |
| `pen-text.psd` | 1258678 | PSD | RGB | 32 | 300x300 | 0 | 3 | yes | 1 pixel, 2 text, 2 shape SoCo | 0.07 | 83514b47cb106a79bc1d676dfd851be372d315f6ba209a943cb7add03f242aa4 |
| `300dpi.psd` | 201944 | PSD | RGB | 32 | 100x150 | 0 | 3 | yes | 1 pixel, 2 shape SoCo | 0.00 | 613a5c22e0afdaed8fc3e2c11ab0f30267c515cecb27165833b0ed3833d0f51f |
| `masks.psd` | 694395 | PSD | RGB | 8 | 640x1394 | 1 | 1 | yes | 2 fill SoCo, 6 group/divider, 11 shape SoCo, 6 text | 0.12 | 8cd1a0d53274436e79662a96d0f8d020a73df0626cf7921429047a6fe7bf0d07 |
| `artboard-duplicate.psd` | 195444 | PSD | RGB | 8 | 900x500 | 1 | 1 | yes | 4 group/divider, 6 pixel, 4 shape SoCo, 2 smart object, 2 text | 0.03 | e6ab0d6af9f33041b3848ece4729422659c7215c4aa3a03b151f6b2dc0717fbf |
| `effects/drop-shadow-knockout.psd` | 245720 | PSD | RGB | 8 | 400x300 | 1 | 1 | yes | 13 pixel | 0.21 | c181db58675f2426d67335ca12bdc3e115d837902af3e3c373466c2d101f034f |
| `effects/drop-shadow-spread.psd` | 248934 | PSD | RGB | 8 | 560x280 | 1 | 1 | yes | 9 pixel | 0.85 | dbdfb766299489d0931e41ef6032ede972ce2c0c38fb8a6abb361d119329ab5f |
| `effects/drop-shadow-blend-modes.psd` | 313950 | PSD | RGB | 8 | 384x320 | 1 | 1 | yes | 27 pixel | 0.25 | d42b9b1df079517f771c88379ddec850221883146b75682b12876751cf947475 |
| `effects/gradient-overlay-methods.psd` | 123336 | PSD | RGB | 8 | 240x720 | 1 | 1 | yes | 13 pixel | 0.01 | 988d25b69480a8aeb6fb89b25847c153df054080a8fa09fac9cec5ddb53edf06 |
| `effects/gradient-overlay-smooth.psd` | 134228 | PSD | RGB | 8 | 270x120 | 1 | 1 | yes | 11 pixel | 0.31 | 5e41b2120d6a9770f96c810f481bde2978fb75130fdf49da1e46dc58f4846a6b |
| `effects/gradient-scaled-lines.psd` | 203814 | PSD | RGB | 8 | 256x240 | 1 | 1 | yes | 21 pixel | 0.04 | 9b78b1fb2fbd1c9025b0aeb0ab16cf0c2658c0794ed1fa3764877464025f4023 |
| `effects/stroke-gradient-methods.psd` | 163938 | PSD | RGB | 8 | 240x840 | 1 | 1 | yes | 15 pixel | 0.10 | 0a484ae7b0eb435dec5d1f3ea0ef8f655eb069a198bbc460d3ab8a58aeed8e2a |
| `transparency/knockout-isolated-groups.psd` | 309908 | PSD | RGB | 8 | 256x256 | 1 | 1 | yes | 1 pixel, 4 shape GdFl, 8 group/divider, 16 shape SoCo | 0.12 | 4db674ff13022a3b688d0e23fc087f0978fab8f45a581d601ef050d05ae14189 |
| `PsdParser rgb.psd` | 795472 | PSD | RGB | 8 | 800x600 | 1 | 1 | no 1057 | 4 pixel, 2 group/divider | - | 5a3cdc6e5aa09fd5afd0dcbdd4c60769a79c03f667f99cbbd0c643a0bff5106d |
| `PsdParser rgb.psb` | 810884 | PSB | RGB | 8 | 800x600 | 1 | 1 | no 1057 | 4 pixel, 2 group/divider | - | 79647de4e0c69fe16b28861d8635c15871d151a6cd09bab860a2df1450e000c8 |
| `PsdParser cmyk.psd` | 848209 | PSD | CMYK | 8 | 800x600 | 1 | 1 | no 1057 | 4 pixel, 2 group/divider | - | cff8ff7e2b3b5ce39ba5b77e481d464d64ab42c5d1d742d82aeda28ed7621e3e |
| `PsdParser cmyk.psb` | 871423 | PSB | CMYK | 8 | 800x600 | 1 | 1 | no 1057 | 4 pixel, 2 group/divider | - | 7a104bb4d8e97d9795d7a6dad1a85398be2bd59f318e5ce20b0d3b2313ec7c2f |

ag-psd samples are useful to run by hand (blend-if, inner effects, artboards), but its licence excludes them. Never commit or mirror them.

### F.5 What no sample covers

| Gap | How to make a test |
|---|---|
| ZIP merged image (codes 2, 3) | Script: rewrite a merged section of a small file |
| Layer channel code 2 in an MIT file | Same script |
| 8-bit code 3 | Same script |
| CMYK merged image with partial alpha | Only Photoshop can answer. A script proves self-consistency only. |
| Lab with transparency, Lab blend modes | Only Photoshop |
| Linear Light, Hard Mix, Difference with fill below 100 | Only Photoshop |
| 32-bit with other blend modes | Only Photoshop |
| 16-bit shape and text layers | Only Photoshop |
| Blend-if split points and channel entries | Script for parsing. Photoshop for the look. |
| Custom contours, glow with gradient, noise | Only Photoshop |
| Precise inner glow, centre source, isolated | Only Photoshop |
| Gradient midpoints not at 50 | Only Photoshop |
| Files from Photoshop 5 to CS with only `lrFX` | Script for parsing |
| PSB above 30,000 pixels | Script: a wide 1-pixel-high image with RLE |
| Truncated and hostile files | Script and fuzzing |
| 8-bit RLE with 2-byte counts in a 1-bit file | Covered by `100x20_1bit_bitmap_rle.psd` |

A script can write a minimal file in about 60 lines: 26-byte header, zero-length colour data, resource 1057, one layer info section, raw planes. The layouts in section A are enough.

## G. Hostile input

| Field | Risk | Bound |
|---|---|---|
| Width, height | Allocation of up to 300,000 x 300,000 x 56 planes from a 26-byte header | Format limits first ([IM psd.c:2545](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L2545)). Then the library's own allocation limit. For a raw merged image, check that the remaining file size can hold the data. |
| Channel count | Up to 56 planes | 1..56 ([IM psd.c:91](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L91)). Decode only the planes you need. |
| RLE count table | `height * channels * 2 or 4` bytes before any pixel. For the largest PSB: 67 MB. | Check it against the remaining section length before allocating |
| RLE row count | Row data beyond the section; long input for one row | Row count <= remaining bytes. Decoder stops at the row width and at the input end. Sum with 64-bit integers. |
| PackBits expansion | Up to 64:1 | A blank 30,000 x 30,000 RGB image is a legal 42 MB file. Apply the pixel limit, not a ratio. |
| ZIP | About 1000:1 | Stop at the exact expected size plus 1 byte. psd-tools also rejects more than 16 MiB when the ratio exceeds 1000 ([psd-tools compression/__init__.py:112](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/compression/__init__.py#L112)). |
| 8-byte lengths | Overflow in `position + length`; negative as signed | Reject above the remaining length of the parent. Compare as `length > end - position`. |
| Layer count | -32,768..32,767 from 2 bytes. `abs(-32768)` overflows a 16-bit integer. | Each record needs at least 34 bytes. Check count x 34 against the section. The largest sample has 220 layers. |
| Layer channel count | 65,535 records of 6 or 10 bytes | <= 56, as ImageMagick does ([IM psd.c:2087](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L2087)) |
| Layer rectangle | `bottom - top` overflows int32. Huge layers on a small canvas. | 64-bit subtraction. Width and height 0..300,000 ([IM psd.c:2079](https://github.com/ImageMagick/ImageMagick/blob/29eb12125fb41678a141ffaea41e07256d4096ca/coders/psd.c#L2079)). Crop to the canvas (plus effect reach) while decoding. |
| Many huge layers | 32,767 layers x full canvas, all RLE blanks. Tiny file, hours of work. | Budget for total decoded layer pixels. Total work = sum of layer areas. |
| Mask rectangle | Same as a layer rectangle, independent of it | Same checks |
| Nested groups | Recursion | No format limit found. Use an explicit stack or a depth limit. Each level may need a full canvas, so memory is depth x canvas. Suggested limit 64 (**inferred**). |
| Unclosed or extra group markers | Stack underflow | Ignore extra openers. Close open groups at the end. |
| Descriptors | Recursion and very large counts | psd-tools limits a file to 1,000,000 objects and 64 levels ([psd-tools parse_limits.py:25](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/psd/parse_limits.py#L25)). A descriptor item needs at least 13 bytes and a list element at least 5. Check counts against the remaining bytes. |
| Unicode string length | 4-byte count x 2 overflows | 64-bit product against the remaining bytes |
| Blur, stroke and spread sizes | Kernel work, and canvas growth by size and distance | Clamp size to 250 px ([psd-tools effects.py:113](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/effects.py#L113)), feather to 1000 px ([psd-tools feather.py:13](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/feather.py#L13)), distance to 30,000 (**inferred**). Use running-sum box blurs and a linear-time distance transform. |
| Effects per layer | `*Multi` lists of any length | Limit, for example 100 per layer (**inferred**) |
| Clipped layers | Each needs the base canvas | Count in the pixel budget |
| Gradient stops | Table size | psd-tools limits splines to 1,024 stops ([psd-tools paint.py:1040](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/composite/paint.py#L1040)) |
| NaN and infinity in float64 and 32-bit pixels | Spreads through every sum | Reject non-finite descriptor numbers. Clean 32-bit samples on read. |
| ICC, EXIF, XMP, thumbnail | Nested parsers | Use the library's existing limits. Never decode the thumbnail by default. |

psd-tools also has a total allocation budget of 4 GiB by default ([psd-tools utils.py:43](https://github.com/psd-tools/psd-tools/blob/ded000c953c9210bb21f7d5c574e1be10e6a8287/src/psd_tools/api/utils.py#L43)).

## H. Recommendation

### H.1 Conclusions for the design

1. **Phase 1 is the merged image.** It covers every mode and depth, needs no layer code, and is exact. It needs two facts from the layer section: the sign of the layer count, and whether `Mtrn`, `Mt16` or `Mt32` exists.
2. **Default order:** real merged image first. If 1057 says "not real", composite. If the composite needs a refused feature, fail with an error that names the feature and the layer. Offer an option to continue with a list of warnings.
3. Composite on request too. Users who hide or inspect layers want it, and tests need it.
4. **Files with no merged image have empty shape and fill layers.** Support solid fills natively. Expect to refuse shapes there. This is the main limit of goal 2, and it follows from the vector non-goal.
5. **Design the compositor around the two-state model of D.3** (outside, inside, mix by shape). A plain "blend this source" function cannot express strokes beside soft edges, knocked-out shadows, fill opacity and ungrouped clipping together.
6. Composite in the document's native mode and depth. Convert once at the end. Use float per channel, not premultiplied. Work on tiles or on the layer's rectangle.
7. Shadows and strokes need the silhouette **outside** the canvas. Solid fills have no edge at the canvas border. Without this, `mask-fill-canvas-edge-shadow-45.psd` goes from 0.19 to 12.2.
8. Parse descriptors in full or not at all, with both enum spellings. Keep effects behind one small typed model.
9. Test with the oracle per file: MAE and maximum, inside layer rectangles. Limits from the tables here.

Suggested build order: merged image and metadata; layer records and pixels; blend modes, masks, groups, clipping, fill opacity; solid fills and blend-if; tier 1 effects; gradients.

### H.2 Keep, ignore, refuse

| Handle | Ignore | Refuse or warn |
|---|---|---|
| All 27 blend modes except Dissolve, pass-through and isolated groups, clipping, `iOpa`, `clbl`, `infx`, `brst`, blend-if, masks with density and feather, `SoCo`, tier 1 effects | Locks, names beyond display, `lrFX`, slices, guides, smart object data, text data, vector data of layers that hold pixels, `Scl ` | Adjustment layers, shapes without pixels, `PtFl` without pixels, artboards, knockout, `tsly` 0, Dissolve, Lab with blend modes, density or feather with both masks, refused effects of E.8 |

### H.3 Decisions only the maintainer can take

1. When a composite needs a refused feature: fail by default, or return an approximate image with warnings?
2. When the layers are requested for a file with a real merged image: may the reader fall back to the merged image, or must it fail?
3. Multichannel and spot channels: refuse, or return the first planes as grayscale or CMYK?
4. 32-bit files: return linear float, or convert to the gamma-encoded space of the target pixel type? How to handle values above 1?
5. Do saved alpha channels (selections) get exposed, or dropped?
6. Is a frame per layer wanted, or only one flattened image?
7. Port code from psd-tools (MIT notice needed), or write from the formulas here?
8. Is 3.3 MB of new test files in Git acceptable, or should the 27 blend mode files be fetched?
9. Can somebody with Photoshop make about 10 small files for the gaps in F.5? Those gaps cannot be closed otherwise.

### H.4 Not verified

- CMYK and Lab merged images with partial transparency: no sample.
- Linear Light, Hard Mix and Difference with fill below 100.
- Any blend mode except Normal in Lab. Any except Normal and Linear Dodge in 32-bit.
- The threshold pattern of Dissolve.
- Order of pattern, gradient and colour overlay; order of inner glow and inner shadow; place of satin and bevel.
- Satin and bevel: I did not try to write them.
- Precise and centre inner glows on their own. Gradient glows. Contours, noise, jitter, dither, gradient midpoints.
- Inner shadow and inner glow accuracy rests on one MIT layer each, plus one ag-psd layer each.
- Blend-if beyond one gray source limit.
- The reason why shape pixels are missing, and 16-bit shape layers.
- Mask flag bit 0 (relative position) with a layer rectangle that is not at 0, 0.
- `lmgm` and `vmgm` set to 1.
- Multichannel polarity.
- ZIP merged images.
- Magick.NET itself. I read its Readme and ran `magick`.
- Whether Photoshop's current version renders old files exactly as their stored merged image shows. Samples come from CS3 to 28.0.
