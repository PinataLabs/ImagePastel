#### Generated JPEG XL test files

These files cover features that no conformance vector checks. They were made for this repository, with the libjxl tools at v0.12.0 (`jxl-x64-windows-static.zip` from the [v0.12.0 release](https://github.com/libjxl/libjxl/releases/tag/v0.12.0)). They are licensed under the Apache License, Version 2.0, like the rest of the repository.

| File | Why it is here | Reference |
|---|---|---|
| `premultiplied_alpha.jxl` | Lossless Modular, 16-bit RGB with premultiplied (associated) alpha. Alpha is 0, 1/4, 1/2, 3/4 and 1 in bands of 8 columns. | `premultiplied_alpha_straight.png` (straight alpha, for `Image<TPixel>`); `External/ReferenceOutput/JxlDecoderTests/premultiplied_alpha.png` (as coded, for `DecodeToPlanes`) |
| `greyscale.jxl` | Lossless Modular, 8-bit grey, no squeeze. | `External/ReferenceOutput/JxlDecoderTests/greyscale.png` |
| `greyscale_alpha.jxl` | Lossless Modular, 16-bit grey with straight alpha, no squeeze. `cjxl` puts it in a container with a `jxll` box. | `External/ReferenceOutput/JxlDecoderTests/greyscale_alpha.png` |
| `greyscale_squeeze.jxl` | Lossless Modular, 8-bit grey with the default squeeze and no loop filters: the D3 done-check. Same pixels as `greyscale.jxl`. | `External/ReferenceOutput/JxlDecoderTests/greyscale_squeeze.png` |
| `rgba_squeeze.jxl` | Lossless Modular, 8-bit RGBA with the default squeeze, including the chroma and alpha channels. 321 x 283: odd sizes, and more than one group. | `External/ReferenceOutput/JxlDecoderTests/rgba_squeeze.png` |
| `greyscale_squeeze_wide.jxl` | Lossless Modular, 8-bit grey with the default squeeze, 2061 x 40. It is wider than one 2048-pixel DC group, so the squeezed channels with a shift of 3 or more are decoded in the DC groups. | `External/ReferenceOutput/JxlDecoderTests/greyscale_squeeze_wide.png` |
| `exif_xmp.jxl` | Lossless Modular, 16 x 16 8-bit RGB with the Exif and XMP of libjxl's `1x1_exif_xmp.jpg` in uncompressed `Exif` and `xml ` boxes. `cjxl` splits the codestream into two `jxlp` boxes with the metadata boxes between them. | `External/ReferenceOutput/JxlDecoderTests/exif_xmp.png` |
| `exif_xmp_brob.jxl` | The same image and metadata, with both metadata boxes Brotli-compressed in `brob` boxes. | `External/ReferenceOutput/JxlDecoderTests/exif_xmp.png` |
| `custom_icc.jxl` | Lossless Modular, 32 x 32 8-bit RGB with an embedded 600-byte ICC profile: made-up primaries and a tabulated tone curve, so no colour encoding describes it. | `External/ReferenceOutput/JxlDecoderTests/custom_icc.png`, whose `iCCP` chunk holds the same profile |
| `colour_srgb.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `sRGB`: sRGB: the pixel profile is null. | `External/ReferenceOutput/JxlDecoderTests/colour_srgb.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_grey_srgb.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `Gra_D65_Rel_SRG`: grey with the sRGB curve: the pixel profile is null. | `External/ReferenceOutput/JxlDecoderTests/colour_grey_srgb.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_rec2020.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `RGB_D65_202_Rel_709`: Rec.2020 primaries, BT.709 curve. | `External/ReferenceOutput/JxlDecoderTests/colour_rec2020.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_display_p3.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `DisplayP3`: P3 primaries, sRGB curve. | `External/ReferenceOutput/JxlDecoderTests/colour_display_p3.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_linear_srgb.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `RGB_D65_SRG_Rel_Lin`: sRGB primaries, linear. | `External/ReferenceOutput/JxlDecoderTests/colour_linear_srgb.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_gamma22.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `RGB_D65_SRG_Per_g0.45455`: sRGB primaries, gamma 2.2, perceptual intent. | `External/ReferenceOutput/JxlDecoderTests/colour_gamma22.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_grey_linear.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `Gra_D65_Rel_Lin`: grey, linear. | `External/ReferenceOutput/JxlDecoderTests/colour_grey_linear.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_custom.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `RGB_0.3457;0.3585_0.7;0.29;0.18;0.72;0.14;0.05_Abs_SRG`: custom white point and primaries, absolute intent. | `External/ReferenceOutput/JxlDecoderTests/colour_custom.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_dci.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `RGB_DCI_DCI_Rel_DCI`: DCI white point, P3 primaries, DCI curve. | `External/ReferenceOutput/JxlDecoderTests/colour_dci.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_hlg.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `Rec2100HLG`: HLG with primaries a `cicp` tag names: a pixel profile with libjxl's tone-mapping 3D LUT to PCS Lab (D11f). Its intensity target is 1000 nits. | `External/ReferenceOutput/JxlDecoderTests/colour_hlg.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_grey_hlg.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `Gra_D65_Rel_HLG`: grey HLG, intensity target 1000 nits: a pixel profile with libjxl's 64-entry HLG table curve (D11d). | `External/ReferenceOutput/JxlDecoderTests/colour_grey_hlg.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_custom_pq.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `RGB_D65_0.7;0.29;0.18;0.72;0.14;0.05_Rel_PeQ`: PQ with custom primaries, intensity target 10000 nits: a pixel profile with libjxl's 64-entry PQ table curve (D11d). | `External/ReferenceOutput/JxlDecoderTests/colour_custom_pq.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_pq.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `Rec2100PQ`: PQ with primaries a `cicp` tag names, intensity target 10000 nits: a pixel profile with libjxl's tone-mapping 3D LUT (D11f). `ToneMapPixel` is checked against the `A2B0` grid of its profile (D11e). | `External/ReferenceOutput/JxlDecoderTests/colour_pq.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `colour_p3_hlg.jxl` | Lossless Modular, 32 x 32 8-bit, with the colour encoding `RGB_D65_0.68;0.32;0.265;0.69;0.15;0.06_Rel_HLG`, which `cjxl` stores as P3 primaries and a D65 white: HLG, intensity target 1000 nits: a pixel profile with libjxl's tone-mapping 3D LUT (D11f). `ToneMapPixel` is checked against the `A2B0` grid of its profile (D11e). | `External/ReferenceOutput/JxlDecoderTests/colour_p3_hlg.png`, whose `iCCP` chunk is the profile `djxl` builds |
| `orientation_1.jxl` to `orientation_8.jxl` | Lossless Modular, 37 x 23 8-bit RGBA, with codestream orientations 1 to 8. The files differ only in the three orientation bits; every pixel differs, so a wrong flip or transpose shows. Orientations 5 to 8 decode to 23 x 37. | `External/ReferenceOutput/JxlDecoderTests/orientation_1.png` to `orientation_8.png` |
| `orientation_exif.jxl` | The same image with orientation 6, in a container with an uncompressed `Exif` box whose orientation tag is also 6. | `External/ReferenceOutput/JxlDecoderTests/orientation_exif.png`, whose Exif (a `zTXt` "Raw profile type exif" chunk) has the orientation reset to 1 |
| `two_alpha_a.jxl`, `two_alpha_b.jxl` | Lossless Modular, 16 x 16 8-bit RGB with two alpha extra channels, one colour each: (200, 100, 50) with alphas 128 and 255, and (40, 220, 160) with alphas 64 and 192. Their image headers are equal, so the layer tests stack the frame of one on the other and blend the second alpha channel with the first as its alpha. | `djxl` on each layered codestream, in `JxlLayersTests` |
| `depth.jxl` | Lossless Modular, 16 x 16 8-bit RGB with a depth extra channel. The colour is (200, 100, 50) and the depth 7. `Image<TPixel>` drops the depth. | None: the colour is known |
| `animation_from_apng.jxl` | Lossless Modular, 30 x 20 8-bit RGBA animation made from a four-frame APNG. The APNG's second frame has a delay of 0, so it becomes a frame with no duration that is blended into the next one: the animation shows three frames, of 120, 250 and 80 ticks at 1000 ticks per second. The later frames are cropped, and one blends over the canvas. | `External/ReferenceOutput/JxlDecoderTests/animation_from_apng.npy`: every displayed frame, as float32 (frames, height, width, channels) |
| `vardct_small.jxl` | Lossy VarDCT, 64 x 48 8-bit RGB with no XYB: every block DCT8, no Gaborish, no EPF, one-band parametric quant tables. One group, so the frame is a single section. | `External/ReferenceOutput/JxlDecoderTests/vardct_small.npy`, float32 |
| `vardct_groups.jxl` | The same kind of frame, 280 x 72: two groups, each in its own section, and a custom DCT8 coefficient order. | `External/ReferenceOutput/JxlDecoderTests/vardct_groups.npy` |
| `vardct_alpha.jxl` | The same kind of frame, 72 x 56 8-bit RGBA: the alpha is a Modular extra channel beside the VarDCT colour. | `External/ReferenceOutput/JxlDecoderTests/vardct_alpha.npy` |
| `vardct_grey.jxl` | The same kind of frame, 70 x 50 8-bit grey. A VarDCT frame codes three colour planes even for grey, and the output has one. Neither side is a multiple of 8. | `External/ReferenceOutput/JxlDecoderTests/vardct_grey.npy`, one channel |
| `vardct_grey_alpha.jxl` | The same kind of frame, 70 x 50 8-bit grey with alpha: the alpha is a Modular extra channel after the three VarDCT colour planes. | `External/ReferenceOutput/JxlDecoderTests/vardct_grey_alpha.npy`, two channels |
| `vardct_strategies.jxl` | The image of `vardct_small.jxl` at a slower effort, which also uses 4x8, 8x4 and 32x32 blocks with one-band parametric quant tables at their sizes (D9e). | `External/ReferenceOutput/JxlDecoderTests/vardct_strategies.npy` |
| `vardct_identity_afv.jxl` | `Png/bike-small.png`, 288 x 163 8-bit RGBA, at effort 7 with no XYB: every kind of block up to 32x32, Identity and AFV0 to AFV3 among them (D9f), an adaptive quant field and non-zero chroma-from-luma maps. Two groups. | `External/ReferenceOutput/JxlDecoderTests/vardct_identity_afv.npy` |
| `vardct_xyb.jxl` | Lossy VarDCT of the same image with XYB (`cjxl -e 2`). It decodes since D8d; the `vardct_xyb_*` files below check XYB VarDCT output. | None: it must decode |
| `jpeg_rgb.jxl` | `cjxl`'s lossless transcode of `Jpg/baseline/jpeg-rgb.jpg`, a 200 x 200 baseline JPEG coded in RGB (Adobe transform 0). An RGB JPEG transcodes to a VarDCT frame with no colour transform and no chroma subsampling, so it checks the raw quantization tables (D10d) on their own: the DCT8 table is raw, and the others come from the library. One group; the frame has the skip-adaptive-DC-smoothing flag and no loop filters. | `External/ReferenceOutput/JxlDecoderTests/jpeg_rgb.npy` |
| `twelve_bit.jxl` | Lossless Modular, 45 x 33 12-bit RGBA: ramps and noise, with alpha 0, 4095 and noise in turn. The encoder tests decode it, encode it again and check that it stays 12-bit with the same samples. | `External/ReferenceOutput/JxlDecoderTests/twelve_bit.png` (16-bit) |

D10 decodes every file here that uses upsampling, chroma upsampling, YCbCr or raw quant tables. Apart from `jpeg_rgb` above (D10d), those files have their own tables in the sections below: `upsampling_*` (D10b), `modular_ycbcr*` (D10c) and the JPEG transcodes `jpeg_*` (D10e). The conformance vectors `upsampling`, `cafe`, `grayscale_jpeg` and `bench_oriented_brg` check the same features.

#### How `premultiplied_alpha` was made

```sh
py -3 make_premultiplied_alpha.py
cjxl premultiplied_alpha_source.png premultiplied_alpha.jxl -d 0 --premultiply=1
djxl premultiplied_alpha.jxl ../../../External/ReferenceOutput/JxlDecoderTests/premultiplied_alpha.png
```

- `make_premultiplied_alpha.py` writes `premultiplied_alpha_source.png`, whose colours are already multiplied by alpha, and `premultiplied_alpha_straight.png`, the same pixels with straight alpha. The source PNG is not committed; the script makes it again.
- `--premultiply=1` only marks the alpha as premultiplied. It does not change the samples, so the file stores the source colours as they are.
- `djxl` v0.12.0 does not un-premultiply, so its PNG holds the colours as coded. It matches the source PNG pixel for pixel.

#### How the greyscale and squeeze files were made

```sh
py -3 make_greyscale_and_squeeze.py
cjxl greyscale_source.png greyscale.jxl -d 0
cjxl greyscale_alpha_source.png greyscale_alpha.jxl -d 0
cjxl greyscale_source.png greyscale_squeeze.jxl -d 0 --responsive=1
cjxl rgba_source.png rgba_squeeze.jxl -d 0 --responsive=1
cjxl greyscale_wide_source.png greyscale_squeeze_wide.jxl -d 0 --responsive=1
djxl greyscale.jxl ../../../External/ReferenceOutput/JxlDecoderTests/greyscale.png
djxl greyscale_alpha.jxl ../../../External/ReferenceOutput/JxlDecoderTests/greyscale_alpha.png
djxl greyscale_squeeze.jxl ../../../External/ReferenceOutput/JxlDecoderTests/greyscale_squeeze.png
djxl rgba_squeeze.jxl ../../../External/ReferenceOutput/JxlDecoderTests/rgba_squeeze.png
djxl greyscale_squeeze_wide.jxl ../../../External/ReferenceOutput/JxlDecoderTests/greyscale_squeeze_wide.png
```

- `make_greyscale_and_squeeze.py` writes the source PNGs. They are not committed; the script makes them again.
- `--responsive=1` makes lossless `cjxl` use the squeeze transform. Lossless encoding turns the loop filters off, and these files have one pass.
- The files are lossless, so each `djxl` PNG holds the same pixels as its source PNG.

#### How the Exif and XMP files were made

```sh
py -3 make_exif_xmp.py ../libjxl/jxl/jpeg_reconstruction/1x1_exif_xmp.jpg
cjxl exif_xmp_source.png exif_xmp.jxl -d 0 --compress_boxes=0
cjxl exif_xmp_source.png exif_xmp_brob.jxl -d 0 --compress_boxes=1
djxl exif_xmp.jxl ../../../External/ReferenceOutput/JxlDecoderTests/exif_xmp.png
```

- `make_exif_xmp.py` writes `exif_xmp_source.png`, with the JPEG's Exif in an `eXIf` chunk and its XMP in an `iTXt` chunk. It is not committed; the script makes it again. `cjxl` given the JPEG itself keeps the Exif but drops the XMP, so the PNG carries both.
- `djxl` gives the same PNG for `exif_xmp_brob.jxl`.

#### How `custom_icc` was made

```sh
py -3 make_custom_icc.py
cjxl custom_icc_source.png custom_icc.jxl -d 0
djxl custom_icc.jxl ../../../External/ReferenceOutput/JxlDecoderTests/custom_icc.png
```

- `make_custom_icc.py` writes the profile to `custom_icc.icc` and `custom_icc_source.png`, which carries it in an `iCCP` chunk. Neither is committed; the script makes them again.
- `djxl --icc_out` gives back `custom_icc.icc` byte for byte.

#### How the colour-encoding files were made

```sh
py -3 make_colour_encodings.py
cjxl colour_source.ppm colour_srgb.jxl -d 0 -x "color_space=sRGB"
cjxl colour_grey_source.pgm colour_grey_srgb.jxl -d 0 -x "color_space=Gra_D65_Rel_SRG"
cjxl colour_source.ppm colour_rec2020.jxl -d 0 -x "color_space=RGB_D65_202_Rel_709"
cjxl colour_source.ppm colour_display_p3.jxl -d 0 -x "color_space=DisplayP3"
cjxl colour_source.ppm colour_linear_srgb.jxl -d 0 -x "color_space=RGB_D65_SRG_Rel_Lin"
cjxl colour_source.ppm colour_gamma22.jxl -d 0 -x "color_space=RGB_D65_SRG_Per_g0.45455"
cjxl colour_grey_source.pgm colour_grey_linear.jxl -d 0 -x "color_space=Gra_D65_Rel_Lin"
cjxl colour_source.ppm colour_custom.jxl -d 0 -x "color_space=RGB_0.3457;0.3585_0.7;0.29;0.18;0.72;0.14;0.05_Abs_SRG"
cjxl colour_source.ppm colour_dci.jxl -d 0 -x "color_space=RGB_DCI_DCI_Rel_DCI"
cjxl colour_source.ppm colour_hlg.jxl -d 0 -x "color_space=Rec2100HLG"
cjxl colour_grey_source.pgm colour_grey_hlg.jxl -d 0 -x "color_space=Gra_D65_Rel_HLG"
cjxl colour_source.ppm colour_custom_pq.jxl -d 0 -x "color_space=RGB_D65_0.7;0.29;0.18;0.72;0.14;0.05_Rel_PeQ"
cjxl colour_source.ppm colour_pq.jxl -d 0 -x "color_space=Rec2100PQ"
cjxl colour_source.ppm colour_p3_hlg.jxl -d 0 -x "color_space=RGB_D65_0.68;0.32;0.265;0.69;0.15;0.06_Rel_HLG"
djxl colour_srgb.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_srgb.png
djxl colour_grey_srgb.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_grey_srgb.png
djxl colour_rec2020.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_rec2020.png
djxl colour_display_p3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_display_p3.png
djxl colour_linear_srgb.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_linear_srgb.png
djxl colour_gamma22.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_gamma22.png
djxl colour_grey_linear.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_grey_linear.png
djxl colour_custom.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_custom.png
djxl colour_dci.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_dci.png
djxl colour_hlg.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_hlg.png
djxl colour_grey_hlg.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_grey_hlg.png
djxl colour_custom_pq.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_custom_pq.png
djxl colour_pq.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_pq.png
djxl colour_p3_hlg.jxl ../../../External/ReferenceOutput/JxlDecoderTests/colour_p3_hlg.png
```

- `make_colour_encodings.py` writes `colour_source.ppm` and `colour_grey_source.pgm`. PPM and PGM carry no colour information, so `cjxl` takes the colour encoding from `-x color_space`. They are not committed; the script makes them again.
- Each file stores its colour encoding as enumerated fields, not as an ICC profile.
- `djxl` writes the profile it builds from the colour encoding into the PNG's `iCCP` chunk; it equals `djxl --icc_out`. For `colour_srgb` and `colour_grey_srgb` it writes an `sRGB` chunk instead.
- `cjxl` writes an intensity target of 1000 nits for HLG and 10000 for PQ by default (`--intensity_target=N` changes it). The PQ and HLG table curves do not depend on it.
- The PQ file uses the primaries of `colour_custom`. The primaries `0.68;0.32;0.265;0.69;0.15;0.06` would not do: they are P3, `cjxl` stores them as the P3 enum, and `djxl` builds the 3D-LUT profile for them (`colour_p3_hlg` below).
- Measured: the table curves of `colour_grey_hlg` and `colour_custom_pq` equal `djxl`'s entry by entry (largest difference 0 steps). The curve, `wtpt`, `chad` and colorant tags are byte-identical to `djxl`'s; the `desc` and `cprt` tags differ in their padding and the custom primaries' number format, as for the other colour files.
- `colour_hlg`, `colour_pq` and `colour_p3_hlg` are RGB PQ and HLG encodings that libjxl's `CanToneMap` accepts, so `djxl` builds a profile with a 9 x 9 x 9 3D LUT to PCS Lab (`A2B0`, `mft1`). `colour_p3_hlg` is the P3 HLG case: `cjxl` stores the primaries `0.68;0.32;0.265;0.69;0.15;0.06` as the P3 enum (`jxlinfo` shows `Primaries: P3`).
- Measured: `ToneMapPixel` gives the `A2B0` grid of all three profiles byte for byte (largest Lab-byte difference 0). A build of libjxl without FMA gives profiles identical to `djxl`'s for `colour_pq` and `colour_p3_hlg`.
- Measured (D11f): the built 3D-LUT profiles of the three files have `djxl`'s tags in `djxl`'s order, and every `A2B0` CLUT entry equals `djxl`'s (largest difference 0 of one 8-bit step). The `wtpt`, `chad`, `cicp`, colorant, `A2B0` and `B2A0` data are byte-identical. Apart from the `desc` and `cprt` differences above, the only difference is the `A2B0` size in the tag table: 3771 bytes here, 3772 in `djxl`'s, which counts the padding byte after the tag.

#### How the orientation files were made

```sh
py -3 make_orientation.py
cjxl orientation_source.png orientation_base.jxl -d 0 --container=0
cjxl orientation_source.png orientation_exif.jxl -d 0 --compress_boxes=0
py -3 make_orientation.py orientation_base.jxl
djxl orientation_1.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_1.png
djxl orientation_2.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_2.png
djxl orientation_3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_3.png
djxl orientation_4.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_4.png
djxl orientation_5.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_5.png
djxl orientation_6.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_6.png
djxl orientation_7.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_7.png
djxl orientation_8.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_8.png
djxl orientation_exif.jxl ../../../External/ReferenceOutput/JxlDecoderTests/orientation_exif.png
```

- With no argument, `make_orientation.py` writes `orientation_source.png`, whose `eXIf` chunk sets the Exif orientation to 6. `cjxl` copies that orientation into the codestream.
- `--container=0` drops the Exif box but keeps the codestream orientation, so `orientation_base.jxl` is a bare codestream with orientation 6. Its orientation field is present, because the orientation is not 1.
- Given that file, `make_orientation.py` rewrites its three orientation bits to each orientation and writes `orientation_1.jxl` to `orientation_8.jxl`. `orientation_6.jxl` equals `orientation_base.jxl`. Neither the source PNG nor the base file is committed; the commands make them again.
- `djxl` orients its output by default, and when it writes the Exif it resets the orientation tag to 1 (`ResetExifOrientation`).

#### How `animation_from_apng` was made

```sh
py -3 make_animation.py
cjxl animation_source.png animation_from_apng.jxl -d 0
djxl animation_from_apng.jxl ../../../External/ReferenceOutput/JxlDecoderTests/animation_from_apng.npy
```

- `make_animation.py` writes `animation_source.png`, an APNG with four frames and no disposal. It is not committed; the script makes it again.
- `cjxl` keeps every APNG frame as a JPEG XL frame, with the APNG delay in milliseconds as its duration (1000 ticks per second). `jxlinfo -v` lists the zero-delay frame as a "Layer" with a duration of 0.
- Given a `.png` output, `djxl` writes an APNG, and this repository's PNG decoder reads only its first frame. Given `.npy`, it writes every displayed frame, coalesced onto the full canvas: three frames, one fewer than the APNG.

#### How the extra-channel files were made

```sh
py -3 make_extra_channels.py
cjxl two_alpha_a_source.pam two_alpha_a.jxl -d 0
cjxl two_alpha_b_source.pam two_alpha_b.jxl -d 0
cjxl depth_source.pam depth.jxl -d 0
```

- `make_extra_channels.py` writes the source PAMs. They are not committed; the script makes them again.
- In a PAM header, `cjxl` reads each `TUPLTYPE` line after the first as one more extra channel: `TUPLTYPE RGB_ALPHA` then `TUPLTYPE Alpha` gives two alpha channels, and `TUPLTYPE RGB` then `TUPLTYPE Depth` a depth channel.
- `jxlinfo -v` lists the channels as "RGB+Alpha+Alpha" and "RGB+Depth".

#### How the lossy Modular (XYB) files were made

| File | Why it is here | Reference |
|---|---|---|
| `xyb_modular_rgb.jxl` | Lossy Modular (`-m 1 -d 1`), 283 x 67 8-bit RGB, sRGB: XYB, no loop filters. Wider than one group. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_rgb.npy` |
| `xyb_modular_grey.jxl` | The same in grey. The XYB stage gives three equal planes, and the output has one. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_grey.npy`, one channel |
| `xyb_modular_icc.jxl` | Lossy Modular, 32 x 32 8-bit RGB with the embedded ICC profile of `custom_icc.jxl`. The XYB stage cannot output to an ICC profile, so the output is linear sRGB (ADR 0002). | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_icc.npy`, linear sRGB |
| `xyb_modular_display_p3.jxl` | Lossy Modular, 32 x 32 8-bit RGB, `DisplayP3`: the inverse opsin matrix is adapted to the P3 primaries. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_display_p3.npy` |
| `xyb_modular_intensity_target.jxl` | Lossy Modular, 32 x 32 8-bit RGB, sRGB, with an intensity target of 1000 nits, which scales the inverse opsin matrix. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_intensity_target.npy` |
| `xyb_modular_gamma22.jxl` | Lossy Modular, 32 x 32 8-bit RGB, `RGB_D65_SRG_Per_g0.45455`: XYB output to a gamma curve (libjxl's `OpGamma`, D11a), with the pixel profile of that encoding. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_gamma22.npy` |
| `xyb_modular_icc_animation.jxl` | Lossy Modular, 24 x 16 8-bit RGBA animation with the ICC profile of `custom_icc.jxl`. Its second frame is blended, and libjxl does not blend in the linear sRGB fallback. | None: `djxl` fails on it, and decoding throws `InvalidImageContentException` |

```sh
py -3 make_custom_icc.py
py -3 make_colour_encodings.py
py -3 make_xyb_modular.py custom_icc.icc
cjxl xyb_modular_source.ppm xyb_modular_rgb.jxl -m 1 -d 1
cjxl xyb_modular_grey_source.pgm xyb_modular_grey.jxl -m 1 -d 1
cjxl custom_icc_source.png xyb_modular_icc.jxl -m 1 -d 1
cjxl colour_source.ppm xyb_modular_display_p3.jxl -m 1 -d 1 -x "color_space=DisplayP3"
cjxl colour_source.ppm xyb_modular_intensity_target.jxl -m 1 -d 1 --intensity_target=1000
cjxl colour_source.ppm xyb_modular_gamma22.jxl -m 1 -d 1 -x "color_space=RGB_D65_SRG_Per_g0.45455"
cjxl xyb_modular_icc_animation_source.png xyb_modular_icc_animation.jxl -m 1 -d 1
djxl xyb_modular_rgb.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_rgb.npy
djxl xyb_modular_grey.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_grey.npy
djxl xyb_modular_icc.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_icc.npy
djxl xyb_modular_display_p3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_display_p3.npy
djxl xyb_modular_intensity_target.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_intensity_target.npy
djxl xyb_modular_gamma22.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_gamma22.npy
```

- `make_xyb_modular.py` writes `xyb_modular_source.ppm` and `xyb_modular_grey_source.pgm`, and, given the profile that `make_custom_icc.py` writes, the APNG `xyb_modular_icc_animation_source.png`. `make_colour_encodings.py` writes `colour_source.ppm`. None of the sources is committed; the scripts make them again.
- Lossy `cjxl` encodes XYB, so the files are XYB with the colour encoding of the source as their original encoding. `-m 1` makes Modular frames rather than VarDCT, and at `-d 1` they have no Gaborish or EPF.
- `djxl` writes float32 `.npy` of (frames, height, width, channels), not clamped: some samples are below 0. The decoder cannot match it bit for bit, because libjxl uses FMA (ADR 0004), so the tests compare at the lossy thresholds (docs/jxl/spec.md, "Tolerance for lossy output").
- `djxl` gives linear sRGB for `xyb_modular_icc.jxl`, as with `--color_space=RGB_D65_SRG_Rel_Lin`.

#### How the VarDCT files were made

```sh
py -3 make_vardct.py
benchmark_xl --input=vardct_small.png --codec=jxl:thunder:d1:gab0:epf0:noperc --save_compressed --output_dir=out
benchmark_xl --input=vardct_groups.png --codec=jxl:thunder:d1:gab0:epf0:noperc --save_compressed --output_dir=out
benchmark_xl --input=vardct_alpha.png --codec=jxl:thunder:d1:gab0:epf0:noperc --save_compressed --output_dir=out
benchmark_xl --input=vardct_grey.png --codec=jxl:thunder:d1:gab0:epf0:noperc --save_compressed --output_dir=out
benchmark_xl --input=vardct_grey_alpha.png --codec=jxl:thunder:d1:gab0:epf0:noperc --save_compressed --output_dir=out
benchmark_xl --input=vardct_small.png --codec=jxl:wombat:d1:gab0:epf0:noperc --save_compressed --output_dir=out
cp ../../Png/bike-small.png .
benchmark_xl --input=bike-small.png --codec=jxl:squirrel:d1:gab0:epf0:noperc --save_compressed --output_dir=out --print_more_stats
mv out/vardct_small.png.noperc.epf0.gab0.d1.thunder.jxl vardct_small.jxl
mv out/vardct_groups.png.noperc.epf0.gab0.d1.thunder.jxl vardct_groups.jxl
mv out/vardct_alpha.png.noperc.epf0.gab0.d1.thunder.jxl vardct_alpha.jxl
mv out/vardct_grey.png.noperc.epf0.gab0.d1.thunder.jxl vardct_grey.jxl
mv out/vardct_grey_alpha.png.noperc.epf0.gab0.d1.thunder.jxl vardct_grey_alpha.jxl
mv out/vardct_small.png.noperc.epf0.gab0.d1.wombat.jxl vardct_strategies.jxl
mv out/bike-small.png.noperc.epf0.gab0.d1.squirrel.jxl vardct_identity_afv.jxl
cjxl vardct_small.png vardct_xyb.jxl -e 2 --gaborish=0 --epf=0
djxl vardct_small.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_small.npy
djxl vardct_groups.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_groups.npy
djxl vardct_alpha.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_alpha.npy
djxl vardct_grey.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_grey.npy
djxl vardct_grey_alpha.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_grey_alpha.npy
djxl vardct_strategies.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_strategies.npy
djxl vardct_identity_afv.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_identity_afv.npy
```

- `make_vardct.py` writes the source PNGs. They are not committed; the script makes them again. `bike-small.png` is copied from `Png/` because `benchmark_xl` names its output after the input path; delete the copy afterwards.
- `benchmark_xl` is from the same v0.12.0 release as `cjxl`. `noperc` (`disable_perceptual_optimizations`) turns XYB off and codes every quant table as parametric DCT with one distance band, which needs no `FastPowf`. `thunder` is effort 2, where every block is DCT8 and the quant field is constant. `gab0` and `epf0` turn the loop filters off.
- `vardct_strategies.jxl` has 9 DCT8, 5 DCT4X8, 2 DCT8X4 and 2 DCT32X32 blocks, counted from its AC metadata. `benchmark_xl --print_more_stats` prints 7 "4x8" blocks and 2 "16x32" blocks: v0.12.0 prints each count from "8x32" to "32x32" against the name of the next smaller size (see the XYB VarDCT notes below).
- `vardct_identity_afv.jxl` (squirrel is effort 7) has 389 DCT8, 19 Identity, 37 DCT2X2, 13 DCT4X8, 6 DCT8X4, 5 AFV0, 4 AFV1, 6 AFV2, 3 AFV3, 11 DCT16X8, 38 DCT8X16, 16 DCT16X16, 2 DCT32X16, 10 DCT16X32 and 1 DCT32X32 blocks, counted from its AC metadata. `benchmark_xl --print_more_stats` prints 18 AFV blocks and 56 "small" blocks (Identity, DCT2X2 and DCT4X4 together). Read from the decoder's state after its DC groups (the AC metadata and the chroma-from-luma maps), its quant field runs from 4 to 10 over the first blocks of its varblocks, and 9 of the 15 YtoX entries and 2 of the 15 YtoB entries of its chroma-from-luma maps are not 0.
- The VarDCT output cannot match `djxl` bit for bit (`docs/jxl/spec.md`, "Tolerance for lossy output"). Measured on x64 against `djxl` with AVX2, the worst channel RMSE is 8.1e-8 (`vardct_small`), 8.3e-8 (`vardct_groups`), 8.1e-8 (`vardct_alpha`) 6.4e-8 (`vardct_grey`, `vardct_grey_alpha`), 2.7e-7 (`vardct_strategies`) and 1.0e-7 (`vardct_identity_afv`), and the peak error 3.6e-7, 4.2e-7, 4.2e-7, 3.0e-7, 1.7e-6 and 1.4e-6.

#### How the XYB VarDCT files were made

| File | Why it is here | Reference |
|---|---|---|
| `vardct_xyb_64.jxl` | Lossy VarDCT with XYB (`cjxl -e 2 --gaborish=0 --epf=0 -d 1`), 64 x 64 8-bit RGB, sRGB: every block DCT8, the default quant tables, no loop filters. One group, so the frame is a single section. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_64.npy` |
| `vardct_xyb_300x200_d05.jxl` | The same kind of frame at `-d 0.5`, 300 x 200: two groups and a custom DCT8 coefficient order. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_300x200_d05.npy` |
| `vardct_xyb_600x400_d3.jxl` | The same kind of frame at `-d 3`, 600 x 400: three by two groups, a custom DCT8 coefficient order, and an X quant-matrix scale of 4. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_600x400_d3.npy` |
| `vardct_xyb_grey.jxl` | The same kind of frame, 300 x 200 8-bit grey. The XYB stage gives three equal planes, and the output has one. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_grey.npy`, one channel |
| `vardct_xyb_alpha.jxl` | The same kind of frame, 72 x 56 8-bit RGBA (the image of `vardct_alpha.jxl`): the alpha is a Modular extra channel. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_alpha.npy` |
| `vardct_xyb_icc.jxl` | The same kind of frame, 32 x 32 8-bit RGB with the embedded ICC profile of `custom_icc.jxl`. The output is linear sRGB (ADR 0002). | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_icc.npy`, linear sRGB |
| `vardct_xyb_grey_d50.jxl` | The same kind of frame, 70 x 50 8-bit grey (the image of `vardct_grey.jxl`) with a D50 white point, which the XYB stage cannot output for grey: the output is linear sRGB, and `Image<TPixel>` gets sRGB with no pixel profile (ADR 0002). | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_grey_d50.npy`, one channel, linear |
| `vardct_xyb_e7.jxl` | The 64 x 64 image at `cjxl -d 1` and the default effort (7): Gaborish, EPF with one iteration, other block sizes, and EPF sharpness 0 and 7. It needs Gaborish (D9b), EPF (D9c) and the other block sizes (D9e), so it decodes since all three are in. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_e7.npy` |
| `vardct_xyb_epf.jxl` | The 64 x 64 image at `-e 2` with EPF only (D9). `vardct_xyb_gaborish.jxl`, with Gaborish only, is in the Gaborish files below, and the other EPF files in the EPF files. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf.npy` |
| `vardct_xyb_strategies.jxl` | The 64 x 64 image at `-e 7` with no loop filters, which uses blocks other than DCT8 (D9e): DCT2X2, DCT4X8, DCT16X8, DCT8X16, DCT16X16, DCT32X16, DCT16X32 and DCT32X32. One group. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_strategies.npy` |
| `vardct_xyb_sizes_noisy.jxl` | Lossy VarDCT with XYB at `cjxl -e 7 --gaborish=0 --epf=0 -d 0.15`, 320 x 288 8-bit RGB: smooth colour with soft noise, so mostly small blocks. Two by two groups, and custom coefficient orders for DCT8, the 2x2 / 4x8 bucket and DCT32X32. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_sizes_noisy.npy` |
| `vardct_xyb_sizes_fine.jxl` | The same kind of frame at `-d 1`, with a fine, fading texture: blocks from 8x8 to 64x32, and custom coefficient orders for DCT8, DCT32X32, DCT16X8 and DCT32X16. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_sizes_fine.npy` |
| `vardct_xyb_sizes_smooth.jxl` | The same kind of frame at `-d 1`, with smooth colour only: 64x64 and 32x64 blocks in their natural coefficient order. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_sizes_smooth.npy` |
| `vardct_xyb_identity_afv.jxl` | `Png/bike-small.png`, 288 x 163 8-bit RGBA, at `-e 7` with no loop filters, which has Identity and AFV0 to AFV3 blocks (D9f), an adaptive quant field and a non-zero chroma-from-luma map. Two groups. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_identity_afv.npy` |
| `vardct_xyb_passes.jxl` | The 64 x 64 image at `-e 2 --progressive_ac`: three passes. It decodes since D13b; one group, so each pass has one AC section. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_passes.npy` |
| `vardct_xyb_dc_frame.jxl` | The 64 x 64 image at `-e 2 --progressive_dc=1`: a Modular DC frame comes first, and the VarDCT frame takes its DC from it (D13c). See "How the DC-frame files were made". | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_dc_frame.npy` |

```sh
py -3 make_vardct_xyb.py
py -3 make_vardct.py
py -3 make_custom_icc.py
cjxl vardct_xyb_64_source.ppm vardct_xyb_64.jxl -e 2 --gaborish=0 --epf=0 -d 1
cjxl vardct_xyb_300x200_source.ppm vardct_xyb_300x200_d05.jxl -e 2 --gaborish=0 --epf=0 -d 0.5
cjxl vardct_xyb_600x400_source.ppm vardct_xyb_600x400_d3.jxl -e 2 --gaborish=0 --epf=0 -d 3
cjxl vardct_xyb_grey_source.pgm vardct_xyb_grey.jxl -e 2 --gaborish=0 --epf=0 -d 1
cjxl vardct_alpha.png vardct_xyb_alpha.jxl -e 2 --gaborish=0 --epf=0 -d 1
cjxl custom_icc_source.png vardct_xyb_icc.jxl -e 2 --gaborish=0 --epf=0 -d 1
cjxl vardct_grey.png vardct_xyb_grey_d50.jxl -e 2 --gaborish=0 --epf=0 -d 1 -x color_space=Gra_D50_Rel_SRG
cjxl vardct_xyb_64_source.ppm vardct_xyb_e7.jxl -d 1
cjxl vardct_xyb_64_source.ppm vardct_xyb_gaborish.jxl -e 2 --gaborish=1 --epf=0 -d 1
cjxl vardct_xyb_64_source.ppm vardct_xyb_epf.jxl -e 2 --gaborish=0 --epf=1 -d 1
cjxl vardct_xyb_64_source.ppm vardct_xyb_strategies.jxl -e 7 --gaborish=0 --epf=0 -d 1
cjxl vardct_xyb_64_source.ppm vardct_xyb_passes.jxl -e 2 --gaborish=0 --epf=0 -d 1 --progressive_ac
cjxl vardct_xyb_64_source.ppm vardct_xyb_dc_frame.jxl -e 2 --gaborish=0 --epf=0 -d 1 --progressive_dc=1
py -3 make_vardct_sizes.py
cjxl vardct_xyb_sizes_noisy_source.ppm vardct_xyb_sizes_noisy.jxl -e 7 --gaborish=0 --epf=0 -d 0.15
cjxl vardct_xyb_sizes_fine_source.ppm vardct_xyb_sizes_fine.jxl -e 7 --gaborish=0 --epf=0 -d 1
cjxl vardct_xyb_sizes_smooth_source.ppm vardct_xyb_sizes_smooth.jxl -e 7 --gaborish=0 --epf=0 -d 1
cjxl ../../Png/bike-small.png vardct_xyb_identity_afv.jxl -e 7 --gaborish=0 --epf=0 -d 1
benchmark_xl --input=vardct_xyb_sizes_noisy_source.ppm --codec=jxl:squirrel:d0.15:gab0:epf0 --print_more_stats
benchmark_xl --input=vardct_xyb_sizes_fine_source.ppm --codec=jxl:squirrel:d1:gab0:epf0 --print_more_stats
benchmark_xl --input=vardct_xyb_sizes_smooth_source.ppm --codec=jxl:squirrel:d1:gab0:epf0 --print_more_stats
benchmark_xl --input=../../Png/bike-small.png --codec=jxl:squirrel:d1:gab0:epf0 --print_more_stats
djxl vardct_xyb_64.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_64.npy
djxl vardct_xyb_300x200_d05.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_300x200_d05.npy
djxl vardct_xyb_600x400_d3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_600x400_d3.npy
djxl vardct_xyb_grey.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_grey.npy
djxl vardct_xyb_alpha.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_alpha.npy
djxl vardct_xyb_icc.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_icc.npy
djxl vardct_xyb_grey_d50.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_grey_d50.npy
djxl vardct_xyb_strategies.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_strategies.npy
djxl vardct_xyb_sizes_noisy.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_sizes_noisy.npy
djxl vardct_xyb_sizes_fine.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_sizes_fine.npy
djxl vardct_xyb_sizes_smooth.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_sizes_smooth.npy
djxl vardct_xyb_identity_afv.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_identity_afv.npy
djxl vardct_xyb_e7.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_e7.npy
djxl vardct_xyb_passes.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_passes.npy
```

- `make_vardct_xyb.py` writes the PPM and PGM sources, `make_vardct.py` writes `vardct_alpha.png` and `vardct_grey.png`, `make_custom_icc.py` writes `custom_icc_source.png`, and `make_vardct_sizes.py` writes the three `vardct_xyb_sizes_*_source.ppm`. None of the sources is committed; the scripts make them again.
- The `vardct_xyb_sizes_*` files are the same bytes that `benchmark_xl --codec=jxl:squirrel:dD:gab0:epf0 --save_compressed` writes (squirrel is effort 7). Their blocks, counted from their AC metadata:
  - `vardct_xyb_sizes_noisy.jxl`: 528 DCT8, 114 DCT2X2, 17 DCT4X8, 161 DCT8X4, 1 DCT16X16, 1 DCT16X32 and 38 DCT32X32.
  - `vardct_xyb_sizes_fine.jxl`: 70 DCT8, 11 DCT16X8, 2 DCT8X16, 12 DCT16X16, 27 DCT32X16, 15 DCT16X32, 54 DCT32X32, 2 DCT64X32 and 1 DCT32X64.
  - `vardct_xyb_sizes_smooth.jxl`: 5 DCT32X64 and 20 DCT64X64.
  - `vardct_xyb_strategies.jxl`: 8 DCT8, 2 DCT2X2, 2 DCT4X8, 1 DCT16X8, 3 DCT8X16, 1 DCT16X16, 1 DCT32X16, 2 DCT16X32 and 1 DCT32X32.
  - `vardct_xyb_identity_afv.jxl`: 315 DCT8, 23 Identity, 133 DCT2X2, 40 DCT4X8, 23 DCT8X4, 11 AFV0, 14 AFV1, 10 AFV2, 11 AFV3, 3 DCT16X8, 37 DCT8X16, 10 DCT16X16, 1 DCT32X16, 4 DCT16X32 and 1 DCT32X32.
- The quant fields and the chroma-from-luma maps, read from the decoder's state after the DC groups: `vardct_xyb_strategies.jxl`'s quant field runs from 6 to 8 over the first blocks of its varblocks, but its one chroma-from-luma tile is 0. `vardct_xyb_identity_afv.jxl`'s runs from 5 to 18, and 1 of the 15 YtoX entries of its map is not 0 (its YtoB entries are 0). The non-XYB `vardct_identity_afv.jxl` has non-zero YtoX and YtoB entries too (see the VarDCT notes above). `DecodeDcGroups_QuantFieldAndChromaFromLuma` in `JxlXybVarDctTests` and `DecodeDcGroups_IdentityAfv_HasAnAdaptiveQuantFieldAndNonZeroChromaFromLuma` in `JxlVarDctTests` check these values.
- `benchmark_xl --print_more_stats` (v0.12.0) shows no AFV blocks for the `vardct_xyb_sizes_*` sources and 46 for `bike-small.png`. Its "small blocks" count adds Identity, DCT2X2 and DCT4X4, so the 114 small blocks of the noisy source were checked to be DCT2X2 by decoding them. Read its other counts with care: v0.12.0's `JxlEncoderStatsGet` (`lib/jxl/encode.cc`) returns each count from "8x32" to "32x32" for the next larger size, so its "8x32" line counts DCT16X16 blocks, "16x16" counts DCT16X32 and DCT32X16, "16x32" counts DCT32X32 and "32x32" counts DCT32X64 and DCT64X32. It has no line for DCT8X16, DCT8X32 or the sizes above 64x64; `cjxl -e 7` writes none above 64x64.
- At `-e 2`, every block is DCT8, the quant field is constant, the chroma-from-luma maps are 0, and the quant tables are the library defaults, whose DCT8 table has six distance bands and so needs `FastPowf`. Gaborish is off below effort 5; `--epf=0` is needed, because at `-d 1` cjxl turns EPF on.
- The chroma-from-luma maps are 0, but an XYB frame still adds Y to B: the default B ratio is 1.
- `djxl` writes float32 `.npy`, not clamped. The decoder cannot match it bit for bit (`docs/jxl/spec.md`, "Tolerance for lossy output"): libjxl fuses multiplies and adds on AVX2 and approximates the reciprocal in the quantisation bias, and this port does neither (ADR 0004). Measured on x64 against `djxl` with AVX2, the worst channel RMSE and the peak error are 1.1e-6 and 1.2e-5 (`vardct_xyb_64`), 1.1e-6 and 2.6e-5 (`vardct_xyb_300x200_d05`), 1.3e-6 and 7.8e-5 (`vardct_xyb_600x400_d3`), 2.6e-7 and 1.6e-6 (`vardct_xyb_grey`), 3.0e-6 and 4.1e-5 (`vardct_xyb_alpha`), 1.4e-6 and 7.7e-6 (`vardct_xyb_icc`), 1.1e-7 and 7.8e-7 (`vardct_xyb_grey_d50`), 9.8e-7 and 1.3e-5 (`vardct_xyb_strategies`), 6.7e-7 and 2.5e-5 (`vardct_xyb_sizes_noisy`), 7.2e-7 and 3.0e-5 (`vardct_xyb_sizes_fine`), 6.1e-7 and 1.0e-5 (`vardct_xyb_sizes_smooth`), 4.1e-7 and 2.8e-5 (`vardct_xyb_identity_afv`), and 1.1e-6 and 1.2e-5 (`vardct_xyb_passes`, D13b). `Image.Load<Rgb24>` of each is within 0.50 of one 8-bit step of the clamped reference, which is the rounding.
- `djxl` gives linear sRGB for `vardct_xyb_icc.jxl`, as with `--color_space=RGB_D65_SRG_Rel_Lin`.
- `djxl` gives linear grey with sRGB's D65 white point for `vardct_xyb_grey_d50.jxl`: libjxl's `CanOutputToColorEncoding` rejects grey with any other white point.

#### How the transfer-function files were made

An XYB image renders to its own colour encoding, so its last stage encodes the linear samples with the encoding's transfer function (D11). `xyb_modular_gamma22.jxl` above has a gamma curve.

| File | Why it is here | Reference |
|---|---|---|
| `vardct_xyb_bt709.jxl` | The 64 x 64 image of `vardct_xyb_64.jxl` at `cjxl -d 1` (default effort), `RGB_D65_SRG_Rel_709`: XYB output to the BT.709 curve (libjxl's `Op709`, D11a), with the pixel profile of that encoding. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_bt709.npy` |
| `vardct_xyb_dci.jxl` | The same image, `RGB_DCI_DCI_Rel_DCI`: DCI white point, P3 primaries and the DCI curve, a gamma of 2.6 (libjxl's `OpGamma`, D11a). | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_dci.npy` |
| `vardct_xyb_pq.jxl` | The same image, `Rec2100PQ`, intensity target 10000 nits: XYB output to PQ (libjxl's `OpPq`, D11b), where linear 1.0 is PQ's 1.0. Its pixel profile is the 3D-LUT profile of `colour_pq.jxl` (D11f). | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_pq.npy` |
| `vardct_xyb_pq_1000.jxl` | The same image, `Rec2100PQ`, intensity target 1000 nits: `OpPq` scales linear 1.0 to PQ's 0.1 (D11b). | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_pq_1000.npy` |
| `vardct_xyb_hlg.jxl` | The same image, `Rec2100HLG`, intensity target 1000 nits: XYB output to HLG (libjxl's `OpHlg`, D11c), through the HLG OOTF to scene light with the luminances of the BT.2100 primaries. This is the `cjxl`-made HLG file. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_hlg.npy` |
| `vardct_xyb_grey_hlg.jxl` | The 300 x 200 grey image of `vardct_xyb_grey.jxl` at `cjxl -d 1` (default effort), `Gra_D65_Rel_HLG`, intensity target 1000 nits: grey XYB output to HLG, whose OOTF takes the sRGB luminances (D11c). | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_grey_hlg.npy`, one channel |

```sh
py -3 make_vardct_xyb.py
cjxl vardct_xyb_64_source.ppm vardct_xyb_bt709.jxl -d 1 -x "color_space=RGB_D65_SRG_Rel_709"
cjxl vardct_xyb_64_source.ppm vardct_xyb_dci.jxl -d 1 -x "color_space=RGB_DCI_DCI_Rel_DCI"
cjxl vardct_xyb_64_source.ppm vardct_xyb_pq.jxl -d 1 -x "color_space=Rec2100PQ" --intensity_target=10000
cjxl vardct_xyb_64_source.ppm vardct_xyb_pq_1000.jxl -d 1 -x "color_space=Rec2100PQ" --intensity_target=1000
cjxl vardct_xyb_64_source.ppm vardct_xyb_hlg.jxl -d 1 -x "color_space=Rec2100HLG"
cjxl vardct_xyb_grey_source.pgm vardct_xyb_grey_hlg.jxl -d 1 -x "color_space=Gra_D65_Rel_HLG"
djxl vardct_xyb_bt709.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_bt709.npy
djxl vardct_xyb_dci.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_dci.npy
djxl vardct_xyb_pq.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_pq.npy
djxl vardct_xyb_pq_1000.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_pq_1000.npy
djxl vardct_xyb_hlg.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_hlg.npy
djxl vardct_xyb_grey_hlg.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_grey_hlg.npy
```

- `make_vardct_xyb.py` writes `vardct_xyb_64_source.ppm` and `vardct_xyb_grey_source.pgm`, which are not committed. A PPM or PGM carries no colour information, so `cjxl` takes the colour encoding from `-x color_space`, and the intensity target is `cjxl`'s default for it (`jxlinfo` shows 10000 nits for PQ and 1000 for HLG). `--intensity_target=10000` writes the same bytes as the default for `vardct_xyb_pq.jxl`; `--intensity_target=1000` changes it for `vardct_xyb_pq_1000.jxl`.
- `djxl` writes float32 `.npy` in the image's own encoding, not clamped. Measured on x64 against `djxl` with AVX2, the worst channel RMSE and the peak error are 5.8e-7 and 6.6e-6 (`xyb_modular_gamma22`), 6.9e-7 and 6.0e-6 (`vardct_xyb_bt709`), 2.7e-6 and 1.1e-4 (`vardct_xyb_dci`), 3.5e-6 and 1.7e-4 (`vardct_xyb_hlg`), and 1.8e-7 and 2.5e-6 (`vardct_xyb_grey_hlg`). The DCI curve is steep near 0 (its slope is about 460 at 1e-5), and so is HLG's square-root segment after the OOTF (its slope is 3 / 2E, about 360 at E = 0.004), so they magnify the small differences of the linear samples, which come from libjxl's FMA (ADR 0004). `Image.Load<Rgb24>` of each is within 0.50 of one 8-bit step of the clamped reference, which is the rounding. `Image.Load<Rgb48>` of `vardct_xyb_grey_hlg` is within 0.58 of one 16-bit step. `vardct_xyb_hlg` is within 0.93 of one 16-bit step where the clamped reference is at least 0.1; 14 of its 12288 samples, all darker, are more than one step away, the largest 8.1 steps at 0.0041.
- PQ is steeper still near 0, so `vardct_xyb_pq` gives 2.1e-5 and 7.1e-4, and `vardct_xyb_pq_1000` 3.1e-5 and 1.3e-3, all at small encoded values. The curve is not the cause: this decoder's `TF_PQ` applied to `djxl`'s own linear output (`djxl <file>.jxl <out>.npy --color_space=RGB_D65_202_Rel_Lin`) gives `djxl`'s PQ output within 3.6e-7 (RMSE 6.7e-8). `Image.Load<Rgb24>` is within 0.58 (`vardct_xyb_pq`) and 0.59 (`vardct_xyb_pq_1000`) of one 8-bit step of the clamped reference. `Image.Load<Rgb48>` of each is within 0.50 of one 16-bit step of this decoder's planes, clamped, and within 5.2e-4 (34 steps) and 1.3e-3 (83 steps) of `djxl`'s.
- Each PQ and HLG file renders to its own encoding, so its pixel profile is the one its lossless twin gets (D11f), byte for byte: `colour_pq.jxl`'s 3D-LUT profile for both PQ files (the profile does not depend on the intensity target), `colour_hlg.jxl`'s for `vardct_xyb_hlg`, and `colour_grey_hlg.jxl`'s table-curve profile for `vardct_xyb_grey_hlg`.
- D11 decodes every file in this section and `xyb_modular_gamma22.jxl`; none throws. `Image.Load` picks `Rgb24` for each `vardct_xyb_*` file here but `vardct_xyb_grey_hlg`, which gets `L8`, and `Identify` reports each transfer function (D11g).

#### How the VarDCT patches files were made

`cjxl` stores repeated content once in a reference frame and pastes it with patches, also in a lossy file (D12a). The conformance vectors `patches` and `bike` are RGB, so the grey file checks that a grey XYB image keeps three XYB planes in its reference slot and its patches until the colour transform, as libjxl does. The colour file adds noise to the patches (D12d): no conformance vector has both.

| File | Why it is here | Reference |
|---|---|---|
| `vardct_xyb_grey_patches.jxl` | `cjxl -d 1 --patches=1` (default effort), 200 x 120 8-bit grey, sRGB curve, 964 bytes: five lines of four repeated glyphs on a flat background, and a gradient band. A Modular reference-only frame holds the glyphs, saved before its colour transform, so in XYB with three planes; the displayed VarDCT frame pastes them with patches. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_grey_patches.npy`, one channel |
| `vardct_xyb_patches_noise.jxl` | `cjxl -d 1 --patches=1 --photon_noise_iso=3200` (default effort), 200 x 120 8-bit RGB, sRGB, 1913 bytes: the same layout with each line of glyphs in a colour of its own, and a colour gradient band. Both frames have the noise flag: the Modular reference-only frame that holds the glyphs, and the displayed VarDCT frame, which pastes them with patches. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_patches_noise.npy` |

```sh
py -3 make_vardct_patches.py
cjxl vardct_xyb_grey_patches_source.pgm vardct_xyb_grey_patches.jxl -d 1 --patches=1
cjxl vardct_xyb_patches_noise_source.ppm vardct_xyb_patches_noise.jxl -d 1 --patches=1 --photon_noise_iso=3200
djxl vardct_xyb_grey_patches.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_grey_patches.npy
djxl vardct_xyb_patches_noise.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_patches_noise.npy
```

- `make_vardct_patches.py` writes `vardct_xyb_grey_patches_source.pgm` and `vardct_xyb_patches_noise_source.ppm`, which are not committed. Each glyph is 5 x 7 pixels drawn at twice its size, in ink 30 on background 235 (grey), or in the line's colour on (235, 235, 235) (colour).
- The frames, read from their headers (`GreyPatches_IsAnXybReferenceFrameThenAVarDctFrameWithPatches` in `JxlXybVarDctTests`): a Modular reference-only frame with the save-before-colour-transform flag, which decodes three colour planes, then the last frame, VarDCT with the patches flag.
- `djxl` writes float32 `.npy`, not clamped. Measured on x64 against `djxl` with AVX2, the RMSE is 1.4e-7 and the peak error 7.2e-7. `Image.Load<Rgb24>` is within 0.50 of one 8-bit step of the clamped reference, which is the rounding.
- `vardct_xyb_patches_noise`: the frame headers are checked in `JxlNoiseTests` (`PatchesAndNoise_IsAReferenceFrameThenAVarDctFrameWithPatchesAndNoise`). The reference frame's noise is seeded by the non-visible frame counter and saved with the glyphs, so the patches paste it, and the displayed frame adds its own. The worst channel RMSE is 5.8e-7 and the peak error 1.4e-5; `Image.Load<Rgb24>` is within 0.50 of one 8-bit step.

#### How the Gaborish files were made

| File | Why it is here | Reference |
|---|---|---|
| `vardct_xyb_gaborish.jxl` | The 64 x 64 image of `vardct_xyb_64.jxl` at `cjxl -e 2 --gaborish=1 --epf=0 -d 1`: Gaborish with the default weights and no EPF. One group. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gaborish.npy` |
| `vardct_xyb_gaborish_600x400.jxl` | The same at 600 x 400: three by two groups, so the filter reads across group edges. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gaborish_600x400.npy` |
| `vardct_xyb_gaborish_grey.jxl` | The same, 300 x 200 8-bit grey: two groups. The filter runs on the three planes before the output drops to one. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gaborish_grey.npy`, one channel |
| `vardct_xyb_gaborish_custom.jxl` | `vardct_xyb_gaborish.jxl` with custom Gaborish weights in its frame header (x 0.2 and 0.05, y 0.08 and 0.03, b 0.15 and -0.02). `cjxl` never writes custom weights, so `set_gaborish_weights.py` sets them; the coefficients are unchanged. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gaborish_custom.npy` |
| `vardct_xyb_gaborish_zero_kernel.jxl` | `vardct_xyb_gaborish.jxl` with x weights of -0.125 and -0.125, whose kernel sums to 0 before it is scaled. | None: `djxl` fails on it, and decoding throws `InvalidImageContentException` |
| `xyb_modular_gaborish.jxl` | The 64 x 64 image as lossy Modular (`-m 1 -d 1 --gaborish=1 --epf=0`): Gaborish on a Modular frame. It decodes since D9d. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_gaborish.npy` |

```sh
py -3 make_vardct_xyb.py
cjxl vardct_xyb_64_source.ppm vardct_xyb_gaborish.jxl -e 2 --gaborish=1 --epf=0 -d 1
cjxl vardct_xyb_600x400_source.ppm vardct_xyb_gaborish_600x400.jxl -e 2 --gaborish=1 --epf=0 -d 1
cjxl vardct_xyb_grey_source.pgm vardct_xyb_gaborish_grey.jxl -e 2 --gaborish=1 --epf=0 -d 1
py -3 set_gaborish_weights.py vardct_xyb_gaborish.jxl vardct_xyb_gaborish_custom.jxl 0.2 0.05 0.08 0.03 0.15 -0.02
py -3 set_gaborish_weights.py vardct_xyb_gaborish.jxl vardct_xyb_gaborish_zero_kernel.jxl -0.125 -0.125 0.1 0.05 0.1 0.05
cjxl vardct_xyb_64_source.ppm xyb_modular_gaborish.jxl -m 1 -d 1 --gaborish=1 --epf=0
djxl vardct_xyb_gaborish.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gaborish.npy
djxl vardct_xyb_gaborish_600x400.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gaborish_600x400.npy
djxl vardct_xyb_gaborish_grey.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gaborish_grey.npy
djxl vardct_xyb_gaborish_custom.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gaborish_custom.npy
djxl xyb_modular_gaborish.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_gaborish.npy
```

- `set_gaborish_weights.py` rewrites only the loop-filter bits of the frame header: it sets `gab_custom` and inserts the six weights as float16. The TOC and the sections are copied as they are. It reads the headers with `lfhdr.py` and writes the bits with `patch_lf.py` (below), and handles only a frame with Gaborish on, its default weights and EPF off, in a bare codestream with no ICC profile.
- The custom weights move `djxl`'s output away from that of the default weights by an RMSE of 0.039, so a decoder that ignored them would fail the test.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE and the peak error are 1.0e-6 and 1.7e-5 (`vardct_xyb_gaborish`), 1.1e-6 and 3.8e-5 (`vardct_xyb_gaborish_600x400`), 1.9e-7 and 9.5e-7 (`vardct_xyb_gaborish_grey`), and 1.1e-6 and 2.0e-5 (`vardct_xyb_gaborish_custom`). libjxl fuses the filter's multiplies and adds on AVX2, and this port does not (ADR 0004).

#### How the EPF files were made

| File | Why it is here | Reference |
|---|---|---|
| `vardct_xyb_epf.jxl` (above), `vardct_xyb_epf2.jxl`, `vardct_xyb_epf3.jxl` | The 64 x 64 image at `cjxl -e 2 --gaborish=0 -d 1` with `--epf=1`, `2` and `3` (D9c). At `-d 1` the image is barely filtered: with EPF off, `vardct_xyb_epf` changes by at most 2.9e-6, inside the tolerance, so it cannot show a missing EPF. Pass 2 changes the other two by 2.1e-2. | `External/ReferenceOutput/JxlDecoderTests/<name>.npy` |
| `vardct_xyb_epf1_d3.jxl`, `vardct_xyb_epf2_d3.jxl`, `vardct_xyb_epf3_d3.jxl` | The same at `-d 3`, where every pass changes the output well above the tolerance. | the same |
| `vardct_xyb_epf3_300x200_d3.jxl`, `vardct_xyb_epf3_600x400_d3.jxl` | Three iterations at `-d 3` on the 300 x 200 image (2 groups, a width that is not a multiple of 8) and the 600 x 400 image (3 x 2 groups). Every block is DCT8. | the same |
| `vardct_xyb_epf3_13x37_d3.jxl` | Three iterations at `-d 3` on a 13 x 37 image: neither side is a multiple of 8, and the frame is less than two blocks wide. | the same |
| `vardct_xyb_epf3_custom.jxl` | `vardct_xyb_epf3.jxl` with custom EPF fields patched into the frame header: sharpness LUT `[0, 0.1, 0.3, 0.5, 0.7, 0.8, 0.9, 1.2]`, channel scales `(30, 6, 4)`, zero-flush `(0.4, 0.5)`, quant_mul 0.6, pass 0 scale 1.1, pass 2 scale 5.0, border SAD multiplier 0.5. | the same |
| `vardct_xyb_epf_sharp0.jxl`, `vardct_xyb_epf_quant_mul0.jxl` | `vardct_xyb_epf.jxl` with an all-zero sharpness LUT, and with quant_mul 0. Every sigma is then clamped to -1e-4, so every block passes through unfiltered: the output equals the frame without EPF. | the same |
| `xyb_modular_epf2.jxl` | Lossy Modular with XYB, 300 x 200, `cjxl -m 1 -d 1 --gaborish=0 --epf=2`: EPF on a Modular frame, whose sigma is `epf_sigma_for_modular` (1.0 here). It decodes since D9d. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_epf2.npy` |
| `xyb_modular_epf_sigma0.jxl`, `xyb_modular_epf_sigma_neg.jxl` | `xyb_modular_epf2.jxl` with `epf_sigma_for_modular` patched to 0 and to -1, below libjxl's bound of 1e-8. `djxl` rejects both. | None: decoding throws `InvalidImageContentException` |
| `xyb_modular_epf_sigma_tiny.jxl` | The same with `epf_sigma_for_modular` 5.96e-8, the smallest F16 subnormal, which is above the bound. `djxl` decodes it; the inverse sigma is below `kMinSigma`, so every pixel passes through. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_epf_sigma_tiny.npy` |

```sh
py -3 make_vardct_xyb.py
cjxl vardct_xyb_64_source.ppm vardct_xyb_epf2.jxl -e 2 --gaborish=0 --epf=2 -d 1
cjxl vardct_xyb_64_source.ppm vardct_xyb_epf3.jxl -e 2 --gaborish=0 --epf=3 -d 1
cjxl vardct_xyb_64_source.ppm vardct_xyb_epf1_d3.jxl -e 2 --gaborish=0 --epf=1 -d 3
cjxl vardct_xyb_64_source.ppm vardct_xyb_epf2_d3.jxl -e 2 --gaborish=0 --epf=2 -d 3
cjxl vardct_xyb_64_source.ppm vardct_xyb_epf3_d3.jxl -e 2 --gaborish=0 --epf=3 -d 3
cjxl vardct_xyb_300x200_source.ppm vardct_xyb_epf3_300x200_d3.jxl -e 2 --gaborish=0 --epf=3 -d 3
cjxl vardct_xyb_600x400_source.ppm vardct_xyb_epf3_600x400_d3.jxl -e 2 --gaborish=0 --epf=3 -d 3
cjxl vardct_xyb_13x37_source.ppm vardct_xyb_epf3_13x37_d3.jxl -e 2 --gaborish=0 --epf=3 -d 3
cjxl vardct_xyb_300x200_source.ppm xyb_modular_epf2.jxl -m 1 -d 1 --gaborish=0 --epf=2
py -3 patch_lf.py vardct_xyb_epf3.jxl vardct_xyb_epf3_custom.jxl "{'epf': 3, 'sharp': [0, 0.1, 0.3, 0.5, 0.7, 0.8, 0.9, 1.2], 'weight': [30, 6, 4, 0.4, 0.5], 'sigma': [0.6, 1.1, 5.0, 0.5]}"
py -3 patch_lf.py vardct_xyb_epf.jxl vardct_xyb_epf_sharp0.jxl "{'epf': 1, 'sharp': [0, 0, 0, 0, 0, 0, 0, 0]}"
py -3 patch_lf.py vardct_xyb_epf.jxl vardct_xyb_epf_quant_mul0.jxl "{'epf': 1, 'sigma': [0.0, 0.9, 6.5, 0.6666666666666666]}"
py -3 patch_lf.py xyb_modular_epf2.jxl xyb_modular_epf_sigma0.jxl "{'epf': 2, 'sigma_modular': 0.0}"
py -3 patch_lf.py xyb_modular_epf2.jxl xyb_modular_epf_sigma_neg.jxl "{'epf': 2, 'sigma_modular': -1.0}"
py -3 patch_lf.py xyb_modular_epf2.jxl xyb_modular_epf_sigma_tiny.jxl "{'epf': 2, 'sigma_modular': 5.96e-08}"
djxl vardct_xyb_epf.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf.npy
djxl vardct_xyb_epf2.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf2.npy
djxl vardct_xyb_epf3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf3.npy
djxl vardct_xyb_epf1_d3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf1_d3.npy
djxl vardct_xyb_epf2_d3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf2_d3.npy
djxl vardct_xyb_epf3_d3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf3_d3.npy
djxl vardct_xyb_epf3_300x200_d3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf3_300x200_d3.npy
djxl vardct_xyb_epf3_600x400_d3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf3_600x400_d3.npy
djxl vardct_xyb_epf3_13x37_d3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf3_13x37_d3.npy
djxl vardct_xyb_epf3_custom.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf3_custom.npy
djxl vardct_xyb_epf_sharp0.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf_sharp0.npy
djxl vardct_xyb_epf_quant_mul0.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_epf_quant_mul0.npy
djxl xyb_modular_epf2.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_epf2.npy
djxl xyb_modular_epf_sigma_tiny.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_epf_sigma_tiny.npy
```

- `cjxl` v0.12.0 never writes the custom loop-filter fields, so `patch_lf.py` rewrites the loop-filter bundle of a bare codestream's frame header and copies the rest; it re-aligns the TOC. `lfhdr.py` is the header parser it uses; run on its own, it prints a file's headers, with the loop-filter fields.
- At `-e 2`, `cjxl` codes the same coefficients for every `--epf`, so the files of one image and distance differ only in their frame header. Every block is DCT8 and has EPF sharpness 4.
- The zero-flush fields are read, but libjxl's EPF never uses them.
- Each test records how far each reference is from the same file decoded by `djxl` with `epf_iters` patched to 0. Measured on x64 against `djxl` with AVX2, the worst channel RMSE is at most 1.6e-6 and the peak error at most 7.8e-5 (`vardct_xyb_epf3_600x400_d3`). `JxlEpfTests` records the error of each file.

#### How the Modular and both-filter files were made

| File | Why it is here | Reference |
|---|---|---|
| `vardct_xyb_gab_epf1.jxl` | The 64 x 64 image at `cjxl -e 2 --gaborish=1 --epf=1 -d 1`: both filters in one VarDCT frame. At `-d 1` EPF barely touches this image (turning it off changes the output by 3.2e-6), so the next file checks EPF after Gaborish. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gab_epf1.npy` |
| `vardct_xyb_gab_epf3_300x200_d3.jxl` | The 300 x 200 image at `-e 2 --gaborish=1 --epf=3 -d 3`: Gaborish and all three EPF passes, two groups, and a width that is not a multiple of 8. | `External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gab_epf3_300x200_d3.npy` |
| `xyb_modular_gab_epf3.jxl` | The 300 x 200 image as lossy Modular with XYB, `-m 1 -d 2 --gaborish=1 --epf=3`: both filters on a Modular frame, with `epf_sigma_for_modular` 2.0. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_gab_epf3.npy` |
| `xyb_modular_gab_epf1_600x400.jxl` | The 600 x 400 image at `-m 1 -d 1 --gaborish=1 --epf=1`: both filters across several Modular groups. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_gab_epf1_600x400.npy` |
| `xyb_modular_epf2_custom.jxl` | `xyb_modular_epf2.jxl` with custom EPF fields: channel scales `(30, 6, 4)`, zero-flush `(0.4, 0.5)`, pass 0 scale 1.1, pass 2 scale 5.0, border SAD multiplier 0.5, and `epf_sigma_for_modular` 1.5. | `External/ReferenceOutput/JxlDecoderTests/xyb_modular_epf2_custom.npy` |
| `modular_grey_gab_epf3.jxl` | The 300 x 200 grey image as lossy Modular **without** XYB (`--disable_perceptual_optimizations`), `-m 1 -d 2 --gaborish=1 --epf=3`: the layout of the conformance file `grayscale_public_university`. libjxl copies the grey channel into three channels and filters all three. The output takes the first. | `External/ReferenceOutput/JxlDecoderTests/modular_grey_gab_epf3.npy`, one channel |
| `modular_grey_gab_epf3_custom.jxl` | `modular_grey_gab_epf3.jxl` with custom Gaborish weights (x 0.2 and 0.05, y 0.08 and 0.03, b 0.15 and -0.02) and `epf_sigma_for_modular` 20, as `grayscale_public_university` has. The three channels then differ after Gaborish, and EPF sums its distances over all three, so a decoder that filtered the one grey plane alone fails. | `External/ReferenceOutput/JxlDecoderTests/modular_grey_gab_epf3_custom.npy`, one channel |

```sh
py -3 make_vardct_xyb.py
cjxl vardct_xyb_64_source.ppm vardct_xyb_gab_epf1.jxl -e 2 --gaborish=1 --epf=1 -d 1
cjxl vardct_xyb_300x200_source.ppm vardct_xyb_gab_epf3_300x200_d3.jxl -e 2 --gaborish=1 --epf=3 -d 3
cjxl vardct_xyb_300x200_source.ppm xyb_modular_gab_epf3.jxl -m 1 -d 2 --gaborish=1 --epf=3
cjxl vardct_xyb_600x400_source.ppm xyb_modular_gab_epf1_600x400.jxl -m 1 -d 1 --gaborish=1 --epf=1
cjxl vardct_xyb_grey_source.pgm modular_grey_gab_epf3.jxl -m 1 -d 2 --gaborish=1 --epf=3 --disable_perceptual_optimizations
py -3 patch_lf.py modular_grey_gab_epf3.jxl modular_grey_gab_epf3_custom.jxl "{'gab': True, 'gab_custom': [0.2, 0.05, 0.08, 0.03, 0.15, -0.02], 'epf': 3, 'sigma_modular': 20.0}"
py -3 patch_lf.py xyb_modular_epf2.jxl xyb_modular_epf2_custom.jxl "{'epf': 2, 'weight': [30, 6, 4, 0.4, 0.5], 'sigma': [1.1, 5.0, 0.5], 'sigma_modular': 1.5}"
djxl vardct_xyb_gab_epf1.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gab_epf1.npy
djxl vardct_xyb_gab_epf3_300x200_d3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_gab_epf3_300x200_d3.npy
djxl xyb_modular_gab_epf3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_gab_epf3.npy
djxl xyb_modular_gab_epf1_600x400.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_gab_epf1_600x400.npy
djxl xyb_modular_epf2_custom.jxl ../../../External/ReferenceOutput/JxlDecoderTests/xyb_modular_epf2_custom.npy
djxl modular_grey_gab_epf3.jxl ../../../External/ReferenceOutput/JxlDecoderTests/modular_grey_gab_epf3.npy
djxl modular_grey_gab_epf3_custom.jxl ../../../External/ReferenceOutput/JxlDecoderTests/modular_grey_gab_epf3_custom.npy
```

- `cjxl -m 1 --gaborish=1` forces Gaborish on a Modular frame, and `--epf=N` is used as given. So `cjxl` v0.12.0 writes lossy Modular files with either filter alone (`xyb_modular_gaborish.jxl`, `xyb_modular_epf2.jxl`) or with both. It sets `epf_sigma_for_modular` to the distance, and to at least 1.
- Without `--disable_perceptual_optimizations`, `cjxl -m` codes a grey image in XYB, with three planes.
- `JxlLoopFilterTests` records, for each file, how far its reference is from the same file decoded by `djxl` with a filter patched off by `patch_lf.py`. Each filter of each file moves the output by more than the tolerance, except EPF in `vardct_xyb_gab_epf1` (3.2e-6), EPF in `xyb_modular_gab_epf1_600x400` (peak 5.0e-2, RMSE 3.0e-4: above the RMSE tolerance only) and EPF in `modular_grey_gab_epf3` (peak 1.9e-3, RMSE 1.4e-4: above the RMSE tolerance only).
- `modular_grey_gab_epf3_custom.jxl` was checked against a decoder that keeps the three grey channels equal after each filter, as filtering one plane would: that decoder fails it by an RMSE of 6.1e-3. With the default weights the three channels stay equal, so `modular_grey_gab_epf3.jxl` cannot tell the two apart.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE is at most 1.3e-6 and the peak error at most 4.6e-5 (`vardct_xyb_gab_epf3_300x200_d3`). `JxlLoopFilterTests` records the error of each file. `Image.Load<Rgb24>` is within 0.50 of one 8-bit step of the clamped reference.

#### How the upsampling files were made

Frames coded at a lower resolution and upsampled on decode (D10b). Each reference is `External/ReferenceOutput/JxlDecoderTests/<name>.npy`. `JxlUpsamplingTests` checks them.

| File | Why it is here |
|---|---|
| `upsampling_2x_xyb.jxl`, `upsampling_4x_xyb.jxl`, `upsampling_8x_xyb.jxl` | A 67 x 45 crop of `Png/bike-small.png`, lossy VarDCT with XYB, Gaborish and EPF, upsampled 2x, 4x and 8x with the default weights. The frames are coded at 34 x 23, 17 x 12 and 9 x 6: odd sizes, which the upsampling rounds back down. |
| `upsampling_2x_xyb_nolf.jxl` | The same at 2x with no loop filters. |
| `upsampling_2x_lossless.jxl`, `upsampling_4x_lossless.jxl`, `upsampling_8x_lossless.jxl` | The same crop as lossless Modular: no XYB and no loop filters, so the upsampling stage alone makes the difference from the coded pixels. |
| `upsampling_4x_nn_lossless.jxl` | A 37 x 21 crop, lossless Modular, with custom 4x weights in the image header that pick the nearest pixel. Every 4 x 4 block of the 148 x 84 output is one coded pixel, so `upsampling_4x_nn_lossless.png` (the source) is a bit-exact reference too. |
| `upsampling_2x_custom.jxl`, `upsampling_4x_custom.jxl`, `upsampling_8x_custom.jxl` | The 37 x 21 crop, lossy VarDCT with XYB, with custom "pixel dots" weights for 2x, 4x and 8x in the image header (custom weights mask 1, 2 and 4). |
| `upsampling_2x_alpha_late.jxl` | The 67 x 45 crop with its alpha, upsampled 2x, the alpha too. Every extra channel has the frame's upsampling, so the alpha is upsampled with the colour, after the patches ("late"). |
| `upsampling_2x_alpha_4x.jxl` | The same with the alpha upsampled 4x: the alpha has its own stage, before the patches ("early"). |
| `upsampling_4x_alpha_8x.jxl` | The same at 4x, with the alpha at 8x: coded 17 x 12, alpha 9 x 6. |
| `upsampling_1x_alpha_2x.jxl` | A 288 x 40 crop with alpha: the colour is not upsampled, and the alpha is upsampled 2x. Two groups, so the alpha's group rectangles are half the colour's. |

```sh
magick ../../Png/bike-small.png -alpha off -crop 67x45+100+60 +repage upsampling_rgb_source.png
magick ../../Png/bike-small.png -crop 67x45+100+60 +repage upsampling_rgba_source.png
magick ../../Png/bike-small.png -crop 288x40+0+60 +repage upsampling_rgba_wide_source.png
magick ../../Png/bike-small.png -alpha off -crop 37x21+120+70 +repage upsampling_small_source.png
cjxl upsampling_rgb_source.png upsampling_2x_xyb.jxl -d 1 --resampling=2
cjxl upsampling_rgb_source.png upsampling_4x_xyb.jxl -d 1 --resampling=4
cjxl upsampling_rgb_source.png upsampling_8x_xyb.jxl -d 1 --resampling=8
cjxl upsampling_rgb_source.png upsampling_2x_xyb_nolf.jxl -d 1 --resampling=2 --gaborish=0 --epf=0
cjxl upsampling_rgb_source.png upsampling_2x_lossless.jxl -d 0 --resampling=2
cjxl upsampling_rgb_source.png upsampling_4x_lossless.jxl -d 0 --resampling=4
cjxl upsampling_rgb_source.png upsampling_8x_lossless.jxl -d 0 --resampling=8
cjxl upsampling_small_source.png upsampling_4x_nn_lossless.jxl -d 0 --resampling=4 --already_downsampled --upsampling_mode=0
cjxl upsampling_small_source.png upsampling_2x_custom.jxl -d 1 --resampling=2 --already_downsampled --upsampling_mode=1
cjxl upsampling_small_source.png upsampling_4x_custom.jxl -d 1 --resampling=4 --already_downsampled --upsampling_mode=1
cjxl upsampling_small_source.png upsampling_8x_custom.jxl -d 1 --resampling=8 --already_downsampled --upsampling_mode=1
cjxl upsampling_rgba_source.png upsampling_2x_alpha_late.jxl -d 1 --resampling=2 --ec_resampling=2
cjxl upsampling_rgba_source.png upsampling_2x_alpha_4x.jxl -d 1 --resampling=2 --ec_resampling=4
cjxl upsampling_rgba_source.png upsampling_4x_alpha_8x.jxl -d 1 --resampling=4 --ec_resampling=8
cjxl upsampling_rgba_wide_source.png upsampling_1x_alpha_2x.jxl -d 1 --resampling=1 --ec_resampling=2
for f in upsampling_*.jxl; do djxl $f ../../../External/ReferenceOutput/JxlDecoderTests/${f%.jxl}.npy; done
cp upsampling_small_source.png ../../../External/ReferenceOutput/JxlDecoderTests/upsampling_4x_nn_lossless.png
```

- ImageMagick 7.1.2 made the crops. Only the 37 x 21 crop is committed, as the nearest-neighbour reference; the commands make the others again.
- `cjxl` writes custom weights only with `--already_downsampled`: it then codes the input as it is and sets `--upsampling_mode` (0 nearest neighbour, 1 "pixel dots") in the image header. Without it, `cjxl` downsamples with the default weights and ignores `--upsampling_mode`.
- The upsampling stage clamps each output pixel to the smallest and largest of the 5 x 5 input pixels it is made from. A decoder without the clamp fails 13 of the 14 `djxl` comparisons, all but `upsampling_2x_custom`.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE and the peak error are 5.9e-7 and 3.5e-6 (`upsampling_2x_xyb`), 4.4e-7 and 3.1e-6 (`upsampling_4x_xyb`), 5.4e-7 and 3.3e-6 (`upsampling_8x_xyb`), 5.0e-7 and 5.3e-6 (`upsampling_2x_xyb_nolf`), 1.9e-8 and 1.2e-7 (`upsampling_2x_lossless`), 1.8e-8 and 1.2e-7 (`upsampling_4x_lossless`, `upsampling_8x_lossless`), 0 and 0 (`upsampling_4x_nn_lossless`), 5.2e-7 and 2.9e-6 (`upsampling_2x_custom`), 3.9e-7 and 2.9e-6 (`upsampling_4x_custom`), 4.2e-7 and 2.9e-6 (`upsampling_8x_custom`), 5.7e-7 and 3.6e-6 (`upsampling_2x_alpha_late`), 5.9e-7 and 3.5e-6 (`upsampling_2x_alpha_4x`), 4.4e-7 and 3.1e-6 (`upsampling_4x_alpha_8x`) and 3.7e-7 and 8.9e-6 (`upsampling_1x_alpha_2x`). libjxl fuses the stage's multiplies and adds on AVX2, and this port does not (ADR 0004). `Image.Load<Rgba32>` is within 0.50 of one 8-bit step of the clamped reference.

#### How `twelve_bit` was made

```sh
py -3 make_twelve_bit.py
cjxl twelve_bit_source.png twelve_bit.jxl -d 0 --override_bitdepth=12
djxl twelve_bit.jxl ../../../External/ReferenceOutput/JxlDecoderTests/twelve_bit.png
```

- `make_twelve_bit.py` writes `twelve_bit_source.png`, a 16-bit PNG whose samples are 12-bit values scaled to 16 bits, with an `sBIT` chunk of 12. The source PNG is not committed; the script makes it again.
- `--override_bitdepth=12` stores 12 bits per sample, for alpha too; `jxlinfo` reports "12-bit RGB+Alpha".

#### How `jpeg_rgb` was made

```sh
cjxl ../../Jpg/baseline/jpeg-rgb.jpg jpeg_rgb.jxl
djxl jpeg_rgb.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_rgb.npy
```

- Given a JPEG, `cjxl` transcodes it losslessly by default (`--lossless_jpeg=1`), at effort 7. It writes a container with a `jbrd` box, which holds what is needed to rebuild the JPEG, between two `jxlp` boxes.
- The frame is VarDCT with no colour transform, because the JPEG's components are R, G and B. Its DC quantization factors are all 1/255, and its DCT8 quantization table is raw: before D10d, decoding it threw `NotSupportedException` ("RAW quantization tables") in the AC global section.
- `djxl` decodes the frame to pixels; the `jbrd` box only matters when rebuilding the JPEG, which this decoder does not do.
- The JPEG conformance vectors allow an RMSE of 1e-5, ten times less than the general lossy rule, so `JxlRawQuantTableTests` holds this file to that too. Measured on x64 against `djxl` with AVX2, the worst channel RMSE is 8.4e-8 and the peak error 2.0e-6. `Image.Load<Rgb24>` is within one 8-bit step of the clamped reference.

#### How the YCbCr files were made

| File | Why it is here | Reference |
|---|---|---|
| `modular_ycbcr.jxl` | A 67 x 45 8-bit Modular frame with the YCbCr colour transform, 4:4:4, written by `jxl_from_tree` from `modular_ycbcr.tree`. Cb, Y and Cr each vary across the image, so it checks the YCbCr stage (D10c) on its own, with no VarDCT and no chroma upsampling. | `External/ReferenceOutput/JxlDecoderTests/modular_ycbcr.npy` |
| `modular_ycbcr_alpha.jxl` | The same kind of frame from `modular_ycbcr_alpha.tree`, 150 x 70 with alpha and 128 x 128 groups (`GroupShift 0`): two groups, and an extra channel that the YCbCr stage leaves alone. | `External/ReferenceOutput/JxlDecoderTests/modular_ycbcr_alpha.npy` |

```sh
jxl_from_tree modular_ycbcr.tree modular_ycbcr.jxl
jxl_from_tree modular_ycbcr_alpha.tree modular_ycbcr_alpha.jxl
djxl modular_ycbcr.jxl ../../../External/ReferenceOutput/JxlDecoderTests/modular_ycbcr.npy
djxl modular_ycbcr_alpha.jxl ../../../External/ReferenceOutput/JxlDecoderTests/modular_ycbcr_alpha.npy
```

- The `CbYCr` token makes `jxl_from_tree` write a YCbCr frame, always 4:4:4. `cjxl` never writes Modular YCbCr: its YCbCr frames are JPEG transcodes, which are VarDCT.
- The trees predict every sample exactly, so the files are 33 and 50 bytes. Channels 0, 1 and 2 are Cb, Y and Cr, and channel 3 is alpha. `Alpha` must come after `Width` and `Height` in a tree, or `jxl_from_tree` fails.
- Cb and Cr are signed, so some samples convert to RGB below 0 or above 1. The planes are not clamped; `Image<TPixel>` clamps them.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE is 1.6e-8 and the peak error 1.2e-7. `Image.Load<Rgb24>` is within one 8-bit step of the clamped reference.

#### How the JPEG transcodes were made

| File | Why it is here | Reference |
|---|---|---|
| `jpeg_444.jxl` | `cjxl`'s lossless transcode of `jpeg_444_source.jpg`, a 67 x 45 crop of `Png/bike-small.png` saved as a 4:4:4 JPEG. A VarDCT YCbCr frame with a raw DCT8 table and the skip-adaptive-DC-smoothing flag. 67 x 45 is not a multiple of a block. | `External/ReferenceOutput/JxlDecoderTests/jpeg_444.npy` |
| `jpeg_420.jxl`, `jpeg_422.jxl`, `jpeg_440.jxl` | The same crop as a 4:2:0, 4:2:2 and 4:4:0 JPEG: Cb and Cr are subsampled both ways, across, and down. They check the chroma-upsampling stage (D10e), and D8's subsampled DC, AC metadata and group decode. 67 x 45 is not a multiple of the 16 pixels of a subsampled block either. | `External/ReferenceOutput/JxlDecoderTests/jpeg_420.npy`, `jpeg_422.npy`, `jpeg_440.npy` |
| `jpeg_grey.jxl` | The same crop as a grey JPEG. The image is grey, and its frame is YCbCr 4:4:4 with three planes; the output is R. `Image.Load` gives `L8`. | `External/ReferenceOutput/JxlDecoderTests/jpeg_grey.npy`, one channel |
| `jpeg_420_groups.jxl` | All of `Png/bike-small.png`, 288 x 163, as a 4:2:0 JPEG: two groups, so the chroma upsampling reads across a group edge. | `External/ReferenceOutput/JxlDecoderTests/jpeg_420_groups.npy` |
| `jpeg_mixed.jxl` | The transcode of the repo's `Jpg/baseline/jpeg422.jpg`, 200 x 200. `cjxl` writes it in a "mixed" mode: Y is subsampled down, and Cb and Cr are not. So the chroma-upsampling stage runs on Y. | `External/ReferenceOutput/JxlDecoderTests/jpeg_mixed.npy` |
| `jpeg_444_smoothing.jxl` | The 4:4:4 transcode of `jpeg_444_smoothing_source.jpg`, a 67 x 45 gradient, with the skip-adaptive-DC-smoothing flag cleared by `clear_skip_smoothing.py`, so that adaptive DC smoothing runs on a YCbCr frame. A bare codestream. | `External/ReferenceOutput/JxlDecoderTests/jpeg_444_smoothing.npy` |

```sh
magick ../../Png/bike-small.png -alpha off -crop 67x45+100+60 +repage odd67x45.png
magick odd67x45.png -quality 90 -sampling-factor 1x1 jpeg_444_source.jpg
magick odd67x45.png -quality 90 -sampling-factor 2x2 jpeg_420_source.jpg
magick odd67x45.png -quality 90 -sampling-factor 2x1 jpeg_422_source.jpg
magick odd67x45.png -quality 90 -sampling-factor 1x2 jpeg_440_source.jpg
magick odd67x45.png -quality 90 -colorspace Gray -type Grayscale jpeg_grey_source.jpg
magick ../../Png/bike-small.png -alpha off -quality 90 -sampling-factor 2x2 jpeg_420_groups_source.jpg
magick -size 67x45 gradient:'#305070'-'#a0b0c0' -quality 90 -sampling-factor 1x1 jpeg_444_smoothing_source.jpg
cjxl jpeg_444_source.jpg jpeg_444.jxl
cjxl jpeg_420_source.jpg jpeg_420.jxl
cjxl jpeg_422_source.jpg jpeg_422.jxl
cjxl jpeg_440_source.jpg jpeg_440.jxl
cjxl jpeg_grey_source.jpg jpeg_grey.jxl
cjxl jpeg_420_groups_source.jpg jpeg_420_groups.jxl
cjxl ../../Jpg/baseline/jpeg422.jpg jpeg_mixed.jxl
cjxl jpeg_444_smoothing_source.jpg jpeg_444_smoothing_flagged.jxl
py -3 clear_skip_smoothing.py jpeg_444_smoothing_flagged.jxl jpeg_444_smoothing.jxl
djxl jpeg_444.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_444.npy
djxl jpeg_420.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_420.npy
djxl jpeg_422.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_422.npy
djxl jpeg_440.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_440.npy
djxl jpeg_grey.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_grey.npy
djxl jpeg_420_groups.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_420_groups.npy
djxl jpeg_mixed.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_mixed.npy
djxl jpeg_444_smoothing.jxl ../../../External/ReferenceOutput/JxlDecoderTests/jpeg_444_smoothing.npy
```

- The source JPEGs were made with ImageMagick 7.1.2-31 and are committed, as another version may write other bytes. `odd67x45.png` and `jpeg_444_smoothing_flagged.jxl` are not committed.
- Given a JPEG, `cjxl` transcodes it losslessly by default, into a container with a `jbrd` box. Every transcode from `cjxl` v0.12.0 sets the skip-adaptive-DC-smoothing flag, 4:4:4 included. libjxl ef67fde2, which this decoder ports, would not set it for 4:4:4, so newer files run the smoothing on YCbCr. `clear_skip_smoothing.py` clears it: the flags are a U64 in the frame header, 128 takes 10 bits and 0 takes 2, and every other bit stays. The TOC starts on a byte boundary, so the sections are copied as they are. It writes a bare codestream, without the `jbrd` box.
- On the bike crop the smoothing changes nothing, as the DC steps between blocks are too large. On the gradient it moves `djxl`'s output by an RMSE of 7.4e-4, so a decoder that skipped it would fail.
- `djxl` v0.12.0 rejects a subsampled VarDCT frame without the flag ("Non-444 chroma subsampling is not allowed when adaptive DC smoothing is enabled"). libjxl ef67fde2 dropped that check, and this decoder decodes such a frame, so no subsampled file here clears the flag.
- The JPEG conformance vectors allow an RMSE of 1e-5, ten times less than the general lossy rule, so `JxlChromaSubsamplingTests` holds these files to that too. Measured on x64 against `djxl` with AVX2, the worst channel RMSE and the peak error are 3.1e-7 and 2.1e-6 (`jpeg_444`), 2.9e-7 and 2.1e-6 (`jpeg_420`), 2.9e-7 and 2.2e-6 (`jpeg_422`), 3.0e-7 and 2.1e-6 (`jpeg_440`), 2.6e-7 and 2.0e-6 (`jpeg_grey`), 2.7e-7 and 2.8e-6 (`jpeg_420_groups`), 9.2e-8 and 4.8e-7 (`jpeg_mixed`), and 4.2e-8 and 1.2e-7 (`jpeg_444_smoothing`). `Image.Load` is within one 8-bit step of the clamped reference.

#### How the noise files were made

Lossy VarDCT frames with the noise flag (D12c), which `cjxl` sets with `--photon_noise_iso`. `JxlNoiseTests` checks them.

| File | Why it is here | Reference |
|---|---|---|
| `noise_resampling_2x.jxl` | A 540 x 280 8-bit RGB image of gradients, XYB, coded at 270 x 140 and upsampled 2x, with photon noise at ISO 3200. The noise is made at the upsampled size: each of the frame's two groups covers 2 x 2 tiles of 256 x 256 pixels, each tile with a generator of its own, and the tiles of the second group are cut at the right and bottom edges. | `External/ReferenceOutput/JxlDecoderTests/noise_resampling_2x.npy` |
| `noise_animation.jxl` | A 280 x 80 8-bit RGB animation of four frames, XYB, with photon noise at ISO 6400. Its second frame, a 120 x 50 rectangle at (10, 10), has no duration, so it is not shown; the third frame, a 120 x 50 rectangle at (150, 25), does not cover it. The three shown frames and the hidden one seed their noise with different frame counters. | `External/ReferenceOutput/JxlDecoderTests/noise_animation.npy` |
| `vardct_grey_noise.jxl` | A 200 x 120 8-bit grey image, sRGB, not XYB (`--disable_perceptual_optimizations`), with photon noise at ISO 3200, 6840 bytes. Its VarDCT frame has three decoded colour planes that differ by their quantization, and the add-noise stage takes the noise strength from the first two, so the decoder must keep the second plane up to the noise. | `External/ReferenceOutput/JxlDecoderTests/vardct_grey_noise.npy` |

```sh
py -3 make_noise.py
cjxl noise_source.ppm noise_resampling_2x.jxl -d 1 --resampling=2 --photon_noise_iso=3200
cjxl noise_animation_source.png noise_animation.jxl -d 1 --photon_noise_iso=6400
cjxl noise_grey_source.pgm vardct_grey_noise.jxl -d 1 --photon_noise_iso=3200 --disable_perceptual_optimizations
djxl noise_resampling_2x.jxl ../../../External/ReferenceOutput/JxlDecoderTests/noise_resampling_2x.npy
djxl noise_animation.jxl ../../../External/ReferenceOutput/JxlDecoderTests/noise_animation.npy
djxl vardct_grey_noise.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_grey_noise.npy
```

- `make_noise.py` writes `noise_source.ppm`, `noise_grey_source.pgm` and the APNG `noise_animation_source.png`. None is committed; the script makes them again.
- `--disable_perceptual_optimizations` makes `cjxl` keep the original colour space (`uses_original_profile`), so the grey image is not XYB, and `jxlinfo` reports "(possibly) lossless, 8-bit Grayscale". `djxl` writes one channel.
- `vardct_grey_noise`: a decoder that copies the first colour plane into the other two for the noise, as this one did before the D12 review, misses `djxl` by an RMSE of 2.5e-5 (peak 2.4e-4). That is within the lossy threshold, so `JxlNoiseTests` holds the file to an RMSE of 4e-6. Measured on x64 against `djxl` with AVX2: 1.2e-7, peak 1.0e-6; `Image.Load<Rgb24>` is within 0.50 of one 8-bit step of the clamped reference.
- `jxlinfo -v noise_animation.jxl` lists the second frame as a "Layer" with a duration of 0. `djxl` writes the three shown frames to the `.npy`, coalesced onto the full canvas.
- The noise comes from libjxl's `Xorshift128Plus`, seeded by the counts of shown and hidden frames and by the position of each tile, so a decoder that seeds a tile wrongly fails the comparison. A decoder that seeds the hidden frame's noise as a shown frame's misses `noise_animation`'s second frame by an RMSE of 9.0e-4; one that seeds every tile of a group with the group's position misses `noise_resampling_2x`.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE and the peak error are 1.4e-6 and 4.2e-5 (`noise_resampling_2x`) and, in the worst frame, 1.5e-6 and 4.1e-5 (`noise_animation`). libjxl fuses the multiplies and adds of the noise stages on AVX2, and this port does not (ADR 0004). `Image.Load<Rgb24>` is within 0.50 of one 8-bit step of the clamped reference.

#### How the progressive-pass files were made

Frames of more than one pass (D13b), from `Png/Bike.png` (582 x 453, 3 x 2 groups). Only the two `-p` files have a permuted TOC, and only `vardct_progressive` has a DC frame. `JxlProgressivePassesTests` checks them.

| File | Why it is here | Reference |
|---|---|---|
| `vardct_progressive_ac.jxl` | Lossy VarDCT, XYB, with `--progressive_ac`: three passes, each with its own coefficient orders and histograms, all with a shift of 0, and downsampling targets 4 and 2 after passes 0 and 1. `--progressive_dc=0` keeps the DC in the frame, so there is no DC frame. | `External/ReferenceOutput/JxlDecoderTests/vardct_progressive_ac.npy` |
| `vardct_qprogressive_ac.jxl` | The same with `--qprogressive_ac`: two passes, the first with a coefficient shift of 1. | `External/ReferenceOutput/JxlDecoderTests/vardct_qprogressive_ac.npy` |
| `modular_progressive_ac.jxl` | Lossless Modular with `--progressive_ac`: two passes. In each group, the first pass decodes the squeezed channels with a shift of 1 or 2, and the second pass those with a shift of 0; the smaller channels come in the global and DC sections. Unlike `cjxl -d 0 -p`, its TOC is not permuted. | `External/ReferenceOutput/JxlDecoderTests/modular_progressive_ac.npy`; also `Png/Bike.png` itself |
| `modular_progressive.jxl` | Lossless Modular with `-p`: the same two passes, with the groups stored centre first, so the TOC is permuted (D13a). | `External/ReferenceOutput/JxlDecoderTests/modular_progressive.npy`; also `Png/Bike.png` itself |
| `vardct_progressive.jxl` | Lossy VarDCT, XYB, with `-p` (D13d), 48,244 bytes: a Modular DC frame at level 1 (D13c), then the VarDCT frame that uses it, in three passes with shifts of 0. Both frames store their sections centre first, so both TOCs are permuted. It combines the three D13 features, as the `progressive` conformance vector does. | `External/ReferenceOutput/JxlDecoderTests/vardct_progressive.npy` |

```sh
cjxl ../../Png/Bike.png vardct_progressive_ac.jxl -d 1 --progressive_ac --progressive_dc=0
cjxl ../../Png/Bike.png vardct_qprogressive_ac.jxl -d 1 --qprogressive_ac --progressive_dc=0
cjxl ../../Png/Bike.png modular_progressive_ac.jxl -d 0 --progressive_ac
cjxl ../../Png/Bike.png modular_progressive.jxl -d 0 -p
cjxl ../../Png/Bike.png vardct_progressive.jxl -d 1 -p
djxl vardct_progressive_ac.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_progressive_ac.npy
djxl vardct_qprogressive_ac.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_qprogressive_ac.npy
djxl modular_progressive_ac.jxl ../../../External/ReferenceOutput/JxlDecoderTests/modular_progressive_ac.npy
djxl modular_progressive.jxl ../../../External/ReferenceOutput/JxlDecoderTests/modular_progressive.npy
djxl vardct_progressive.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_progressive.npy
```

- The two VarDCT files split the same quantized coefficients into passes in different ways, so `djxl` gives the same output for both: the two `.npy` files are identical.
- A decoder that ignores the first pass's shift misses `vardct_qprogressive_ac` by an RMSE of 0.054. One that takes the first pass's coefficient orders for every pass misses `vardct_progressive_ac` by 0.091 and `vardct_qprogressive_ac` by 0.026. One that gives every Modular pass the first pass's downsampling bracket fails the ANS final-state check on `modular_progressive_ac`.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE and the peak error are 1.0e-6 and 1.2e-5 for both `--progressive_ac` VarDCT files, and 9.7e-7 and 1.7e-5 for `vardct_progressive`. `Image.Load<Rgb24>` is within 0.501 of one 8-bit step of the clamped reference, and gives one frame for `vardct_progressive`: the DC frame is not shown. `modular_progressive_ac` and `modular_progressive` match exactly.
- A decoder that reads the sections of `vardct_progressive` in their stored order instead of through the permutation throws "Invalid AC".
- `cjxl -d 0 -p --group_order=0` writes the same bytes as `cjxl -d 0 --progressive_ac`: on a lossless file, `-p` adds only the centre-first group order to the passes.

#### How the permuted-TOC file was made

`cjxl --group_order=1` stores the groups centre first, so the frame's TOC starts with a permutation (D13a). `JxlPermutedTocTests` checks the file.

| File | Why it is here | Reference |
|---|---|---|
| `group_order_centre.jxl` | `Png/Bike.png`, 582 x 453 8-bit RGB, at `cjxl -d 1 --group_order=1` (default effort), 44,849 bytes: one VarDCT frame of 3 x 2 groups, so nine sections, stored in a permuted order. | `External/ReferenceOutput/JxlDecoderTests/group_order_centre.npy` |

```sh
cjxl ../../Png/Bike.png group_order_centre.jxl -d 1 --group_order=1
djxl group_order_centre.jxl ../../../External/ReferenceOutput/JxlDecoderTests/group_order_centre.npy
```

- The TOC, read from the frame header (`CentreFirst_IsOneVarDctFrameWithAPermutedToc`): the permuted bit is set, and the permutation of the nine sections is not the identity.
- `cjxl -d 1` of the same image without `--group_order=1` gives a file 6 bytes smaller whose `djxl` output is byte-identical: the group order changes only where each section is stored.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE is 1.0e-6 and the peak error 1.2e-5.

#### How the DC-frame files were made

Lossy VarDCT frames that take their DC from a DC frame (D13c), which `cjxl` writes with `--progressive_dc`. `JxlDcFrameTests` checks them. Neither file permutes its TOC or splits a frame into passes.

| File | Why it is here | Reference |
|---|---|---|
| `progressive_dc1.jxl` | `Png/Bike.png`, 582 x 453 8-bit RGB, at `-d 1 --progressive_dc=1`: a Modular DC frame at level 1 (73 x 57), then the VarDCT frame (3 x 2 groups) that uses it. | `External/ReferenceOutput/JxlDecoderTests/progressive_dc1.npy` |
| `progressive_dc2.jxl` | The same image at `-d 1 --progressive_dc=2`: a Modular DC frame at level 2 (10 x 8), a VarDCT DC frame at level 1 that uses it, then the VarDCT frame that uses that. | `External/ReferenceOutput/JxlDecoderTests/progressive_dc2.npy` |

```sh
cjxl ../../Png/Bike.png progressive_dc1.jxl -d 1 --progressive_dc=1
cjxl ../../Png/Bike.png progressive_dc2.jxl -d 1 --progressive_dc=2
djxl progressive_dc1.jxl ../../../External/ReferenceOutput/JxlDecoderTests/progressive_dc1.npy
djxl progressive_dc2.jxl ../../../External/ReferenceOutput/JxlDecoderTests/progressive_dc2.npy
djxl vardct_xyb_dc_frame.jxl ../../../External/ReferenceOutput/JxlDecoderTests/vardct_xyb_dc_frame.npy
```

- `cjxl` codes the smallest DC frame as Modular and any larger one as VarDCT in its max-error mode (`enc_cache.cc`), so `progressive_dc2` decodes a VarDCT DC frame from a DC frame.
- The DC frames are not shown: `djxl` writes one frame, and so does `Image.Load`.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE and the peak error are 9.7e-7 and 1.7e-5 (`progressive_dc1`), 1.0e-6 and 1.2e-5 (`progressive_dc2`), and 9.1e-7 and 1.2e-5 (`vardct_xyb_dc_frame`). `Image.Load<Rgb24>` is within 0.502 of one 8-bit step of the clamped reference.
- A decoder that leaves the DC at zero instead of taking it from the DC frame misses both files by an RMSE of 0.59. One that does so only for the level-1 DC frame of `progressive_dc2` misses that file by 0.55.

#### How the grey YCbCr files were made

Hand-built codestreams of grey YCbCr frames that need three colour planes before their colour transform (D14b). `jxl_from_tree` cannot write a grey image, a save before the colour transform or patches. So `JxlGreyYCbCrTests.Build` builds the files with `JxlTestLayers`, from these parts:

- the image header and frame section of `greyscale.jxl` (64 x 64 8-bit grey) or `greyscale_alpha.jxl` (64 x 64 16-bit grey and alpha);
- the `ColourA` section of `JxlTestLayers`, which codes Cb = 200, Y = 100, Cr = 50 and alpha 128 in a YCbCr frame.

`JxlGreyYCbCrTests.CommittedFile_IsTheHandBuiltCodestream` checks that each file holds the bytes that `Build` writes. It also writes them to `tests/Images/ActualOutput/<target framework>/Jxl/JxlGreyYCbCrTests/` (for example `net10.0`), from where they were copied.

| File | Why it is here | Reference |
|---|---|---|
| `grey_ycbcr_saved_before_ct.jxl` | A reference-only grey YCbCr frame saved before its colour transform in slot 1, then the grey frame of `greyscale.jxl` with two patches from that slot, one added and one replacing. libjxl's slot keeps Cb, Y and Cr, and a grey frame's patches take channel 0, Cb. | `External/ReferenceOutput/JxlDecoderTests/grey_ycbcr_saved_before_ct.npy` |
| `grey_ycbcr_patches.jxl` | The grey frame of `greyscale.jxl` in slot 2 and a grey YCbCr frame in slot 1, both reference-only and saved before their colour transform, then a grey YCbCr frame with an added patch from each. The patches blend all three colour planes before the YCbCr transform mixes them. | `External/ReferenceOutput/JxlDecoderTests/grey_ycbcr_patches.npy` |
| `grey_ycbcr_alpha_blending.jxl` | A reference-only grey YCbCr frame with alpha, saved before its colour transform in slot 1, then the frame of `greyscale_alpha.jxl`, whose alpha is added to the alpha of slot 1. The colour planes of that slot are three, not one. | `External/ReferenceOutput/JxlDecoderTests/grey_ycbcr_alpha_blending.npy`, two channels |
| `grey_ycbcr_patch_chain.jxl` | D14 review. A reference-only grey YCbCr frame saved before its colour transform in slot 1. Then the grey frame of `greyscale.jxl`, reference-only and saved before its colour transform in slot 2, with an added patch from slot 1. Then a grey YCbCr frame with an added patch from slot 2. libjxl's slot 2 holds three different planes (grey plus Cb, Y and Cr inside the first patch), which the last frame's YCbCr transform mixes. | `External/ReferenceOutput/JxlDecoderTests/grey_ycbcr_patch_chain.npy` |

```sh
djxl grey_ycbcr_saved_before_ct.jxl ../../../External/ReferenceOutput/JxlDecoderTests/grey_ycbcr_saved_before_ct.npy
djxl grey_ycbcr_patches.jxl ../../../External/ReferenceOutput/JxlDecoderTests/grey_ycbcr_patches.npy
djxl grey_ycbcr_alpha_blending.jxl ../../../External/ReferenceOutput/JxlDecoderTests/grey_ycbcr_alpha_blending.npy
djxl grey_ycbcr_patch_chain.jxl ../../../External/ReferenceOutput/JxlDecoderTests/grey_ycbcr_patch_chain.npy
```

- libjxl does not let a frame blend its colour onto a slot saved before the colour transform ("Trying to blend XYB reference frame"). So patches are the only colour use of such a slot. libjxl does not check the slot that an extra channel blends onto.
- Measured on x64 against `djxl` with AVX2: `grey_ycbcr_saved_before_ct` and `grey_ycbcr_alpha_blending` are exact. `grey_ycbcr_patches` has a worst channel RMSE of 3.6e-8 and a peak error of 2.4e-7, the float rounding of the YCbCr transform. `grey_ycbcr_patch_chain` has 3.3e-8 and 2.4e-7. A decoder that keeps one plane in slot 2 (the one patched from Cb) misses it by an RMSE of 0.26 and a peak of 1.2.

#### How the preview file was made

A codestream whose header has a preview (D14a). `cjxl` cannot write a preview, so the test helper `JxlPreviewTests.WithPreview` inserts one: it sets the preview size in the image header and writes a single-group Modular preview frame before the first frame. `JxlPreviewTests` checks the file.

| File | Why it is here | Reference |
|---|---|---|
| `preview_noise.jxl` | A 24 x 16 8-bit RGBA layered codestream (`JxlTestLayers`) with a 12 x 8 preview, 101 bytes. After the preview come a hidden frame with the strongest noise (a regular frame that is not the last and has no duration), then the last frame, which replaces only its 4 x 4 corner. So the hidden frame's noise shows, and that noise is seeded by the frame counters, which count the preview as a frame that is not shown. | `External/ReferenceOutput/JxlDecoderTests/preview_noise.npy` |

```sh
# Run JxlPreviewTests.PreviewNoise_IsTheStreamPreviewNoiseBuilds, which writes the stream to
# tests/Images/ActualOutput/net10.0/Jxl/JxlPreviewTests/preview_noise.jxl, and copy that file here.
djxl preview_noise.jxl ../../../External/ReferenceOutput/JxlDecoderTests/preview_noise.npy
```

- `jxlinfo -v preview_noise.jxl` reports "Have preview: 1" and "Preview image: 12x8", then two layers: "Full image size" and "4x4 at position (0,0)". `djxl` skips the preview frame and writes one frame.
- The hidden frame's noise is seeded with a visible frame index of 0 and a non-visible frame index of 2. A decoder that does not count the preview (index 1) misses the reference by an RMSE of 0.68; one that counts it as a shown frame (indexes 1 and 1) misses it by 0.71.
- Measured on x64 against `djxl` with AVX2, the worst channel RMSE is 6.8e-8 and the peak error 2.4e-7.
- The preview frame's section is the `ColourA` section of `JxlTestLayers`. Neither `djxl` nor this decoder decodes it.

#### How the clamped-gradient files were made

The files in `clamped_gradient/` have samples so large that the property W + N - NW does not fit in 32 bits ([#508](https://github.com/PinataLabs/ImagePastel/issues/508)). For a channel whose MA tree tests nothing else and has only plain gradient leaves, `djxl` clamps it to -8192 to 8191. For any other tree it wraps. `JxlClampedGradientFileTests` checks them.

| File | Why it is here | Reference |
|---|---|---|
| `float_wrong_pixels.jxl` | 9 x 9 grey 32-bit float samples of 0 and 2.0, 257 bytes. A decoder that wraps gives 33 wrong samples and no error. | `float_wrong_pixels.pfm`, the source |
| `float_refused.jxl` | 16 x 8 samples of the same kind, 269 bytes. A decoder that wraps runs out of data. | `float_refused.pfm`, the source |
| `float_disc.jxl` | A black 400 x 300 RGB 32-bit float image, 2,655 bytes, at effort 1. The samples of the disc are 8.0 in all channels: where (x - 200)^2 + (y - 150)^2 < 2500, so its centre is (200, 150) and its radius is 50. | In the test |
| `gradient_only`, `split_8190`, `split_minus_8193`, `other_group_differs` | Hand-built trees for which it is clamped: a plain one, the largest and the smallest split value of the range, and one with another kind of tree for other groups. | The `.ppm` of the same name |
| `split_8191`, `split_minus_8194`, `leaf_west`, `leaf_offset`, `split_row` | Trees for which it wraps: a split value just outside the range, or one other leaf or split. | The `.ppm` of the same name |
| `channels_differ`, `channels_differ_shared` | It is clamped in channels 0 and 2 and wraps in channel 1. The second has so many nodes that this library uses one tree for all three channels. | The `.ppm` of the same name |

```sh
cjxl float_wrong_pixels.pfm float_wrong_pixels.jxl -d 0 -e 7 --container=0   # v0.12.0
cjxl float_refused.pfm float_refused.jxl -d 0 -e 7 --container=0
python -c "import struct; open('disc.pfm', 'wb').write(b'PF\n400 300\n-1.0\n' + b''.join(struct.pack('<3f', *[8.0 * ((x - 200) ** 2 + (y - 150) ** 2 < 2500)] * 3) for y in range(299, -1, -1) for x in range(400)))"
cjxl disc.pfm float_disc.jxl -d 0 -e 1
python ../make_clamped_gradient.py                                            # in clamped_gradient/
```

- `djxl` 0.12.0 gives exactly the samples of each reference.
