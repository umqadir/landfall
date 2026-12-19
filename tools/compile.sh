#!/usr/bin/env bash
# Import + compile the project in batch mode and report compiler errors.
#
#   tools/compile.sh [--timeout <sec>]
#
# Prints every unique compiler error and the unique warning count; exit 0 only when there
# are no errors (the log is parsed, Unity's exit code alone is not trusted). Also refreshes
# Library/LandfallTypecheck/export.json for tools/typecheck.sh.
# Env: LANDFALL_PROJECT (see tools/unity.sh)
set -u
SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
ROOT="${LANDFALL_PROJECT:-$SELF_DIR/..}"
ROOT="$(cd "$ROOT" 2>/dev/null && pwd -P)" || { echo "compile.sh: FAIL project dir not found"; exit 2; }
export LANDFALL_PROJECT="$ROOT"

TIMEOUT=1800
case "${1:-}" in
  --timeout) TIMEOUT="${2:?--timeout needs a value}" ;;
  -h|--help) sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
  "") ;;
  *) echo "compile.sh: unknown argument $1"; exit 2 ;;
esac

ARGS=(-quit)
EXPORT=0
if [ -f "$ROOT/Assets/Landfall/Editor/Tooling/TypecheckExport.cs" ]; then
  ARGS+=(-executeMethod Landfall.Editor.Tooling.TypecheckExport.Export)
  EXPORT=1
fi

LOGOUT="$(mktemp "${TMPDIR:-/tmp}/landfall-compile.XXXXXX")"
trap 'rm -f "$LOGOUT"' EXIT
T0=$(date +%s)
_LANDFALL_NO_SUMMARY=1 _LANDFALL_LOG_OUT="$LOGOUT" "$SELF_DIR/unity.sh" --name compile --timeout "$TIMEOUT" -- "${ARGS[@]}"
RC=$?
LOG="$(cat "$LOGOUT" 2>/dev/null)"
SECS=$(( $(date +%s) - T0 ))
if [ -z "$LOG" ] || [ ! -f "$LOG" ]; then
  echo "compile.sh: FAIL (unity.sh exit $RC before the editor started)"
  exit "$(( RC == 0 ? 1 : RC ))"
fi

python3 "$SELF_DIR/lib/unitylog.py" compile "$LOG"
CRC=$?
if [ "$CRC" != 0 ]; then
  echo "compile.sh: FAIL compiler errors (${SECS}s) log $LOG"
  exit 1
fi
if [ "$RC" != 0 ]; then
  python3 "$SELF_DIR/lib/unitylog.py" summary "$LOG" | sed 's/^/  /'
  echo "compile.sh: FAIL editor exit $RC with no compiler errors (${SECS}s) log $LOG"
  exit "$RC"
fi
if [ "$EXPORT" = 1 ] && ! grep -q '\[TypecheckExport\] wrote' "$LOG"; then
  echo "compile.sh: FAIL compiled, but the typecheck export did not run (${SECS}s) log $LOG"
  exit 1
fi
echo "compile.sh: OK (${SECS}s) log $LOG"
