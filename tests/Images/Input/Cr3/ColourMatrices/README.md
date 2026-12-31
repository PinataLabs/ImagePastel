# Colour matrix fit data for CR3 cameras

Written by `build/cr2-colour-matrices.py`. See `build/cr2-colour-matrices.md` for the method.

- `training-patches.json` and `fit-report.json` hold the same data as those in `tests/Images/Input/Cr2/ColourMatrices`, with the same sources and licences, for the cameras that write CR3.
- `average-report.json` compares the two averages that a CR3 camera without a matrix could use. For each fitted CR3 body it holds the CIEDE2000 on its patches of the CR2 average and of the average over the other CR3 bodies.
