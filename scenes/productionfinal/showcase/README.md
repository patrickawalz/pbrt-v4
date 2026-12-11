# Production volume showcase

Normal-size (960 wide, 256 spp / 128 mutations per pixel) scenes for the production renderers and the production volume features.
Each scene comes in three files, one per integrator:

| suffix    | integrator | what it is |
|-----------|------------|------------|
| `_volpath`| `volpath`  | the production path tracer (`Volume.Integrate` / `Volume.Transmittance`; `prodvolpath` and `production` are the same) |
| `_bdpt`   | `bdpt`     | the production bidirectional path tracer (`prodbidir`) |
| `_mlt`    | `mlt`      | Metropolis light transport; the bdpt estimator by default, the production path tracer for scene 12 (`"string pathestimator" "volpath"`) |

Run: `pbrt --outfile out.exr scene.pbrt` (the sampler lines are `independent`; the film writes `<scene>.exr`).
All three integrators of one scene should converge to the same image; differences in noise and render time are the point.
These scenes were written to be tried on your machine; only their syntax was checked (`pbrt --format`), none was rendered here.

| scene | volume features |
|-------|-----------------|
| 01_fog_room | homogeneous medium around the camera, multiple scattering, Henyey-Greenstein `g`, area + point light |
| 02_grid_smoke, 02_adaptive_grid_smoke | `uniformgrid` density grid (24^3) and `adaptivegrid` (adaptive majorants) |
| 03_rgb_grid | `rgbgrid`: RGB absorption/scattering per voxel |
| 04_cloud | procedural `cloud` medium, Henyey-Greenstein and Mie (`mie`, `reff`, `veff`) phase function |
| 05_noise_media | `cosinenoise` and `kernelnoise` media with closed-form transmittance |
| 06_atmosphere, 06_atmosphere_shadowaware | `atmosphere` medium with a sun; `"bool shadowaware" true` (Breyer and Zirr) for volpath and bdpt |
| 07_emissive_media | homogeneous emission (`Le`, `Lescale`; `emission` "ratio" and "residual") and a flame grid with `Lescale` per voxel |
| 08_aggregate_volume | volume aggregate (`aggregate`) of a grid, a cloud and a haze, sampled as one volume |
| 09_distance_sampling | per-volume `distancesampling`: density, equiangular, mis, uniform |
| 09_distance_sampling_integrator | the integrator's `equiangular`, `equiangularsamples`, `equiangulardepth` |
| 10_scattering_modes | per-volume `scattering`: multiple, single, singlepdf, absorption, none |
| 11_trackers_transmittance | per-volume `tracker` (majorant, global, decomposition) and `transmittance` (ratio, residual, tracklength, raymarching) |
| 12_oncemore_doublescattering | `oncemore` (omnee, omnee2) and `doublescattering` (plain, joint, mis). `volpath` and `mlt` only: `bdpt` does not support these volumes |
| 13_laser_beam | laser light in fog: the beam's own distance sampling |
| 14_polarised_fog | `"bool polarised" true` with Rayleigh scattering (`rayleigh`) |
| 15_spectral_media | `spectral` hero / tracking, `spectralprobabilities`, `spectralabsorption` in strongly chromatic media |
| 22_spectral_mis_overlap | two overlapping chromatic media as one `aggregate`: volpath's path-level spectral MIS (`MAGI_PATHMIS=0` gives the exact mixture to compare); bdpt and mlt keep the exact mixture |
| 23_adaptive_rgb_grid | `adaptivergbgrid` (the grid of scene 03 with refined majorants, `adaptivewalk`) |
| 24_light_cache | 308 point lights, 300 of them in a closed box: `"lightsampler" "lightcache"` (Hyperion light cache, course 7.2) against `bvh`; `volpath` only; the cache pre-pass costs a few seconds before the first sample |
| 25_shading_choice | `"string shadechoice" "stochastic"` (course 4.2.5) against both-shading, single scattering; `"string lightsegments" "path"` (course 4.3) against the control, multiple scattering; `volpath` only |
| `*_integralvolpath`, `*_integralbdpt`, `*_mlt_integralvolpath`, `*_jrlt_integralvolpath`, `*_mlt_integralbdpt`, `*_jrlt_integralbdpt` | Every scene above (01-25) again with the new engines: the `volpath` file with `integralvolpath`, the `bdpt` file with `integralbdpt`, and the `mlt` file with `integralvolpath` or `integralbdpt` as its path estimator (`*_jrlt_integralvolpath` and `*_jrlt_integralbdpt` are the same with `jrlt`, chain starts `hilbert`). Only the Integrator line and the output name differ from the original, so each image compares directly with its `volpath` / `bdpt` / `mlt` counterpart. |
| 16..21 | the checked test scenes (bidir rooms, caustic, regularize, point light fog, laser fog, twilight) at normal size |

Notes: volumes that gather light themselves (single scattering, distance sampling other than density, emission) take only the
`s <= 1` strategies of `bdpt`/`mlt`, so those scenes show the production path's estimator inside the bidirectional ones.
