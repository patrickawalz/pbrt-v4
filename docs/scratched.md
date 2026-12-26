# Scratched and brushed metal (scratched.cs)

Wave-optical brushed metal. `Material "scratched"` models long thin scratches (box grooves of random width and depth) in a metal, with the
scalar (Kirchhoff) diffraction of Werner et al. 2017 averaged over the scratches. Light is diffracted across the scratches into a streak, and
the depth of the grooves colours the streak and the mirror part by interference.

Parameters: `scratchwidth` (1500 nm), `widthvariation` (0.35, lognormal sigma), `scratchdepth` (300 nm), `depthvariation` (0.3), `coverage` (0.3),
`orientationspread` (4 degrees), `rotation` (degrees), `scratchlength` (nm), `classes` (8), `orientation` ("u", "v", "circular", "radialuv", with
`centeru`/`centerv`), `spectrum eta`/`k` (aluminium), `displacement`.

Polarised: the Mueller matrix is that of the conductor at the half vector. Sampling: a mirror lobe plus a diffracted lobe that is sampled by single
sample MIS over the four wavelengths and the groove classes (unbiased for all four wavelengths). Scenes: `scenes/scratched`. Tests: `Scratched.*`.
Limits: box profile only, no crossing scratches, diffraction does not change the polarisation state.
