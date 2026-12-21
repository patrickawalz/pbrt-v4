#!/bin/bash
# Unbiased progressive null-tracking on a Cornell box with fbm fog. "control" takes its majorants from the texture bounds;
# "prog" learns them (8 scouting lookups a voxel, then the lookups of the passes before); "prog0" starts without scouting.
# All of them estimate the same image; the bdpt pair repeats control and prog with the bidirectional tracer.
cd "$(dirname "$0")"
for n in control prog prog0 bdpt_control bdpt_prog reference; do
  /usr/bin/time -f "$n %e s" dotnet ../../src/pbrt/cmd/bin/Release/net10.0/pbrt.dll --quiet $n.pbrt
done
