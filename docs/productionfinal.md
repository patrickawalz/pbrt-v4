# pbr-productionfinal

Goal: one volume interface, the production volume rendering one (`Volume.Integrate`, `Volume.Transmittance`,
productionvolume.cs). The old medium interface and the medium walking of volpath, bdpt and mlt are removed at the end.

## Integrators
- `prodvolpath` (also `production`): the production path tracer with volpath's features.
  - regularize: done (`bool regularize`).
  - equiangular sampling: the volumes do it ("distancesampling"), for point lights and chosen light points. Still to move
    into the volume code, from volpath: laser / Gaussian beam distance sampling (`ChooseLight` gives a laser no point),
    shadow-aware planetary sampling (atmosphere), `uniformdistance`, `equiangularsamples`, `equiangulardepth`.
    (Area lights already work: `ChooseLight` picks a point on them and the volume samples about it.)
- `prodbidir`: bdpt on the volume interface, with regularize, equiangular and everything prodvolpath does, polarised.
- mlt family on the same interface afterwards.

## Removal
Old interface users to move over: volpath, simplevolpath, bdpt (+ onesample, adjoint), mlt family, lightpath.
Then delete the old Medium walking code (SampleSegmentPoint, SampleShadowAware, EquiangularSegment, ...).
