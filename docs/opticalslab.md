# opticalslab: optical activity and dichroism (colour change)

`Material "opticalslab"` is a smooth plate of a transparent material with an optically active and dichroic interior: a quartz plate, a sugar solution, a pleochroic crystal (tourmaline, iolite, andalusite), a film that polarises, a medium with a circular dichroism band. It is made for the polarised render engine (`"bool polarised" true`): the interior is an exact Jones matrix, turned into a Mueller matrix, and the faces are the Fresnel factors of the plate. Without polarisation the plate is an absorbing slab with the mean of the two axes.

Polarisation is carried only at surface events in Magi (not along the rays in a medium), so the interior is the plate itself: it has a thickness, in millimetres, and the light goes through at its own angle (the path in the plate is `thickness / cos(theta_inside)`).

## Parameters

| name | unit | meaning |
| --- | --- | --- |
| `thickness` | mm | thickness of the plate (default 1) |
| `eta` | | index of refraction, as in the other dielectrics (default 1.55) |
| `rotation` | degrees/mm at 589.3 nm | optical rotation; positive is dextrorotatory (the plane turns clockwise as seen facing the source) |
| `rotationresonance` | nm | the resonance of the Drude dispersion `rho = A / (lambda^2 - lambda0^2)` (default 132: quartz) |
| `rotationspectrum` | degrees/mm | rotation as a spectrum, instead of `rotation` and the dispersion |
| `absorption` | 1/mm | intensity absorption, equal for both axes (spectrum or float) |
| `absorption1`, `absorption2` | 1/mm | intensity absorption of light polarised along the first and the second axis (added to `absorption`) |
| `circulardichroism` | 1/mm | alpha_left - alpha_right of the circular dichroism (a spectrum can be a Cotton band) |
| `axis` | degrees | direction of the first axis, from the first tangent (dpdu) of the surface |
| `displacement` | | as in the other materials |

Quartz is the default of the dispersion: 21.72 degrees/mm at 589.3 nm gives 48.9, 41.5, 25.5 and 16.5 degrees/mm at 404.7, 435.8, 546.1 and 670.8 nm (tested). A strong dichroism (`absorption1` 60, `absorption2` 0, thickness 0.1) is a polariser that absorbs the light polarised along `axis`.

## What is exact

* The Jones matrix of the interior is `exp(d G)` with `G = [[-a1/2, rho + i Delta/4], [-(rho + i Delta/4), -a2/2]]` per mm, in the frame of the axis, evaluated in closed form and checked against a Runge-Kutta integration (test `JonesIsTheExponentialOfTheGenerator`).
* The sense and the size of the rotation do not depend on the azimuth of the ray, on the side of the plate, or on the way the light is traced (radiance or importance); the dichroism follows the axis of the plate, not the frame of the light (tests `RotationTurnsThePlane`, `DichroismFollowsTheAxis`).
* Slabs in a row (a polariser, a plate, an analyser) keep the frames (test `SlabsInRowKeepTheFrames`).
* The clear plate keeps the energy: reflected plus transmitted is 1 (test `ClearSlabKeepsTheEnergy`), with the reflections between the two faces added.

The render is unbiased; the transmission and the reflection are chosen with a probability and the sample carries the other.

## Scenes (scenes/opticalslab)

The light is a D65 panel behind; the camera looks through the stack. The strips are in order of increasing thickness from the left.

* `opticalslab_quartz_crossed`, `opticalslab_quartz_parallel`: quartz plates of 0.25, 0.5, 1, 2, 4 and 8 mm between crossed and between parallel polarisers (the colours of the dispersion of the rotation).
* `opticalslab_sugar`, `opticalslab_invertsugar`: columns of 50 to 300 mm of a sucrose solution (dextrorotatory) and of invert sugar (levorotatory) between crossed polarisers.
* `opticalslab_sense`: a plate of each hand between a polariser and two analysers at 100 and 80 degrees; the dark half tells the sense.
* `opticalslab_pleochroic`: pleochroic plates with the axis at 0 to 150 degrees, seen through a polariser (top) and without (bottom).
* `opticalslab_circular`: a Cotton band of circular dichroism of both signs between crossed polarisers.

Colour change (alexandrite) needs no special code: it is a reflectance or absorption spectrum with two windows, seen in the spectrum of the light; the lamp and LED spectra of `docs/lamps.md` and `docs/led.md` change the colour.
