# Volume features from Kulla and Fajardo 2011 and Kulla 2017

What was added from "Importance Sampling of Area Lights in Participating Media" (2011) and "Volume Rendering Techniques at
Imageworks" (2017). Equiangular sampling (point and area lights, the D = 0 case, MIS with density sampling), the decoupled
ray march, stochastic single scattering on a subset of path segments and the priority stack were there already.

## Priorities (`boundarystack.cs`)
- `string mediumprioritylevel` on shapes and `string volumeprioritylevel` on materials: `off`, `veryhigh`, `high`, `normal`,
  `low`, `verylow`. They are Kulla's 0, 50, 100, 200, 300, 400, where a smaller number wins; the stack lets the larger priority
  win, so a level n is the priority 1000 - n (off 1000, veryhigh 950, high 900, normal 800, low 700, verylow 600). `off` is
  the strongest: never hidden by another volume. The integers `mediumpriority` / `volumepriority` still work, larger wins.
- `bool mergeequalpriorities` (every integrator, default false): volumes of equal priority merge. The one entered first stays
  the medium; one entered inside it is ignored until the first is left. By default the one entered last is on top.
- A boundary with a priority and no medium is an empty volume: while the path is inside it nothing of lower priority is seen
  (Kulla's clipping plane, a very high priority empty box). Before, such a boundary was ignored.

## Starting stack (`MediumTracking.Configure`, `ProbeStack`)
`bool probestartvolumes` (default false): a probe ray from the camera along its viewing direction crosses every boundary with
a priority; one that it leaves without having entered is one the camera is inside of, and goes on the start stack above the
camera medium. A material with `volumescale` (volume depends on the point of entry) is skipped with a warning.

## Holdouts (`volumeholdout.cs`)
`float holdout` on a medium (0 to 1): sigma_h = holdout * sigma_t, in the units of the extinction, so overlapping volumes add
up (CompositeMedium sums them). The picture is not changed. The "alpha" AOV becomes one minus the held out amount where a
surface or a volume is seen: bgvis = integral of T(t) sigma_h(t) dt along the camera ray (depth 0 only, through interfaces
that do not scatter, weighted by the path's transmittance so far). It is estimated, unbiased and without a step size, by the
tentative collisions of the majorant of the first wavelength: each adds Tr sigma_h / sigma_maj, with Tr the ratio tracking
estimate of the transmittance up to it. A scattering of the camera path in a volume counts as hit for alpha (so a fog now has
alpha 1 - T, where it was 0). Not done: holdouts of surfaces.

## Mesh volumes (`meshvolume.cs`)
Any medium with `point3 meshvolumeP` and `integer meshvolumeindices` (triangles, in the coordinates of the medium) exists
inside the mesh only: the intersections of the ray with it are counted and pair up into intervals (odd means inside), from
scratch for every ray, with the bounding box as the sanity check of the point test. The majorant segments of the medium are
cut to the intervals. The mesh should be closed. An emissive medium cannot be given a mesh.

## Not done
- The clamp of the equiangular pdf (biased; the slides show it to say why MIS is used).
- The ray march as the estimator is the existing `raymarching` option (biased by the step size, as in the deck).
- Shadow-ray deferral through refractive interfaces for approximate caustics (a biased approximation).
- The slides' future work (analytic rectangles and discs, phase function in the estimate): not specified in the papers.
