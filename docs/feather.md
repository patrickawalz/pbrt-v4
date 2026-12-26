# Feather barbule structural colour (feather.cs)

`Material "feather"`: the cortex plus rows of melanin rods (with air holes) in keratin that colour peacock, kingfisher, starling and hummingbird
feathers (Zi et al., PNAS 2003; Stavenga et al., Proc. R. Soc. B 2011). A polarised, absorbing multilayer solved with 4 x 4 Berreman matrices
(complex tensors, uniaxial Maxwell Garnett rod rows, keratin spacers, absorbing melanin base), tabulated by angle, rod azimuth and wavelength.

Parameters: `latticespacing` (150 nm), `roddiameter` (0.57 spacing), `rowspacing` (0.866 spacing), `holefraction` (0.4), `rodlayers` (10),
`cortexthickness` (150 nm), `keratinindex` (1.56), `melaninindex` (2.0), `melaninabsorption` (0.1), `rotation`, `orientation` ("u", "v",
"circular", "radialuv"), `roughness`/`uroughness`/`vroughness`.

Behaviour: the spacing sets the colour (about 2 n_eff x row spacing), the rows set the saturation, the band moves to the blue with the angle. The
direction of the rods changes the colour only a little for real spacings (the crystal is too fine to diffract, so it acts as an effective layered medium).
Scenes in `scenes/feather` (spacing, eye rings, rows); tests `Feather.*`.
