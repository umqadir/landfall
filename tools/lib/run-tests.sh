#!/usr/bin/env bash
# Shared body of tools/test-editmode.sh and tools/test-playmode.sh.
#   run-tests.sh <EditMode|PlayMode> [filter]
set -u
MODE="$1"; shift
FILTER="${1:-}"
LIB_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
TOOLS_DIR="$(cd "$LIB_DIR/.." && pwd -P)"
ROOT="${LANDFALL_PROJECT:-$TOOLS_DIR/..}"
ROOT="$(cd "$ROOT" 2>/dev/null && pwd -P)" || { echo "test: FAIL project dir not found"; exit 2; }
export LANDFALL_PROJECT="$ROOT"
TAG="test-$(printf '%s' "$MODE" | tr '[:upper:]' '[:lower:]')"

RESULTS="$ROOT/artifacts/test-results/$(printf '%s' "$MODE" | tr '[:upper:]' '[:lower:]').xml"
mkdir -p "$(dirname "$RESULTS")"
rm -f "$RESULTS"

# No -quit with -runTests; no -nographics (PlayMode needs a real GPU device).
ARGS=(-runTests -testPlatform "$MODE" -testResults "$RESULTS")
[ -n "$FILTER" ] && ARGS+=(-testFilter "$FILTER")

LOGOUT="$(mktemp "${TMPDIR:-/tmp}/landfall-test.XXXXXX")"
trap 'rm -f "$LOGOUT"' EXIT
T0=$(date +%s)
_LANDFALL_NO_SUMMARY=1 _LANDFALL_LOG_OUT="$LOGOUT" "$TOOLS_DIR/unity.sh" --name "$TAG" -- "${ARGS[@]}"
RC=$?
LOG="$(cat "$LOGOUT" 2>/dev/null)"
SECS=$(( $(date +%s) - T0 ))
if [ -z "$LOG" ] || [ ! -f "$LOG" ]; then
  echo "$TAG: FAIL (unity.sh exit $RC before the editor started)"
  exit "$(( RC == 0 ? 1 : RC ))"
fi

# Compile errors first: they also explain a missing results file.
if ! python3 "$LIB_DIR/unitylog.py" compile "$LOG" >/dev/null; then
  python3 "$LIB_DIR/unitylog.py" compile "$LOG"
  echo "$TAG: FAIL compiler errors, tests did not run (${SECS}s) log $LOG"
  exit 1
fi
if [ ! -s "$RESULTS" ]; then
  python3 "$LIB_DIR/unitylog.py" summary "$LOG" | sed 's/^/  /'
  echo "$TAG: FAIL no results XML ($RESULTS), editor exit $RC (${SECS}s) log $LOG"
  exit "$(( RC == 0 ? 1 : RC ))"
fi

python3 "$LIB_DIR/nunit.py" "$RESULTS"
NRC=$?
case "$NRC" in
  0) echo "$TAG: OK (${SECS}s) results $RESULTS" ; exit 0 ;;
  4) echo "$TAG: FAIL no tests matched${FILTER:+ filter '$FILTER'} (${SECS}s) log $LOG"; exit 1 ;;
  *) echo "$TAG: FAIL (${SECS}s) results $RESULTS log $LOG"; exit 1 ;;
esac
