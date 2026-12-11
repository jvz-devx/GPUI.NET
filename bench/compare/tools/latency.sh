#!/usr/bin/env bash
# Sample-to-photon latency runs on Wayland (see README "Latency on Wayland"). Run from the repository root.
# usage: latency.sh <out dir> <reps> <workload> <presenthook.so> NAME=BINARY[:VAR=v,VAR=v] ...
# Each app runs <workload> for 20 s per repetition; apps are interleaved and their order is reversed on odd repetitions.
set -uo pipefail
out=$1 reps=$2 wl=$3 hook=$(realpath "$4"); shift 4
apps=("$@")
tools=$(dirname "$(realpath "$0")")
mkdir -p "$out"
eval "$("$tools/linux-env.sh" wayland)"
for ((r = 0; r < reps; r++)); do
  order=("${apps[@]}")
  if ((r % 2)); then order=(); for ((i = ${#apps[@]} - 1; i >= 0; i--)); do order+=("${apps[i]}"); done; fi
  for spec in "${order[@]}"; do
    name=${spec%%=*} rest=${spec#*=}
    bin=${rest%%:*} vars=""
    [[ $rest == *:* ]] && vars=${rest#*:}
    tag="$out/$r-$name"
    rm -f "$tag.present"
    (while :; do awk '{s+=$1} END {printf "%d\n", s/NR/1000}' /sys/devices/system/cpu/cpu[0-9]*/cpufreq/scaling_cur_freq; sleep 0.5; done) > "$tag.mhz" &
    mhz=$!
    # shellcheck disable=SC2086 # vars is a list of VAR=v words
    env CMP_WORKLOAD="$wl" CMP_SECONDS=20 CMP_SETTLE=2 CMP_TRACE_SAMPLES=1 CMP_PRESENT_FEEDBACK=1 CMP_PRESENT_LOG="$tag.present" \
      LD_PRELOAD="$hook" ${vars//,/ } timeout 90 "$bin" > "$tag.err" 2>&1
    echo "$r $name rc=$?"
    kill $mhz
    sleep 1
  done
done
python3 "$tools/latency.py" "$out"
