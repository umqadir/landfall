#!/usr/bin/env bash
# Run PlayMode tests through tools/unity.sh and summarise the NUnit results.
#
#   tools/test-playmode.sh [filter]      filter is passed to Unity's -testFilter (name or regex)
#
# Results: artifacts/test-results/playmode.xml. Exit non-zero on compile errors, failed tests,
# missing results XML, or when no tests matched.
# Env: LANDFALL_PROJECT (see tools/unity.sh)
case "${1:-}" in -h|--help) sed -n '2,8p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;; esac
exec "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)/lib/run-tests.sh" PlayMode "$@"
