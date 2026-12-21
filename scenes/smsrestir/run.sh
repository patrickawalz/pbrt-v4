#!/bin/bash
# equal-time (about 200 s) comparison of plain SMS, the sample space partition with the prior, and partition + spatiotemporal resampling
cd "$(dirname "$0")"
export PATH=/home/claude/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
EXE=/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0
render(){ name=$1; spp=$2; opts=$3
  sed "s|OUT|$name|; s|SPP|$spp|; s|OPTS|$opts|" smsrestir_base.pbrt > $name.pbrt
  s=$(date +%s.%N); dotnet $EXE/pbrt.dll --quiet --seed 1 $name.pbrt > $name.log 2>&1; e=$(date +%s.%N)
  dotnet $EXE/imgtool.dll convert --outfile $name.pfm $name.exr >/dev/null 2>&1
  echo "$name spp=$spp seconds=$(echo "$e - $s" | bc)" >> times.txt; }
: > times.txt
render control_plain_sms 512 ''
render partition_prior 512 '"integer smstiles" 16'
render partition_restir_pairwise 200 '"bool smsrestir" true "integer smstiles" 16'
render partition_restir_spmis 200 '"bool smsrestir" true "string smsrestirspatial" "spmis" "integer smstiles" 16'
# (the spmis stage costs about 1.9 times the pairwise one a sample: an equal-time pairwise run needs about 380 spp)
render partition_restir_pairwise_equaltime 380 '"bool smsrestir" true "integer smstiles" 16'
render reference_plain_sms 2560 ''
echo finished >> times.txt
