# opal: play of colour

`Material "opal"` (`src/pbrt/opal.cs`, tests in `opal_test.cs`) is precious opal: the colour of a lattice of silica spheres in domains.

## Model

* A domain is a face-centred cubic lattice of spheres of the diameter D. Its planes (111) are a Bragg mirror: a cell of two films (the plane of the centres of the spheres and the plane between them, with the indices of the effective medium of each) of the spacing d = 0.8165 D, repeated for the planes of the domain (`cells`). The reflectance and the phases of the two polarisations are the closed form of Yeh (`FrBraggPolarised`), as in `bragg`; the wavelength is the Bragg condition `lambda = 2 sum t_i sqrt(n_i^2 - n_host^2 sin^2 theta)` (tested to 0.1 percent at 0, 25 and 45 degrees: 559, 507 and 395 nm for the default sphere of 240 nm), so the colour changes with the angle: the play.
* The spheres of a domain differ a little in size from one end to the other (`polydispersity`): the domain is five mirrors in series with the spacings (1 +/- 0.03, +/- 0.015, 0) of the first, each reflecting what the ones before it let through. A perfect lattice has a band of 5 nm; this has about 50 nm, as a real stone has.
* The domains are the cells of a 3D Voronoi diagram of the stone (`domainsize`, in the units of the scene). Each has its own axis (the normal of its planes, in a cone of `tilt` degrees around the normal of the surface), its own diameter (`diametervariation`) and its own chance of having no lattice (`coverage`: the potch, the body only). That is the patchwork or harlequin pattern. `seed` changes it.
* The layer of a domain (`OpalDomainBxDF`) reflects as a mirror about the planes, with the Bragg reflectance at the angle to their normal, and lets the rest go straight through. A reflection that would go below the stone is none (so the layer is reciprocal).
* The stack is: the smooth surface of the stone (the mean index of the lattice, about 1.4) over the layer of the domain over the body (a Lambertian base, `reflectance`: 0.04 is a black opal, 0.7 a white one). The layered random walk of the renderer puts them together (every reflection between the surface, the lattice and the body, the total internal reflection, the polarisation of the Bragg mirror).

## Parameters

| name | default |
|---|---|
| `float spherediameter` (nm) | 240 (green at the normal) |
| `float diametervariation` | 0.12 |
| `float polydispersity` | 0.03 |
| `float domainsize` (scene units) | 0.05 |
| `float tilt` (degrees) | 35 |
| `float coverage` | 0.85 |
| `float sphereindex`, `float voidindex` | 1.46, 1.33 (1.0 for the air of a dry hydrophane) |
| `integer cells` | 100 |
| `spectrum reflectance` (the body) | 0.04 |
| `integer seed` | 1 |
| `integer maxdepth`, `integer nsamples`, `bool polarisedinside` | 100, 1, false |

## Tests

The peak and its shift with the angle (above), the saturation of the mirror (0.99), the width of the band of the domain, the mirror about the planes and its own inverse, the energy of the layer (R + T = 1), and the energy of the whole stone: a white body with a lattice that does not absorb returns every bit of the light (0.997 to 1.003 at three angles and four wavelengths).

## Scenes (scenes/opal)

`opal_black`, `opal_white` (the body), `opal_diameters` (200, 240, 290 nm: blue, green and red), `opal_aligned` (planes parallel to the surface against a tilt of 35 degrees), `opal_hydrophane` (air in the voids: a higher contrast and a broader band). The colour is a narrow band: the renders show it more cleanly with many samples per pixel.

Not modelled: the roughness of the stone, the pinfire and the thickness of the domains below the 100 cells, the polarisation of the light that the body returns (it depolarises).
