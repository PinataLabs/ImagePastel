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

**Demosaicing**:
The development step that estimates the two missing colours at every photosite of a raw mosaic, producing camera RGB.
_Avoid_: debayering, CFA interpolation

**Active area**:
The rectangle of the sensor whose pixels form the image. Pixels outside it are masked from light and only show the sensor's black level. For CR2 it is the area the camera itself uses, so a developed image has the size of the camera's own JPEG.
_Avoid_: crop, visible area, image area

**CFA pattern**:
The 2x2 arrangement of colour filters that repeats across the raw mosaic, named from the active area's top-left photosite (for example RGGB).
_Avoid_: Bayer pattern (unless it is one), filter layout

**Black level**:
The raw value a photosite reports when it receives no light, given per CFA colour. Development subtracts it before anything else.
_Avoid_: black point, offset, pedestal

**White level**:
The highest raw value a photosite can report: the value at which it saturates.
_Avoid_: white point, max value, saturation (alone)

**Development parameters**:
Everything development needs about one raw file besides its pixels: black and white levels, as-shot white balance, and the camera colour matrix. A container reads them; development never reads the file.
_Avoid_: raw settings, decode parameters

**Camera colour matrix**:
The 3x3 matrix that maps camera RGB to CIE XYZ for one camera model. Development applies it after demosaicing.
_Avoid_: colour profile, camera profile, ColorMatrix (the DNG tag)

**As-shot white balance**:
The per-channel multipliers the camera recorded for the light it judged the scene to be lit by. Development uses them unless told otherwise.
_Avoid_: camera white balance, auto white balance

**Camera RGB**:
Three-channel linear colour in the camera's own colour space, before the camera colour matrix is applied. Demosaicing produces it from a raw mosaic; sRAW stores it in YCbCr form.
_Avoid_: sensor RGB, native RGB

### JPEG

**Lossless JPEG**:
The lossless process of the original JPEG standard (ITU T.81, process 14, frame marker SOF3). Each sample is predicted from its decoded neighbours and only the difference is coded. Camera raw files such as CR2 and DNG store their raw mosaic this way.
_Avoid_: JPEG-LS (a different standard), lossless mode
