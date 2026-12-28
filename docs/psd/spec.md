# Photoshop PSD and PSB reading: handoff spec

This spec turns [the research](research.md) into decisions and ordered slices. Each slice has one issue, linked from the [slice table](#slices). The parent issue is [#581](https://github.com/PinataLabs/ImagePastel/issues/581). The research holds the byte layouts, formulas, sources and measurements. This file does not repeat them. Section numbers such as "research C.3" refer to it.

[`GLOSSARY.md`](../../GLOSSARY.md) defines *merged image*, *composite*, *white matte*, *clipping base*, *fill opacity*, *pass-through group*, *silhouette*, *layer pixels* and *unsupported feature*. [ADR 0007](../adr/0007-psd-decoder-from-adobe-spec-with-psd-tools-as-reference.md) says which sources may be read.

## Goal

A managed reader for PSD and PSB files in `src/ImagePastel/Formats/Psd`, for every target framework of the library, with no native dependency.

- `Image.Load` returns the merged image when the file has a real one.
- When it does not, or when the caller asks, the decoder composites the visible layers.
- The composite includes masks, groups, clipping, blend modes and basic layer effects.

Correctness comes first. There is no performance target.

### Out of scope

- Reading vector data and text data. The decoder draws a text layer, smart object or shape from its layer pixels, and never from its vectors or text.
- Adjustment layers, bevel, satin, pattern overlay, gradient strokes, custom contours, glow noise, and glows with the precise technique, a centre source or a gradient.
- Gradients of the noise type, with "smooth" interpolation, or with midpoints other than 50 percent.
- The legacy effects block `lrFX`. Every sample that has it also has a descriptor block.
- Writing PSD files, access to single layers, and access to saved selections.

### The main limit

Photoshop stores the pixels of shape layers only in 8-bit files with a real merged image (research C.2). The files that most need compositing, those without a real merged image, therefore have empty shape layers. Drawing them needs a vector rasteriser, which is out of scope. The decoder reports such a layer as an unsupported feature. Solid fill layers do not have this problem, because the decoder draws them from their colour.

## Decisions

### Which image the decoder returns

`PsdDecoder.Target` is a `PsdDecodeTarget`:

| Value | Result |
|---|---|
| `Auto` (default) | The merged image if resource 1057 says it is real, or if the resource is missing. Otherwise the composite. |
| `Merged` | The stored merged image, even if the file says it is not real. |
| `Composite` | The composite. It never falls back to the merged image. |

`PsdMetadata.HasRealMergedImage` tells the caller what the file says. Before slice L4, `Composite` does not exist, and `Auto` throws `NotSupportedException` when the merged image is not real.

### Unsupported features

`PsdDecoder.UnsupportedFeatures` is a `PsdUnsupportedFeatureHandling`. It applies only when the decoder composites.

- `Throw` (default) throws `NotSupportedException`. The message names the layer and the feature, and mentions `Skip`.
- `Skip` leaves the feature out and continues. `PsdMetadata.SkippedFeatures` lists each layer name and feature.

Hidden layers, and layers with an opacity of 0, never count. With `Skip`:

| Unsupported feature | What the composite does |
|---|---|
| Adjustment layer | Ignores the layer |
| Shape, gradient fill or pattern fill layer without layer pixels | Ignores the layer. Slice E3 draws gradient fills. |
| Effect that is not in the basic set | Draws the layer without that effect |
| Artboard | Draws it as an ordinary group, without its background or clip |
| Dissolve | Uses Normal |
| Knockout, `tsly` = 0, `lmgm` = 1 or `vmgm` = 1 with effects | Uses the default value |
| Density or feather on a layer with both a user mask and a vector mask | Uses the masks without density and feather |
| Lab document with a blend mode other than Normal | Uses Normal |
| Effect or fill colour that needs a colour conversion, such as RGB in a CMYK document | Leaves that effect or fill out |

### Colour

| Topic | Decision |
|---|---|
| Working space | Composite in the document's own mode and depth, as `float` per channel, not premultiplied. Convert to the pixel type once, at the end, with the code that the merged image uses. |
| CMYK | Stored values are inverted. Convert to ink amounts, then use the CMYK formula, or the embedded profile through `DecoderColorProfileConversion.TryCreateCmykTransform`, as TIFF does. A CMYK profile is never the pixel profile. `PsdMetadata.EmbeddedIccProfile` exposes it. |
| Lab | Convert D50 Lab to sRGB with `ColorSpaceConverter`. No pixel profile. |
| 32 bits | The values are linear. When the image keeps its embedded RGB or gray profile, leave them as stored: that profile is linear in 17 of 18 samples. When it has no profile, or when `IgnoreMetadata` drops it, apply the sRGB transfer function, because an image without a pixel profile is sRGB. Replace NaN and infinity with 0. Clamp to 0..1, as `RgbaVector` does. |
| Duotone | Grayscale. The ink curves are not documented. |
| Multichannel | `Identify` works. `Decode` throws `NotSupportedException`, because the channels have no defined colour. |
| Saved selections and spot channels | Not part of the image. An extra channel is transparency only under the rules of research B.2. |

`Image.Load` without a pixel type picks the smallest type that keeps the data:

| File | Opaque | With transparency |
|---|---|---|
| Bitmap, Grayscale, Duotone, up to 8 bits | `L8` | `La16` |
| Grayscale, 16 bits | `L16` | `La32` |
| Indexed, RGB, CMYK, Lab, up to 8 bits | `Rgb24` | `Rgba32` |
| RGB, CMYK, Lab, 16 bits | `Rgb48` | `Rgba64` |
| Any 32-bit file | `RgbaVector` | `RgbaVector` |

A composite uses the same table. Its result has transparency unless every pixel is opaque. `Identify` reports the type for the merged image.

### Public API

All public types are in `PinataLabs.ImagePastel.Formats.Psd`.

- `PsdFormat`: name `PSD`, extensions `psd` and `psb`, MIME type `image/vnd.adobe.photoshop`.
- `PsdDecoder`: `Target`, `UnsupportedFeatures`, `IgnoreMetadata`, `ColorProfileConversion` and `ColorProfileConversionTarget`.
- `PsdMetadata`, from `GetPsdMetadata()`: `ColorMode`, `BitsPerChannel`, `ChannelCount`, `IsLargeDocument`, `HasRealMergedImage`, `LayerCount`, `EmbeddedIccProfile` and `SkippedFeatures`. The layer count leaves out group end markers.
- `PsdColorMode`, `PsdDecodeTarget`, `PsdUnsupportedFeatureHandling`, `PsdSkippedFeature`, `PsdImageFormatDetector` and `PsdConfigurationModule`. The module is part of the default configuration.
- There is no encoder.

### Architecture

Everything is in `src/ImagePastel/Formats/Psd`. Only the types listed above are public.

| Part | Responsibility |
|---|---|
| `PsdContainer` | Reads the header, colour mode data, image resources and section positions, with all bounds checks. The only code that knows the difference between PSD and PSB lengths. |
| `PsdChannelReader` | Turns compressed channel data into rows of big-endian samples. Serves the merged image, layers and masks. |
| `PsdPixelConverter` | Turns native channels plus alpha into `TPixel` rows. Serves the merged image and the composite. |
| `PsdLayerTree` | Parses layer records into a tree of layers and groups. Its nodes hold typed values, not raw flags. |
| `PsdDescriptorReader` | Parses the descriptor format into typed values. |
| `PsdLayerStyle` | The effects of one layer as a typed model, built from a descriptor. |
| `Compositing/` | The canvas, the blend functions, the compositor, the silhouette and one renderer per effect. Knows nothing about the file. |

The compositor follows the two-state model of research D.3. For each layer it keeps an `outside` and an `inside` picture, and mixes them by the layer's shape. Do not replace it with a chain of "blend this source over the canvas" calls. That cannot express strokes, shadows, fill opacity and clipping together.

`PixelBlender<TPixel>` and `PorterDuffFunctions` are not used. They have 9 of the 27 modes, work on RGB only, and would round to the pixel type between layers. Do not extend them for this work.

Code to reuse:

| Need | Existing code |
|---|---|
| Inflate | `Compression/Zlib/ZlibInflateStream.cs` |
| Undo horizontal prediction, 8 and 16 bits | `HorizontalPredictor.Undo` in `Formats/Tiff/Compression`, with one sample per group and big-endian data. The 32-bit byte-plane predictor is new. |
| PackBits | `PackBitsTiffCompression` is bound to TIFF strips. Write a small row decoder for PSD, and leave the TIFF one alone. |
| Image resource blocks | `JpegDecoderCore.ReadPhotoshopData` walks the same blocks. M2 moves the walk into a shared internal reader and uses it in both decoders. |
| CMYK | `TiffCmykFormula`, `DecoderColorProfileConversion` |
| Memory limits | `Configuration.MemoryAllocator`, which throws `InvalidMemoryOperationException` |

## Rules for every slice

- **Sources.** Follow [ADR 0007](../adr/0007-psd-decoder-from-adobe-spec-with-psd-tools-as-reference.md). Never read SixLabors/ImageSharp source (`CLAUDE.md`). When code ports logic or constants, name the source in the file header and add the notice. Where the research marks a claim as inferred or unverified, say so in a comment or refuse the feature.
- **Oracle.** Compare the composite with the stored merged image, in the document's own mode, after applying the white matte (research F.1). Check the mean absolute error (MAE) and the maximum, both on a 0 to 255 scale. A mean alone hides wrong edges. Unless the issue gives another limit, the limits are a mean of 0.5 and a maximum of 3.
- **No reference tools in tests or CI.** Tests read committed files and expected values only.
- **Hostile input.** Apply the bounds of research G to every field that the slice parses, and test each with a broken file. Only `InvalidImageContentException`, `InvalidMemoryOperationException`, `NotSupportedException` and `OperationCanceledException` may escape. Compare lengths as `length > end - position`, in 64 bits.
- **Cancellation.** Check the token at least once per layer and once per band of rows.
- **Memory.** Decode a layer only when the compositor reaches it. Allocate for the layer's rectangle plus the reach of its effects, cropped to what can touch the canvas. Do not allocate the whole canvas per layer.
- **Visibility.** Everything stays `internal` until M2 or L4 makes it public. A slice that changes the public API updates `apicompat-suppressions.xml` if `ci-apicompat.ps1` asks for it.

## Slices

An issue can start when the issues in "After" are closed. L2 and D1 can run at the same time. So can E2 and E3.

| Slice | Issue | After | Ships |
|---|---|---|---|
| T1 | [#582](https://github.com/PinataLabs/ImagePastel/issues/582) | | Test files, expected values, PSD builder for tests |
| M1 | [#583](https://github.com/PinataLabs/ImagePastel/issues/583) | T1 | Container and merged image pixels, internal |
| M2 | [#584](https://github.com/PinataLabs/ImagePastel/issues/584) | M1 | Metadata, colour, `Identify` and the public decoder. **First release point** |
| L1 | [#585](https://github.com/PinataLabs/ImagePastel/issues/585) | M2 | Layer records, layer tree and layer pixels |
| L2 | [#586](https://github.com/PinataLabs/ImagePastel/issues/586) | L1 | Compositor with blend modes, opacity and groups |
| D1 | [#587](https://github.com/PinataLabs/ImagePastel/issues/587) | L1 | Descriptor reader and typed effects model |
| L3 | [#588](https://github.com/PinataLabs/ImagePastel/issues/588) | L2 | Masks, clipping, fill opacity and blending ranges |
| L4 | [#589](https://github.com/PinataLabs/ImagePastel/issues/589) | L3, D1 | `Composite` target, unsupported features and solid fills. **Second release point** |
| E1 | [#590](https://github.com/PinataLabs/ImagePastel/issues/590) | L4 | Colour overlay and solid stroke |
| E2 | [#591](https://github.com/PinataLabs/ImagePastel/issues/591) | E1 | Drop shadow, inner shadow, outer glow and inner glow |
| E3 | [#592](https://github.com/PinataLabs/ImagePastel/issues/592) | E1 | Gradient overlay and gradient fill layers. **Third release point**, with E2 |
| F1 | [#593](https://github.com/PinataLabs/ImagePastel/issues/593) | E2, E3 | Fuzz targets |

## Sample files

[`samples.tsv`](samples.tsv) lists the 103 files that T1 commits, 9,483,953 bytes in total, under Git LFS like every other test image. All come from psd-tools at commit `ded000c953c9210bb21f7d5c574e1be10e6a8287`, folder `tests/psd_files`, under the MIT license. There is no fetched set and no extra CI job.

| Column | Meaning |
|---|---|
| `first_slice` | The first slice after which the composite must match the merged image. `merged only` files have no layers. `refused` files need a feature that stays unsupported. |
| `real_merged_image` | What resource 1057 says. `missing` counts as real. A file with `no` cannot act as its own oracle. |
| `features` | What the visible layers use beyond pixels, opacity, groups and blend modes. |
| `psd_tools_mean`, `psd_tools_max` | The error of psd-tools 1.29.0 against the merged image. psd-tools draws some things that this decoder refuses. |

## Gaps that need Photoshop

No sample covers these cases, and only a file saved by Photoshop can settle them (research F.5). None blocks a slice. Someone with Photoshop can close each one with a small file saved with "Maximize Compatibility" on:

- a transparent CMYK document and a transparent Lab document, both with soft edges
- Linear Light, Hard Mix and Difference with a fill opacity of 50 percent
- one layer with colour, gradient and pattern overlays all enabled
- one layer with an inner glow and an inner shadow in different colours
- a 16-bit document with a shape layer and a text layer
- a 32-bit document with Multiply and Screen layers
- blending ranges with split sliders, on one channel and on gray
- a gradient overlay whose midpoints are not at 50 percent
