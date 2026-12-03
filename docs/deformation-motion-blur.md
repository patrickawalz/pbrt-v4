# Deformation motion blur

Triangle meshes (`trianglemesh`) can move their vertices while the shutter is open.

## Parameters

| Parameter | Type | Meaning |
|-----------|------|---------|
| `P` | point3 | Vertex positions at the first key. |
| `P1`, `P2`, ... | point3 | Vertex positions at the later keys. Each has as many points as `P`. |
| `N1`, `N2`, ... | normal | Shading normals at the later keys; only with `N`. All of them, one per later key, each with as many as `P`. |
| `S1`, `S2`, ... | vector3 | Shading tangents at the later keys; only with `S`. All of them or none. |
| `Ptimes` | float | Time of each key (`P`, `P1`, ...). Strictly increasing, one value per key. Default: evenly spaced from 0 to 1. |

The times are the ray times, `lerp(shutteropen, shutterclose)` in the camera, as for `AnimatedTransform`.
Outside the first and last key time the positions are held. Each key is transformed by the current `renderFromObject`.
A wrong count or an order that does not increase gives a `pbrt.Error` and the mesh is rendered without the deformation.

```
Shape "trianglemesh" "integer indices" [...] "point3 P" [...] "point3 P1" [...] "point3 P2" [...] "float Ptimes" [0 0.5 1]
```

## Method

Each vertex moves linearly between its keys. `TriangleMesh.Points` finds the segment and lerps the three vertices;
`Intersect`, `IntersectP` and `InteractionFromIntersection` use the positions at the ray time.
`Bounds` is the union of the vertices over all keys, which is exact for linear motion.

Normals and tangents are interpolated linearly between the keys and normalized at the hit. With `N` but no `N1`, ...
the shading normals stay as they are at every time (a warning); the same holds for `S`.

## Velocities

A mesh can move by velocities instead of keys (the way `temporalgrid` volumes can). The position of a vertex at a time is
`P + s V + 1/2 s^2 A`, where `s` is the time (clamped to the shutter) minus `Vtime`.

| Parameter | Type | Meaning |
|-----------|------|---------|
| `V` | vector3 | The velocity of each vertex, in the units of the object space for a unit of the time of the rays. |
| `A` | vector3 | The acceleration of each vertex (optional). |
| `Vtime` | float | The time of `P` (0). |
| `shutter` | float | The times the shutter opens and closes ([ 0 1 ]). The time of a ray is clamped to them, and the bounds are for them. |

`V` and `A` are transformed as vectors. With `P1`, ... too the velocities are ignored (an error).
The bounds are exact: each vertex moves on a parabola, so its box holds the positions at the two ends of the shutter and at the
extreme of each axis. The cone of the normals of the light sampler comes from the Bezier control points of the normal, which is a
polynomial of the fourth degree of the time, as it does for keys. The shading normals do not deform (a warning for a mesh with `N`).

## Area lights

A light on a deforming mesh follows the triangle: the point and its density by area (1/area at the time) of `Shape.Sample(u, time)`,
the solid angle and the density of `Sample(ctx, u)` and `PDF(ctx, wi)` (at `ctx.time`) and the density of `PDF(Interaction)` (at the
time of the point) all use the vertices at that time. The power and the importance of the light sampler use the mean of the area over
the keys, which changes only the choice of light, not the estimate.

The bounds of the normals of the light sampler hold the normal at every time: between two keys the unnormalized normal is a
quadratic Bezier curve of the time, which lies in the hull of its three control points, so a cone around them is exact (the entire
sphere when they are not within a quarter of the sphere). The side the light emits to is that of the first key.

## Other shapes

| Shape | Keys | Velocities |
|-------|------|------------|
| `trianglemesh` | `P1`, ... | `V`, `A` |
| `plymesh` | `filename1`, `filename2`, ... (PLY files with the same vertices) and `Ptimes` | `V`, `A` (one for each vertex of the file) |
| `bilinearmesh` | `P1`, ... | `V`, `A` |
| `curve` | `P1`, ... (control points) | `V`, `A` (for each control point) |

- A `plymesh` moves its triangles, its quads as bilinear patches (the default) and its quads as triangles (`"quads" "triangles"`). The
  `"quad"` mode does not move, and neither does a displaced mesh (a warning).
- A bilinear patch is inside the hull of its vertices, so its bounds are those of the vertices at every time. Its normal bounds are the
  entire sphere. An area light on a bilinear patch that moves follows the time: its area, the rectangle test, the sampling of the area
  and of the spherical rectangle, and the densities are at the time of the reference point (`ctx.time`), and its power uses the mean
  of the area over the keys (the opening, the middle and the closing of the shutter for velocities).
- A curve moves the control points of each cubic Bezier segment (the conversions of the quadratic and the B-spline bases are affine, so
  the keys and the velocities go through them). Only the `"pbrt"` engine follows the time: a curve with motion is made with it (a
  warning) instead of the `"strands"` engines, and the shapes `curves` and the hair files do not move.
- The shading normals deform with keys (`N1`, ...) on a `trianglemesh`, and not on the others.

## Limitations

- The other shapes (spheres, `quad`, `ngon`, patches, the strand engines, ...) are not supported.
- Equiangular sampling of a medium does not use a light on a deforming mesh (it samples a point without a time); this holds for triangles and bilinear patches.
- The side an area light emits to is that of the first key; a triangle that turns over while the shading normals turn it back is
  not followed.

## Tests

`deformation_test.cs`, suite `Deformation`: hits at interpolated vertices (100000 rays, times -0.2 to 1.2), bounds at every time,
shading normals at the keys, hits, bounds and the cone of normals by velocities, the area and the sampling densities at a time (triangles, and bilinear patches that are rectangles or not), the cone of the normals at every time,
bilinear patches and curves against the same shape made still at the time of the ray (keys and velocities), and a mesh without keys
unchanged.
