#!/usr/bin/env python3
"""Downloads the models in godot/assets/models/manifest.json into godot/assets/models/<prefab id>/.
Polyfork GLBs need nothing. Sketchfab downloads need your own API token (sketchfab.com > Settings > Password & API):
    SKETCHFAB_API_TOKEN=... python3 python/fetch_models.py
The token is only sent to api.sketchfab.com. Already downloaded files are skipped."""
import json, os, sys, time, urllib.request, urllib.error, zipfile, io

ROOT = os.path.join(os.path.dirname(__file__), "..", "godot", "assets", "models")
TOKEN = os.environ.get("SKETCHFAB_API_TOKEN")
UA = "Mozilla/5.0 (model fetch script)"

def fetch(url, headers=None):
    """Sketchfab answers 429 when asked too fast: wait (Retry-After, else 30 s, 60 s, ...) and try again."""
    for attempt in range(8):
        req = urllib.request.Request(url, headers={"User-Agent": UA, **(headers or {})})
        try:
            with urllib.request.urlopen(req, timeout=120) as r: return r.read()
        except urllib.error.HTTPError as ex:
            if ex.code != 429 or attempt == 7: raise
            wait = int(ex.headers.get("Retry-After") or 30 * (attempt + 1))
            print(f"  rate limited, waiting {wait} s", flush=True); time.sleep(wait)

def name_of(e): return "".join(c if c.isalnum() else "_" for c in (e["name"] or e["uid"]))[:60].strip("_")

done, skipped, failed = 0, 0, []
man = json.load(open(os.path.join(ROOT, "manifest.json")))["models"]
for pid, es in man.items():
    for e in es:
        d = os.path.join(ROOT, pid); os.makedirs(d, exist_ok=True)
        stem = os.path.join(d, name_of(e))
        if os.path.exists(stem + ".glb") or os.path.isdir(stem): skipped += 1; continue
        try:
            if e["src"] == "Polyfork":
                open(stem + ".glb", "wb").write(fetch(e["file"]))
            else:
                if not TOKEN: failed.append((pid, e["name"], "no SKETCHFAB_API_TOKEN")); continue
                info = json.loads(fetch(f"https://api.sketchfab.com/v3/models/{e['uid']}/download", {"Authorization": f"Token {TOKEN}"}))
                if "glb" in info:
                    open(stem + ".glb", "wb").write(fetch(info["glb"]["url"]))
                else:   # gltf zip
                    zipfile.ZipFile(io.BytesIO(fetch(info["gltf"]["url"]))).extractall(stem)
                time.sleep(5)   # keep under the rate limit
            done += 1; print("ok", pid, e["name"], flush=True)
        except Exception as ex:
            failed.append((pid, e["name"], str(ex)))
print(f"downloaded {done}, already there {skipped}, failed {len(failed)}")
for f in failed: print("  FAIL", *f)
