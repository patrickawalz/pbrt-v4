#!/bin/bash
# the same Gaussian field through the representations of the framework: the mean images must agree
cd "$(dirname "$0")"
export PATH=/home/claude/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
EXE=/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0
COMMON='"string kernel" "se" "float sigma" 0.07 "float lengthscale" 0.3 "string mean" "sphere" "float radius" 1'
SPP=${SPP:-64}
render(){ name=$1; shift
  sed "s|OUT|$name|; s|SPP|$SPP|; s|SHAPE|$*|" base.pbrt > $name.pbrt
  s=$(date +%s.%N); dotnet $EXE/pbrt.dll --quiet $name.pbrt > $name.log 2>&1; e=$(date +%s.%N)
  dotnet $EXE/imgtool.dll convert --outfile $name.pfm $name.exr >/dev/null 2>&1
  echo "$name spp=$SPP seconds=$(echo "$e - $s" | bc)" >> times.txt; }
: > times.txt
render gpis_adaptive "\"gpis\" $COMMON"
render gpis_fixed_0.1 "\"gpis\" $COMMON \"float fixedstep\" 0.1"
render scgpis_16 "\"scgpis\" $COMMON \"integer impulses\" 16"
render scgpis_64 "\"scgpis\" $COMMON \"integer impulses\" 64"
render scgpis_64_fixed "\"scgpis\" $COMMON \"integer impulses\" 64 \"bool fixedstep\" true \"float step\" 0.03"
echo finished >> times.txt
