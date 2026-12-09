# Integrator to-do (2026-12-09)

Audit of the integrators for progressive rendering, polarisation and noise-aware importance.

| Integrator | Progressive | Polarisation | Noise-aware |
|---|---|---|---|
| path, polpath, production, volpath | yes | yes | n/a |
| bdpt, onesample, adjoint | yes | yes | n/a |
| mlt, mlt3 | yes | yes | yes (`progressivenoise`) |
| mlt2 | yes | yes | **no** |
| erpt, pmcer, jrlt, smmc, jrsmmc | yes | yes | not checked |
| simplepath, simplevolpath, lightpath, randomwalk, ambientocclusion | yes | **no** (ignore `polarised`) | n/a |
| featureline | yes | **no** (no Stokes code) | n/a |
| function | **no** (own `Render`, no `RenderSession`) | n/a | n/a |

## To do
1. Polarisation in simplepath, simplevolpath, lightpath, randomwalk, ambientocclusion, featureline.
2. `function` integrator on `RenderSession`.
3. Noise-aware importance for mlt2 (port the mask and noise passes of `mlt`); check erpt, pmcer, jrlt, smmc, jrsmmc.
4. New integrators `prodvolpath` and `prodbidir`: volpath and bidirectional that leave the volume integration to the volumes
   (`Volume.Integrate`, `Volume.Transmittance`, productionvolume.cs) instead of doing it in the integrator, beside the existing
   integrators, both polarised.

## Done
- magiview hides the selection and mask tools, their options bar, and the Brush and Noise Aware windows (and menu items)
  unless the render declares itself noise-aware (`RenderSession.DeclareNoiseAware`, shared header flag).
