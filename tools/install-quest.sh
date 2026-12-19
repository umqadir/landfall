#!/usr/bin/env bash
# Install the Quest APK on the attached headset and launch it.
#
#   tools/install-quest.sh [-s <serial>] [apk]      (default apk: Builds/Landfall.apk)
#
# Uses adb from the Unity-bundled Android SDK (by path). Needs exactly one authorised device,
# or a serial via -s / ANDROID_SERIAL. Installs with `adb install -r`, launches the APK's
# launch activity, and prints how to tail the Unity log.
set -u
SELF_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
ROOT="$(cd "$SELF_DIR/.." && pwd -P)"

SERIAL="${ANDROID_SERIAL:-}"
APK=""
while [ $# -gt 0 ]; do
  case "$1" in
    -s) SERIAL="${2:?-s needs a serial}"; shift 2 ;;
    -h|--help) sed -n '2,8p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    -*) echo "install-quest.sh: unknown option $1"; exit 2 ;;
    *) APK="$1"; shift ;;
  esac
done
APK="${APK:-$ROOT/Builds/Landfall.apk}"
if [ ! -f "$APK" ]; then
  echo "install-quest.sh: FAIL no APK at $APK (build it with tools/build-quest.sh)"
  exit 1
fi

VER="$(sed -n 's/^m_EditorVersion: *//p' "$ROOT/ProjectSettings/ProjectVersion.txt" 2>/dev/null | tr -d '[:space:]')"
SDK="/Applications/Unity/Hub/Editor/${VER:-6000.3.29f1}/PlaybackEngines/AndroidPlayer/SDK"
ADB="$SDK/platform-tools/adb"
[ -x "$ADB" ] || { echo "install-quest.sh: FAIL adb not found at $ADB"; exit 2; }
AAPT2="$(ls -d "$SDK"/build-tools/*/aapt2 2>/dev/null | sort -V | tail -1)"

# Lines of `adb devices`: "<serial>\t<state>", state device | unauthorized | offline | ...
DEVICES="$("$ADB" devices 2>/dev/null | awk -F'\t' 'NF == 2')"
if [ -n "$SERIAL" ]; then
  STATE="$(printf '%s\n' "$DEVICES" | awk -v s="$SERIAL" '$1 == s { print $2 }')"
  if [ -z "$STATE" ]; then
    ATTACHED="$(printf '%s\n' "$DEVICES" | awk '{print $1}' | tr '\n' ' ' | sed 's/ *$//')"
    echo "install-quest.sh: FAIL device $SERIAL is not attached (attached: ${ATTACHED:-none})"
    exit 1
  fi
else
  COUNT="$(printf '%s\n' "$DEVICES" | sed '/^$/d' | wc -l | tr -d ' ')"
  if [ "$COUNT" = 0 ]; then
    echo "install-quest.sh: FAIL no device attached (connect the Quest over USB with developer mode on, then check \`$ADB devices\`)"
    exit 1
  fi
  if [ "$COUNT" -gt 1 ]; then
    echo "install-quest.sh: FAIL $COUNT devices attached; choose one with -s <serial> or ANDROID_SERIAL:"
    printf '%s\n' "$DEVICES" | sed 's/^/  /'
    exit 1
  fi
  SERIAL="$(printf '%s\n' "$DEVICES" | awk '{print $1}')"
  STATE="$(printf '%s\n' "$DEVICES" | awk '{print $2}')"
fi
case "$STATE" in
  device) ;;
  unauthorized) echo "install-quest.sh: FAIL device $SERIAL is unauthorised: put the headset on and accept \"Allow USB debugging\", then retry"; exit 1 ;;
  *) echo "install-quest.sh: FAIL device $SERIAL is $STATE"; exit 1 ;;
esac

PKG="io.qqlab.landfall"
ACTIVITY=""
if [ -x "$AAPT2" ]; then
  BADGING="$("$AAPT2" dump badging "$APK" 2>/dev/null)"
  APK_PKG="$(printf '%s\n' "$BADGING" | sed -n "s/^package: name='\([^']*\)'.*/\1/p")"
  PKG="${APK_PKG:-$PKG}"
  ACTIVITY="$(printf '%s\n' "$BADGING" | sed -n "s/^launchable-activity: name='\([^']*\)'.*/\1/p" | head -1)"
fi

echo "install-quest.sh: installing $APK on $SERIAL"
"$ADB" -s "$SERIAL" install -r "$APK" || { echo "install-quest.sh: FAIL adb install"; exit 1; }

if [ -n "$ACTIVITY" ]; then
  echo "install-quest.sh: launching $PKG/$ACTIVITY"
  "$ADB" -s "$SERIAL" shell am start -n "$PKG/$ACTIVITY" || { echo "install-quest.sh: FAIL launch"; exit 1; }
else
  echo "install-quest.sh: launching $PKG (launcher intent)"
  "$ADB" -s "$SERIAL" shell monkey -p "$PKG" -c android.intent.category.LAUNCHER 1 >/dev/null || { echo "install-quest.sh: FAIL launch"; exit 1; }
fi
echo "install-quest.sh: OK. Tail the log with: $ADB -s $SERIAL logcat -s Unity"
