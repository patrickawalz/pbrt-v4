# pbr-productionfinal

Goal: one volume interface, the production volume rendering one (`Volume.Integrate`, `Volume.Transmittance`,
productionvolume.cs). The old medium interface and the medium walking of volpath, bdpt and mlt are removed at the end.

## Integrators
- `prodvolpath` (also `production`): the production path tracer with volpath's features, all done and tested
  (scenes/productionfinal, 64x32 and 64x48 renders against `volpath`, 6 seeds each, means agree within their errors):
  - `bool regularize`
  - `bool equiangular`: the volumes that do not say `distancesampling` use "mis"; `bool uniformdistance`: "uniform" (new
    `distancesampling` value: uniform points over the interval, weighed against the tracked ones; any light takes part)
  - `integer equiangularsamples`, `integer equiangulardepth`: points drawn on a ray, down to that depth (weights with N p)
  - `bool shadowaware`: atmosphere volumes draw the distance among the points the sun/distant light can see (Breyer and Zirr)
  - lasers: `ChooseLight` gives a laser a beam (`VolumeLight.beam`), whose density of crossing distances
    (`GaussianBeamLight.SampleDistance`) is an `EquiangularDensity`
- `prodbidir` (done, tested against prodvolpath/bdpt in scenes/productionfinal bidir_*.pbrt): bdpt whose walks call
  `Volume.Integrate` and whose connections call `Volume.Transmittance`; regularize, polarised, equiangular/uniform/equiangularsamples/shadowaware
  are the volumes' and bdpt's own. Volumes that gather light themselves (single scattering, distancesampling other than density, emission,
  oncemore/doublescattering) are production-path only: no light-subpath connection to their points (`Vertex.gathering`, `BDPT.PathGathers`).
  Not supported: oncemore/doublescattering volumes (use prodvolpath).
- mlt family (mlt, mlt3, mlt2, erpt, pmcer, jrlt, smmc, jrsmmc): done. The bdpt estimator runs the prodbidir strategies, the volpath
  estimator is the production path tracer; checked against prodvolpath on bidir_rooms (plain, equiangular, polarised Rayleigh, single scattering).

## Removal
Old interface users to move over: volpath, simplevolpath, bdpt (+ onesample, adjoint), mlt family, lightpath.
Then delete the old Medium walking code (SampleSegmentPoint, SampleShadowAware, EquiangularSegment, ...).
