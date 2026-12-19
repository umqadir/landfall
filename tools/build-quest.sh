#!/usr/bin/env bash
# Build the Quest 3 APK and verify it.
#
#   tools/build-quest.sh [--dev] [--timeout <sec>]
#
# Release (default): IL2CPP release, ARM64, low managed stripping -> Builds/Landfall.apk
# --dev: development build with script debugging (profiler connections allowed) -> Builds/Landfall-dev.apk
# Signed with the Android debug keystore.
#
# Builds in a shadow project (Builds/.android-project, git-ignored) whose Library stays on the
# Android target: Assets/, Packages/ and ProjectSettings/ are rsynced from the working tree, then
# the editor runs Landfall.Editor.Build.QuestBuild.Run there through tools/unity.sh. The main
# project's build target, Library and editor lock are not touched. The first run imports the whole
# project for Android (slow); later runs are incremental. Concurrent runs serialise.
# com.unity.xr.mock-hmd (desktop screenshot helper) is removed from the shadow's package manifest.
# After the build, tools/lib/verify_apk.py checks the APK; exit 0 only if build and checks pass.
set -u
SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
ROOT="$(cd "$SELF_DIR/.." && pwd -P)"
SHADOW="$ROOT/Builds/.android-project"
LOCK="$ROOT/Builds/.android-project.lock"

DEV=0
TIMEOUT=5400
while [ $# -gt 0 ]; do
  case "$1" in
    --dev) DEV=1; shift ;;
    --timeout) TIMEOUT="${2:?--timeout needs a value}"; shift 2 ;;
    -h|--help) sed -n '2,16p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "build-quest.sh: unknown argument $1"; exit 2 ;;
  esac
done
NAME="Landfall"; [ "$DEV" = 1 ] && NAME="Landfall-dev"
APK="$ROOT/Builds/$NAME.apk"

mkdir -p "$SHADOW" "$ROOT/Builds"
# One build at a time: the rsync must not change the shadow under a running build.
waited=0
until shlock -f "$LOCK" -p $$; do
  [ "$waited" = 0 ] && echo "build-quest.sh: waiting for another build-quest.sh (pid $(cat "$LOCK" 2>/dev/null))"
  waited=1; sleep 3
done
trap 'rm -f "$LOCK"' EXIT

T0=$(date +%s)
echo "build-quest.sh: syncing working tree -> $SHADOW"
for d in Assets Packages ProjectSettings; do
  rsync -a --delete --exclude '.DS_Store' "$ROOT/$d/" "$SHADOW/$d/" || { echo "build-quest.sh: FAIL rsync $d"; exit 1; }
done
python3 - "$SHADOW/Packages/manifest.json" <<'PY' || { echo "build-quest.sh: FAIL editing shadow manifest"; exit 1; }
import json, sys
p = sys.argv[1]
m = json.load(open(p))
if m.get("dependencies", {}).pop("com.unity.xr.mock-hmd", None) is not None:
    json.dump(m, open(p, "w"), indent=2)
    print("build-quest.sh: removed com.unity.xr.mock-hmd from the shadow manifest")
PY

OUT="$SHADOW/Out/$NAME.apk"
rm -f "$OUT"
LOGOUT="$(mktemp "${TMPDIR:-/tmp}/landfall-build-quest.XXXXXX")"
trap 'rm -f "$LOCK" "$LOGOUT"' EXIT
ARGS=(-buildTarget Android -quit -executeMethod Landfall.Editor.Build.QuestBuild.Run -landfallOut "$OUT")
[ "$DEV" = 1 ] && ARGS+=(-landfallDev)
LANDFALL_PROJECT="$SHADOW" _LANDFALL_LOG_OUT="$LOGOUT" "$SELF_DIR/unity.sh" --name build-quest --timeout "$TIMEOUT" -- "${ARGS[@]}"
RC=$?
LOG="$(cat "$LOGOUT" 2>/dev/null)"
SECS=$(( $(date +%s) - T0 ))

if [ -n "$LOG" ] && [ -f "$LOG" ]; then
  grep -E '^\[QuestBuild\] (assert|result|build error|OpenXR|splash|building|FAIL)' "$LOG" | sed 's/^/  /'
fi
if [ "$RC" != 0 ] || [ ! -f "$OUT" ]; then
  echo "build-quest.sh: FAIL build (editor exit $RC, ${SECS}s) log ${LOG:-none}"
  exit 1
fi
mv -f "$OUT" "$APK"
SIZE=$(stat -f %z "$APK")
echo "build-quest.sh: build PASS $APK ($(( SIZE / 1048576 )) MB, $SIZE bytes) in ${SECS}s; signed with the debug keystore"
echo "build-quest.sh: log $LOG"

python3 "$SELF_DIR/lib/verify_apk.py" "$APK" --log "$LOG"
VRC=$?
if [ "$VRC" != 0 ]; then
  echo "build-quest.sh: FAIL APK verification ($APK)"
  exit 1
fi
echo "build-quest.sh: OK $APK"
