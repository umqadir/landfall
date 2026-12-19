#!/usr/bin/env bash
# Render PNG screenshots of the Main scene as the player sees it (play mode, real runtime, head camera
# through the URP Quest asset with its MSAA, sRGB output) into artifacts/shots/<name>.png.
#
#   tools/shot.sh [options] [key=value ...]
#   tools/shot.sh --batch <file> [options] [key=value ...]   one shot per line, same options; command-line
#                                                            options/keys are defaults for every line
#   tools/shot.sh --stereo [options] [key=value ...]         single-pass instanced stereo, left | right
#   --name <n>         output artifacts/shots/<n>.png (default: shot; batch: <file stem>-<line>)
#   --utc <iso>        DebugHooks.UtcOverride, e.g. 2026-06-21T03:15:00Z (default: unset)
#   --lat <deg> --lon <deg>  DebugHooks latitude (north+) / longitude (east+) (default: unset)
#   --yaw <deg>        0 = looking along +Z (north), positive = clockwise/east (default 0)
#   --pitch <deg>      positive = up (default 0)
#   --fov <deg>        vertical field of view (default 96, about one Quest 3 eye's vertical FOV)
#   --res <WxH>        default 1920x1080 (per eye with --stereo)
#   --eye-height <m>   eye height above the deck/rig origin (default 1.6)
#   --frames <n>       warm-up frames before capture (default 30)
#   --controllers on|off  show the simulated controllers (default on)
#   key=value          free-form DebugHooks keys (no ; , or spaces), e.g. scope=on arm=41.5
# All hooks are in DebugHooks before Bootstrap.Awake (seeded through LANDFALL_DEBUG). The XR Interaction
# Simulator's HMD is moved to the shot pose (the head's TrackedPoseDriver follows it) and its controllers rest
# 0.3 m in front of the head, 0.1 m to each side, 0.05 m down, turned with the yaw. Prints the PNG paths and a
# PASS/FAIL line; exit 0 only when every shot passed (no error/exception logged during play, PNG written,
# image not a single flat colour, all black, magenta or placeholder cyan, head camera at the shot pose).
# --stereo renders through the Mock HMD XR display (com.unity.xr.mock-hmd) in single-pass instanced mode and
# saves both slices of the XR eye texture side by side; --fov is ignored (Mock HMD: ~111 deg vertical) and the
# head camera is placed directly (Mock HMD has its own HMD device the pose driver would follow). It runs
# in a synced copy of the project, artifacts/stereo-project (Assets, Packages, ProjectSettings rsynced each
# run, package added to the copy's manifest only), so this project never contains the package.
# Env: LANDFALL_PROJECT (see tools/unity.sh)
set -u
SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
ROOT="${LANDFALL_PROJECT:-$SELF_DIR/..}"
ROOT="$(cd "$ROOT" 2>/dev/null && pwd -P)" || { echo "shot.sh: FAIL project dir not found"; exit 2; }
export LANDFALL_PROJECT="$ROOT"

MOCK_HMD="com.unity.xr.mock-hmd"
MOCK_HMD_VERSION="1.5.0-exp.3"
STEREO=0
for a in "$@"; do
  case "$a" in
    -h|--help) sed -n '2,30p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    --stereo) STEREO=1 ;;
  esac
done

RUN_DIR="$ROOT/artifacts/shots/.run"
mkdir -p "$RUN_DIR"
PLAN="$RUN_DIR/plan-$(date '+%Y%m%d-%H%M%S')-$$.json"
COUNTS="$(python3 "$SELF_DIR/lib/shot-plan.py" plan "$ROOT" "$PLAN" "$@")" || exit 2
read -r NSHOTS NGROUPS <<<"$COUNTS"
TIMEOUT=$(( 240 + 60 * NGROUPS + 10 * NSHOTS ))

T0=$(date +%s)
EDITOR_PROJECT="$ROOT"
if [ "$STEREO" = 1 ]; then
  # A copy of this project with the Mock HMD package; its Library persists between runs (first one is an
  # APFS clone of ours). This project's manifest, settings and Library are never touched.
  EDITOR_PROJECT="$ROOT/artifacts/stereo-project"
  if [ ! -d "$EDITOR_PROJECT/Library" ]; then
    mkdir -p "$EDITOR_PROJECT"
    cp -cR "$ROOT/Library" "$EDITOR_PROJECT/Library" 2>/dev/null || rm -rf "$EDITOR_PROJECT/Library"
  fi
  rsync -a --delete --exclude .DS_Store "$ROOT/Assets" "$ROOT/Packages" "$ROOT/ProjectSettings" "$EDITOR_PROJECT/" \
    || { echo "shot.sh: FAIL could not sync $EDITOR_PROJECT"; exit 2; }
  python3 - "$EDITOR_PROJECT/Packages/manifest.json" "$MOCK_HMD" "$MOCK_HMD_VERSION" <<'PY' || exit 2
import json, sys
path, name, version = sys.argv[1:]
m = json.load(open(path))
m["dependencies"][name] = version
json.dump(m, open(path, "w"), indent=2)
PY
  TIMEOUT=$(( TIMEOUT + 600 ))  # package resolve and recompile in the copy
fi
LANDFALL_PROJECT="$EDITOR_PROJECT" "$SELF_DIR/unity.sh" --name shot --timeout "$TIMEOUT" -- \
  -executeMethod Landfall.Editor.ShotHarness.Run -landfallShotPlan "$PLAN"
RC=$?
python3 "$SELF_DIR/lib/shot-plan.py" report "$PLAN" "$RC" "$(( $(date +%s) - T0 ))"
