#!/usr/bin/env bash
# Fast type-check of Landfall.* assemblies with Unity's bundled csc; does not launch Unity
# and does not take the unity.sh lock, so several can run at once.
#
#   tools/typecheck.sh [assembly ...]     e.g. tools/typecheck.sh Landfall.Common
#
# With no argument checks every Landfall.* assembly. Landfall dependencies are compiled from
# current sources first. Needs Library/LandfallTypecheck/export.json from tools/compile.sh;
# exits 3 with "run tools/compile.sh" when that export is missing or stale (asmdef/asmref,
# csc.rsp, Packages manifest/lock or scripting define symbols changed).
# Exit: 0 clean, 1 compile errors, 2 usage, 3 export missing/stale.
# Env: LANDFALL_PROJECT (see tools/unity.sh)
set -u
SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
case "${1:-}" in -h|--help) sed -n '2,12p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;; esac
ROOT="${LANDFALL_PROJECT:-$SELF_DIR/..}"
ROOT="$(cd "$ROOT" 2>/dev/null && pwd -P)" || { echo "typecheck.sh: FAIL project dir not found"; exit 2; }
LANDFALL_PROJECT="$ROOT" exec python3 "$SELF_DIR/lib/typecheck.py" "$@"
