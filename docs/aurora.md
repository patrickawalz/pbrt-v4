# Aurora medium

`MakeNamedMedium "aurora" "string type" "aurora" ...` is an emission-only medium for the light of an aurora (or of any thermospheric emission) seen from the ground, from a high-altitude aircraft or from orbit. It is built in two layers.

1. **A general emission volume.** Any aurora that is fed in is rendered: the emission rate of each *feature* (a line or a band system) at a point is

       eps_k(x) = Q(footpoint(x)) * P_k(h(x), E0(footpoint(x)))  +  G_k(x)      [photons m^-3 s^-1]

   `Q` (mW/m^2) and `E0` (keV) are maps of the precipitating electrons on a reference altitude, the footpoint is where the magnetic field line through `x` meets that altitude, `h` is the altitude, `P_k` is the profile of feature k per unit flux and `G_k` is a 3D grid of rates of any origin (a simulation, a measurement). Either term may be absent.
2. **A reference model of `P_k`**: a thermosphere in diffusive equilibrium, the deposition of the electron energy (Rees range, a beta-shaped dissipation function), ionisation at 35 eV per pair and, per feature, a yield, a radiative decay rate and the quenching by N2, O2 and O. It is a stand-in, and every part can be replaced by `profile_<name>`.

The emission goes through the Medium interface (`sigma_a Le`, absorption a millionth of the majorant), as in the glow discharge, so every integrator works: volpath, bdpt, the integral variants and mlt, polarised or not, with next event estimation of the emission (`emission_nee`) and with the exact sampling of the lines (`wavelengthfraction`).

## Units and frames
A scene unit is `metersperunit` metres (default 1). The coordinates are those of pbrt (left-handed): with `y` up and magnetic north along `+z`, east is `+x`. `p0`, `p1` (required) are the box of the medium in the medium space. The planet has radius `planetradius` (6371000 m) and its centre is `center` (default `(0, -R/metersperunit, 0)`, the surface at `y = 0`).

## Parameters
| Parameter | Default | Meaning |
|---|---|---|
| `point3 p0`, `p1` | required | box of the medium |
| `float metersperunit` | 1 | metres per scene unit |
| `float planetradius` | 6371000 | m |
| `point3 center` | below the origin | centre of the planet |
| `string field` | `dipole` | `dipole` (L-shell mapping), `radial`, or `uniform` (straight lines along `fielddirection`, altitude along `up`) |
| `float magneticlatitude` | 67 | degrees, at `location` (dipole axis from it and `north`), or give `vector3 axis` |
| `point3 location`, `vector3 north`, `vector3 up` | origin, +z, +y | where the magnetic latitude is given; horizontal north; up (uniform) |
| `point3 mapcentrepoint` | `location` | the point whose footpoint is the centre of the maps |
| `float mapsize` | 1000 1000 | east and north size of the maps, km |
| `float referencealtitude` | 110000 | m, where the maps are given |
| `float fluxmap`, `integer mapnx`, `mapny` | | `Q` in mW/m^2, rows from the south |
| `float energymap` or `float energy` | 5 | `E0` in keV (map, or one value) |
| `float arcs` | | groups of nine: `x0 y0 x1 y1 x2 y2` (quadratic curve, km from the centre of the map), `width` (FWHM, km), `flux`, `energy`; rasterised to `mapnx` by `mapny` (256 by default) |
| `float raydepth`, `rayperiod`, `integer seed` | 0, 10 km, 1 | rays: modulation of the flux along each arc |
| `string features` | oi5577 oi6300 n2p1ng n2p1p n2p2p | the features; others need `lines_<name>` |
| `float yield_<name>`, `decay_<name>`, `branch_<name>`, `quench_<name>` | presets | photons per ion pair, decay rate (1/s, 0 prompt), share of decays that is the feature, quenching coefficients N2, O2, O (cm^3/s) |
| `float scale_<name>` | 1 | multiplies the emission of a feature (profile and grid): the colour balance, whatever the model |
| `float lines_<name>`, `mass_<name>` | | custom feature: pairs of wavelength (nm) and share of photons; atomic mass for the Doppler width |
| `float profile_<name>` | | replaces the model: 41 energies (log, 0.1 to 100 keV) by 801 altitudes (60 to 860 km), photons m^-3 s^-1 per mW/m^2 |
| `float grid_<name>`, `integer gridnx`, `gridny`, `gridnz`, `point3 gridp0`, `gridp1` | | rates (photons m^-3 s^-1, x fastest, trilinear) added to the map term |
| `float exospherictemperature`, `density120`, `temperature` | 1000 K, 3.4e17 4.7e16 7.5e16 m^-3 (N2 O2 O), 1000 K | model atmosphere; Doppler temperature of the oxygen lines |
| `float voxelsize` | 25 | km: the voxels of the grid of majorants |
| `float controlsamples`, `wavelengthfraction`, `bool emission_nee`, `integer emission_nee_res` | 8, 0.5, true, 32 | collisions across a voxel; the rest as in the glow discharge |

## Presets and calibration
`oi5577` (557.73 nm, O(1S), A about 1.2/s, quenched by O2), `oi6300` (630.03, 636.38, 639.17 nm, O(1D), A 0.0085/s, quenched by N2, O2, O), `ni5200` (orange-yellow N doublet, long-lived), `halpha` (656.3 nm red) and `hbeta` (486.1 nm blue-green) of proton aurora, and the visible bands of N2+ first negative, N2 first positive and N2 second positive (the tables of the glow discharge). The yield of a preset is of the whole band system; the visible share is applied.

Calibration: radiance is `683.002/(4 pi) * metersperunit * eps_k * E_k` per scene unit of path, with `E_k` the energy of a visible photon of the feature and the unit-radiant-power line spectrum. The column emission rate in rayleighs is `1e-10 * integral eps dz` (photons m^-2 s^-1 over 4 pi sr, with dz in metres), so a radiance in W m^-2 sr^-1 is that times `1e10 / (4 pi) * E_k`.

## What is approximate
* The yields (photons per ion pair) and the quenching rates are order-of-magnitude defaults. Replace them with `yield_<name>`, `quench_<name>`, or give measured/simulated profiles with `profile_<name>` or `grid_<name>`.
* The dissipation function is a beta function, not the tabulated function of Rees; backscatter is ignored; the atmosphere is a smooth model (not MSIS) with the densities at 120 km as input.
* No scattering by the lower atmosphere, no absorption (the medium is emission-only and optically thin). Compose with the atmosphere medium for that.
* The majorant grid covers every voxel that can emit (conservatively), so the estimates are unbiased; the NEE density is a bound sampled at 27 points of each box with a floor, positive wherever the medium may emit.
