# Read CR3 from public descriptions, and release the embedded preview and metadata before the raw mosaic

The Canon CR3 reader follows ADR 0005: it is written from public descriptions and sample files, and copyleft raw decoders are run as test oracles only, never read. Two kinds of source that ADR 0005 does not name are also permitted for CR3:

- **The prose of Laurent Clévy's `canon_cr3` readme.** It is the main public description of the CR3 container. The repository is GPL-3.0, so we take facts from the prose, write our own text and code, and never open its scripts.
- **Canon's patents and patent applications, as technical descriptions.** Reading one is not a decision that we may ship what it describes.

CR3 stores its raw mosaic in Canon's own codec (CRX), and no permitted source we found describes that codec completely. The container, the metadata and the embedded preview do not depend on it, so they shipped first. Until raw decoding existed, `Image.Load` on a CR3 threw `NotSupportedException`, and the caller got the embedded preview by asking for it. Lossless RAW ([issue #692](https://github.com/PinataLabs/ImagePastel/issues/692)) and C-RAW ([issue #704](https://github.com/PinataLabs/ImagePastel/issues/704)) now develop. The findings behind this are in [`docs/cr3/research.md`](../cr3/research.md).

## Considered Options

- **Return the embedded preview from `Image.Load` for now:** rejected. A CR2 gives a developed image there, so CR3 would mean something else, and the result would change without warning when development arrives.
- **Wait and release CR3 only with raw decoding:** rejected. Raw decoding depends on a patent decision and on experiments that may fail, and the preview and metadata are useful without it.
- **Amend ADR 0005 so that LibRaw may be read or ported:** rejected. Its copyleft licence would bind this library, as ADR 0005 says.

## Consequences

- Shipping a CRX decoder needs a patent decision, made separately for lossless RAW and for C-RAW. The maintainer decided on 2026-12-31 to continue with lossless RAW. On 2027-01-01 the maintainer decided the same for C-RAW. [Issue #572](https://github.com/PinataLabs/ImagePastel/issues/572) tracks it.
- Every format fact in the code cites its source: a public source permitted here or by ADR 0005, or the sample file that settled it.
- HDR PQ files store their previews as HEVC, which this library cannot decode. Asking for their embedded preview throws `NotSupportedException`. They still develop from their raw image.
- A permissively licensed CR3 decoder that was derived from a copyleft one is ruled out too. ADR 0005 does not say so, but it follows from the same reasoning: the copyleft terms reach the derived code whatever its own licence says. `docs/cr3/research.md` lists the decoders already checked.
