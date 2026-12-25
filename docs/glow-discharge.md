# Glow discharge

The light of a gas in a discharge tube (a neon sign, a spectral lamp), as a medium: `src/pbrt/glowdischarge.cs`.
After Sivaram, Ramamoorthi and Li, "Modeling and Rendering Glow Discharge" (SIGGRAPH 2025), but rendered as any other
emitting volume, by the unbiased integrators that are already there, with line spectra that are sampled exactly.

```
MakeNamedMedium "sign" "string type" "glowdischarge" "string gas" "neon"
    "point3 P" [ -1 0 0  1 0 0 ] "float radius" 0.006 "float luminousflux" 60
AttributeBegin
  MediumInterface "sign" ""
  Material "interface"
  Shape ...            # any closed shape around the tube (or the glass of the tube itself)
AttributeEnd
```

Declare the medium after `WorldBegin` (before it, the points are taken in camera space, as for every medium of pbrt).

## Parameters

| Parameter | Default | Meaning |
|---|---|---|
| `point3 P` | | Centre line of the tube, a polyline |
| `integer subdivide` | 0 | Catmull-Rom curve through `P`, this many segments per span |
| `float radius` | 0.01 | Inner radius of the tube (scene units) |
| `string gas` | `neon` | `neon`, `helium`, `hydrogen`, `mercury`, `sodium`, `argon`, `krypton`, `xenon`, `nitrogen` (atomic N I lines only), `nitrogenmolecular` (the bands of N2 and N2+: see below) |
| `float lines` | | Own spectrum: pairs of wavelength (nm, air) and relative radiant strength; needs `float atomicmass` |
| `float power` | | Per metre of tube, as for the other lights: with an `efficacy` the electrical watts (the tube emits `power` x `efficacy` lumens), without one lumens |
| `float efficacy` | | Lumens per watt of the tube (`efficiency` is read as well); needs a `power` |
| `float gain` or `rgb gain` | 1 | A factor on the power (the luminance of an rgb gain; the lines have no colour to tint); `scale` multiplies it too |
| `bool normalizebycolor` | true | Read for the likeness to the other lights: a line spectrum has no colour that changes its flux |
| `float radiantpower` | 1 | Without a `power`: watts per metre of tube in the listed lines between 360 and 830 nm |
| `float luminousflux` | | Without a `power`: lumens per metre of tube, instead of `radiantpower` |
| `string gas2`, `float mixture` | | A second gas, with `mixture` the radiant share of it (0 to 1, default 0.1): a Penning mixture, for example. A mixture has no levels of its own, so `speedtemperature` does nothing with it |
| `float ionfraction` | 0 | Argon only: the radiant share of the lines of Ar II (the blue and green of an argon tube), from NIST at an excitation of `ionexcitationtemperature` (23209 K) |
| `float broadening` | 0 | Standard deviation in nm added in quadrature to the width of every line (a pressure broadening as a Gaussian: its Lorentzian wings are not modelled) |
| `bool photonweights` | false | The weights of the paper for the lines of a table, the rates of photons g A, in place of the radiant powers g A h nu (see Against the paper) |
| `float n2firstpositive`, `n2secondpositive`, `n2firstnegative`, `bandwidth` | 1, 0.2, 0.02, 1 | `nitrogenmolecular`: the photon rates of the three systems (the defaults are a typical pink glow, a choice) and a factor on the widths of the bands |
| `string electrodes` | `none` | `cathode` (at the start of `P`), `anode` (at its end), `both`: the regions at the electrodes (column model). `darkspace`, `negativeglow`, `faradayspace`, `anodedarkspace`, `anodeglow` are lengths in scene units (defaults 1, 2, 4, 0.5, 0.5 radii); `darkspacelevel`, `negativeglowgain`, `faradaylevel`, `anodedarklevel`, `anodeglowgain` the levels (0.05, 4, 0.1, 0.2, 2) |
| `float striationperiod`, `striationdepth`, `striationphase` | 0, 0.5, 0 | Striations of the column: the factor `1 + depth cos(2 pi s / period + phase)` along the tube (period 0: none) |
| `integer tableresolution` | 0 | Drift model of a tube: tabulate the source on that many nodes along the tube (and 129 across), interpolated in its logarithm, in place of solving the differential equations at every point (about 35 microseconds each) |
| `bool cubic`, `bool normalizeoverlap`, `float axiscore`, `integer fieldresolution` | false, false, 0, 0 | Curves: `cubic` four control points to a curve; `normalizeoverlap` spreads the power over the union of the capsules; `axiscore` holds the source of the extruding flow inside that share of the radius; `fieldresolution` 0 is automatic |
| `float scale` | 1 | Multiplies the power |
| `float metersperunit` | 1 | Size of a scene unit |
| `float gastemperature` | 300 | Kelvin; the Doppler width of the lines |
| `float excitationtemperature` | 11604.5 | Kelvin (1 eV); the Boltzmann factor of the upper levels |
| `float controlsamples` | 8 | Collisions of the tracker across a diameter (variance only) |
| `float wavelengthfraction` | 0.5 | Part of the film's wavelengths that are taken from the lines; 0 turns it off |
| `bool emission_nee`, `integer emission_nee_res` | true, 32 | The emission is also a light (next event estimation) |
| `string model` | `column` | `column`: Schottky's positive column. `drift`: the paper's model of the particle densities |
| `string flow` | `laminar` | Drift model: `laminar` (along the tube) or `extruding` (from the wall toward the centre line) |
| `float ionization`, `recombination`, `attachment`, `ionscale` | 100, 1e-8, 0.25, 10 | Drift model: the paper's alpha, beta, eta, rho |
| `float driftspeed`, `driftdecay`, `driftfalloff` | 1, 0, 1 | Drift model: the speed, its decay per unit length along the tube, and the exponent of `(1 - (r/R)^2)` across it (laminar) |
| `bool speedtemperature` | false | Drift model: the excitation temperature goes as the square of the local speed (the paper's rule) |
| `float tolerance` | 1e-9 | Drift model: the tolerance of the integration of the densities |

The radiance has the units of the thermal emitters: W m^-2 sr^-1 nm^-1 times 683, so the Y of the film is cd/m^2.

## What is modelled

* **Where it emits.** By default the positive column, by Schottky's theory: the electron density across the tube is
  `J0(2.405 r / R)`, uniform along the tube, and the gas is excited in proportion to it. `J0` is its power series
  (no table). The ends are flat. The emission coefficient is
  `j(r, lambda) = P / (4 pi) * J0(2.405 r / R) / (1.3564 R^2) * phi(lambda)`; `1.3564 R^2` is the integral of the
  profile over the cross section, so a metre of straight tube radiates exactly `P`.
* **The spectrum.** `phi` is the sum of the lines, each a Gaussian of its Doppler width
  `sigma = lambda sqrt(k T / (m c^2))` (0.0007 nm for neon at 300 K). The lines stand to each other as
  `g_k A_ki h nu exp(-E_k / k T_exc)`.
* **Nothing else.** No scattering; no absorption beyond the one the Medium interface needs (below); unpolarised.

## How it is rendered

* **Emission through the Medium interface.** The interface gives emission as `sigma_a Le`. The medium has an absorption
  that is 10^-6 of its majorant and `Le = j / sigma_a`, so `sigma_a Le` is `j` exactly; what that absorption removes from
  light crossing the tube is below 10^-5. The majorant is a control majorant in a grid around the centre line: the
  trackers gather the emission at its collisions. No integrator was changed.
* **Wavelengths.** While a glow discharge is in the scene, `Film::SampleWavelengths` returns a mixture: a fraction of the
  wavelengths from the lines (line by its share of X+Y+Z, each gas an equal part, wavelength by the Gaussian), the rest
  as before, each with the density of the mixture. Everything else in the scene is still estimated without bias (the
  test below checks a smooth spectrum too). A scene without a glow discharge is rendered as before.
* **Light sampling.** The existing `VolumeEmissionLight`, with the profile as its density.

Changes outside the new file: `Film::SampleWavelengths` of the RGB/G-buffer and spectral films (four lines each); the
buckets of the spectral film are estimated with the density of the wavelengths while lines are sampled (they assume a
uniform density otherwise, as before); `SampledWavelengths.FromSamples` (new static method); the medium name in
`Medium.Create`; one line in the dispatch of `SampleT_maj`; and `Medium.EmissionForPower` (new virtual, default
`sigma_a Le`): what `VolumeEmissionLight.Phi` asks, so that a line spectrum, which a few fixed wavelengths never find,
tells the light samplers its power as the constant spectrum of the same luminance.

## The drift model (`"string model" "drift"`)

The paper's equations for the electrons and the positive and negative ions along a drift velocity (its equations 9
and 14), with the emission proportional to the speed times the electron density (its equation 4).

* The drift is given in the coordinates of the tube: along it (`laminar`, speed
  `v0 (1 - (r/R)^2)^falloff exp(-decay s)`) or toward the centre line (`extruding`, speed `v0 (r/R) exp(-decay s)`, whose
  divergence is constant, so there is no singularity on the axis). The integral curves are then known exactly and the
  paper's backward trace is not needed.
* The three equations are integrated along the curve by an adaptive Dormand-Prince 5(4) method to `tolerance`, where the
  paper takes a fixed number of Euler steps. A laminar drift without decay stops as soon as the densities have reached
  their steady state.
* `radiantpower` / `luminousflux` keep their meaning: the emission is divided by its integral over the tube, computed at
  creation by Gauss-Legendre quadrature (32 nodes) of the same solver.
* `speedtemperature`: the Boltzmann temperature of the lines at a point is `excitationtemperature (speed / v0)^2`, the
  paper's `T = m |mu|^2 / k`; the shares of the lines are normalised at every point.
* Cost: one integration of the densities per collision, about 35 microseconds; a laminar drift with decay is the
  slowest. `controlsamples` 4 halves it.

## Drift of Bezier curves (`"point3 curves"`)

The paper's section 5.3: the active region is the union of capsules of radius `radius` around quadratic Bezier curves, and the
drift at a point is given by the curve nearest to it. Add `"point3 curves"` (three control points to a curve, or four with `"bool cubic" true`) to a
`"string model" "drift"` medium; `"point3 P"` is not needed then. Curved and branching shapes, bends included, are handled
exactly in the coordinates of the curves (the tube model above treats a bend as a straight tube).

```
MakeNamedMedium "sign" "string type" "glowdischarge" "string gas" "neon" "float power" 12 "float efficacy" 60
    "float radius" 0.012 "string model" "drift" "string flow" "laminar" "float driftdecay" 2.5
    "float driftmodulation" 0.5 "float driftlobes" 1 "integer fieldresolution" 256
    "point3 curves" [ -0.5 0 0.1  -0.3 0 0.9  0.05 0 0.45    0.05 0 0.45  0.35 0 0  0.6 0 0.6 ]
```

* **The drift** `mu = f(t, theta) T(t)` (`"flow" "laminar"`: along the tangent of the nearest curve) or `mu = -f (x - c) / R`
  (`"extruding"`: toward the nearest curve point `c`, so that it enters at the wall, as the boundary condition of the paper
  needs; the size `f r / R` vanishes on the curve). `f(t, theta) = driftspeed exp(-driftdecay s) (1 + driftmodulation
  cos(driftlobes theta + driftphase))`, `s` the length along the curve and `theta` the angle around it; the laminar flow has
  the profile `(1 - (r/R)^2)^driftfalloff` across the curve as well. Where the capsules of several curves meet, their drifts
  are blended (weights that fall off over a quarter of the radius), so that the drift is continuous: a jump would be a source
  or a sink of the flow, where the paper takes a potential flow.
* **The densities** are the paper's equations 14 along the integral curves `x' = mu`, from densities of one where the curve
  enters the region: the backward trace to the boundary (its algorithm 1, `TraceBackwards`, `"integer maxsteps"` = its N1,
  default 1024; a curve that has not left by then is cut where it is, as in the paper), then `IntegrateDensities` forward
  (RK4, half a cell of path per step and no more than a tenth of change of a log density, which the stiff cases need).
* **Tabulated.** The paper evaluates this at every point of every ray on a GPU. Here the drift, its divergence, the
  distance to the wall and the source `||mu|| E` are tabulated at the nodes of a regular grid of the box of the active
  region when the medium is made (`"integer fieldresolution"`, the nodes along the longest side; the default 0 is automatic: a cell of a quarter of the radius, with no
  more than 256 nodes along the longest side), and the medium interpolates the source trilinearly. It is
  the same model discretised in space; the radiance estimate that uses it is unbiased. Thin tubes in large boxes reach the cap of 256 nodes with a cell above a quarter of
  the radius; give a larger `fieldresolution` for them (the memory is 24 bytes a node). Near the axis of an extruding flow the density
  is singular (`1/r^2`, as in the paper) and the grid does not resolve it within a cell of the axis.
* `power` is per metre of curve (the total length of the curves, overlaps counted twice), or with `"bool normalizeoverlap" true`
  per metre of the one tube that the union of the capsules makes (its volume over the cross section: the round caps at the ends
  count a little extra).
* Check: a straight curve with a laminar drift of constant speed gives the source of the tube model within 5% away from its
  ends, and its volume within 8% (`GlowDischarge.BezierFieldIsTheStraightTube`).

What is still simplified here against the paper: the drift of the tube model is one of two families in the coordinates of the
tube; the drift of the Bezier curves is the nearest curve's (blended), not a general field.

## Options beyond the paper

Every one is off by default, so a scene without them is the paper's model. They are choices of this implementation, with
their sources:

* **Krypton** has its green and yellow lines (556.22, 557.03, 587.09, 587.99, 599.39 nm), with the rates of Dzierzega, Volz,
  Nave and Griesmann, Phys. Rev. A 62 (2000), which NIST does not list. At the default 1 eV the infrared lines still carry
  most of the power of the tube (about 5 lm/W); a higher `excitationtemperature` shows the visible ones more.
* **Argon** has all its Ar I lines between 380 and 830 nm with a listed transition probability and a share of 2% at 1 eV
  (15 lines and the two blue ones of Martin and Wiese). The blue and green of an argon tube are lines of the ion: with
  `ionfraction` the 28 strongest Ar II lines (NIST, a share of 10% at 2 eV) carry that share of the power.
* **Molecular nitrogen** (`nitrogenmolecular`): the first positive (B-A), second positive (C-B) and the first negative
  (N2+ B-X) systems. Band origins are from the vibrational terms of the states' spectroscopic constants; the rate of a band
  is `population(v') x Franck-Condon(v', v'') x nu^3`, the factors from Morse potentials solved on a grid, the electronic
  states populated from the ground state by electron impact (the Franck-Condon factors from `v = 0`); the transition moment
  is taken as constant, the rotational structure is a Gaussian per band (1.5 nm second positive, 4 nm first positive, 1 nm
  first negative). The wavelengths agree with the observed band heads to about 0.5 nm; the relative rates are approximate (the
  first positive system is populated by cascades and collisions in a real discharge, not by the ground state alone). Give
  the three rates, or your own bands with `float lines`, to match a measurement.
* **Mixtures** (`gas2`): the radiant shares are the ones given, not computed from the partial pressures (a Penning mixture
  transfers excitation, which no table here describes).
* **Electrode regions and striations** (column model, `electrodes`, `striationperiod`): a factor along the centre line of
  mean one (the power of the tube is that of the tube without them), a dark space then a negative glow of
  `glowgain` decaying over `negativeglow`, then the Faraday dark space recovering over `faradayspace`; at the anode a dark
  space and a short glow. The shape is the qualitative one of a glow discharge, not a solution of the discharge. The drift
  model keeps its own structure along the tube.
* **Photon weights** (`photonweights`): see Against the paper.
* **Axis core** (`axiscore`): the source of the extruding flow goes as 1/r on the axis in the paper; with a core the source
  inside it is held at its value on the core's edge. The paper's model is `axiscore` 0. The difference is the
  small power in the core, normalised away.
* **Tabulated drift model** (`tableresolution`): the same model, interpolated; it agrees with the solved one to 3%
  (`GlowDischarge.DriftTableIsTheModel`).

## Against the paper

| | Paper | Here |
|---|---|---|
| Integration along the ray | One uniform sample per ray | Null-collision tracking, unbiased |
| Particle densities | Backward trace and Euler steps, fixed counts, at every point | Tube: exact curves, adaptive integration to a tolerance. Bezier curves: backward trace (N1) and RK4 forward, tabulated on a grid |
| Spectrum | Lines, Boltzmann shares, weights by the rates of photons | The same, with Doppler widths, sampled exactly; the weights include the energy of the photon (g A h nu: the radiant power of a line), `photonweights` gives the paper's |
| Light on the scene | BRDF sampling only | Next event estimation, MIS with the path |
| Integrators | One | `volpath`, `production`, `bdpt`, `mlt`, each with or without `"bool polarised"` where it has it |
| Brightness | Cross section constant, free scale | Watts or lumens per metre |
| Drift field | From quadratic Bezier curves, laminar or extruding, modulated by `f(t, theta)` | The same (`"point3 curves"`), blended where curves meet; or laminar/extruding in the coordinates of a straight tube |
| Positive column | Not modelled | Schottky's profile (`"model" "column"`) |

## Validation

Independent sampler throughout.

**Positive column, bare straight tube** (neon, R = 0.05, 0.001 W/m, 64x64, 256 samples, box filter) against the analytic
image (chord integral of `J0` times the tristimulus sum of the lines):

| Run | Image total / analytic (R channel) |
|---|---|
| `volpath` | 0.9996 |
| `production` | 0.9998 |
| `bdpt` | 0.9995 |
| `volpath`, `"bool polarised" true` | 0.9996 |
| `volpath`, lines 2.4 nm wide, stock wavelength sampling (reference of the wavelength sampling) | 0.9976 |
| `volpath`, true line width, stock wavelength sampling | not converged (the lines are never found) |
| Spectral film: sum of the buckets times their width against the radiant power, analytic | 1.0026 |

**Light on a floor**, against the analytic irradiance of the tube over the footprint of the camera (expected R channel
0.10446 +- 0.00009):

| Run | Rendered |
|---|---|
| `volpath` | 0.10436 +- 0.00025 |
| `volpath`, no next event estimation | 0.10442 +- 0.00033 |
| `bdpt` | 0.10444 +- 0.00044 |
| `volpath`, spectral film (its RGB) | 0.10436 +- 0.00025 |
| `mlt` | 0.10256 +- 0.0006 (pixel scatter; the error of the normalisation of MLT is not in it) |

**Drift model**: the solver against the closed form without recombination (1e-7) and against a fixed-step fourth order
reference written from the paper (2e-6), laminar, decaying and extruding; the integral over the volume and the tracked
emission along a ray against quadrature. Renders over a floor, 128 samples: `production` / `volpath` 1.0035 +- 0.0034,
`bdpt` / `volpath` 1.0021 +- 0.0024.

**Glass tube around the gas** (two dielectric cylinders, `maxdepth` 60): `production` / `volpath` 0.9998 +- 0.0016.
`bdpt` / `volpath` 1.0002 +- 0.0011 over the image and 0.9977 +- 0.0022 on the floor (1280 against 4096 samples).
This needed a correction in `bdpt` that is not specific to this medium: the density of a collision that gathers the
emission of a medium, after a specular bounce, was left at zero, which the weights take as one, so the majorant was
dropped and emission seen through glass was weighed too low against the light subpaths (the floor was 2.3% dark). It
is now the majorant along the ray. Without glass nothing changes (`bdpt` / `volpath` 1.0005 +- 0.0007).

Tests (`GlowDischarge.*`, six): the profile and its integral; the wavelength mixture (tristimulus sums of neon, mercury
and helium, a smooth spectrum, the ends of the random number); the inversion of the Gaussian; the tracked emission; the
drift solver; the power of the drift model.

## What is not exact, and what is missing

* **Level populations.** A Boltzmann factor with one excitation temperature is the paper's model and this one's. A real
  discharge is not in equilibrium: the populations follow electron-impact cross sections, which could not be obtained
  here. The default of 1 eV is a choice. Lines that share an upper level (the three visible mercury lines) do not depend
  on it.
* **Line lists.** Helium: complete between 380 and 730 nm (Wiese and Fuhr 2009, 23 multiplets). Hydrogen: Balmer alpha,
  beta, gamma from the same source. Neon: the 16 persistent lines of the NIST Handbook plus four more of Bridges and Wiese
  1970 (20% accuracy); the remaining weak 2p-1s lines have no transition probability in any source that could be reached.
  Mercury: no yellow doublet (577/579 nm). Argon: the atom completely (NIST), the ion lines with `ionfraction`. Every row was checked by the
  difference of its levels, which checks wavelengths and levels and not the transition probabilities. `float lines`
  takes any list.
* **Absorption.** The Medium interface gives emission as `sigma_a Le`, so an emitter needs some absorption: 10^-6 of the
  majorant, below 10^-5 across the tube. It cannot be made zero without changing the integrators. Real self-absorption
  of the lines (it matters for resonance lines) is not modelled: it needs the densities of the lower levels.
* **Line shape.** Doppler broadening, and `broadening` as a Gaussian; no Lorentzian wings or Stark shifts; helium multiplets are one line each. Invisible in an image.
* **Bends.** The source depends on the distance to the centre line. For a bend of constant curvature the power per unit
  length is still exact (the volume element of a torus adds a term in the cosine of the angle around the tube, which
  integrates to zero); at a corner of a polyline it is approximate. `subdivide` makes the corners small.
* **`bdpt` needs the emission light** (`emission_nee`, on by default): without it `bdpt` renders the medium black, as it
  does every emitting medium.
* **`path` and `sppm`** do not render media in pbrt, and render nothing here.
* **`mlt`**: agrees over the image (1.0008 +- 0.0025 with 2 million bootstrap samples), 1.8% low in the floor test.
* **Path length.** With a glass tube, `maxdepth` 5 loses 5% of the light and the integrators count depth differently
  (3% apart); use a large `maxdepth`.
* **Noise with several gases.** A camera sample has four wavelengths; with five gases in view each sample carries the
  lines of two or three of them. Unbiased, but it needs samples; `wavelengthfraction` 0.75 helps when the discharges are
  the only light.
