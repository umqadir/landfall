#!/usr/bin/env bash
# Rebuild the instrument models from their Blender scripts.
#
#   tools/art/build.sh [--no-preview] [name ...]     e.g. tools/art/build.sh sextant
#
# With no name, runs every model script tools/art/<name>.py (files starting with lf_ or _ are helpers).
# Each script writes Assets/Landfall/Art/Instruments/Resources/Instruments/Models/<Name>.fbx and, unless
# --no-preview is given, preview renders in artifacts/art/. Exit non-zero when any script fails.
# Env: BLENDER  blender binary (default /opt/homebrew/bin/blender)
set -u
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
BLENDER="${BLENDER:-/opt/homebrew/bin/blender}"
EXTRA=()
NAMES=()
for a in "$@"; do
  case "$a" in
    -h|--help) sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    --no-preview) EXTRA+=("--no-preview") ;;
    *) NAMES+=("$a") ;;
  esac
done
if [ ${#NAMES[@]} -eq 0 ]; then
  for f in "$DIR"/*.py; do
    b="$(basename "$f" .py)"
    case "$b" in lf_*|_*) continue ;; esac
    NAMES+=("$b")
  done
fi
status=0
for n in ${NAMES[@]+"${NAMES[@]}"}; do
  f="$DIR/$n.py"
  [ -f "$f" ] || { echo "build.sh: FAIL no script $f"; status=1; continue; }
  echo "== $n"
  if ! "$BLENDER" --background --factory-startup --python-exit-code 1 --python "$f" -- ${EXTRA[@]+"${EXTRA[@]}"} 2>&1 | grep -v '^$'; then
    echo "build.sh: FAIL $n"; status=1
  fi
  [ "${PIPESTATUS[0]}" -eq 0 ] || { echo "build.sh: FAIL $n"; status=1; }
done
exit $status
