#!/bin/bash
export PATH=/home/claude/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd /home/claude/work/magi/scenes/kernelmedia
for n in "$@"; do s=$(date +%s); dotnet ../../src/pbrt/cmd/bin/Release/net10.0/pbrt.dll --quiet mini/$n.pbrt > bd/$n.log 2>&1; echo "$n $(( $(date +%s)-s ))" >> bd/times.txt; done; echo done >> bd/times.txt
