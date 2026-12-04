# Glinty microfacet distributions

    MakeNamedMaterial "gold" "string type" "conductor" "spectrum eta" "metal-Au-eta" "spectrum k" "metal-Au-k"
        "float roughness" 0.3 "bool remaproughness" false
        "float glintdensity" 4000000 "float glintroughness" 0.02

Code: `src/pbrt/glinty.cs` (`GlintParams`, `GlintyDistribution`, `GlintyMultiScatterBxDF`), tests `src/pbrt/glinty_test.cs`.

Kemppinen, Paulin, Thonat, Thiery, Lehtinen, Boubekeur, *Evaluating and Sampling Glinty NDFs in Constant Time*, ACM TOG 44(6), 2025,
and the shader of the paper (shadertoy `tcdGDl`). Not to be confused with `glint` (glint.md), which is the exact glints of a normal map.

## What it is

The facets of the surface are the points of a 4D point process: a place (u, v) on the texture and a place on the unit disk that
the map T of the smooth distribution (Lambert o M for Trowbridge-Reitz, Marsaglia for Beckmann) takes to the normal. The points
are the jittered cells of an implicit grid (a hash of the cell), so nothing is stored. A pixel sees the facets in its footprint
on the surface; each is a Gaussian lobe on the disk (width `glintroughness`, scaled by the Jacobian of T), the pixel filter is a
Gaussian on the texture, and the NDF is `D*(x, wm) = D_smooth(wm) * sum of lobes`. The cost does not depend on the number of
facets: two levels of a multiscale grid are evaluated (the 4 x 4 cells nearest, an erf compensation for the rest), mixed by a
mollified Russian roulette of the cells.

The port follows the shader line by line in double precision (the column-major `mat2` of `uv_ellipsoid` and `inv_quadratic`,
the level `log2(max column * f) + 2^f`, the hash salts 1, 2, 4, the cell clamp that the shader leaves undefined for one angular
cell is replaced by the one cell).

## Parameters

| Parameter | Default | |
|---|---|---|
| `float glintdensity` | 0 (off) | Facets per unit of the uv square (the N of the paper) |
| `float glintroughness` | 0.01 | The roughness of one facet. Small: bright sparse glints; large: stable and smooth |
| `float glintanisotropy` | 0 | log2 of the stretch of the facets along u against v |
| `float glintfilter` | 0.7 | The size of the pixel filter on the surface |
| `bool glintconserve` | false | ECGlint: the energy corrected estimator (below) |
| `float glintsampling` | 0.5 | The share of the normals that are drawn from the facets (the rest: visible normals of the smooth distribution) |

The base distribution is the one of the material (`roughness` or `uroughness`/`vroughness`, `"string distribution" "ggx"` or
`"beckmann"`). It is taken by `conductor`, `dielectric`, `thinfilm` and the microsurface materials (`multiscatterconductor`,
`multiscatterdielectric`, with or without films).

## Sampling

The paper estimates the density of its sampling with a reservoir (its Algorithm 2). Here the sampling has a density that can be
written: a mixture, with the share `glintsampling`, of (a) the facets of the footprint and (b) the visible normals of the smooth
distribution. For (a) the lobe of a facet is cut to the cell of the angular grid that holds it, inside the disk, so that the
density at a normal is a sum over the lobes of the cell of the normal (levels up to 3, 4 lobes per level); the normal of a lobe is
drawn from the truncated normal distribution. A mixture of exact densities is unbiased, which the reservoir is only in the mean.
`GlintyDistribution.PDF` is the density of `Sample_wm`, as the BxDFs (and the multiple importance sampling) need.

## Thin films, transparency, multiple scattering

* **Thin films**: `ThinFilmBxDF` takes the distribution, so the film (reflection and transmission, dispersion, `layerrepeat`) goes
  with the glints. The Fresnel term is that of the film.
* **Transparency**: `DielectricBxDF` takes it, so reflection and refraction both glitter. The glints are the facets of the
  normal; the transmitted light is the refraction at that facet.
* **Multiple scattering**: a glinty microsurface walk would need D* in the walk, whose sampling and density must agree, and
  the "multiscatter minus single scatter" difference is negative where the glints are. So the first scattering is the glinty
  single scattering BxDF, and the second and later scatterings (a walk of the smooth base distribution that skips the first) are
  added: `GlintyMultiScatterBxDF` (microsurface materials only). Directions are drawn from the glinty single scattering BxDF,
  whose density is positive where the higher orders reflect (the visible normals part reaches everywhere the smooth lobe does),
  so the sum is evaluated and sampled consistently.

## Physical correctness (what is and what is not)

* **Reciprocal**: D depends on the half vector and the place, the masking is the Smith masking of the smooth distribution, and the
  higher orders are the walk of the smooth distribution. `f(wo, wi) = f(wi, wo)` to the precision of a float (tested for the
  conductor).
* **ECGlint (`"bool glintconserve" true`) is energy conserving in the mean over the surface**: see "ECGlint" below. The text of this
  bullet is about the estimator of the paper, which is the default.
* **Not exactly energy conserving** (the estimator of the paper), as the paper says (its Fig. 15). The mean of D* over places is not D: the lobes lose mass at the
  border of the disk and the roulette of a level is a smoothstep. Measured here (200 000 places, a normal at 10 degrees): the
  mean is **0.95 of D (Trowbridge-Reitz)** and **0.87 to 0.91 of D (Beckmann)**, and the albedo of a glinty conductor is 3 to 8 %
  below the smooth one (alpha 0.2: 0.83 against 0.90; the glints plus the higher orders 0.91 against the smooth multiple
  scattering 0.95; alpha 0.5: 0.89 against 0.93). It never **gains** energy on average; at one place a glint can be much
  brighter than the smooth lobe, which is what a glint is. If you need the energy of the smooth surface, scale `reflectance` by the
  deficit.
* **Per pixel noise**: the glints are sparse (one facet of thousands lights up for a given light and eye). It needs samples:
  render with many samples per pixel or accept the sparkle.
* Per facet colours (the shader's `hash` colour) are not implemented.
* `EffectivelySmooth()` base distributions are returned unchanged, and so is any base that is not Trowbridge-Reitz or Beckmann.
* Combined with LEAN/LEADR (lean-leadr.md), the glints are those of the widened distribution, with the position of the glints
  fixed to the (u, v) of the texture.

## Tests

`glinty_test.cs`: the mean over places is the smooth distribution within the loss above (both distributions); the mean of 1/pdf over
samples is the solid angle of the visible normals of the hemisphere, 2 (pi - theta) (the density is the density of the samples);
the conductor is reciprocal; `Sample_f` agrees with `f` and `PDF`; the glinty multiscatter albedo is more than the single
scattering and less than one.

## Demo scenes (`scenes/glinty/`)

`v_A` to `v_J` (a tilted plate, two small lights, independent sampler, 400 x 300, 128 spp; times on 2 cores): smooth gold 28 s, glinty
gold 65 s, anisotropic 143 s, Beckmann, multiscatter 44 s / glinty multiscatter 74 s, thin film 67 s / glinty thin film 92 s,
dielectric 40 s / glinty dielectric 80 s. The mean of the plate matches the smooth reference to 2 to 4 % in every pair (B 0.967 of A,
F 0.978 of E, G 0.974 of H, J 0.97 of I), which is the loss above. `v_N1` to `v_N5`, `v_NR`, `v_NS`: LEAN and LEADR on a hammered
relief (`height.pfm`, `normal.png` are the same relief); LEAN with `multiscatterconductor` needs nothing more than `"bool lean" true`.

## ECGlint (`glintconserve`)

The loss of the estimator of the paper (the mean of D* below D) was measured to come from the **spatial** window: the explicit sum visits
2 x 2 cells of the grid in space, and the Gaussian pixel filter has mass outside them, which is lost. ECGlint divides the explicit sum of
a level by the mass of the filter in the cells that it visits (`FilterMass`, computed once per footprint by Gauss-Legendre
quadrature of the conditional bivariate normal), and takes the angular compensation of the cells that are visited (the base cell
is clamped, as the explicit sum is) divided by the mass of the lobe in the unit square. The mean over the jitters of the facets is
then exactly the smooth D. It is the same constant time, with about 1.5 times the cost of a distribution evaluation.

Mean of D* over 60 000 places divided by D (4e6 facets per uv^2, facet roughness 0.02; paper / ECGlint):

| | footprint 0.0004 | 0.002 | 0.02 |
|---|---|---|---|
| GGX, tilt 0.1 | 0.937 / 0.994 | 0.965 / 1.000 | 0.997 / 1.000 |
| GGX, tilt 0.3 | 0.962 / 1.022 | 0.956 / 0.999 | 0.989 / 0.997 |
| GGX, tilt 0.6 | 0.944 / 0.995 | 0.948 / 0.990 | 0.968 / 0.995 |
| GGX, tilt 1.2 and 2.5 (200 000 places) | | 0.958 / 1.001, 0.960 / 1.003 | 0.953 / 0.999, 0.943 / 0.999 |
| Beckmann, tilt 0.1 | 0.932 / 0.989 | 0.966 / 1.003 | 0.998 / 1.000 |
| Beckmann, tilt 0.3 | 0.923 / 0.978 | 0.961 / 1.004 | 0.992 / 0.998 |

(the standard errors are 0.001 to 0.02, and 0.04 to 0.09 for the smallest footprint at tilt 0.6; for a Beckmann normal 1.2 or more
slopes from the normal D is below 1e-9 and no facet is ever found, which is a limit of the point process, not of the estimator).
The angular correction (the `Full` mode over `Spatial`) changed nothing measurable at these tilts, and is there for consistency
at the border of the disk.

Albedo of a conductor (eta 0.2, k 3.9, wo at 20 degrees, 150 000 places), the single scattering and with the higher orders, against the
smooth microsurface:

| alpha, footprint | smooth single | paper | ECGlint | smooth multiscatter | paper + higher | ECGlint + higher |
|---|---|---|---|---|---|---|
| 0.2, 0.0004 | 0.8988 | 0.8518 | 0.9065 | 0.9485 | 0.9039 | 0.9586 |
| 0.2, 0.004 | 0.8988 | 0.8770 | 0.8989 | 0.9485 | 0.9291 | 0.9510 |
| 0.5, 0.0004 | 0.6522 | 0.6237 | 0.6647 | 0.9307 | 0.9045 | 0.9456 |
| 0.5, 0.004 | 0.6522 | 0.6297 | 0.6536 | 0.9307 | 0.9105 | 0.9345 |

ECGlint is within the noise of the smooth albedo (about +/-1.5 %), the paper estimator is 2 to 5 % below.

Renders (plate mean over the same pixels, 128 spp; paper / ECGlint, against the smooth material): GGX gold 0.967 / 0.999, multiscatter
gold 0.978 / 0.996, thin film 0.973 / 0.997, dielectric 0.968 / 1.025 (the dielectric is the noisiest). Render times 65 to 92 s
with the estimator of the paper and 99 to 132 s with ECGlint (a plate of 400 x 300, 2 cores).

What ECGlint is not: it is conserving on average over places, not at each place. A single place can have more or less than the
smooth albedo (that is a glint), and the Smith masking is still the one of the smooth distribution.
