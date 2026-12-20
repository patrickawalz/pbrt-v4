#!/bin/bash
# usage: run.sh kind count  -> appends "kind seed mean" to results.txt (the mean of the image over its pixels)
export PATH=/home/claude/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd "$(dirname "$0")"
EXE=/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0
for ((i=0;i<$2;++i)); do
  f=tmp_$1_$i
  python3 gen.py $1 $((1000+i)) $f.pbrt > /dev/null
  dotnet $EXE/pbrt.dll --quiet --spp 64 --seed $((i+1)) $f.pbrt > /dev/null 2>&1
  dotnet $EXE/imgtool.dll convert --outfile $f.pfm $f.exr > /dev/null 2>&1
  python3 -c "
import numpy as np
d=open('$f.pfm','rb').read();k=0
for _ in range(3): k=d.index(b'\n',k)+1
print('$1',$i,'%.6f'%np.frombuffer(d[k:],dtype='<f4').mean())" >> results.txt
  rm -f $f.pbrt $f.exr $f.pfm
done
