#!/usr/bin/env bash
# The crew screen in the game's menu, without a battle:  tools/screentest.sh <run name> [campaign.json]
# Presses the buttons in tools/screentest.txt and leaves pictures, log and the saved campaign in ~/dow4-test/runs/<run name>.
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
G=$B/plugins/DoW4Gang; O=$HOME/dow4-test/runs/$NAME
trap 'rm -rf "$G"; leave_box' EXIT
date '+sandbox ours %T'
if [ ! -d "$ASIDE" ]; then
  mkdir -p "$ASIDE"
  [ ! -d "$B/plugins/DoW4Factions" ] || mv "$B/plugins/DoW4Factions" "$ASIDE/"
  [ ! -f "$B/config/narfman0.dow4.factions.cfg" ] || mv "$B/config/narfman0.dow4.factions.cfg" "$ASIDE/"
fi
pgrep -u "$USER" -x steam >/dev/null || "$MODS/tools/steam-isolated.sh" start
rm -rf "$G"; mkdir -p "$G"
cp "$HERE/build/DoW4Gang.dll" "$HERE/data/roster.json" "$HERE/core/rules.json" "$HERE/core/gangs.json" "$G/"
cp "$HERE/tools/screentest.txt" "$G/screentest"; touch "$G/unattended"
[ -z "${2:-}" ] || cp "$2" "$G/campaign.json"
printf 'RES=1920x1080\nQUALITY=medium\n' > "$B/../../../picture"
"$MODS/tools/boxrun.sh" "$NAME" '{"scenario":"","mode":"","seconds":120,"maxSeconds":240,"shotEvery":0,"fast":true}'
cp "$G"/*.png "$G/campaign.json" "$O/" || true
grep -a "gang:" "$O/LogOutput.log" | cut -c1-300 || true
ls "$O"/*.png
