#!/usr/bin/env bash
# Launch the Unity editor in batch mode for this project, one run at a time.
#
#   tools/unity.sh [--name <logname>] [--timeout <sec>] -- <editor args...>
#
# Adds -batchmode -projectPath <root> -logFile Logs/<name>-<timestamp>.log; the
# caller decides -quit / -nographics / -executeMethod / -runTests etc.
# Runs are serialised with a lock (Logs/.unity.lock); a second caller waits.
# Also waits while an editor not started by this script has the project open.
# Exit code is the editor's; 124 on timeout (editor killed).
#
# Env: LANDFALL_PROJECT  project root (default: the directory above tools/)
#      LANDFALL_UNITY    editor binary (default: from ProjectSettings/ProjectVersion.txt)
set -u

SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
ROOT="${LANDFALL_PROJECT:-$SELF_DIR/..}"
ROOT="$(cd "$ROOT" 2>/dev/null && pwd -P)" || { echo "unity.sh: FAIL project dir not found: ${LANDFALL_PROJECT:-$SELF_DIR/..}"; exit 2; }

NAME="unity"
TIMEOUT=3600
while [ $# -gt 0 ]; do
  case "$1" in
    --name) NAME="${2:?--name needs a value}"; shift 2 ;;
    --timeout) TIMEOUT="${2:?--timeout needs a value}"; shift 2 ;;
    --) shift; break ;;
    -h|--help) sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) break ;;
  esac
done
case "$TIMEOUT" in ''|*[!0-9]*) echo "unity.sh: FAIL --timeout must be whole seconds"; exit 2 ;; esac
case "$NAME" in *[!A-Za-z0-9._-]*|'') echo "unity.sh: FAIL --name may only use letters, digits, . _ -"; exit 2 ;; esac
for a in "$@"; do
  case "$(printf '%s' "$a" | tr '[:upper:]' '[:lower:]')" in
    -logfile|-projectpath|-batchmode) echo "unity.sh: FAIL do not pass $a; unity.sh adds it"; exit 2 ;;
  esac
done

if [ ! -d "$ROOT/Assets" ]; then
  echo "unity.sh: FAIL no Assets/ in $ROOT (not a Unity project)"; exit 2
fi

# Editor binary: the version the project is pinned to.
if [ -n "${LANDFALL_UNITY:-}" ]; then
  EDITOR_BIN="$LANDFALL_UNITY"
else
  VER=""
  [ -f "$ROOT/ProjectSettings/ProjectVersion.txt" ] && \
    VER="$(sed -n 's/^m_EditorVersion: *//p' "$ROOT/ProjectSettings/ProjectVersion.txt" | tr -d '[:space:]')"
  VER="${VER:-6000.3.29f1}"
  EDITOR_BIN="/Applications/Unity/Hub/Editor/$VER/Unity.app/Contents/MacOS/Unity"
fi
[ -x "$EDITOR_BIN" ] || { echo "unity.sh: FAIL editor not found: $EDITOR_BIN"; exit 2; }

mkdir -p "$ROOT/Logs"
LOCK="$ROOT/Logs/.unity.lock"
REAP="$ROOT/Logs/.unity.lock.reap"
OWN_LOCK=0
UPID=""

proc_start() { ps -o lstart= -p "$1" 2>/dev/null | sed 's/  */ /g;s/^ //'; }
MY_START="$(proc_start $$)"

release_lock() {
  if [ "$OWN_LOCK" = 1 ] && [ "$(cat "$LOCK/pid" 2>/dev/null)" = "$$" ]; then
    rm -rf "$LOCK"
  fi
  OWN_LOCK=0
}

kill_editor() {
  [ -n "$UPID" ] || return 0
  if kill -0 "$UPID" 2>/dev/null; then
    kill -TERM "$UPID" 2>/dev/null
    for _ in 1 2 3 4 5 6 7 8 9 10; do kill -0 "$UPID" 2>/dev/null || break; sleep 1; done
    kill -0 "$UPID" 2>/dev/null && kill -KILL "$UPID" 2>/dev/null
  fi
  wait "$UPID" 2>/dev/null
  UPID=""
  [ -n "${OPID:-}" ] && kill "$OPID" 2>/dev/null
}

on_signal() {
  echo "unity.sh: interrupted ($1); stopping editor"
  kill_editor
  release_lock
  exit "$2"
}
trap 'release_lock' EXIT
trap 'on_signal INT 130' INT
trap 'on_signal TERM 143' TERM
trap 'on_signal HUP 129' HUP

# True when the lock holder recorded in $LOCK is gone (dead pid, or pid reused).
lock_is_stale() {
  local pid start
  pid="$(cat "$LOCK/pid" 2>/dev/null)"
  if [ -z "$pid" ]; then
    # pid not written yet (holder between mkdir and write) or a crashed half-made lock.
    local age=$(( $(date +%s) - $(stat -f %m "$LOCK" 2>/dev/null || date +%s) ))
    [ "$age" -gt 10 ]
    return
  fi
  kill -0 "$pid" 2>/dev/null || ps -p "$pid" >/dev/null 2>&1 || return 0
  start="$(cat "$LOCK/start" 2>/dev/null)"
  [ -n "$start" ] && [ "$start" != "$(proc_start "$pid")" ]
}

# Remove a stale lock; serialised through $REAP so two reapers cannot remove a fresh lock.
reap_stale_lock() {
  if mkdir "$REAP" 2>/dev/null; then
    if [ -d "$LOCK" ] && lock_is_stale; then
      echo "unity.sh: removing stale lock (pid $(cat "$LOCK/pid" 2>/dev/null || echo '?') is gone)"
      rm -rf "$LOCK"
    fi
    rmdir "$REAP" 2>/dev/null
  else
    local age=$(( $(date +%s) - $(stat -f %m "$REAP" 2>/dev/null || date +%s) ))
    [ "$age" -gt 30 ] && rmdir "$REAP" 2>/dev/null
  fi
}

# PIDs of Unity editors (not import workers) that have this project open.
foreign_editors() {
  ps -axww -o pid=,command= 2>/dev/null | python3 -c '
import re, sys
root = sys.argv[1].rstrip("/")
alts = {root}
if root.startswith("/private/"):
    alts.add(root[len("/private"):])
for line in sys.stdin:
    pid, _, cmd = line.strip().partition(" ")
    if "/Contents/MacOS/Unity" not in cmd or "AssetImportWorker" in cmd:
        continue
    if any(re.search(r"-projectpath\s+\"?" + re.escape(a) + r"/?\"?(\s|$)", cmd, re.I) for a in alts):
        print(pid)
' "$ROOT"
}

acquire_lock() {
  local last="" holder
  while ! mkdir "$LOCK" 2>/dev/null; do
    if lock_is_stale; then reap_stale_lock; continue; fi
    holder="pid $(cat "$LOCK/pid" 2>/dev/null || echo '?') $(cat "$LOCK/info" 2>/dev/null)"
    if [ "$holder" != "$last" ]; then
      echo "unity.sh: waiting for lock held by $holder"
      last="$holder"
    fi
    sleep 2
  done
  echo $$ > "$LOCK/pid"
  printf '%s\n' "$MY_START" > "$LOCK/start"
  printf '(%s, since %s, args: %s)\n' "$NAME" "$(date '+%H:%M:%S')" "$*" > "$LOCK/info"
  OWN_LOCK=1
}

wait_for_foreign_editor() {
  local pids last=""
  while :; do
    pids="$(foreign_editors | tr '\n' ' ' | sed 's/ $//')"
    [ -z "$pids" ] && return 0
    if [ "$pids" != "$last" ]; then
      local lf=""
      [ -e "$ROOT/Temp/UnityLockfile" ] && lf=" (Temp/UnityLockfile present)"
      echo "unity.sh: waiting: a Unity editor not started by unity.sh has this project open: pid $pids$lf; close it to continue"
      last="$pids"
    fi
    sleep 5
  done
}

acquire_lock "$@"
wait_for_foreign_editor

TS="$(date '+%Y%m%d-%H%M%S')"
LOG="$ROOT/Logs/$NAME-$TS.log"
[ -e "$LOG" ] && LOG="$ROOT/Logs/$NAME-$TS-$$.log"
ln -sfn "$(basename "$LOG")" "$ROOT/Logs/$NAME-latest.log"
[ -n "${_LANDFALL_LOG_OUT:-}" ] && printf '%s\n' "$LOG" > "$_LANDFALL_LOG_OUT"
echo "unity.sh: log $LOG"

T0=$(date +%s)
# Launch through LaunchServices in the background (open -g -j) so the editor never takes the foreground or shows
# its windows on top of what the user is doing. open does not pass on the editor's exit code, so it is read from
# the log. LANDFALL_FOREGROUND=1 launches the binary directly, as a child, with its real exit code.
APP="${EDITOR_BIN%/Contents/MacOS/*}"
OPID=""
if [ "${LANDFALL_FOREGROUND:-0}" != 1 ] && [ "${APP##*.}" = app ] && [ -d "$APP" ]; then
  ENVARGS=()
  while IFS= read -r kv; do ENVARGS+=(--env "$kv"); done < <(env | grep -E '^(LANDFALL_|_LANDFALL_)[A-Za-z0-9_]*=')
  open -n -g -j -W -a "$APP" ${ENVARGS[@]+"${ENVARGS[@]}"} --args -batchmode -projectPath "$ROOT" -logFile "$LOG" "$@" </dev/null >/dev/null 2>&1 &
  OPID=$!
  for _ in $(seq 1 60); do
    UPID="$(foreign_editors | head -1)"
    [ -n "$UPID" ] && break
    kill -0 "$OPID" 2>/dev/null || break
    sleep 0.5
  done
  WAITPID="$OPID"
  # The editor (an accessory app in batch mode) activates itself when it enters play mode. Hand the foreground
  # straight back to whatever the user was in. No permission is needed for this.
  if [ -n "$UPID" ] && [ "${LANDFALL_SHOW_EDITOR:-0}" != 1 ]; then
    osascript -l JavaScript -e 'ObjC.import("AppKit");
      function run(argv) {
        var pid = parseInt(argv[0]), prev = null, ws = $.NSWorkspace.sharedWorkspace;
        while (true) {
          $.NSRunLoop.currentRunLoop.runUntilDate($.NSDate.dateWithTimeIntervalSinceNow(0.03));
          var app = $.NSRunningApplication.runningApplicationWithProcessIdentifier(pid);
          if (app.isNil() || app.terminated) break;
          var front = ws.frontmostApplication;
          if (!front.isNil() && front.processIdentifier != pid) { prev = front; continue; }
          if (app.active && prev && !prev.terminated) prev.activateWithOptions(2);
        }
      }' "$UPID" >/dev/null 2>&1 &
    HIDER=$!
  fi
else
  "$EDITOR_BIN" -batchmode -projectPath "$ROOT" -logFile "$LOG" "$@" </dev/null >/dev/null 2>&1 &
  UPID=$!
  WAITPID="$UPID"
fi
TIMED_OUT=0
while kill -0 "$WAITPID" 2>/dev/null; do
  if [ $(( $(date +%s) - T0 )) -ge "$TIMEOUT" ]; then
    TIMED_OUT=1
    echo "unity.sh: timeout after ${TIMEOUT}s; killing editor pid ${UPID:-?}"
    kill_editor
    [ -n "$OPID" ] && kill "$OPID" 2>/dev/null
    break
  fi
  sleep 1
done
RC=124
if [ "$TIMED_OUT" = 0 ]; then
  wait "$WAITPID"; RC=$?
  UPID=""
  if [ -n "$OPID" ]; then
    # Exit code from the log: an explicit code wins; a clean batch-mode quit is 0; anything else is a failure.
    RC="$(python3 - "$LOG" <<'PY'
import re, sys
try:
    text = open(sys.argv[1], errors="replace").read()
except OSError:
    print(1); sys.exit()
codes = re.findall(r"(?:\[Landfall\] exit code|terminate with return code|Exiting with code)\s+(-?\d+)", text)
if codes:
    print(int(codes[-1]) & 255)
elif "Exiting batchmode successfully now!" in text:
    print(0)
else:
    print(1)
PY
)"
  fi
fi
[ -n "${HIDER:-}" ] && kill "$HIDER" 2>/dev/null
release_lock
SECS=$(( $(date +%s) - T0 ))

if [ "$RC" = 0 ]; then
  echo "unity.sh: OK (exit 0, ${SECS}s) log $LOG"
else
  if [ "${_LANDFALL_NO_SUMMARY:-0}" != 1 ]; then
    python3 "$SELF_DIR/lib/unitylog.py" summary "$LOG" | sed 's/^/  /'
  fi
  echo "unity.sh: FAIL (exit $RC, ${SECS}s) log $LOG"
fi
exit "$RC"
