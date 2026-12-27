#!/usr/bin/env python3
"""Show the crew colours on the exported colour pictures, without the game:  recolour_check.py <out.png>
Same rule as Recolour.One in plugin/Colours.cs: change both together. The result shows game art: local use only."""
import io
import json
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
GLB = ROOT.parent / "dow4-assets/out/glb/imperialguards"


def picture(name):
    b = (GLB / f"{name}.glb").read_bytes()
    n = struct.unpack("<I", b[12:16])[0]
    j = json.loads(b[20:20 + n])
    m = j["materials"][0]["pbrMetallicRoughness"]["baseColorTexture"]["index"]
    v = j["bufferViews"][j["images"][j["textures"][m]["source"]]["bufferView"]]
    return Image.open(io.BytesIO(b[28 + n + v.get("byteOffset", 0):][:v["byteLength"]])).convert("RGB")


def ramp(v, a, z):
    return np.clip((v - a) / (z - a), 0, 1)


def recolour(im, plate, cloth):
    p = np.asarray(im, np.float32) / 255
    r, g, b = p[..., 0], p[..., 1], p[..., 2]
    hi, d = p.max(-1), p.max(-1) - p.min(-1)
    e = np.maximum(d, 1e-6)
    h = np.where(hi == r, 60 * (g - b) / e, np.where(hi == g, 60 * (b - r) / e + 120, 60 * (r - g) / e + 240)) % 360
    s = d / np.maximum(hi, 1e-6)
    green = ramp(h, 65, 85) * ramp(h, 185, 170) * ramp(s, .05, .12) * ramp(s, .75, .6)
    tan = ramp(h, 20, 25) * ramp(h, 60, 50) * ramp(s, .10, .16) * ramp(s, .5, .42) * ramp(hi, .25, .36)
    w = np.maximum(green, tan) * ((hi >= .04) & (d >= .004))
    is_plate = green >= tan
    light = (.3 * r + .59 * g + .11 * b) / np.where(is_plate, .34, .50)
    to = np.where(is_plate[..., None], np.float32(plate), np.float32(cloth)) * light[..., None]
    print(f"  plate {100 * np.mean(is_plate & (w > 0)):.0f} %, cloth {100 * np.mean(~is_plate & (w > 0)):.0f} %")
    return Image.fromarray((np.clip(p + (to - p) * w[..., None], 0, 1) * 255).astype(np.uint8))


crews = json.loads((ROOT / "data/roster.json").read_text())["crews"]
sheet = Image.new("RGB", (1536, 1536))
for row, name in enumerate(("imp_guardsman_flamer", "imp_veteran_base", "imp_commander_base")):
    im = picture(name)
    print(name, im.size)
    for col, x in enumerate([im] + [recolour(im, c["plate"], c["cloth"]) for c in crews.values()]):
        sheet.paste(x.resize((512, 512)), (col * 512, row * 512))
sheet.save(sys.argv[1])
