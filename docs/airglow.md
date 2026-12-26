# Airglow medium

`MakeNamedMedium "airglow" "string type" "airglow" "point3 p0" ... "point3 p1" ... "float metersperunit" 1000` is the light of the night sky from shells of the upper atmosphere, an emission-only medium separate from the aurora.

Each feature is a Gaussian shell around the planet: `eps(h) = R * 1e10 / (sigma sqrt(2 pi)) * exp(-(h - h0)^2 / 2 sigma^2)` photons m^-3 s^-1, with `R` its brightness straight up in rayleighs. The brightening towards the horizon (van Rhijn) comes from the geometry of the curved shell, not from a formula (test `SlantViewFollowsVanRhijn`).

| Parameter | Default | Meaning |
|---|---|---|
| `point3 p0`, `p1` | required | box of the medium; reach below `y = 0` to see to the horizon |
| `float metersperunit`, `planetradius`, `point3 center` | 1, 6371000, below origin | units and planet |
| `string features` | oi5577 oi6300 na5890 continuum | oi5577 (96 km, 8 km FWHM, 250 R), oi6300 (250 km, 60 km, 100 R), na5890 (92 km, 10 km, 40 R), continuum (90 km, 12 km, 1100 R, 420 to 700 nm); others by `float lines_<name>` (wavelength nm, photon share pairs) and `mass_<name>` |
| `float rayleighs_<name>`, `altitude_<name>`, `width_<name>` | per feature | brightness (R), altitude (km), full width at half maximum (km) |
| `float wavelength` (km), `wavedepth`, `wavephase`, `float wavedirection` (x z) | 0 | gravity wave across the sky, factor `1 + depth sin(...)` |
| `float patchsize` (km), `patchdepth`, `integer seed` | 0 | smooth patches of mean one |
| `float voxelsize` (km), `controlsamples`, `wavelengthfraction`, `bool emission_nee` | 25, 8, 0.5, true | sampling, as in the aurora and the glow discharge |

Not included: stars, zodiacal light, moonlight and scattered light of the lower atmosphere: use a distant light for the moon and the atmosphere medium for scattering.
