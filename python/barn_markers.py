"""Measures the game's barns for in-game marker posts (godot/data/barn_markers.json): the wall corners (footprint of
the wall meshes' vertices in the lowest metre, roofs, windows, doors and interior left out) and each door leaf's hinge
(its component origin) with the leaf's height. Barn-local Unreal coordinates (uu), actor pivot at 0.
Run: python3 -I python/barn_markers.py /mnt/games/projects/DrainSimMapEditor-dev/python"""
import sys, os, json, struct
dev = sys.argv[1]
sys.argv = [sys.argv[0], dev]
sys.path.insert(0, dev)
import bp_bounds as B, bp_bounds2 as B2, mesh_vertices as V

SKIP = ("roof", "window", "door", "interior", "lightblocker")
out = {}
for pid, bp in [("barn_1", "BP_Barn_1"), ("barn_2", "BP_Barn_2"), ("barn_3", "BP_Barn_3"), ("barn_4", "BP_Barn_4"),
                ("barn_5", "BP_Barn_5"), ("barn_6_roof", "BP_Barn_6_Roof")]:
    walls, doors = [], []
    for nm, mesh, trips in B2.parts("/Game/BarnyardStructures/Blueprints/" + bp):
        if not mesh: continue
        L, R, S = B2.classify(trips)
        short = mesh.rsplit("/", 1)[-1]
        if "door" in short.lower() and "wall" not in short.lower():
            m = B.mesh_box(mesh)
            if not m: continue
            zs = [B.rotate((x * S[0], y * S[1], z * S[2]), *R)[2] + L[2] for x in (m["min"][0], m["max"][0])
                  for y in (m["min"][1], m["max"][1]) for z in (m["min"][2], m["max"][2])]
            doors.append({"mesh": short, "x": round(L[0], 1), "y": round(L[1], 1), "z0": round(min(zs), 1), "z1": round(max(zs), 1)})
            continue
        if any(k in short.lower() for k in SKIP): continue
        data = None
        for ext in (".uexp", ".ubulk"):
            d = V.M.read(mesh.rsplit("/", 1)[0], ext)
            if not d: continue
            for start, n in V.buffers(d):
                if data is None or n > data[2]: data = (d, start, n)
        if not data: continue
        d, start, n = data
        xs = struct.unpack_from(f"<{n * 3}f", d, start)
        for i in range(0, n * 3, 3):
            p = B.rotate((xs[i] * S[0], xs[i + 1] * S[1], xs[i + 2] * S[2]), *R)
            walls.append((p[0] + L[0], p[1] + L[1], p[2] + L[2]))
    floor = min(p[2] for p in walls)
    low = [p for p in walls if p[2] < floor + 100]
    lo = [min(p[i] for p in low) for i in range(2)]; hi = [max(p[i] for p in low) for i in range(2)]
    top = max(p[2] for p in walls)
    out[pid] = {"floor": round(floor, 1), "top": round(top, 1), "min": [round(c, 1) for c in lo], "max": [round(c, 1) for c in hi], "doors": doors}
    print(pid, out[pid]["min"], out[pid]["max"], "floor", out[pid]["floor"], "doors", len(doors))
json.dump({"note": "game barns measured by python/barn_markers.py: wall footprint (lowest metre) and door hinges, barn-local uu",
           "barns": out}, open(os.path.join(os.path.dirname(__file__), "..", "godot", "data", "barn_markers.json"), "w"), indent=1)
