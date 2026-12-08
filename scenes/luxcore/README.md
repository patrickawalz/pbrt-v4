# LuxCore test scenes ported to pbrt-v4 (Magi)

Scenes from [LuxCoreTestScenes](https://github.com/LuxCoreRender/LuxCoreTestScenes) (Apache 2.0), converted by `lux2pbrt.py`.
Meshes and image maps are the original files; the `.pbrt` files are the conversion.

| Scene | Author (LuxCoreTestScenes) | Size |
|---|---|---|
| `hotel/` (LuxMark-Hotel) | Peter Sandbacka | 1024x576, as in LuxCore |
| `prism/` (Prism) | Lighting_freak | 1920x1080, as in LuxCore |

## Hotel variants (`hotel/`)

All use the independent sampler, 64 samples (or 64 mutations per pixel) and a path depth of 6, unless the name says otherwise.

| File | What it is |
|---|---|
| `hotel_faithful.pbrt` | LuxCore's materials as pbrt-v4 ones: `diffuse`, `coateddiffuse`, `conductor`, `thindielectric`. Velvet is `diffuse`. |
| `hotel.pbrt` | Upgraded materials: `multiscatterconductor` (metal2, mirror), `sggxsheen` (velvet), and `archglass` for the window panes. |
| `hotel_thinglass.pbrt` | As `hotel.pbrt`, but the panes are `thindielectric`, to compare with `archglass`. |
| `hotel_sobol.pbrt` | `hotel.pbrt` with the `sobol` sampler. |
| `hotel_mlt_bdpt.pbrt` | `hotel.pbrt` with `mlt` (default `bdpt` estimator). |
| `hotel_mlt_volpath.pbrt` | `mlt` with `"string pathestimator" "volpath"`. |
| `hotel_mlt_volpath_noise.pbrt` | As above with `"string importance" "noise"`. |

## Prism variants (`prism/`)

`prism_bdpt.pbrt` (`bdpt`, equiangular sampling of the air) and `prism_mlt.pbrt` (`mlt`, 400 mutations per pixel). The glass is SF10 with
`"float cauchy" [1.728 0.01342]`. The scene is in metres.

## `archglass`

`Material "archglass" "float eta" 1.5 "rgb kt" [1 1 1]` (in `src/pbrt/materials.cs`): the window glass of LuxCore. Camera paths see a
thin dielectric (no refraction); shadow rays pass it with the probability of the transmission `kt`, so sun and sky light the room behind
a window by direct lighting. A shadow ray takes `kt` without the reflection of the pane, as LuxCore does.

## State of the port

- The scenes were rendered here at 512x288 (64 to 128 samples); the full-size files only had a one-sample check that they load.
- Not calibrated against LuxCore: the sun and the sky (LuxCore's `sun` and `sky2` are the `hosek` light here), and the exposure. The
  reference image of LuxCore has a linear scale of 0.000777.
- Approximations: velvet (diffuse in the faithful variant), `glossy2` (`coateddiffuse`, with the index from `ks` when it is not given),
  and the roughness of LuxCore, which is passed as alpha (`remaproughness` false).
- No firefly clamp yet; the Hotel is noisy at 64 samples.

## `lux2pbrt.py`

```
python3 lux2pbrt.py <scene folder> <out.pbrt> <image.exr> <width> <height> <spp> [upgrade | upgrade-thin]
```

A prototype: reads `scene.scn`, writes pbrt-v4. Lights other than `sun` and `sky2`, textures other than `constfloat1/3`, `imagemap`,
`scale` and `fresnelapprox*`, and materials other than the ones in the table are reported as notes and approximated.

## Wallpaper (`wallpaper/`)

The LuxCoreRender wallpaper (Simon Wendsche, B.Y.O.B.; LuxCoreTestScenes, Apache 2.0): a dispersive glass prism, a logo cut out of a grid
plane, and an area light. Three variants at 1920x1080, 64 spp, depth 12: `wallpaper_bdpt.pbrt`, `wallpaper_mlt.pbrt` (bdpt estimator) and
`wallpaper_onesample.pbrt` (the `onesample` integrator). The film `iso` is 50000: LuxCore's auto-linear tone mapping has no pbrt
equivalent, and the value was set by matching the mean colour of the reference image (uncalibrated).

## Integrators of bdpt strategies

- `adjoint`: bdpt with the camera subpath ended at its first non-specular vertex (`maxeyevertices`, default 2: the camera, the specular
  vertices, one other), the light subpath to the full depth. The MIS weights are over the strategies in use.
- `onesample`: each sample is an eye sample (a camera subpath with a light sample at each vertex, `eyeprobability`, default 0.5) or a
  light sample (a light subpath connected to the camera); the weight of a strategy is f / sum(c p) over all the strategies, c being the
  probability of the technique of each.
- `mlt3`: `mlt` (bdpt estimator) with the strategies of `adjoint`: the camera subpath ends at its first non-specular vertex (`maxeyevertices`, default 2).
