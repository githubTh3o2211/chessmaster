"""Erzeugt Markierungen, Koordinaten-Atlas, Verlaeufe und App-Symbol."""
import pathlib
import numpy as np
from PIL import Image, ImageDraw, ImageFont
ART = pathlib.Path(__file__).resolve().parent.parent / "Client/UnityProject/Assets/ChessMaster/Art"
OUT = ART / "Textures"; N = 256
y, x = np.mgrid[0:N, 0:N]; u = (x + .5) / N * 2 - 1; v = (y + .5) / N * 2 - 1; r = np.hypot(u, v)
step = lambda e, w, a: np.clip((e - a) / w + .5, 0, 1)
def save(name, alpha):
    im = np.full((N, N, 4), 255, np.uint8); im[..., 3] = np.clip(alpha * 255, 0, 255); Image.fromarray(im, "RGBA").save(OUT / f"{name}.png")
save("mark_dot", step(.30, .03, r))
save("mark_ring", step(.94, .03, r) * (1 - step(.74, .03, r)))
save("mark_square", np.ones_like(r))
edge = np.maximum(abs(u), abs(v)); save("mark_frame", (edge > .90) * 1.0 + (edge <= .90) * .22)
save("mark_glow", np.clip(1.12 - r, 0, 1) ** 1.1)
save("ground_fade", np.clip((1 - r) / .72, 0, 1) ** 1.6)
font = ImageFont.truetype(str(ART / "Fonts/Marcellus-Regular.ttf"), 92)
atlas = Image.new("L", (1024, 256), 0); d = ImageDraw.Draw(atlas)
for i, c in enumerate("abcdefgh12345678"):
    cx, cy = (i % 8) * 128 + 64, (i // 8) * 128 + 64
    d.text((cx, cy + (30 if i < 8 else 32)), c, font=font, fill=255, anchor="ms")
im = Image.new("RGBA", atlas.size, (255, 255, 255, 0)); im.putalpha(atlas); im.save(OUT / "coordinates.png")
# Symbol: Springer auf gruenem Tuch mit Messingrand
S = 1024; ic = Image.new("RGBA", (S, S), (0, 0, 0, 0)); g = ImageDraw.Draw(ic)
g.rounded_rectangle((32, 32, S - 32, S - 32), 200, fill=(217, 164, 65)); g.rounded_rectangle((58, 58, S - 58, S - 58), 178, fill=(23, 45, 38))
kn = Image.open(ART / "Icons/w_knight.png").resize((760, 760), Image.LANCZOS); ic.alpha_composite(kn, (110, 140)); ic.resize((512, 512), Image.LANCZOS).save(ART / "Icons/app_icon.png")
print("Texturen erzeugt")
