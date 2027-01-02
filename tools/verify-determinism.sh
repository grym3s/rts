#!/usr/bin/env bash
# Cross-OS determinism check for TODO-05 / issue #73.
#
# Runs the two pinned scenarios through tools/scenario on THIS machine and prints one
#   DETERMINISM <scenario> <hash>
# line per scenario. CI runs this on ubuntu-latest AND windows-latest and diffs the two
# outputs: identical hashes prove SimWorld.StateHash() is Windows <-> Linux stable, which the
# road-to-skirmish plan lists as the last unverified lockstep prerequisite.
#
# Usage:
#   tools/verify-determinism.sh            # print hashes
#   tools/verify-determinism.sh --check    # compare against tools/determinism-hashes.txt
set -uo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-dotnet}"
if [ -x "$HOME/.dotnet/dotnet" ]; then DOTNET="$HOME/.dotnet/dotnet"; fi

SCENARIOS=(tri-point-skirmish perf-500)
PIN="tools/determinism-hashes.txt"

run() {
  local s="$1"
  local out hash
  out="$("$DOTNET" run --project tools/scenario/Scenario.csproj -- "content/scenarios/$s.json")" || {
    echo "DETERMINISM-FAIL $s (scenario runner exited non-zero)" >&2; return 1; }
  hash="$(printf '%s\n' "$out" | sed -n 's/.*hash=\([0-9a-f]*\).*/\1/p' | tail -1)"
  [ -n "$hash" ] || { echo "DETERMINISM-FAIL $s (no hash= in output)" >&2; return 1; }
  echo "DETERMINISM $s $hash"
}

fail=0
if [ "${1:-}" = "--check" ]; then
  [ -f "$PIN" ] || { echo "CHECK FAIL: $PIN missing — run without --check to (re)generate" >&2; exit 1; }
  while read -r s h; do
    [ -n "$s" ] || continue
    got="$(run "$s")" || { fail=1; continue; }
    goth="${got##* }"
    if [ "$goth" = "$h" ]; then
      echo "CHECK OK   $s $goth"
    else
      echo "CHECK FAIL $s pinned $h got $goth" >&2; fail=1
    fi
  done < "$PIN"
else
  for s in "${SCENARIOS[@]}"; do run "$s" || fail=1; done
fi

[ "$fail" -eq 0 ] && echo "determinism ok"
exit "$fail"