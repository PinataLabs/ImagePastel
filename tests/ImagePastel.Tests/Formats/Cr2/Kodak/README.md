# Kodak test images

`kodak-manifest.json` lists the 24 Kodak PhotoCD test images (PCD0992), 768x512 lossless PNG, with the sha256 of each file.
The images are not committed. With `CR2_CORPUS=1` the tests download them into `tests/Images/External/Cr2/.cache/kodak`
and check each against its sha256 before use.

Source: https://r0k.us/graphics/kodak/. The host states its understanding that Eastman Kodak released the images for unrestricted usage.
They serve as the reference RGB for demosaic quality (PSNR after mosaicing and demosaicing), as chosen in issue #389.
