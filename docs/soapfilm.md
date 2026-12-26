# Soap film dynamics and multilayer shells

`soapfilm` is a float texture that gives the thickness of a draining soap film. It is meant to drive the thin film
material, so that a bubble shows the colours of Newton that move with the age of the film.

    Texture "soap" "float" "soapfilm" "float time" 5 "float marangoni" 0.5 "float swirl" 0.8
    Material "thinfilm" "float layereta" [ 1.33 ] "float layerthickness" [ 100 ]
        "texture layerthicknessscale" "soap" "float substrateeta" 1
    Shape "sphere"

The texture is read in the space of the bubble: the centre of the bubble is the origin of the texture space (put the
`Translate` of the bubble around the texture, or use the sphere at its own origin), and the top of the bubble is +z.

## The law

Gravity drains the film from the top. At depth `s` below the top (0 at the top, 1 at the bottom) and after `time` seconds
the thickness is

    h = drainage * sqrt((s + top) / time)   nanometres

so the top thins first and the film below it is thicker: the bands of the colours go down with the time until the top
reaches the black film (a few nanometres). The surface flow of Marangoni is a multiplier `exp(marangoni * FBm(q))`, with
`q` the direction on the sphere scaled by `frequency` and turned about z by `swirl * time * (0.3 + s)`: the swirls of the
film turn faster toward the equator. The thickness never goes under 2 nm. The texture returns the thickness divided by
100, so with `"float layerthickness" [ 100 ]` the scale is in nanometres.

| parameter | default | meaning |
|---|---|---|
| time | 5 | age of the film in seconds |
| drainage | 1100 | nm at one second at the depth of 1 |
| top | 0.02 | offset of the depth, so that the very top is not zero |
| marangoni | 0.5 | strength of the swirls (0: none) |
| swirl | 0.8 | speed of the turning of the swirls |
| frequency | 2.5 | scale of the swirls on the sphere |
| octaves | 5 | octaves of the noise |

## Multilayer shells (beetles and Morpho)

The multilayer reflectors of beetles and butterflies are the `bragg` material (a mirror of films repeated `layerrepeat`
times). `beetle_multilayer` shows the colour moving from blue to red as all the films are made thicker.

## Scenes

`scenes/thinfilm`: `soap_times` (the age 1, 2, 5, 12 and 30 s), `soap_swirl` (the strength of the swirls 0 to 1.2),
`beetle_multilayer`. They use polarised volpath, the independent sampler and the scatter pass order.
