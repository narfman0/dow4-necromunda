#!/usr/bin/env bash
# Build the gang plugin:  tools/build.sh   -> build/DoW4Gang.dll
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd); S=${DOW4_SCRATCH:-$HOME/.hermes/cache/scratch}; REF=${DOW4_REF:-$ROOT/../dow4-mods/ref}
export DOTNET_ROOT=$S/dotnet9 PATH=$S/dotnet9:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dotnet build "$ROOT/plugin" -c Release -p:RefDir="$REF" -o "$ROOT/build" -v q -nologo
