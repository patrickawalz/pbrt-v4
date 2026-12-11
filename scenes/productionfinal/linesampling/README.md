# Line sampling showcase

Scenes for the line sampling of area lights (Salesin and Jarosz 2019) and of the distance in a medium (Cheng 2020). Documentation: `docs/line_sampling.md`.

Each scene exists as `<scene>_<integrator>_<variant>.pbrt` for `integralvolpath` and `integralbdpt`. The `_standard` file is the control (no line sampling, the integrator's usual light sampling); the others differ only in the `Integrator` line.

| variant | Integrator parameters |
| --- | --- |
| `standard` | none |
| `area` | `"string linesampling" "area"` |
| `solidangle` | `"string linesampling" "solidangle"` |
| `solidangle_equiangular` | `"string linesampling" "solidangle" "bool lineequiangular" true` (the fog scene only) |

| scene | what it shows |
| --- | --- |
| `01_veach_mis` | The multiple importance sampling test scene of Veach, as used in the paper: four plates from rough (top) to smooth (bottom), four lights of the same power and growing size. |
| `02_penumbra_occluders` | Large rectangle and triangle lights above slats, a floating quad and triangle: wide penumbrae and partly hidden lights. The case that the line sampling is for. |
| `03_fog_light_shafts` | A large rectangle light behind slats in homogeneous fog (`"distancesampling" "mis"`). `solidangle_equiangular` also draws the distance along a camera ray from the lit parts of the ray. |

All scenes use the independent sampler at 256 spp. The renders of a scene should have the same mean as the `_standard` render; the line sampling changes the noise, not the image. Triangles and rectangles are line sampled; other light shapes keep their usual sampling.
