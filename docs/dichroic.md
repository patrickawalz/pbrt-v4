# Dichroic glass and interference filters

`Material "dichroic"` is a plate of glass with a coating of thin films (a Bragg mirror) on its face. The coating reflects a band of wavelengths and
lets the rest go through, so the reflected and the transmitted colours are complementary, and both move to the blue as the plate turns. The light goes
straight through the plate (parallel faces), as through `thindielectric`.

    Material "dichroic" "float layereta" [ 2.35 1.46 ] "float layerthickness" [ 58.5 94.2 ] "integer layerrepeat" 8
        "float glasseta" 1.52 "float glassthickness" 3 "spectrum glassabsorption" [ 380 0.5 520 0.45 600 0.05 780 0 ]

| parameter | default | meaning |
|---|---|---|
| layereta, layerthickness | (required) | the films of one cell from the air to the glass, in nm; a quarter-wave stack for the wavelength l0 has d = l0 / (4 n) |
| layerrepeat | 1 | number of cells |
| glasseta, glassthickness | 1.52, 3 | index and thickness (mm) of the glass |
| glassabsorption | 0 | 1/mm, float or spectrum: tinted glass |
| coatboth | false | the coating on both faces (false: only the face of the side of the normal) |

The films are the closed-form Bragg mirror of the renderer (`FrBraggPolarised`, both polarisations with their phases, so a polarised render gets the retardance
of the coating). The plate is the ladder of incoherent reflections between its faces, for each polarisation: reflected Rf + (1 - Rf)(1 - Rf') Rb a^2 / (1 - Rf' Rb a^2),
transmitted (1 - Rf)(1 - Rb) a / (1 - Rf' Rb a^2); the first reflection keeps the phase of the coating, the rest is intensity.

Tests (`dichroic_test.cs`): R + T = 1 for clear glass on either side, with the coating on one face or both; the band reflects 0.999 and transmits 0.001 at its centre and passes 0.88 beyond it;
the band moves from 550 to 488 nm at 53 degrees; the tint of the glass takes exp(-alpha d / cos) of what goes through.

Scenes (`scenes/dichroic`): `dichroic_colours` (coatings tuned to 450 to 650 nm), `dichroic_angle` (one coating at 0 to 62 degrees), `dichroic_tint` (tinted glass, coating on both faces).
