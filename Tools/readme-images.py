"""Verkleinert die Aufnahmen von Tests/EndToEnd/readme-images.mjs fuer README.md nach Documentation/images (braucht: pip install pillow)."""
import pathlib
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parent.parent
SHOTS, OUT = ROOT / ".cache/shots", ROOT / "Documentation/images"
OUT.mkdir(parents=True, exist_ok=True)


def save(name, source, width, crop=None):
    im = Image.open(SHOTS / f"{source}.png").convert("RGB")
    if crop: im = im.crop(crop)
    im.resize((width, round(im.height * width / im.width)), Image.LANCZOS).save(OUT / f"{name}.webp", quality=84, method=6)


save("titel", "titel0", 1600, (0, 0, 2350, 1520))  # ohne Seitenleiste
for n in ("menue", "analyse", "modern", "minimal"): save(n, n, 1200)
save("hochformat", "handy", 500)

# Film: feste 15 Bilder je Sekunde, etwas langsamer als in Wirklichkeit, Schlussbild bleibt stehen
files = [(int(f.stem.split("_")[1]) * 1.35, f) for f in sorted((SHOTS / "film").glob("*.jpg"))]
frames, step = [], 1000 / 15
for i in range(int(files[-1][0] / step) + 1):
    f = max((x for x in files if x[0] <= i * step), key=lambda x: x[0])[1]
    frames.append(Image.open(f).convert("RGB").resize((960, 554), Image.LANCZOS))
frames[0].save(OUT / "mattfinale.webp", save_all=True, append_images=frames[1:], duration=[round(step)] * (len(frames) - 1) + [3000], loop=0, quality=62, method=4)
for f in sorted(OUT.iterdir()): print(f"{f.name}: {f.stat().st_size / 1024:.0f} KB")
