#!/bin/bash
# Renders every variant of gen.py at the same spp and seed, and logs the render time of each in times.txt
export PATH=/home/claude/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd "$(dirname "$0")"
SPP=${SPP:-96}
for f in control_exponential gamma_kernel_1.5 freeflight_uniform freeflight_erlang2 freeflight_expsum freeflight_delta blend_gamma0_linear blend_gamma0.5 blend_gamma_grid pink_fgf_H-0.25; do
  s=$(date +%s.%N)
  dotnet /home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0/pbrt.dll --quiet --spp $SPP --seed 1 $f.pbrt > /dev/null 2>&1
  e=$(date +%s.%N)
  echo "$f spp=$SPP seed=1 time=$(echo "$e - $s" | bc)s" >> times.txt
done
echo finished >> times.txt
