# Line sampling of area lights and of the distance in a medium

Salesin and Jarosz, "Combining Point and Line Samples for Direct Illumination" (EGSR 2019), and Cheng, "Line sampling in participating media" (Dartmouth, 2020).
Code: `src/pbrt/linesampling.cs`, `DiffuseAreaLight` (`lights.cs`), `EquiangularDensity` (`productionvolume.cs`). Tests: `src/pbrt/linesampling_test.cs`.

It is off by default. Every integrator takes the same parameters (they are read in `Integrator.Create`):

| parameter | default | |
| --- | --- | --- |
| `string linesampling` | `"none"` | `"area"`: lines by area (paper section 3.1, equations 14 and 15). `"solidangle"`: lines of the spherical rectangle sampling of Urena et al. (3.2, equations 16 to 19). |
| `bool linesmoothing` | `true` | the weights against the scattering strategy are smoothed (section 4.3, the occluder aware version, equation 24) |
| `float linesmoothingdistance` | `0` | the distance of the smoothing; 0 is half the smallest altitude of the light |
| `bool lineequiangular` | `false` | the distance in a medium is drawn from the parts of the ray that a point of the light is seen from (Cheng, equations 7.5 to 7.8), where a medium has `"distancesampling"` `"equiangular"` or `"mis"` |

## What a line sample is

A line sample is a point sample with the joint density p(u, v) = p(v) p(u | v): a line is chosen by its offset v, then a point on it by u, among the parts of the line that the reference point can see (the "shadow triangle" of the point and the line, intersected with the scene).
Since the point is a point of the light, the scattering function is evaluated at it as for any point sample, its density by solid angle is known (it needs the visible parts of the line through the point), and the strategies are weighed by the heuristic that the integrators use already.

* *By area.* The density by area of a point is 1 / (A S), with S the visible fraction of the line through it. Without occluders it is the uniform density.
* *By solid angle.* The lines are those of Urena's sampling, the point on a line is uniform in h, the cosine of the angle to the direction of the line, over the visible parts. The density is (h1 - h0) / (Omega sum of the visible height); it is 1 / Omega without occluders.
* *Rectangles* have two orientations of lines, chosen with equal probability; the density of a point is the mean of the densities of the two.
* *Triangles* are an extension: the paper names it future work ("Arvo's algorithm instead"). By area the lines are parallel to an edge (two orientations, the length falls linearly towards the opposite vertex). By solid angle they are the lines through a vertex that Arvo's sampling of the spherical triangle chooses its point on, and h is the cosine of the angle to the vertex; two orientations again. Everything is the same as for a rectangle but the pivot of h.
* Other lights (spheres, discs, polygons that are not rectangles, animated lights, lights with "thermal2" candidates) are sampled as before.

## What is different from the paper

* *Mixture instead of one sample per strategy.* The paper takes one sample of each of the three strategies (horizontal lines, vertical lines, BSDF) and weighs by the balance heuristic. Here the light reports the mixture density of its two orientations, and the integrators weigh that against the scattering strategy by the power heuristic they have (the one-sample model). It is the same estimator with the two line strategies as one.
* *Smoothing through the density.* The smoothing multiplies the density of the scattering strategy by m(u) m(v). The power heuristic is homogeneous, PH(p_l, m p_b) = PH(p_l / m, p_b), so the light reports p / m and the radiance L / m (as `"thermal2"` does): L / p is the estimate still, and no integrator knows. m is floored at 1e-3.
* *Conservative occluders.* The visible parts come from a triangle BVH of the surfaces that surely stop a shadow ray: a material that does not let light through (not `thinCoat`, not `archglass`), without an alpha texture, not deforming. Everything else (curves, spheres, displaced shapes, instances that are not collected) is not in it: it makes the visible parts longer, which only costs variance, as the shadow ray of the sample finds the shadow. Occluded intervals are shortened by 2e-4 (of the line) and merged where they touch, so that a shared edge of two triangles is not a gap. Up to 32 visible intervals; with more, the shortest occluded ones are left out.
* *In a medium* the light side is the same as on a surface (the phase function is the scattering function). Line equiangular sampling follows Cheng: the shadow triangle of the point and the ray segment gives the visible parts; a part is chosen in proportion to its length and the distance in it is equiangular, with the angles of its ends. The density is zero outside the parts. It is for a segment with an end, not for a point on the ray.

## Memory and cost

The occluder BVH has 36 bytes per triangle for the triangles and 32 per node; the collection stops at 12 million triangles. A sample costs the traversal of the BVH by the shadow triangle, twice for the density of a point of the BSDF strategy (once per orientation), which is why it pays for lights that are big and partly hidden.
