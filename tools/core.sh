#!/usr/bin/env bash
# The campaign rules without the game: builds core/ when it changed, then runs it.  tools/core.sh test data/roster.json
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd); S=${DOW4_SCRATCH:-$HOME/.hermes/cache/scratch}
[ ! -x "$S/dotnet9/dotnet" ] || export DOTNET_ROOT=$S/dotnet9 PATH=$S/dotnet9:$PATH
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
O=$ROOT/build/core
if [ ! -f "$O/gang.dll" ] || [ -n "$(find "$ROOT/core" -maxdepth 1 -type f -newer "$O/gang.dll")" ]; then
  dotnet build "$ROOT/core" -c Release -o "$O" -v q -nologo >&2; touch "$O/gang.dll"
fi
cp "$ROOT/core/rules.json" "$ROOT/core/gangs.json" "$O/"
exec dotnet "$O/gang.dll" "$@"
