# Cholesteric reflectors (beetle shells)

`Material "cholesteric"` is the shell of a jewel beetle (Chrysina, Plusiotis), or a cholesteric liquid crystal: a helix of layers whose axis of
birefringence turns from one layer to the next. It reflects one circular polarisation in a band of wavelengths and lets the other go through (to a
base that absorbs it), so a right-handed shell is bright through a filter of right circular light and dark through a left one.

    Material "cholesteric" "float pitch" 355 "float pitches" 16 "float ordinaryindex" 1.5 "float extraordinaryindex" 1.6
        "integer handedness" 1 "float roughness" 0.1

| parameter | default | meaning |
|---|---|---|
| pitch | 355 | nm, one turn of the helix. The band is centred at (no + ne) / 2 times the pitch |
| pitches | 14 | number of turns |
| ordinaryindex, extraordinaryindex | 1.5, 1.6 | the band is (ne - no) times the pitch wide |
| handedness | 1 | +1 right-handed helix (reflects right circular light, Stokes V < 0), -1 left-handed |
| pitchgradient, zones | 0, 6 | the relative growth of the pitch from top to bottom, in zones of constant pitch: a broad band (gold, silver beetles) |
| ambientindex, substrateindex | 1, 1.55 | the media above and under the stack |
| roughness, uroughness, vroughness, remaproughness | 0 | Trowbridge-Reitz microfacets; 0 is a mirror |

## Optics

The reflection is the exact solution of Maxwell's equations for the stack, the 4 x 4 matrix method of Berreman (1972): the fields
(Ex, Hy, Ey, -Hx) cross a layer as exp(i k0 d D). The helix is cut in 16 layers a turn, a turn is one matrix, the turns are its power. The
result is the 2 x 2 Jones matrix of the reflection in the s and p of the plane of incidence (with the signs and phases of the renderer's Fresnel
terms), then the Mueller matrix. The matrix is tabulated by angle (46) and wavelength (4 nm) when the material is made (a second or two; the same
parameters share a table); a microfacet of a rough shell reflects with the matrix for its angle. The renderer must be polarised for the handedness to
show (`"bool polarised" true`); without polarisation the shell is a reflector of half the light of its band.

Not in it: dispersion of the indices, absorption in the layers, light that goes through (the base absorbs it).

## Tests (`cholesteric_test.cs`)

- isotropic layers give the thin film terms of the renderer (`FrThinFilmPolarised`): reflectances and phases, no mixing of s and p;
- the band is at n p (546 nm for 355 nm of pitch, n p = 550), 42 nm wide for (ne - no) p = 35.5 nm, reflects 0.95 of one circular polarisation and 0.05 of the other;
- the mirror image helix reflects the other handedness; the right-handed helix reflects V = -1;
- the band follows the cosine of the angle in the layers to the blue (546, 515, 459 nm at 0, 30, 55 degrees);
- the matrix is physical (the reflectance is within 0 and 1 and holds the polarised part).

## Scenes (`scenes/cholesteric`)

`cholesteric_pitch` (the pitch 280 to 450 nm), `cholesteric_gradient` (a growing pitch, from a colour to gold and silver), `cholesteric_handedness`
(helices right, left, right, left, seen through filters of circular polarisation made with `opticalslab` and its circular dichroism: a helix shows only through the filter of its own hand).
