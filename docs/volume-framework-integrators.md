# volpath and bdpt on the volume framework

Not in pbrt-v4. Since this change no integrator walks a medium by itself: a ray in a medium is given to the volume of
that medium (`Volume.Integrate()`, `productionvolume.cs`, after Fong et al., "Production Volume Rendering", SIGGRAPH
2017 course), which answers with the next point of the path and the weight of the step.

| Integrator | Before | Now |
|---|---|---|
| `production` | `Volume.Integrate()` | unchanged |
| `volpath` | its own loop of delta tracking (the shared walk, `cpu/pathwalk.cs`) | the path tracer of the framework: `VolPathIntegrator` is a `ProductionPathIntegrator` |
| `bdpt`, and `mlt` through it | the shared walk | the shared walk, whose ray in a medium is `Volume.Integrate()` |

## volpath

`Integrator "volpath"` and `Integrator "production"` are one path tracer (`cpu/productionpath.cs`). Every medium is
integrated the way its own parameters say: `scattering`, `tracker`, `transmittance`, `spectral`, `distancesampling`,
`lightsampling`, `doublescattering`, `oncemore`. Under `volpath` these were read and, except for `tracker` and
`transmittance`, ignored.

What the path tracer of the framework took over from volpath: `bool regularize`, the visible surface of the first hit
(for the denoising buffers) and the subsurface scattering of a BSSRDF.

The points that volpath's own walk put on a ray and lit itself are the framework's now, as one shared piece
(`VolumeSegmentDensity`, `Volume.SegmentShare`, `VolumeDirectWeight` in `productionvolume.cs`). The parameters of the
integrator are the same as before, and `production` takes them too:

| Parameter of `volpath` and `production` | What every volume then does on a ray |
|---|---|
| `bool equiangular` | A point about a point of a light with a position (point, spot, area), or across the beam of a laser, which has no point to take the angle from (`GaussianBeamLight.SampleDistance`). As `"distancesampling" "mis"` on every medium |
| `integer equiangularsamples`, `integer equiangulardepth` | So many of those points for the paths of fewer scatterings than the depth, one beyond |
| `bool uniformdistance` | A point at a uniform distance along a ray of finite length, for any light |
| `bool shadowaware` | In an atmosphere medium, a point in the part of the ray that the sun or a distant light reaches past the planet (`ShadowAwareDistance`), drawn with the density of the wavelength that samples |

A medium can still ask for its own with `"string distancesampling"`; a laser is then sampled across its beam there too,
which it was not before.

The weights are those of the framework: for the light of one light, the collision of the walk has mu_t W / (mu_t W + p)
and each point p_k / (mu_t W + p), with p the sum over all the points of the ray of their densities at the place. The
same object gives p to both sides, so they add up to one. Light found by a sampled direction that leaves the scene (an
infinite light) takes the weight of the collision that it left as well; without that the uniform point rendered 4.7%
too bright under an infinite light.

Checked against the old volpath with the same options (Magi, a C# port of pbrt-v4):

| Scene | Options | old volpath | new volpath |
|---|---|---|---|
| two laser beams in fog, 2048 samples | `equiangular` | 0.02804 | 0.02806 |
| the same, noise at 64 samples (RMSE over the mean) | `equiangular` | 12.6 | 8.3 |
| | `equiangular`, 4 samples to depth 1 | 9.0 | 7.7 |
| | none | 76 | 105 |
| density grid, a point and an infinite light, 256 samples (reference 0.15676) | `equiangular` | 0.15678 | 0.15685 |
| | `uniformdistance` | 0.15672 | 0.15684 |
| | both | 0.15668 | 0.15668 |
| twilight sky of the atmosphere medium, 1024 samples | `shadowaware` | 0.6015 | 0.6052 |
| the same, noise at 64 samples | `shadowaware` | 1.18 | 1.17 |
| | none | 2.24 | 3.12 |

The twilight sky differs by 0.6% in the mean (1.4% in red) with a noise of about 1% of the mean at that sample count;
polarised (S1) it is 0.0345 before and 0.0348 after. Fog with two point lights agrees within its noise for every
combination of the options. A sphere with a subsurface material and `regularize`: 0.4398 before, 0.4395 after.

## bdpt and mlt

A bidirectional renderer keeps the densities of a path in its vertices and weighs its strategies by them, so it cannot
take a volume of multiple scattering as a closed box. It asks for the walk of collisions (`VolumeContext.tracked`) and
makes the multiple scattering volume that tracks (`MultiScatterHeterogeneousVolume`), homogeneous medium or not. That
volume

* reports every collision to the renderer (`VolumeServices.Collision`), with the weight of its walk so far: the camera
  subpaths gather the emission of a medium there, with the weights of the strategies, as before;
* leaves what the segment is to the spectral weights of the strategies in the context: `segU`, `segL`, `vtx`, which the
  walk kept by itself before;
* gives the coefficients of the medium at the scattering (`VolumeGeometry.properties`).

`WalkServices` (`cpu/pathwalk.cs`) is what the walk gives the volume: the hit that the walk found already, the random
numbers of the sampler, and no light samples (the strategies of the renderer are its light samples).

What the walk gives a volume and takes from it, by the kind of the medium:

| Medium | Camera subpath | Light subpath | Connection through it |
|---|---|---|---|
| `"scattering" "multiple"` (the default) | the tracking volume: vertices at its scatterings, the collisions reported | the same | the transmittance estimator of the medium |
| the same with `"spectral" "tracking"` | real spectral tracking, its collisions reported; no wavelength samples for the others | the same | ratio tracking with one majorant for every wavelength (`Volume.SpectralTransmittance`) |
| `"scattering"` `"single"`, `"absorption"`, `"none"` | the volume integrates the ray by itself: no vertex in it, and what it lights of its own points is a path of its own (`BDPTGatheredLight`) | goes through, with the volume's transmittance | the volume's own transmittance |

* The emission of a medium that is sampled as a light (`"bool emission_nee"`) is gathered at the reported collisions,
  with the weights of the strategies, as before. The emission of a medium that is not was missing in bdpt and mlt (a
  scene lit by such a medium alone was black). No other strategy finds it, so the volume gathers it along the camera
  subpaths with the densities of the path, and it is added as it is. mlt no longer gives up on a scene without lights.
* Spectral tracking: bdpt rendered 1.45% too bright with it while its connections went through the medium with the
  densities of a wavelength that samples and the walk did not. With `Volume.SpectralTransmittance` neither has any, and
  the weights of the strategies are those of a medium without colour.
* A volume that integrates its rays by itself is the same to a walk and to a connection, so a segment through it has
  the same densities for both in the weights (`ShadowRay`). Its light samples are those of the path tracer of the
  framework (`Integrator.VolumeGatherer`). The emission of such a medium is gathered by the volume and is no strategy
  of the light subpaths (`BDPT.LitByItsVolume`).

The points that the camera subpaths of bdpt put on their rays next to a light (`"bool equiangular"`, which bdpt had
for lights with a position) use the shared densities of the framework (`VolumeSegmentDensity`) and so have the same
kinds as volpath:

| Parameter of `bdpt` | Points on the rays of the camera subpath |
|---|---|
| `bool equiangular`, `integer equiangularsamples`, `integer equiangulardepth` | about point, spot and area lights, and now across the beams of lasers |
| `bool uniformdistance` | at a uniform distance, for any light (those at infinity too) |
| `bool shadowaware` | in the lit part of an atmosphere, for the sun and distant lights |

Each is a strategy of its own in the weights (`BDPT.SegmentDensities`, `EquiangularTerm`), with the probability of the
light among those of its strategy. As before they act on the first piece of a segment (from a vertex inside the
medium, or a camera inside it), and not in a medium of spectral tracking or one that integrates itself.

Limits:

* mlt has none of the three (it never had equiangular sampling): its camera subpaths take only what the volumes
  gather.
* An emissive medium with `"emission_nee"` and `"scattering" "single"`: bdpt is 0.8% under volpath (0.6550 against
  0.6603). In volpath itself the image of such a medium depends on `"emission_nee"` (0.6141 without, 0.6603 with):
  the volume lights its points from the emission only when the emission is sampled. Both were found here and are open.
* With several lights at infinity the points of `uniformdistance` and `shadowaware` weigh them together by the density
  of the direction; checked with one.

## Checked

Renders before and after (Magi, a C# port of pbrt-v4; independent sampler). "Old" is the build before the change.

| Scene | old volpath | new volpath | old bdpt | new bdpt |
|---|---|---|---|---|
| sphere of a chromatic medium | 0.2039 | 0.2040 | 0.2033 | 0.2036 |
| SGGX fibres, specular | 0.1453 | 0.1450 | 0.1450 | 0.1454 |
| SGGX fibres, diffuse | 0.2312 | 0.2311 | 0.2315 | 0.2316 |
| density grid | 0.1906 | 0.1918 | 0.1913 | 0.1913 |
| Cornell box in fog | 0.3045 | 0.3056 | 0.3057 | 0.3057 |
| fog with surfaces | 0.3780 | 0.3801 | | |
| surfaces only (two scenes) | 0.5750, 0.5906 | 0.5753, 0.5908 | | |

* At high sample counts the density grid is 0.19130 (old volpath) against 0.19127 (new), the Cornell box in fog
  0.30521 against 0.30550.
* The new volpath has the pixels of the old `production` render of the same scene, to the bit.
* The atmosphere medium with the sun in view is dominated by fireflies in both; with the brightest 1% of the values
  clipped the two agree within 1% (4% in the blue of one sunset scene at 512 samples).
* bdpt: furnace 0.7290 before, 0.7288 after; a medium with `"spectral" "tracking"` 0.5463 against volpath's 0.5465;
  polarised (S1 of a Rayleigh medium) -0.00485 before, -0.00495 after, volpath -0.00487.
* mlt on an emissive grid: 0.03018 before, 0.03023 after.

The OSL volume tests compared an OSL medium with pbrt's homogeneous medium at the same seed and asked for the same
image to 2e-4, which held while both went through the same loop with the same random numbers. Now the homogeneous
medium is integrated in closed form and the OSL medium by tracking, so that assertion was removed; the comparison
against an independent render of the reference, which was there already, stays. Its limit on the means was 1%, which
the same random numbers made easy; the renders are independent now, and it is 1% beyond what two seeds of the reference
differ by (in the three scenes with fireflies those are 1.5, 1.6 and 2.9% apart at 64 samples, and the OSL render 1.1,
1.3 and 1.9% from the reference). At 1024 samples with the fireflies clipped, the camera in fog is 0.2994, 0.3309,
0.3488 (old volpath), 0.3002, 0.3322, 0.3509 (new, pbrt medium) and 0.2996, 0.3309, 0.3488 (new, OSL medium).

Tests: the render, media, polarisation, camera, light and OSL suites, 394 tests, passed after the move; the volume,
sampling, laser, atmosphere, OSL, emission and polarisation suites again after the shared densities.

## Not on pbr-progressive and pbr-simd yet

There `volpath` also assigns what it gathers to the light layers and leaves the stray light of the lights to the camera;
the path tracer of the framework does neither on those branches. Both have to go into it before `volpath` can become it
there.

## Checked: bdpt and mlt with the additions

| Scene | volpath | bdpt | mlt |
|---|---|---|---|
| lit by a homogeneous emissive medium alone (not sampled as a light) | 0.3402 | 0.3405 (was 0) | 0.3405 |
| the same with an infinite light and a floor, grid medium | 0.2284 | 0.2288 | 0.2261 |
| grid medium with `"spectral" "tracking"` | 0.5465 | 0.5464 (was 0.5544) | 0.5435 |
| `"scattering" "single"`, homogeneous | 0.5035 | 0.5032 | |
| `"scattering" "single"`, grid | 0.5296 | 0.5296 | 0.5346 |
| `"scattering" "absorption"`, grid | 0.6017 | 0.6017 | |
| emissive `"scattering" "single"` grid, not sampled as a light | 0.6141 | 0.6143 | |

bdpt with the points on its camera rays, a density grid with a point and an infinite light (reference 0.15676):
`equiangular` 0.15681, `uniformdistance` 0.15682, both 0.15677; under an infinite light alone `uniformdistance` 0.11295
against 0.11295. Two laser beams in fog with `equiangular`: 0.02836 at 1024 samples against volpath's 0.02804 and
0.02806, within the noise of that scene. The twilight sky with `shadowaware` at 1024 samples: 0.6087, with volpath at
0.6015 and 0.6052 and bdpt without the option at 0.6162; the noise of the mean is over 1% there, so this agrees and no
more than that. The noise of the image falls from 2.35 to 1.38 with the option at 64 samples.

Polarised: what a volume gathers by itself reaches bdpt and mlt as polarised light, recorded by the volume as it is for
the path tracer of the framework (`PolarisedGather`) and taken through the Mueller matrices of the subpath. A Rayleigh
medium with `"scattering" "single"`, S1 at 1024 samples: -0.00214 with volpath, -0.00215 with bdpt, and over 6 x 6
blocks of the image a difference of 0.00001 against a signal of 0.00815. Through an analyser at 0 and at 90 degrees the
centre of the image is 0.2330 and 0.2515 with volpath, 0.2332 and 0.2517 with bdpt, 0.2378 and 0.2518 with mlt. An
emissive Rayleigh medium that is not sampled as a light: S1 -0.00477 with volpath, -0.00488 with bdpt.

Renders without any of this have the pixels that they had before.

