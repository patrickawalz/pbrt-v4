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

## Area lights

A light on a deforming mesh follows the triangle: the point and its density by area (1/area at the time) of `Shape.Sample(u, time)`,
the solid angle and the density of `Sample(ctx, u)` and `PDF(ctx, wi)` (at `ctx.time`) and the density of `PDF(Interaction)` (at the
time of the point) all use the vertices at that time. The power and the importance of the light sampler use the mean of the area over
the keys, which changes only the choice of light, not the estimate.

The bounds of the normals of the light sampler hold the normal at every time: between two keys the unnormalized normal is a
quadratic Bezier curve of the time, which lies in the hull of its three control points, so a cone around them is exact (the entire
sphere when they are not within a quarter of the sphere). The side the light emits to is that of the first key.

## Limitations

- PLY meshes and the other shapes are not supported.
- Equiangular sampling of a medium does not use a light on a deforming mesh (it samples a point without a time).
- The side an area light emits to is that of the first key; a triangle that turns over while the shading normals turn it back is
  not followed.

## Tests

`deformation_test.cs`, suite `Deformation`: hits at interpolated vertices (100000 rays, times -0.2 to 1.2), bounds at every time,
shading normals at the keys, the area and the sampling densities at a time, the cone of the normals at every time,
and a mesh without keys unchanged.
