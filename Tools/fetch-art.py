"""Laedt CC0-Texturen (Poly Haven) und OFL-Schriften (Google Fonts). Aufruf: python Tools/fetch-art.py"""
import json, pathlib, urllib.request, concurrent.futures as cf
ART = pathlib.Path(__file__).resolve().parent.parent / "Client/UnityProject/Assets/ChessMaster/Art"
UA = {"User-Agent": "asset-fetch/1.0"}
def get(url): return urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=60).read()
TEX = ["american_walnut_veneer", "white_maple_veneer", "black_walnut_veneer_01", "rosewood_veneer1", "dark_wood"]
FONTS = [("marcellus", "Marcellus-Regular.ttf"), ("barlow", "Barlow-Regular.ttf"), ("barlow", "Barlow-SemiBold.ttf"),
         ("barlowsemicondensed", "BarlowSemiCondensed-SemiBold.ttf")]
def tex(name):
    files = json.loads(get(f"https://api.polyhaven.com/files/{name}"))
    out = []
    for key, suffix in (("Diffuse", "diff"), ("nor_gl", "nor"), ("Rough", "rough")):
        if key not in files: out.append(f"{name}: kein {key}"); continue
        (ART / "Textures" / f"{name}_{suffix}.jpg").write_bytes(get(files[key]["1k"]["jpg"]["url"]))
    return out or [name]
def font(f):
    (ART / "Fonts" / f[1]).write_bytes(get(f"https://raw.githubusercontent.com/google/fonts/main/ofl/{f[0]}/{f[1]}"))
    (ART / "Fonts" / f"OFL-{f[0]}.txt").write_bytes(get(f"https://raw.githubusercontent.com/google/fonts/main/ofl/{f[0]}/OFL.txt"))
    return [f[1]]
def hdri(name):
    files = json.loads(get(f"https://api.polyhaven.com/files/{name}"))
    (ART / "Hdri" / f"{name}.hdr").write_bytes(get(files["hdri"]["1k"]["hdr"]["url"]))
    return [name]
for d in ("Textures", "Fonts", "Hdri"): (ART / d).mkdir(parents=True, exist_ok=True)
with cf.ThreadPoolExecutor(8) as ex:
    jobs = [ex.submit(tex, t) for t in TEX] + [ex.submit(font, f) for f in FONTS] + [ex.submit(hdri, "photo_studio_01")]
    for j in jobs: print(*j.result())
