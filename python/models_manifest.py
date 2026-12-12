#!/usr/bin/env python3
"""Writes godot/assets/models/manifest.json + REFERENCE.md: the stand-in models chosen for the editor's prefabs
(product owner's picks, 2026-12-11/12). Metadata from Sketchfab's public API (no token needed for it)."""
import json, os, sys, time, urllib.request

ROOT = os.path.join(os.path.dirname(__file__), "..", "godot", "assets", "models")
UA = {"User-Agent": "Mozilla/5.0 (model manifest script)"}

def SF(uid, use="", note=""): return {"src": "Sketchfab", "uid": uid, "use": use, "note": note}
def PF(slug, use="", note=""): return {"src": "Polyfork", "uid": slug, "use": use, "note": note}

# prefab id -> models (several when the game's object is built from more than one)
PICKS = {
    "barn_1": [SF("2f8e8dcb15db4cc78a86a78336856dba", "barn", "stretch to the game's 27.8 x 39.1 x 7.6 m"),
               SF("bfb8a392534b412b9be2743529b93288", "horse stable hut beside the barn")],
    "barn_2": [SF("72fb1d4d684348f2855284859e52fa36", "barn")],
    "barn_3": [SF("906b74a1b8d7443eb66545dcc8a1b1c7", "barn"),
               PF("open-sided-machine-shed-ca6577", "side wings, one against each side")],
    "barn_4": [SF("6390f74a24fd4e14868cb6938dfe9563", "barn")],
    "barn_5": [SF("906b74a1b8d7443eb66545dcc8a1b1c7", "three side by side, the middle one taller")],
    "barn_6_roof": [PF("red-barn-d41683", "barn", "cut the long side walls out (open sides); see openbarn.py notes in docs/handoff.md")],
    "beech_tree": [SF("0983d8933531491f9be71c669e8a907b")],
    "bucket": [SF("7c2f91b2e4b34466959dd8e00c83434e")],
    "bulldozer": [PF("crawler-bulldozer-b851fb")],
    "bush": [SF("9d9ce79d3ae040619e96d5b22c7de1a6")],
    "car": [SF("91b2d4d7fe5b4197928c2f0315e24a67", note="lighter grey paint")],
    "concrete_pipe": [SF("92d1cbc20e8c440aad9be60586d5efa6")],
    "cone": [PF("traffic-cone-247748")],
    "construction_light": [SF("9addea6a4129438b83a1fc3ed4a784ec")],
    "copper_pipe": [SF("edbc858ddde0406d9b96bc7e22318972")],
    "crate_pile": [SF("daf5f4a329f946d08a7407001ec463c2")],
    "drainsim_street_light": [SF("9b28be34cf754b71b54a1b6151b24a3c")],
    "fern": [SF("45669699e1454dc0ae3d0eb40da0800f")],
    "fir_large": [SF("7a5db417827244d98827459bce0cc944", note="also for the medium fir")],
    "flood_lights": [SF("9addea6a4129438b83a1fc3ed4a784ec", note="Light Tower by krambulini")],
    "fountain": [SF("0d9f7c9353fa4596984e264e0ecf2067")],
    "fridge": [SF("517e1f1e66d14d3db379e92351a2a283", note="door open at a natural angle")],
    "generator": [SF("55c4f6bc14ff4cdebd8e70bd149588da", note="MK2: red")],
    "generator_small": [SF("146a0eac61174258a5e4409ad6533b6e", note="MK1: yellow")],
    "hanging_light": [SF("01ac564cf0d24007a0a9965048124a04", note="paint red")],
    "hydrant": [SF("6a4f3c1d6ad9407a922a4a44ac85cc8d")],
    "inflatable_barrier": [SF("e19a76c4c94a4412be6e858fa8e14716", note="retexture as orange rubber")],
    "lamp_post": [SF("6341be23fc704d19967944359a410d68")],
    "pallets": [PF("timber-eur-pallet-a1f655")],
    "passenger_van": [SF("41182271ec6948978ad2d0cb0faee4f0")],
    "player_start": [SF("7b62e6e1b58c476f8b421dd007a4ff90", note="normal standing pose")],
    "police_car": [SF("f000e74d02ef462590985be620b964fa")],
    "radio": [SF("5011d3afbf9e48da801cbf22ca5ee226")],
    "rake": [SF("0265240be10549059a0d84b315bfcd37", note="top part grey")],
    "road_closed": [SF("ac919d7e408c4d88a2b0ba0755382aef")],
    "safe": [SF("24e05336dc3740a1af9946b088049d19")],
    "sandbag": [SF("ead56376605b473693b902df2266d8d2")],
    "shovel": [SF("7cf472435d454bbcad276fa4fc7ca832")],
    "site_light": [SF("c1201e60deb143a9a793567b1a2295fa")],
    "squeegee": [SF("b9ff237909a4415589a03cb60bd2a84e")],
    "storage_pipe": [SF("6f61b0cb3fda4c7fbb725b23309fcf94")],
    "townsquare_light": [SF("952fffd5b6504261a9a77bdc981000c7", note="cut the pole away at the mount line; keep arm, head, brace rod")],
    "truck_spawn": [PF("delivery-van-84f155")],
    "tv": [SF("1a6db811760344f6a8e64be01e4d8f09")],
    "utility_box": [SF("e25417f2da1e4308ba4fcd3eda740b33", note="paint red")],
    "water_depot": [SF("45f37e782e49402688550402b72e02a3")],
    "water_vacuum": [SF("ff52b849a1c84e7d89a9319977a6cdbc")],
    "wheelbarrow": [SF("09fb4ec7b6134f13a765c5f540b4a982")],
    "windmill": [SF("eb5dd21563cb49de9428e26a1fb6b510")],
    "wrench": [SF("bb039375e4df43dc8702b0a78ad093ef", note="paint red")],
}
# drawn in the editor (no download): pump (+ MK2-4), street_light, grate, grate_cover; editor shapes: stairs, broken_pipe, clogged_drain
DRAWN = ["pump", "pump_mk2", "pump_mk3", "pump_mk4", "street_light", "grate", "grate_cover", "stairs", "broken_pipe", "clogged_drain"]

def get(url):
    for i in range(3):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=30) as r: return json.load(r)
        except Exception as e: err = e; time.sleep(2)
    print("FAIL", url, err, file=sys.stderr); return {}

LIC = {"CC Attribution": "CC-BY 4.0", "CC0 Public Domain": "CC0"}
def meta(e):
    if e["src"] == "Polyfork":
        d = get(f"https://polyfork.dev/api/assets/{e['uid']}") or {}
        d = d.get("asset", d)
        return {**e, "name": d.get("title", e["uid"]), "author": "Polyfork", "license": "CC-BY 4.0",
                "url": f"https://polyfork.dev/asset/{e['uid']}", "file": f"https://polyfork.dev/cdn/{e['uid']}.glb"}
    d = get(f"https://api.sketchfab.com/v3/models/{e['uid']}")
    return {**e, "name": d.get("name"), "author": (d.get("user") or {}).get("displayName"),
            "license": LIC.get((d.get("license") or {}).get("label"), (d.get("license") or {}).get("label")),
            "url": d.get("viewerUrl"), "downloadable": d.get("isDownloadable"), "tris": d.get("faceCount")}

CHANGES = [
    "## Changes made to the models (CC-BY: changes are indicated)",
    "",
    "- barn_6_roof: `Red_Barn_open_sides.glb` is an edited copy of Polyfork's Red Barn with the long side walls cut out.",
    "- The editor (godot/scripts/Objects/AssetModels.cs) changes every model at load time, the files stay as downloaded:",
    "  it turns, scales and stretches each model to the game's object box; recolours some (wrench, switch box, hanging lamp,",
    "  generators red/yellow, inflatable barrier orange, bucket blue); hides parts (Big Red Barn's grass plane, Red Barn's",
    "  decorations); combines several into one building (barns 1, 3, 5) and uses the site light's model for the construction light.",
    "- Godot's importer extracts the embedded textures next to each .glb (`*_0.png` ...) and writes `.import` files.",
]

if __name__ == "__main__":
    os.makedirs(ROOT, exist_ok=True)
    man = {pid: [meta(e) for e in es] for pid, es in PICKS.items()}
    json.dump({"models": man, "drawn_in_editor": DRAWN}, open(os.path.join(ROOT, "manifest.json"), "w"), indent=1, ensure_ascii=False)
    lines = ["# Stand-in models: references and credits", "",
             "Chosen by the product owner (model review 2026-12-11/12). Files go into `<prefab id>/` next to this file.",
             "Every CC-BY model needs its credit line wherever the editor is shipped.", "",
             "| Prefab | Model | Author | Licence | Use / notes |", "|---|---|---|---|---|"]
    for pid, es in man.items():
        for e in es:
            lines.append(f"| {pid} | [{e['name']}]({e['url']}) | {e['author']} | {e['license']} | {'; '.join(x for x in (e['use'], e['note']) if x)} |")
    lines += ["", "Drawn in the editor (no model to download): " + ", ".join(DRAWN) + ".", ""] + CHANGES
    open(os.path.join(ROOT, "REFERENCE.md"), "w").write("\n".join(lines) + "\n")
    print(sum(len(v) for v in man.values()), "models;", [ (p, e["name"]) for p, es in man.items() for e in es if not e.get("name") or e.get("downloadable") is False or e.get("license") not in ("CC-BY 4.0", "CC0")])
