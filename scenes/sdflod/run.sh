#!/bin/bash
export PATH=/home/claude/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd "$(dirname "$0")"
for n in "$@"; do
  s=$(date +%s.%N)
  dotnet ../../src/pbrt/cmd/bin/Release/net10.0/pbrt.dll --quiet sdflod_$n.pbrt > log_$n.txt 2>&1
  e=$(date +%s.%N)
  echo "$n $(echo "$e - $s" | bc)" >> times.txt
done
