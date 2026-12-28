#!/usr/bin/env bash
# The whole loop: gang, Fight button, battle, result screen, aftermath, a second fight:  tools/looptest.sh <run name>
# Presses the buttons in tools/looptest.txt and leaves pictures, log and the saved campaign in ~/dow4-test/runs/<run name>.
set -euo pipefail
HERE=$(cd "$(dirname "$0")/.." && pwd); ROOT=$HERE/../dow4-campaign; MAIN=$HERE/../dow4-mods
MODS=${DOW4_MODS:-$HERE/../dow4-mods-campaign}; NAME=$1
online() {
  local s; s=$(pgrep -u "$USER" -x steam | tail -1) || return 1
  [ -n "$s" ] && [ "$(readlink "/proc/$s/ns/net")" = "$(readlink /proc/self/ns/net)" ]
}
. "$ROOT/tools/box.sh"
END=$((SECONDS + 21600))
while :; do
  while online; do [ $SECONDS -lt $END ] || { echo "an online Steam runs for 6 h: gave up"; exit 3; }; sleep 20; done
  take_box
  online || break
  kill "$HOLD" 2>/dev/null || true
done
MAPS=$B/plugins/DoW4CustomMaps/maps; ID=HiveCity_Manufactorum_Gang_roster
G=$B/plugins/DoW4Gang; O=$HOME/dow4-test/runs/$NAME
trap 'rm -rf "$MAPS/$ID" "$G"; leave_box' EXIT
date '+sandbox ours %T'
if [ ! -d "$ASIDE" ]; then
  mkdir -p "$ASIDE"
  [ ! -d "$B/plugins/DoW4Factions" ] || mv "$B/plugins/DoW4Factions" "$ASIDE/"
  [ ! -f "$B/config/narfman0.dow4.factions.cfg" ] || mv "$B/config/narfman0.dow4.factions.cfg" "$ASIDE/"
fi
pgrep -u "$USER" -x steam >/dev/null || "$MODS/tools/steam-isolated.sh" start
rm -rf "$G"; mkdir -p "$G"
"$HERE/tools/release.sh" looptest | tail -1
Z=$(mktemp -d -p "$HERE/out"); unzip -q "$HERE/dist/GangCampaign-looptest.zip" -d "$Z"; Z=$Z/BepInEx/plugins   # what a player installs
cp "$Z"/DoW4Gang/* "$G/"
cp "$HERE/tools/looptest.txt" "$G/screentest"; touch "$G/unattended"
[ -z "${2:-}" ] || cp "$2" "$G/campaign.json"
mkdir -p "$MAPS"; cp "$Z/DoW4CustomMaps/DoW4CustomMaps.dll" "$B/plugins/DoW4CustomMaps/"
rsync -a --delete "$Z/DoW4CustomMaps/maps/$ID/" "$MAPS/$ID/"
printf 'RES=1920x1080\nQUALITY=medium\n' > "$B/../../../picture"
"$MODS/tools/boxrun.sh" "$NAME" '{"scenario":"","mode":"","seconds":1100,"maxSeconds":1300,"shotEvery":20,"fast":true}'
cp "$G"/*.png "$G/campaign.json" "$O/" || true
grep -a "gang:" "$O/LogOutput.log" | cut -c1-300 || true
ls "$O"/*.png
