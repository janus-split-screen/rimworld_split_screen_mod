#!/usr/bin/env bash
# What the mod costs: ticks per second on the same save, each time in a new game. Usage: perf.sh save.rws rounds results.jsonl      MODS as in run-headless.sh
# PERF_EXTRA=40 adds that many colonists, and three times as many animals.
# PERF_QUICK=1 is the cost of a tick only. PERF_COUNT=1 lists the patched methods that ticks get into. CONFIGS="none idle idle none" for another order.
# The results have to be outside of /tmp, which the invisible session has for itself.
# none: without the mod. idle: with it, mouse only. solo: one controller. two: two players. four: four.
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
export RW_DEV=$DEV SAVE=$DEV/save-perf PERF_OUT=$3 PERF_SAVE=perf PERF_NAME PERF_PLAYERS LOCAL
unset RWSS_PORT
"$DOTNET_ROOT/dotnet" build "$HERE/../Perf/Perf.csproj" -c Release -v q -nologo -clp:NoSummary
to="$DEV/game/Mods/Perf"; mkdir -p "$to/Assemblies" "$SAVE/Saves" "$SAVE/Config" "$VIEW"
cp -r --remove-destination "$HERE/../Perf/About" "$to/"; cp --remove-destination "$HERE/../Perf/bin/Release/RwssPerf.dll" "$to/Assemblies/"
cp --remove-destination "$1" "$SAVE/Saves/perf.rws"
echo 1 > "$VIEW/every"; trap 'rm -f -- "$VIEW/every"' EXIT # fewer pictures for watch.sh meanwhile
for round in $(seq "$2"); do
  for c in ${CONFIGS:-none idle solo two}; do
    case $c in none) LOCAL="Perf"; PERF_PLAYERS=0 ;; idle) LOCAL="SplitScreen Perf"; PERF_PLAYERS=0 ;; solo) LOCAL="SplitScreen Perf"; PERF_PLAYERS=1 ;; two) LOCAL="SplitScreen Perf"; PERF_PLAYERS=2 ;; four) LOCAL="SplitScreen Perf"; PERF_PLAYERS=4 ;; esac
    PERF_NAME=$c
    echo "Measuring ticks per second, round $round of $2: $c" > "$VIEW/status"
    timeout 240 "$HERE/run-headless.sh" > "$DEV/perf-last.log" 2>&1 || echo "$c: ended with $?" >&2
  done
done
