# Deformation motion blur

Triangle meshes (`trianglemesh`) can move their vertices while the shutter is open.

## Parameters

| Parameter | Type | Meaning |
|-----------|------|---------|
| `P` | point3 | Vertex positions at the first key. |
| `P1`, `P2`, ... | point3 | Vertex positions at the later keys. Each has as many points as `P`. |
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

## Limitations

- Shading normals and tangents (`N`, `S`) are not deformed.
- `Area`, `Sample` and `NormalBounds` use the first key, so an area light on a deforming mesh is sampled at key 0.
- PLY meshes and the other shapes are not supported.

## Tests

`deformation_test.cs`, suite `Deformation`: hits at interpolated vertices (100000 rays, times -0.2 to 1.2), bounds at every time,
and a mesh without keys unchanged.
