#!/usr/bin/env bash
# Runs the Landfall.Core tests under dotnet. Extra args pass through (e.g. --filter Name~Aries).
set -uo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dotnet test "$root/dotnet/Landfall.Core.Tests/Landfall.Core.Tests.csproj" -c Release "$@"
exit $?
