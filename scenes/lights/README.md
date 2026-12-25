# Physical units of the lights, and IES luminaires

Parameters (read in one place for all lights, `src/pbrt/lightunits.cs`; the names are those of SuperLuxCore):

| parameter | meaning |
|---|---|
| `float power` | power in watts. The luminous flux is `power x efficacy` lumens. Without an `efficacy` the power is taken as lumens (what `power` was before). |
| `float efficacy` | luminous efficacy in lm/W (`efficiency`, as SuperLuxCore spells it, is read too) |
| `bool normalizebycolor` | default true. With a power (or an illuminance) the colour of the light changes its hue and not its flux. False: the colour also scales the flux, as in pbrt. |
| `float gain` / `rgb gain` | factor after the normalisation (`scale` does the same; they multiply). An rgb gain tints the light and scales it by its luminance. |
| `float temperature` | blackbody of that temperature in kelvin, tinted by the rgb colour of the light if it has one; always normalised photometrically |
| `float illuminance` / `float irradiance` | lights at infinity: lux, or W/m^2 times the efficacy |

A light that is given a power emits exactly that luminous flux (point 4pi, spot cone integral, area light pi x area x sides, luminaire the integral of its profile).

Spot lights also take `string falloff` (`smoothstep`, pbrt's, or `power4`, SuperLuxCore's) and `bool cosinecompensation` (intensity divided by the cosine of the angle to the axis, off by default).

IES (LM-63) luminaires: `string iesfile` on a `point` light (or a `goniometric` light), and on `AreaLightSource "diffuse"`.

* point/goniometric: the axis of the luminaire (nadir of the file) points from `from` to `to` (default down, -z); `bool flipz` turns it around. With a power the profile is scaled so that the luminaire emits that flux; without one the candela of the file are used as they are (`bool iesnormalize true`: mean intensity 1 cd, as SuperLuxCore does).
* area light: the nadir is along the surface normal (each side of a two-sided light, the back one turned about the reference axis), `vector3 iesreference` (default x) is where the horizontal angle of the file starts. The profile is divided by its cosine-weighted mean, so the power of the light is that of the same light without the file.
* file support: types A, B and C; all horizontal symmetries; TILT=NONE/INCLUDE/file (read, not applied); the 1986 to 2019 headers; comma separated numbers; candela multiplier and ballast factors. A file that cannot be used is an error with the reason.
* EULUMDAT (`.ldt`, or a file that has the lines of its header and no `TILT=`): all five symmetry indicators (none, vertical axis, C0 to C180, C90 to C270, both), the angles of all the planes or only of the planes that hold data, decimal commas, several lamp sets. The intensities are in cd per 1000 lm of the lamps, so the luminaire has the candela of the file times the flux of its lamps over 1000 (a file without a lamp flux is taken as 1000 lm). `ies/downlight.ldt` and `ies/washer.ldt` are the two luminaires of the IES samples in this format, and `lights_ldt_downlight`, `lights_ldt_washer` give the same images as the IES scenes.

`make_ies.py` writes `ies/*.ies`; `make_scenes.py` writes the scenes (a control and its variants: `lights_control_point` and `lights_units_power_efficacy` give the same image).

## Area light power is the power of the whole object

`AreaLightSource "diffuse"` with a `power` emits that flux for the whole shape statement, as in SuperLuxCore: a `trianglemesh` or `bilinearmesh` of many faces shares the power by area. (pbrt-v4 gave every triangle the whole power, so a quad of two triangles emitted twice its power.) A shape alone is not changed.

## TM-25 ray files (`rayfile` light)

`LightSource "rayfile" "string filename" "ies/led_panel.TM25RAY"` is a luminaire measured as rays (ANSI/IES TM-25-13 binary, version 2013). Parameters:

| parameter | meaning |
|---|---|
| `string filename` (`rayfile`) | the `.TM25RAY` file |
| `float power`, `float efficacy` | the flux, as for every light. Photometric files (and files with a spectrum) have their own flux and need none. A radiometric file without spectral data needs `power` or `efficacy`. |
| `point3 from`, `point3 to`, `bool flipz` | the emission axis (+z of the file) |
| `float unitscale` | length of one file unit (mm) in scene units, default 0.001 |
| `integer positionresolution` | cells per side over the emitting area, default 32 |
| `integer directionresolution` | cells per side of the equal-area direction grid, default 64 |

How it works: the rays are moved along their lines to one plane, and their flux is binned into position x direction cells; the light emits from that density (position by a 2D piecewise-constant distribution, then a direction cell, then a uniform direction inside it). Emission and `SampleLi` use the same density, and it is unbiased with respect to the binned function. The only approximation is the binning (the load prints the mean rays per occupied cell; raise the resolutions for files with many rays). The light is a surface emitter that cannot be hit by camera rays, so bdpt and volpath agree on it.

Limits: only version 2013 files; the Stokes columns are ignored (unpolarised emission); a per-ray wavelength or per-ray spectrum is summed into one spectrum for the whole source (the colour does not vary with angle); a file with a damaged layout or size is an error with the reason (the reader checks the size to the byte).

Scenes: `lights_tm25_panel` (400 mm Lambertian panel, 1000 lm, the same as `lights_area_lambertian`), `lights_tm25_beam` (lensed LED, 3 W radiometric) and `lights_tm25_beam_1000lm`. `make_tm25.py` writes the two files.

## Library of photometric files

`ies/library/` holds 28 real and test IES and EULUMDAT files (see its README for flux and peak of each). All load with `iesfile`.

## ATLA S001 / TM-33 files (`iesfile` with an `.xml` or `.json` file)

`iesfile` also takes an ATLA S001 / ANSI-IES TM-33 luminaire file (XML or JSON), on point and area lights, with the same axis, power and efficacy rules as an IES file. The format is found by its content (a file that starts with `<` or `{`). Dialects read: the draft `ATLA_S001_A` and TM-33-18 (`IntData h= v=` inside `LuminousIntensity`), the TM-33-23 drafts (`IntensityData horz= vert=` directly in `LuminousData`, or in an `IntensityDistribution` with `HorizontalAngles`/`VerticalAngles`), the JSON form (arrays `h`, `v`, `IntDataSymm`), roots `ATLA_S001_A`, `IESTM33`, `IESTM33-22`, `LuminaireOpticalData` (with or without a namespace), XML 1.1 declarations. Photometry type A, B or C comes from `PhotometryType` or the type of the `Gonioradiometer`.

* The symmetry is the one of the planes that the table has (the `Symm` element says the same). A table with a missing or repeated value, a negative or non-numeric intensity, or angles outside the range of the photometry is an error with the reason.
* Scale: values are candela times `Multiplier`. With `AbsolutePhotometry false` the table is a distribution of the flux of the emitter, scaled so that it has the `LuminousFlux` (or the `RatedLumens`). A `Units` of cd/klm or Relative inside the intensity block is taken per kilolumen of that flux.
* Several emitters, or a `Quantity` above one, are added in the far field (on the union of their angles, exact at the angles of each emitter). The positions of the emitters, the emission areas and the spectra are not used; the colour temperature is kept as the keyword `ATLA_CCT`. A quantity of -1 or 4294967295 (written by some tools for "not given") is read as 1.
* Photon, radiant and spectral intensities are not luminous: a file that has only those is an error.
* No external content is read (DTDs are refused).

`make_atla.py` writes `ies/downlight.atla.xml` and `ies/washer.atla.json` from the IES files; `lights_atla_downlight` and `lights_atla_washer` give the images of `lights_ies_downlight` and `lights_ies_washer`. `ies/library/atla/` holds 12 sample files (the draft sample as XML and JSON, TM-33-18 lamp samples, two TM-32 BIM luminaires, TM-33-23 samples).

## Exposure of the test scenes

The lights are in physical units, so a 1000 lm luminaire lights a 6 m room to several nits and the raw image is far above 1. Every scene here has `"float iso" 8` on its Film (an exposure of 0.08) so that it opens at a sensible brightness without an auto exposure. The pools of the narrow beams still clip a little, as they should; the EXR values scale with the iso, so compare scenes at the same iso.

## Lasers, temperature and gain (SuperLuxCore parity)

- `laser` and `laser2` read `efficacy` (power in watts x efficacy = lumens), `gain`, and `normalizebycolor` (`laser2`, where the beam has a spectrum or colour; a single spectral line has no colour, so `laser` reads and ignores it). Without an efficacy the power is as before.
- `temperature`: as in LuxRender (0.7 and 0.8) the light is the spectrum of a blackbody, Planck's law and not a table, scaled so that its largest value in 380 to 720 nm is 1. A light without a power has the luminance of that spectrum (683 times its product with the CIE y, thousands of nits, as in LuxRender); a light with a `power` or `illuminance` divides out the luminance of the whole spectrum, the blackbody included, so the flux is the power at any temperature (what LuxRender does with its area lights). `temperature.normalize true` divides the unnormalised light by 89159.6 (SuperLuxCore). SuperLuxCore's RGB `TemperatureToWhitePoint` layer is not used: it is a device of its RGB engine, whose own spectral path uses the same Planck spectrum.
- `distant` takes `theta`, the half angle in degrees of LuxRender's and SuperLuxCore's distant light: a uniform cone (the `sun` without limb darkening, angle 2 theta) with the irradiance of the distant light.
- `gain.normalize`: when written true on a light without a power or illuminance, the colour is divided by its luminance. `lux2pbrt.py` always writes it for material emission.
- Not the same model: the SuperLuxCore laser is a uniform collimated disc of `radius`; Magi's lasers are Gaussian beams.

### Beam scenes (a faint fog makes the beam visible, iso 30)

- `lights_laser_efficacy`: `laser`, 10 mW at 300 lm/W = 3 lm.
- `lights_laser_watts`: the same beam as radiant watts (a `laser` without an efficacy is in watts); the image of the previous one.
- `lights_laser_gain`: the first with `gain` 0.5, half of the light.
- `lights_laser2_red_normalized` / `lights_laser2_red_unnormalized`: `laser2` with a red colour, 3 lm with `normalizebycolor` (default) and the colour scaling the flux without it.

## Options that follow LuxRender and SuperLuxCore (all off by default)

- Area light `"bool defaultpower" true`: an area light not given a `power` has 100 W, one not given an `efficacy` has 17 lm/W, each by itself (so `power 50` alone is 850 lm, and no power at all is 1700 lm). Without it the radiance `L` is used as in pbrt-v4, and a power alone is lumens.
- Spot light `"string fluxnormalization" "linearcone"`: the power is divided by `2 pi (1 - (cosStart + cosEnd) / 2)`, which is exact only for a falloff linear in the cosine. With `"falloff" "power4"` (the falloff of both renderers) the light then emits less than its power (55% for 40 degrees with a delta of 25); the default `"exact"` divides by the flux of the falloff.
- `sky2`: the sky of Hosek and Wilkie with LuxRender's defaults (turbidity 2, ground albedo 0, no sun disc, the sky below the horizon is the sky at the horizon, `gain`). Above the horizon it equals `hosek` with `sun` false and albedo 0 (checked on a lit plane: 0.013541 against 0.013544).
