#!/usr/bin/env bash
# The auto layout benchmark: every sample on a breadboard and a perfboard, with the quality of each result.
# usage: work/autolayout-bench.sh <out dir> [time, default 15s] [seed, default 2026] [samples] [kinds]
# Writes <out>/<sample>-<kind>.cheeseboard, .png (the build sheet) and results.txt. See work/autolayout.md.
set -euo pipefail
out=${1:?usage: autolayout-bench.sh <out dir> [time] [seed]}
time=${2:-15s}
seed=${3:-2026}
samples=${4:-starter class-a-transistor class-a-tube vibrato tremolo}
kinds=${5:-breadboard perfboard}
mkdir -p "$out"
cd "$(dirname "$0")/.."
dotnet build src/CheeseBoard.Cli -v q -nologo > /dev/null
cli="dotnet run --no-build --project src/CheeseBoard.Cli --"
for sample in $samples; do
  for kind in $kinds; do
    case "$kind:$sample" in
      breadboard:starter) size=30x18 ;;
      breadboard:*) size=63x18 ;;
      perfboard:vibrato) size=48x32 ;;
      perfboard:tremolo) size=64x48 ;;
      perfboard:*) size=30x20 ;;
    esac
    name="$sample-$kind"
    echo "== $name $size $time seed $seed" | tee -a "$out/results.txt"
    $cli layout "samples/$sample.cheeseboard" --kind "$kind" --size "$size" --time "$time" --seed "$seed" -o "$out/$name.cheeseboard" | tee -a "$out/results.txt"
    $cli board "$out/$name.cheeseboard" --layout "Auto $kind" -o "$out/$name.svg" 2> /dev/null
    magick -density 150 "$out/$name.svg" "$out/$name.png" && rm "$out/$name.svg"
  done
done
