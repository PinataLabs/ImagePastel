# Write the PSD decoder from Adobe's specification, with psd-tools as the reference and Photoshop's merged image as the oracle

Adobe's public file format page describes the PSD and PSB container. It does not say how Photoshop composites layers or draws effects, and in some places it is wrong: it calls the hidden flag "visible", for example. The decoder takes the container from Adobe's page. It takes corrections, compositing and effects from the W3C and PDF blend formulas, from psd-tools (MIT), and from measurements on sample files. [The research](../psd/research.md) records the source of each fact.

psd-tools, PsdParser and ag-psd (all MIT) and ImageMagick (ImageMagick License) may be read. A file that ports their logic or their fitted constants names its source in its header, and `THIRD-PARTY-NOTICES.TXT` then needs an entry for that project. GIMP, Krita and other copyleft readers may run as tools, but nobody reads their source for this work.

The oracle is the file itself. When Photoshop saves a real merged image, the composite of the visible layers must reproduce it. No reference compositor runs in tests or in CI.

## Considered options

- **Magick.NET as the oracle for composites:** rejected. ImageMagick ignores groups, clipping, fill opacity and every effect, and drops many masks. Flattening its layers matched Photoshop on 65 of 399 files. It is still a good check for the merged image.
- **Port psd-tools closely, as ADR 0001 ported libjxl:** rejected. It is written around whole-image numpy arrays, draws vector data that is out of scope here, and has no inner shadow or inner glow.
- **Wrap a native library:** rejected. It breaks the rule of no native dependencies.

## Consequences

- Test files come from psd-tools, whose contribution rules require its fixtures to be licensable under MIT. ag-psd excludes its images from its licence, so those files are never committed.
- Behaviour that no sample covers cannot be proven without Photoshop. The decoder refuses it and does not guess.
- Constants fitted by others, such as the blur sigma of 0.45 times the size, are not Adobe's. The code labels them as fitted.
