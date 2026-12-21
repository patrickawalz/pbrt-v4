#!/bin/bash
# Equal-image pairs: "control" has the texture bounds as majorants, "prog" learns them (unbiased progressive null-tracking).
# Compare the pairs at equal time: the progressive one is cheaper per sample, so give it more spp, or give both the same --halt-time.
cd "$(dirname "$0")"
for n in spectral_noise_integralvolpath_control spectral_noise_integralvolpath_prog spectral_noise_integralbdpt_control spectral_noise_integralbdpt_prog; do
  /usr/bin/time -f "$n %e s" dotnet ../../src/pbrt/cmd/bin/Release/net10.0/pbrt.dll --quiet $n.pbrt
done
