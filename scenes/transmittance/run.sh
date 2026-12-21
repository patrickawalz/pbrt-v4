#!/bin/bash
# usage: ./run.sh path/to/pbrt.dll   (run from this folder; writes the .exr files and times.txt here)
DLL=${1:-pbrt.dll}
rm -f times.txt
for case in grey_thin grey_dense rgb_dense; do
  s=$(date +%s.%N); dotnet $DLL --quiet --seed 777 grid_${case}_reference.pbrt; echo "grid_${case}_reference $(echo "$(date +%s.%N)-$s" | bc)" >> times.txt
  for est in ratio raymarching pseriescmf pseriescumulative; do
    s=$(date +%s.%N); dotnet $DLL --quiet --seed 5 grid_${case}_${est}.pbrt; echo "grid_${case}_${est} $(echo "$(date +%s.%N)-$s" | bc)" >> times.txt
  done
done
