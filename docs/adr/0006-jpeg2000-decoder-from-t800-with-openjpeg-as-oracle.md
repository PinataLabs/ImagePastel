# Write the JPEG 2000 decoder from ITU-T T.800, with OpenJPEG as the test oracle

The JPEG 2000 decoder is written from ITU-T Recommendation T.800 (the same text as ISO/IEC 15444-1). ITU publishes T.800 free of charge. Unlike ISO/IEC 18181 for JPEG XL (ADR 0001), the spec is open and its decoding procedure is complete, so the decoder can follow the spec's annexes directly. OpenJPEG 2.5.4 (BSD-2-Clause) is the oracle. Its command-line tools generate the fixtures under `tests/Images/Input/Jpeg2000` and the per-component reference output, and Magick.NET's OpenJPEG delegate cross-checks the colour path at test time. OpenJPEG source may be read when T.800 leaves a behaviour open, such as how to recover from a truncated codestream. A file that ports OpenJPEG logic names its source in its header, and `THIRD-PARTY-NOTICES.TXT` then needs an OpenJPEG entry.

The raw decoder (`Jpeg2000RawDecoder`) ships in the ImagePastel assembly. It does not depend on `Configuration`, `Image<TPixel>` or the memory allocator, so a PDF renderer can call it for `/JPXDecode` without using the rest of the library.

## Considered Options

- **Port OpenJPEG closely, as ADR 0001 ported libjxl:** rejected. The spec is free and complete, and a close port would bring in OpenJPEG's C memory model and its encoder-side structure, which a managed decoder does not need.
- **Port the pure-JavaScript `jpx.js` from pdf.js:** rejected. It has known gaps, such as partial support for code-block styles, and pdf.js itself has moved to OpenJPEG compiled to WebAssembly.
- **A separate JPX package:** rejected for now. A raw entry point that has no dependency on `Configuration` meets the PDF renderer's need with less packaging work. A split stays possible because the raw API depends only on types in its own namespace.

## Consequences

- Behaviour that T.800 leaves open, such as truncated or malformed codestreams, is checked against OpenJPEG's output on the same input.
- Fixtures are regenerated with `tests/Images/Input/Jpeg2000/generate.py` and the OpenJPEG tools. The script is the record of which options each fixture uses.
