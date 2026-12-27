# JPEG 2000 decoder

The decoder in `src/ImagePastel/Formats/Jpeg2000` reads raw JPEG 2000 codestreams and JP2/JPX files (issue #395). ADR 0006 records that it is written from ITU-T T.800, with OpenJPEG as the test oracle.

## Layers

| Layer | Files | Input | Output |
| --- | --- | --- | --- |
| Raw API | `Jpeg2000RawDecoder`, `Jpeg2000RawImage`, `Jpeg2000Component`, `Jpeg2000ColorMetadata` and its parts | bytes | components, colour boxes as found |
| JP2/JPX boxes | `Jp2/` | file bytes | `Jp2File`: `Jpeg2000ColorMetadata` and the first `jp2c` box's range |
| Codestream | `Jpeg2000CodestreamDecoder` and `Codestream/`, `Tier2/`, `Tier1/`, `Transform/` | codestream bytes | `Jpeg2000Component[]` at the decoded resolution |
| Image format | `Jpeg2000Format`, `Jpeg2000Decoder`, `Jpeg2000ImageFormatDetector`, `Jpeg2000ConfigurationModule`, colour conversion | stream | `Image<TPixel>` |

The raw API and the layers under it must not use `Configuration`, `Image<TPixel>` or `MemoryAllocator`. A PDF renderer calls `Jpeg2000RawDecoder` alone.

The raw API returns premultiplied opacity as stored and reports it through the channel definitions. Dividing it out loses precision where opacity is low, and a PDF renderer applies its own transparency rules. `Image.Load` divides it out, because `Image<TPixel>` holds unpremultiplied colour.

## Codestream pipeline

1. **Main header** (T.800 Annex A): SIZ, COD, COC, QCD, QCC, RGN, POC, PPM, and TLM, PLM, CRG and COM, which are skipped. Then tile-part headers (SOT, and COD, COC, QCD, QCC, RGN, POC, PPT) and their packet data, gathered per tile. A Part 2 or Part 15 (HTJ2K) capability in `Rsiz`, `CAP`, or code-block style bit 6 throws `NotSupportedException`.
2. **Structure** (Annex B): per tile, the tile-components, their resolution levels, sub-bands, precincts and code-blocks, in reference-grid coordinates with the spec's ceiling divisions. Precincts and code-blocks are created lazily or charged to the memory budget, because a hostile header can declare millions.
3. **Tier-2** (Annex B.9, B.10): the packet iterator for the five progression orders and POC, tag trees, and packet headers, read from the packet data or from PPM/PPT. Handles SOP and EPH. Each code-block collects its data segments and coding passes over the layers.
4. **Tier-1** (Annex C, D): the MQ decoder and the three coding passes, with every code-block style: selective arithmetic coding bypass, context reset, termination on each pass, vertically causal context, predictable termination and segmentation symbols.
5. **Dequantization and ROI** (Annex E, H): the Maxshift ROI shift, then reversible (no quantization) or scalar derived or expounded step sizes. A truncated irreversible coefficient reconstructs at the midpoint of its interval.
6. **Inverse DWT** (Annex F): the 5/3 reversible filter in integers and the 9/7 irreversible filter in floating point, with the parity of each resolution's start coordinates, down to the resolution that `DiscardLevels` keeps.
7. **Component transform and DC level shift** (Annex G): the inverse RCT or ICT on the first three components when COD's multiple component transform is set, then the DC level shift and clamping to each component's range.
8. Each tile's output is copied into the component's sample array.

## Limits on hostile input

- `MaxSamples` is checked against the decoded-resolution component sizes from SIZ and `DiscardLevels`, as soon as SIZ is read and before anything is allocated.
- `MaxMemoryBytes` is a budget that each large allocation charges before it is made: sample arrays, tile coefficient buffers, code-block data, and precinct and code-block structures. A tile's buffers are released when the tile is done. Its structure stays charged for the rest of the decode. A codestream of one megabyte can declare 65535 tiles of 16384 components, and the time to build each tile's structure grows with what it charges, so the budget bounds that time too.
- A tile may have at most 32 progression order changes (POC entries), as in OpenJPEG. Each one costs a pass over the tile's resolution levels.
- The number of tiles must be at most 65535, and tile indices must be in range. Lengths in markers and boxes are checked against the remaining bytes.
- Bit depths above 16 and magnitude bit-plane counts above 30 throw `NotSupportedException` and `InvalidImageContentException` respectively.
- Truncated packet data decodes what is there, as OpenJPEG does. Every other malformation throws `InvalidImageContentException`. No other exception type may escape. `IndexOutOfRangeException` from a hostile input is a bug.
- A packet header costs time in proportion to the bits it holds, not to the size of its precinct. A precinct can hold a million code-blocks, and a packet of one byte can say that it includes none of them. The inclusion tag tree therefore passes over a subtree that the bits read so far exclude, and does not visit its code-blocks (`TagTree.RasterScan`). Every packet takes at least one byte, and packet reading stops where the data ends, so the number of packets read is at most the number of bytes.
- The decoder checks the cancellation token before each tile, before each packet, before each code-block that tier-1 decodes, and before each tile-component's inverse wavelet transform.

## Tests

- `tests/Images/Input/Jpeg2000/generate.py` writes the fixtures with `opj_compress` and the per-component references with `opj_decompress`. `manifest.json` lists them.
- `Jpeg2000RawDecoderFixtureTests` decodes every fixture at every listed reduction and compares each component with the reference. Reversible fixtures must match exactly. Irreversible ones must match within the manifest's tolerance. OpenJPEG's 9-7 synthesis scales the high-pass samples by 13318/8192 where T.800 has 2/K. With OpenJPEG's constant the decoder matches it exactly, so that constant is the whole difference: 1 at 8 and 12 bits, 2 at 16 bits.
- `Jpeg2000CodestreamDecoderTests` covers the limits, the unsupported features, cancellation and `Identify`, with hand-built marker segments where OpenJPEG cannot write the input.
- `Jpeg2000HostileInputTests` decodes damaged copies of every codestream fixture: truncations, byte and bit damage, and corrupt marker and tile-part lengths, from a fixed seed. Only the documented exceptions may escape, each decode has a time limit, and decoded samples must lie in their component's range.
- `Jpeg2000PacketHeaderCostTests` covers the time that hand-built packets cost: one-byte packets on a precinct of a million code-blocks, and cancellation while packets are read.
- `TagTreeRasterScanTests` compares `TagTree.RasterScan` with a query of every leaf in raster order, on random bits: the same leaves, and the same number of bits read.
- `Jpeg2000PackedHeaderTests` covers PPM and PPT, which OpenJPEG cannot write. It moves the packet headers of a fixture that has SOP and EPH markers into those marker segments.
- `Jpeg2000ConformanceTests` runs the T.803 conformance set from openjpeg-data: every `p0_*` and `p1_*` codestream at class 0 and class 1, and `file1.jp2` to `file9.jp2` through `Image.Load`. The files are downloaded at test time, not committed. See `tests/Images/Input/Jpeg2000/Conformance/README.md`.
- `tests/ImagePastel.Fuzz` is a SharpFuzz and libFuzzer harness, shared with the CR2 and JPEG decoders. Three of its targets are for JPEG 2000: `codestream` (`DecodeCodestream`), `jp2` (`DecodeJp2`) and `load` (`Image.Load` with `Jpeg2000Decoder`). Only the documented exceptions may escape, and every decoded sample must be in its component's range. `fuzz.ps1` builds, instruments and runs it, and seeds the corpus from the fixtures, the regression inputs in `tests/Images/Input/Jpeg2000/fuzz`, and the conformance inputs. `-Replay <file or folder>` runs saved inputs through the same oracle.
- `Jpeg2000ParameterPrecedenceTests` covers which marker segment wins (T.800 A.6.2): tile-part header over main header, COC and QCC over COD and QCD. It puts wrong values where they must lose.
