#!/usr/bin/env bash
# Build one gang fight and run it in the windowless sandbox:  tools/gangtest.sh <fight> <run name> [seconds] [shot interval]
# Waits until no Steam with a network runs on this machine (another session may be downloading; it is never stopped here),
# then for its turn in the shared sandbox. Results in ~/dow4-test/runs/<run name>. SPEED=1 and 1080p unless set otherwise.
set -euo pipefail
HERE=$(cd "$(dirname "$0")/.." && pwd); ROOT=$HERE/../dow4-campaign; MAIN=$HERE/../dow4-mods
MODS=${DOW4_MODS:-$HERE/../dow4-mods-campaign}; FIGHT=$1; NAME=$2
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
  echo "an online Steam came back: waiting again"; kill "$HOLD" 2>/dev/null || true
done
MAPS=$B/plugins/DoW4CustomMaps/maps
G=$B/plugins/DoW4Gang
trap 'rm -rf "$MAPS"/HiveCity_Manufactorum_Gang_* "$G"; leave_box' EXIT
date '+sandbox ours %T'
# Another session's faction plugin and its test settings (spawned units, slots) must not reach our fight: leave_box puts
# them back from the same folder dow4-campaign uses.
if [ ! -d "$ASIDE" ]; then
  mkdir -p "$ASIDE"
  [ ! -d "$B/plugins/DoW4Factions" ] || mv "$B/plugins/DoW4Factions" "$ASIDE/"
  [ ! -f "$B/config/narfman0.dow4.factions.cfg" ] || mv "$B/config/narfman0.dow4.factions.cfg" "$ASIDE/"
fi
pgrep -u "$USER" -x steam >/dev/null || "$MODS/tools/steam-isolated.sh" start
# CAMPAIGN=<file>: the crews come from that campaign and the result goes back into it, so runs are linked fights
ROSTER=${ROSTER:-$HERE/data/roster.json}
if [ -n "${CAMPAIGN:-}" ]; then
  [ -f "$CAMPAIGN" ] || "$HERE/tools/core.sh" new "$CAMPAIGN" "$ROSTER" "${SEED:-7}"
  mkdir -p "$HERE/out"; cp "$ROSTER" "$HERE/out/roster.json"; ROSTER=$HERE/out/roster.json
  "$HERE/tools/core.sh" roster "$CAMPAIGN" "$ROSTER"
fi
python3 "$HERE/tools/make_fight.py" "$FIGHT" --roster "$ROSTER" ${AUTO:+--auto}
ID=HiveCity_Manufactorum_Gang_$FIGHT
mkdir -p "$MAPS"
rm -rf "$G"
[ "$FIGHT" = onebody ] || { mkdir -p "$G"; cp "$HERE/build/DoW4Gang.dll" "$G/"; cp "${GANGROSTER:-$ROSTER}" "$G/roster.json"; touch "$G/unattended"; [ -z "${PAUSETEST:-}" ] || touch "$G/pausetest"; }
cp "$MODS/build/CustomMaps/DoW4CustomMaps.dll" "$B/plugins/DoW4CustomMaps/"
rsync -a --delete "$HERE/out/$ID/" "$MAPS/$ID/"
read -r RES QUALITY <<< "${PICTURE:-1920x1080 medium}"
printf 'RES=%s\nQUALITY=%s\n' "$RES" "$QUALITY" > "$B/../../../picture"
"$MODS/tools/boxrun.sh" "$NAME" "{\"scenario\":\"$ID\",\"seconds\":${3:-240},\"maxSeconds\":900,\"shotEvery\":${4:-8},\"untilFinished\":true,\"fast\":true,\"speed\":${SPEED:-1}}"
O=$HOME/dow4-test/runs/$NAME
[ ! -f "$G/result.json" ] || cp "$G/result.json" "$O/"
[ -z "${CAMPAIGN:-}" ] || "$HERE/tools/core.sh" apply "$CAMPAIGN" "$O/result.json"
grep -a "gang:" "$O/LogOutput.log" | cut -c1-260 || true
cp "$B/dumps/CustomMaps/custommaps.log" "$O/" || true
grep -E "phase|result|groups:|finished" "$O/autoplay.log" | tail -40 || true
grep -a "player_match_outcome" "$O/Player.log" | tail -1 | cut -c1-300 || true
awk -F'\t' '$2 == "unit" && $3 !~ /^unit_(imp|gang)_/ {n++} END {print n + 0 " units that are not ours"}' "$O/spawns.tsv" || true
grep -aE "SimulationException|Battle Disposed" "$O/Player.log" | sort | uniq -c || true
