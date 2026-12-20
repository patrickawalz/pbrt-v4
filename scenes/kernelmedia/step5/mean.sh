#!/bin/bash
export PATH=/home/claude/dotnet:$PATH
D=/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0
cd /home/claude/work/magi/scenes/kernelmedia/step5
for n in "$@"; do dotnet $D/imgtool.dll convert --outfile $n.pfm $n.exr > /dev/null 2>&1; python3 - $n <<'P'
import sys,numpy as np
sys.path.insert(0,'/home/claude/work/magi/scenes/ugp'); import pfm
a=pfm.read(sys.argv[1]+'.pfm'); a=np.array(a[0] if isinstance(a,tuple) else a)
c=a[2:6,2:6].reshape(-1,3).mean(0); print(sys.argv[1], "centre mean", c, "image mean", a.reshape(-1,3).mean(0))
P
done
