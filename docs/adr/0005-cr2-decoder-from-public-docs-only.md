# Write the CR2 decoder from public documentation, with copyleft raw decoders as test oracles only

The Canon CR2 decoder is written from public documentation: ITU T.81 for lossless JPEG, Laurent Clévy's CR2 format notes, the TIFF 6.0 and Adobe DNG specifications for raw development, and published papers for demosaicing. Unlike the JPEG XL codec (ADR 0001), there is no permissively licensed reference to port: LibRaw is LGPL-2.1/CDDL, rawspeed is LGPL and dcraw carries its own restrictive terms. Their source is never read, searched or copied while building this decoder. They may run as external tools at test time to produce reference output, because running a tool does not bring its code into this repo.

## Considered Options

- **Port LibRaw or rawspeed closely, as libjxl was:** rejected. Their copyleft licences would bind this library.
- **P/Invoke wrapper over native LibRaw:** rejected. It breaks the no-native-dependency model and brings in LGPL linking terms.

## Consequences

- Where the documentation is silent (per-model quirks, masked areas, black levels), behaviour is found by inspecting sample files and comparing against reference tool output, never by reading their code.
- The per-model colour matrix table needs its own licence-clean source.
- Reference outputs produced by these tools at test time are data, not code, and may be cached for tests.
