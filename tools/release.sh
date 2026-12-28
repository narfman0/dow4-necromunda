#!/usr/bin/env bash
# The mod as a zip:  tools/release.sh <version>   -> dist/GangCampaign-<version>.zip
# Only files of our own. The battlefield is a list of changes to the player's own copy of a mission (clean_mission.sh).
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd); CAMPAIGN=$ROOT/../dow4-campaign; MODS=${DOW4_MODS:-$ROOT/../dow4-mods-campaign}
V=$1; S=${DOW4_SCRATCH:-$HOME/.hermes/cache/scratch}; ID=HiveCity_Manufactorum_Gang_roster
T=$(mktemp -d -p "$S"); trap 'rm -rf "$T"' EXIT; P=$T/zip/BepInEx/plugins; mkdir -p "$P/DoW4CustomMaps/maps" "$P/DoW4Gang" "$ROOT/dist"
"$ROOT/tools/build.sh" > "$T/build.log" || { cat "$T/build.log" >&2; exit 1; }
"$ROOT/tools/core.sh" test "$ROOT/data/roster.json"
python3 "$ROOT/tools/make_fight.py" roster --out "$T/full"
"$CAMPAIGN/tools/clean_mission.sh" "$T/full/$ID" "$P/DoW4CustomMaps/maps/$ID"
cp "$MODS/build/CustomMaps/DoW4CustomMaps.dll" "$P/DoW4CustomMaps/"
cp "$ROOT/build/DoW4Gang.dll" "$ROOT/core/rules.json" "$ROOT/core/gangs.json" "$P/DoW4Gang/"
sed "s/@VERSION@/$V/" "$ROOT/docs/release-readme.md" > "$P/DoW4Gang/README.md"
# every file must be one we know to be ours
BAD=$(cd "$P" && find . -type f | grep -vE '^\./(DoW4CustomMaps/(DoW4CustomMaps\.dll|maps/[^/]+/(patch|meta)\.json)|DoW4Gang/(DoW4Gang\.dll|rules\.json|gangs\.json|README\.md))$' || true)
[ -z "$BAD" ] || { printf 'these may not be in a release:\n%s\n' "$BAD" >&2; exit 1; }
Z=$ROOT/dist/GangCampaign-$V.zip; rm -f "$Z"; (cd "$T/zip" && zip -qr -9 "$Z" BepInEx); unzip -l "$Z"; sha256sum "$Z"
