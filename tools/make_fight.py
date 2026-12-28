#!/usr/bin/env python3
"""Write the spec of a gang fight and compile it with dow4-campaign's mission compiler.

    make_fight.py onebody [--out DIR]

Test 1 of docs/plan.md: ten single-model humans a side, same gang, two colours. The compiled mission holds game data:
local use only. After compiling, every unit we spawn gets ModelCount 1 and the two slots get the crews' colours.
"""
import argparse
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CAMPAIGN = ROOT.parent / "dow4-campaign"
DUMP = ROOT.parent / "dow4-mods" / "dumps" / "build-27447005"
sys.path.insert(0, str(ROOT.parent / "dow4-mods" / "tools"))
from mapgeo import MapGeo  # noqa: E402

CANVAS = "HiveCity_Manufactorum_c02m13_ManufactorumDefence"
CREW = ["unit_imp_commander_default"] + ["unit_imp_veteran_default"] * 2 + ["unit_imp_guardsman_lasgun_default"] * 7
COLOURS = {1: (0.10, 0.25, 0.75), 2: (0.80, 0.15, 0.10)}
APART = 60  # metres between the two crews at the start


def lines(geo):
    """The most open pair of start lines on the map: ten places each, all on free ground, open ground between them."""
    best = None
    for cx in range(int(geo.x0) + 50, int(geo.x1) - 50, 6):
        for cy in range(int(geo.y0) + 50, int(geo.y1) - 50, 6):
            for ax, ay in ((1, 0), (0, 1)):
                sides = [[(cx + s * ax * (APART / 2 + 4 * (i // 5)) + ay * 5 * (i % 5 - 2),
                           cy + s * ay * (APART / 2 + 4 * (i // 5)) + ax * 5 * (i % 5 - 2)) for i in range(10)]
                         for s in (-1, 1)]
                if any(geo.blocked(*p) for side in sides for p in side):
                    continue
                free = sum(not geo.blocked(cx + dx, cy + dy) for dx in range(-40, 41, 5) for dy in range(-40, 41, 5))
                if best is None or free > best[0]:
                    best = (free, (cx, cy), sides)
    if best is None:
        sys.exit("no open ground for two crews")
    return best


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("name", choices=["onebody", "roster"], help="roster: the fighters of data/roster.json, made by the plugin")
    ap.add_argument("--out", type=Path, default=ROOT / "out")
    ap.add_argument("--roster", type=Path, default=ROOT / "data" / "roster.json")
    ap.add_argument("--auto", action="store_true", help="the crew attacks by itself as well")
    ap.add_argument("--health", type=float, default=100, help="percent, by script action: above 100 it did nothing in the game")
    args = ap.parse_args()
    geo = MapGeo(json.loads((DUMP / "battlefields" / f"{CANVAS}.json").read_text()))
    free, (cx, cy), sides = lines(geo)
    print(f"centre {cx}, {cy}; {free} of 289 points around it are free")
    units = [CREW, CREW]
    if args.name == "roster":
        crews = json.loads(args.roster.read_text())["crews"]
        units = [[f["unit"] for f in crews[c]["fighters"]] for c in ("crew", "rivals")]
        if not all(1 <= len(u) <= 10 for u in units):
            sys.exit("each crew needs 1 to 10 fighters")
    # A scripted attack order is given again and again and beats every order of the player (seen), so only the rivals get
    # one: they come to where the crew starts. --auto sends the crew forward too, for runs with nobody at the keyboard.
    home = [round(sum(v) / len(sides[0]), 1) for v in zip(*sides[0])]
    orders = {"crew": {"attack": [cx, cy]} if args.auto else {}, "rivals": {"attack": [cx, cy] if args.auto else home}}
    spec = {
        "id": f"HiveCity_Manufactorum_Gang_{args.name}", "canvas": CANVAS, "title": "Gang test: one body each",
        "description": "Ten single fighters a side.", "clearSlots": [1, 2], "nudge": 10,
        "objectives": [{"id": "rout", "text": "Drive off the rival crew", "level": "primary", "start": True, "win": True,
                        "done": {"groupDead": "rivals"}}],
        "loseWhen": {"groupDead": "crew"},
        "events": [{"id": "start", "when": {"at": 2}, "do": [
            {"fog": False},
            *({"spawn": [[u, x, y] for u, (x, y) in zip(units[k], sides[k])], "slot": k + 1, "group": g, **orders[g]}
              for k, g in enumerate(("crew", "rivals")))]}],
        "dialogs": {}}
    args.out.mkdir(parents=True, exist_ok=True)
    path = args.out / f"{args.name}.spec.json"
    path.write_text(json.dumps(spec, indent=1))
    subprocess.run([sys.executable, str(CAMPAIGN / "tools" / "build_mission.py"), str(path), "--out", str(args.out)], check=True)
    finish(args.out / spec["id"], sum(len(e["spawn"]) for e in spec["events"][0]["do"] if "spawn" in e), (cx, cy), args.health)
    if args.name == "roster":
        name_fighters(args.out / spec["id"] / "battleplan.json", crews)


def walk(node):
    if isinstance(node, dict):
        yield node
        node = node.values()
    if isinstance(node, (list, type({}.values()))):
        for v in node:
            yield from walk(v)


def name_fighters(path, crews):
    """The compiler only knows shipped units, so the fighters' own ids go in afterwards, in roster order."""
    left = {1: list(crews["crew"]["fighters"]), 2: list(crews["rivals"]["fighters"])}
    plan = json.loads(path.read_text())
    for n in walk(plan):
        if "SpawnUnitScriptingActionConfig" in str(n.get("$type", "")) and n.get("BattleSlotId") in left:
            f = left[n["BattleSlotId"]].pop(0)
            if f["unit"] != n["UnitIdentifier"]:
                sys.exit(f"{f['id']} is a {f['unit']}, its place is for a {n['UnitIdentifier']}")
            n["UnitIdentifier"] = "unit_" + f["id"]
    if any(left.values()):
        sys.exit("fighters without a place")
    path.write_text(json.dumps(plan, indent=1))
    print(f"{len(crews['crew']['fighters'])} against {len(crews['rivals']['fighters'])} from the roster")


def toughen(plan, health):
    """One second after the crews spawn: max health to that percentage, then healed to full."""
    top = max((n["SUID"] for n in walk(plan) if isinstance(n.get("SUID"), int)), default=0) + 1000
    for n in list(walk(plan)):
        doing = n.get("Actions")
        if not isinstance(doing, list):
            continue
        groups = sorted({g for a in doing if "SpawnUnitScriptingActionConfig" in a.get("$type", "")
                         for g in a["ScriptGroupSUIDs"]})
        if not groups:
            continue
        kind = "KingArt.BattleLib.BattlePlan.%sScriptingActionConfig, KingArt.BattleLib.Public"
        actions = []
        for g in groups:
            actions.append({"$type": kind % "SetEntityMaxHealth", "SUID": top, "Enabled": True, "Source": 0,
                            "ScriptGroupSUID": g, "HealthPercentage": float(health)})
            actions.append({"$type": kind % "SetScriptGroupHealthPercent", "SUID": top + 1, "Enabled": True, "Source": 0,
                            "ScriptGroupSUID": g, "HealtValueSource": 0, "GlobalVariableSUID": 0, "HealthPercentType": 1,
                            "AssignmentType": 2, "HealthPercent": 100, "Range": {"X": 0, "Y": 100}})
            top += 2
        doing.append({"$type": kind % "ActionSequence", "SUID": top, "Enabled": True,
                      "Steps": [{"Delay": 1, "Actions": actions}]})
        for m in walk(plan):
            if "NextSUID" in m:
                m["NextSUID"] = max(m["NextSUID"], top + 1)
        return len(groups)
    return 0


def finish(pack, wanted, centre, health):
    singles = coloured = tough = cameras = 0
    for f in sorted(pack.rglob("*.json")):
        data = json.loads(f.read_text())
        hits = 0
        for n in walk(data):
            if "SpawnUnitScriptingActionConfig" in str(n.get("$type", "")) and str(n.get("UnitIdentifier")).startswith("unit_imp_"):
                n["ModelCount"] = 1
                singles += 1
                hits += 1
            if n.get("BattleSlotId") in COLOURS and isinstance(n.get("Color"), dict):
                n["Color"] = dict(zip("RGBA", (*COLOURS[n["BattleSlotId"]], 1.0)))
                coloured += 1
                hits += 1
            if n.get("BattleSlotId") == 1 and "CameraStartPosition" in n:
                n["CameraStartPosition"] = {"X": float(centre[0]), "Y": float(centre[1])}
                cameras += 1
                hits += 1
        if f.name == "battleplan.json":
            # the canvas's base layout: 14 armed Ork banners for slot 2, one of them beside the fight (seen shooting the crew)
            layouts = data["Data"].get("BattleSlotBaseBlueprints") or []
            if layouts:
                data["Data"]["BattleSlotBaseBlueprints"] = []
                hits += 1
                print(f"{len(layouts)} base layout of the canvas removed")
            if data["Data"].get("BattleSlotBaseTemplates") or any("SpawnStructure" in str(n.get("$type", "")) for n in walk(data)):
                sys.exit("the canvas still puts up buildings")
        if f.name == "battleplan.json" and health != 100:
            tough = toughen(data, health)
            hits += tough
        if hits:
            f.write_text(json.dumps(data, indent=1))
    print(f"{singles} single-model spawns (wanted {wanted}), {coloured} slot colours (wanted 2), {tough} crews at {health:g} % health, {cameras} camera")
    if singles != wanted or coloured != 2 or cameras != 1 or (health != 100 and tough != 2):
        sys.exit("the compiled mission is not what was asked for")


if __name__ == "__main__":
    main()
