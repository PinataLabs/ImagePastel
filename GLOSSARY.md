# ImageSharp

A managed library that decodes, processes and encodes images. These terms come from its image formats and colour handling.

## Language

### JPEG XL colour

**XYB-encoded**:
A JPEG XL image whose codestream stores colour in the XYB perceptual space instead of in the image's own colour space. The decoder converts it back to RGB or grey.
_Avoid_: XYB image, opsin image

**Colour encoding**:
A JPEG XL header field that names the image's colour space with enumerated values (colour space, white point, primaries, transfer function, rendering intent) instead of an ICC profile.
_Avoid_: enum colour space, CICP

**Embedded ICC profile**:
The ICC profile that a file carries for its image, exactly as the file stores it. It describes the original image, which is not always the decoded pixels.
_Avoid_: original ICC, source profile

**Pixel profile**:
The ICC profile that describes a decoded image's pixels. When an image has none, its pixels are gamma-encoded sRGB.
_Avoid_: output profile, image profile

**Extra channel**:
A per-pixel channel of a JPEG XL image beyond its colour channels, such as alpha, black, a spot colour or depth. The image header describes each one by type.
_Avoid_: auxiliary channel, additional plane

### Colour management

**Profile connection space** (PCS):
The device-independent colour space through which an ICC conversion passes: the source profile maps device values to it and the target profile maps it to device values. It is CIE XYZ or CIE Lab, both relative to a D50 white.
_Avoid_: working space, intermediate space

**Rendering intent**:
The rule an ICC conversion follows for colours that the target cannot show: perceptual, relative colorimetric, saturation or absolute colorimetric. A profile can hold a different table for each one.
_Avoid_: conversion mode, gamut mapping mode

**Black-point compensation** (BPC):
A scaling in the profile connection space that maps the darkest colour of the source profile to the darkest colour of the target profile, keeping white, so that shadows keep their detail when the target cannot show as deep a black. The black points are found with Adobe's published algorithm.
_Avoid_: black-point mapping, shadow compensation

**Media white point**:
The colour of the medium's white (the `wtpt` tag), such as paper. Absolute colorimetric keeps it; the other intents map it to the PCS white.
_Avoid_: paper white (for the tag), reference white

**Matrix/TRC profile**:
An RGB ICC profile that describes its colours with three tone curves (TRCs) and a 3x3 matrix of colorants, instead of lookup tables. Gray profiles are the one-channel case: a single tone curve.
_Avoid_: shaper profile, simple profile

### JPEG XL testing

**Conformance vector**:
One test case from the JPEG XL conformance suite: a codestream, its reference decoded output, and the error thresholds a decoder must meet against that output.
_Avoid_: test vector, conformance image

### JPEG XL encoding

**Distance**:
The JPEG XL encoder's target for lossy error, in butteraugli units: 0 means lossless, about 1 is visually lossless, and larger values allow more visible loss.
_Avoid_: quality, compression level

**Effort**:
How much search the JPEG XL encoder spends to reach a given distance. It changes encode time and file size, not the target error.
_Avoid_: speed, encoder level

### Camera raw

**Raw mosaic**:
The sensor values a camera raw file stores before development: one value per photosite, each behind a single colour filter of the colour filter array (CFA).
_Avoid_: CFA data, Bayer data, raw data (alone)

**Development**:
Turning a raw mosaic into a viewable colour image: black and white levels, white balance, demosaicing, the camera-to-output colour matrix, and the output transfer function.
_Avoid_: rendering, processing, conversion

**Developed image**:
The colour image that development produces. It is what a camera raw decode returns by default.
_Avoid_: rendered image, processed image

**Embedded preview**:
A finished image that the camera stores inside the raw file, usually a full-size JPEG. It shows the camera's own development, not ours.
_Avoid_: thumbnail (unless it is the small one), JPEG preview

### JPEG

**Lossless JPEG**:
The lossless process of the original JPEG standard (ITU T.81, process 14, frame marker SOF3). Each sample is predicted from its decoded neighbours and only the difference is coded. Camera raw files such as CR2 and DNG store their raw mosaic this way.
_Avoid_: JPEG-LS (a different standard), lossless mode

### JPEG 2000

**Codestream**:
The JPEG 2000 compressed image itself, from the SOC marker (`FF 4F`) to EOC. A JP2 or JPX file wraps one or more codestreams in boxes, and a PDF stream may hold either a bare codestream or a whole JP2 file.
_Avoid_: J2K file (for the bytes), bitstream

**Raw components**:
What the raw JPEG 2000 decoder returns: each component's samples after the inverse wavelet and component transforms, before any palette, channel definition or colour conversion. A PDF renderer applies its own colour space to them.
_Avoid_: raw image, planes, channels (a JP2 channel can be a palette column, not a component)

**Code-block**:
The rectangle of one sub-band's wavelet coefficients that tier-1 codes on its own, in bit-planes with the MQ arithmetic coder. Packets carry each code-block's coding passes, layer by layer.
_Avoid_: block, tile (a tile is a region of the whole image)

**Precinct**:
A rectangle of one resolution level, the same in each of its sub-bands, whose code-blocks travel together in one packet per layer. Precincts let a decoder find a region's data without decoding the rest.
_Avoid_: partition, region

**Discard levels**:
How many of the highest resolution levels the decoder skips. Each one halves the decoded width and height, rounding up, so a large image drawn small never decodes at full size.
_Avoid_: reduce factor, reduction (OpenJPEG's names), downscale
