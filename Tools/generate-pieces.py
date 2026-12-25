"""Erzeugt die Figurensaetze (OBJ) und die 2D-Symbole (PNG) vollstaendig prozedural.
Aufruf: Tools/bin/venv/Scripts/python Tools/generate-pieces.py [--preview datei.png]
Einheit: ein Brettfeld = 1.0, Y zeigt nach oben, Figuren blicken nach +Z."""
import pathlib, sys
import numpy as np
from manifold3d import Manifold, CrossSection, Mesh
from scipy.interpolate import splprep, splev
from scipy.ndimage import distance_transform_edt, gaussian_filter
from skimage.measure import marching_cubes
import fast_simplification
from PIL import Image, ImageDraw, ImageFilter

ART = pathlib.Path(__file__).resolve().parent.parent / "Client/UnityProject/Assets/ChessMaster/Art"
SEG = 56

# ---------- Profile ----------
def arc(cx, cy, r, a0, a1, n=10):
    a = np.radians(np.linspace(a0, a1, n)); return [(cx + r * np.cos(t), cy + r * np.sin(t)) for t in a]
def curve(p0, p1, c, n=12):
    t = np.linspace(0, 1, n)[:, None]; p0, p1, c = map(np.array, (p0, p1, c))
    return [tuple(q) for q in (1 - t) ** 2 * p0 + 2 * t * (1 - t) * c + t ** 2 * p1]
def torus(r, y, h): return arc(r, y, h, -90, 90, 9)
def lathe(profile):
    pts = [(max(0.0, float(x)), float(y)) for x, y in profile]
    clean = [pts[0]]
    for p in pts[1:]:
        if abs(p[0] - clean[-1][0]) + abs(p[1] - clean[-1][1]) > 1e-5: clean.append(p)
    poly = [(0, clean[0][1])] + [p for p in clean if p[0] > 0] + [(0, clean[-1][1])]
    return Manifold.revolve(CrossSection([poly]), SEG)          # Z ist oben
def base(r, h):
    """Gemeinsamer Staunton-Fuss: Standring, Kehle, Wulst."""
    return ([(r * .94, 0), (r, .015), (r, .075)] + arc(r - .025, .085, .025, 0, 80, 5) + [(r * .88, .125)]
            + curve((r * .88, .125), (r * .70, h), (r * .86, h * .92)) + torus(r * .68, h + .022, .022))
def staunton(r, h0, neck, hneck, waist):
    return base(r, h0) + curve((r * .60, h0 + .05), (neck, hneck), (waist, h0 + (hneck - h0) * .35), 18)
def sphere(r, y, sy=1.0): return Manifold.sphere(r, SEG).scale([1, 1, sy]).translate([0, 0, y])
def box(x, y, z, cy): return Manifold.cube([x, y, z], True).translate([0, 0, cy])

def pawn():
    return lathe(staunton(.30, .17, .095, .50, .10) + torus(.155, .525, .022) + [(.09, .56), (.085, .60)] + arc(0, .70, .145, -48, 90, 22))
def rook():
    body = lathe(staunton(.335, .20, .165, .66, .165) + torus(.215, .69, .025) + [(.20, .72)] + curve((.20, .72), (.262, .80), (.215, .79), 6)
                 + [(.268, .82), (.268, .985), (.258, .995), (.185, .995), (.175, .985), (.175, .90), (0, .90)])
    for i in range(3): body -= Manifold.cube([.8, .085, .2], True).translate([0, 0, 1.0]).rotate([0, 0, 60 * i])
    return body
def bishop():
    m = lathe(staunton(.32, .20, .095, .78, .10) + torus(.175, .805, .024) + [(.12, .835)] + torus(.135, .855, .016) + [(.085, .875)]
              + curve((.085, .875), (.165, 1.02), (.165, .93), 10) + curve((.165, 1.02), (.035, 1.265), (.155, 1.17), 14) + [(.02, 1.27)])
    m += sphere(.042, 1.295)
    return m - Manifold.cube([.6, .036, .30], True).rotate([38, 0, 0]).translate([0, .115, 1.15])
def queen():
    m = lathe(staunton(.355, .22, .112, 1.03, .115) + torus(.20, 1.06, .026) + [(.14, 1.09)] + torus(.155, 1.11, .018) + [(.105, 1.135)]
              + curve((.105, 1.135), (.232, 1.405), (.125, 1.33), 14) + [(.236, 1.42), (.222, 1.432), (.19, 1.40), (0, 1.40)])
    for i in range(9):
        a = np.radians(40 * i + 20)
        m -= Manifold.sphere(.052, 24).translate([.235 * np.cos(a), .235 * np.sin(a), 1.448])
    return m + lathe([(.17, 1.38)] + curve((.17, 1.40), (.03, 1.49), (.14, 1.48), 10) + [(0, 1.49)]) + sphere(.05, 1.525)
def king():
    m = lathe(staunton(.37, .23, .125, 1.13, .125) + torus(.215, 1.16, .027) + [(.15, 1.19)] + torus(.17, 1.212, .018) + [(.118, 1.238)]
              + curve((.118, 1.238), (.215, 1.475), (.135, 1.40), 14) + torus(.212, 1.49, .015) + curve((.20, 1.507), (.045, 1.575), (.16, 1.56), 10) + [(0, 1.578)])
    vert = Manifold.hull_points([(x * w, y * .026, z) for z, w in ((1.56, .030), (1.655, .022), (1.775, .046)) for x in (-1, 1) for y in (-1, 1)])
    arm = lambda s: Manifold.hull_points([(s * x, y * .026, 1.685 + z * h) for x, h in ((0, .020), (.095, .042)) for y in (-1, 1) for z in (-1, 1)])
    return m + vert + arm(1) + arm(-1)

# ---------- Springer ----------
# Seitenprofil (x nach vorn, y nach oben), im Gegenuhrzeigersinn beginnend an der Brust.
HEAD = [(.200, .235), (.205, .33), (.165, .43), (.125, .52), (.112, .60), (.135, .665), (.185, .685), (.235, .672), (.285, .655),
        (.335, .668), (.358, .715), (.350, .765), (.315, .812), (.262, .868), (.215, .935), (.170, 1.005), (.120, 1.062),
        (.095, 1.105), (.078, 1.172), (.045, 1.135), (.015, 1.100), (-.050, 1.085), (-.130, 1.035), (-.195, .950), (-.238, .840),
        (-.258, .710), (-.262, .580), (-.250, .450), (-.232, .330), (-.220, .235)]
def knight_head(detail=True, thick=.158):
    px = 210                                   # Rasterpunkte pro Feld
    x0, y0, w, h = -.36, .17, .82, 1.08
    W, H = int(w * px), int(h * px); ss = 4
    pts = np.array(HEAD)
    img = Image.new("L", (W * ss, H * ss)); d = ImageDraw.Draw(img)
    # Ohrspitze und Maulwinkel bleiben Ecken, sonst glatte Kurve.
    tck, _ = splprep(np.vstack([pts, pts[:1]]).T, s=.00018, per=True); sx, sy = splev(np.linspace(0, 1, 500), tck)
    d.polygon([((x - x0) * px * ss, (y - y0) * px * ss) for x, y in zip(sx, sy)], fill=255)
    ins = np.asarray(img.resize((W, H), Image.LANCZOS)) > 127
    dist = distance_transform_edt(ins) / px
    X, Y = np.meshgrid(np.arange(W) / px + x0, np.arange(H) / px + y0)
    g = lambda cx, cy, sx, sy=None: np.exp(-((X - cx) / sx) ** 2 - ((Y - cy) / (sy or sx)) ** 2)
    # Grunddicke: Hals kraeftig, Schnauze und Ohren schmal.
    T = np.interp(Y, [.2, .45, .75, .95, 1.10, 1.2], [thick * 1.12, thick, thick * .92, thick * .74, thick * .42, thick * .3])
    T = T * np.interp(X, [-.3, .10, .24, .37], [1, 1, .80, .60])
    D = .115
    f = np.clip(dist / D, 0, 1); half = T * np.sqrt(np.clip(1 - (1 - f) ** 2.2, 0, 1))
    if detail:
        half += .030 * g(.075, .800, .085, .095)                          # Ganasche
        half -= .020 * g(.185, .800, .040, .075)                          # Rinne vor der Ganasche
        half += .020 * g(.165, .925, .034, .022)                          # Augenbraue
        half -= .020 * g(.172, .892, .024, .014); half += .015 * g(.170, .888, .013, .011)   # Auge
        half -= .026 * g(.318, .752, .013, .011)                          # Nuester
        mouth = np.exp(-((Y - (.712 - .10 * (X - .28))) / .0065) ** 2) * (X > .235); half -= .020 * gaussian_filter(mouth, 1.2)
        # Maehne: vom Rand abgesetzte, geschwungene Straehnen
        mane = (X < .03) & (Y > .33); band = np.clip(1 - np.abs(dist - .048) / .052, 0, 1) * mane
        phase = Y * 46 + X * 34; half += gaussian_filter(band * (.010 + .014 * np.sin(phase)), 1.3)
        half -= .012 * gaussian_filter((np.abs(dist - .108) < .006) * mane * 1.0, 1.3)
    half = gaussian_filter(np.where(ins, np.maximum(half, .004), -.02), .8)
    Zn = int(.52 * px); zs = (np.arange(Zn) - Zn / 2) / px
    vol = half[None] - np.abs(zs)[:, None, None]
    v, fc, _, _ = marching_cubes(vol, 0, gradient_direction="ascent")
    v = np.stack([v[:, 2] / px + x0, (v[:, 0] - Zn / 2) / px, v[:, 1] / px + y0], 1)   # x vorn, y seitlich, z oben
    v, fc = fast_simplification.simplify(v.astype(np.float32), fc.astype(np.int32), target_count=9000 if detail else 3500)
    a, b, c = v[fc[:, 0]], v[fc[:, 1]], v[fc[:, 2]]
    if np.einsum("ij,ij->", a, np.cross(b, c)) < 0: fc = fc[:, ::-1]
    return Soup(np.stack([-v[:, 1], v[:, 0], v[:, 2]], 1).astype(float), fc)   # Blick nach +Y
class Soup:
    """Dreiecksnetz ohne Mannigfaltigkeitsgarantie (Springerkopf); wird nur angefuegt, nicht verschnitten."""
    def __init__(self, v, f): self.v, self.f = v, f
    def __radd__(self, solid): v, f = triangles(solid); return Soup(np.vstack([v, self.v]), np.vstack([f, self.f + len(v)]))
    def bounding_box(self): return (*self.v.min(0), *self.v.max(0))
def knight():
    return lathe(base(.335, .20) + [(.24, .245), (0, .245)]) + knight_head()

# ---------- Moderner Satz: glatte Kegel, reduzierte Koepfe ----------
def cone(r, top, h): return [(r - .012, 0), (r, .012), (r, .05), (r - .012, .062)] + curve((r - .03, .062), (top, h), (top + .02, h * .38), 18)
MODERN = {
    "pawn": lambda: lathe(cone(.28, .10, .46) + [(0, .46)]) + sphere(.155, .60),
    "rook": lambda: lathe(cone(.32, .17, .68) + [(.235, .70), (.235, .95), (.225, .96), (.15, .96), (.15, .88), (0, .88)]) - box(.8, .10, .16, .96) - box(.10, .8, .16, .96),
    "knight": lambda: lathe(cone(.32, .22, .26) + [(0, .26)]) + knight_head(False, .125),
    "bishop": lambda: lathe(cone(.31, .10, .76) + curve((.10, .78), (.17, .95), (.175, .84), 10) + curve((.17, .95), (.0, 1.25), (.15, 1.13), 14)) - Manifold.cube([.6, .035, .30], True).rotate([38, 0, 0]).translate([0, .10, 1.10]),
    "queen": lambda: lathe(cone(.34, .115, 1.04) + curve((.115, 1.06), (.235, 1.36), (.12, 1.28), 12) + [(.225, 1.37), (.15, 1.31), (0, 1.31)]) + sphere(.105, 1.42),
    "king": lambda: lathe(cone(.36, .125, 1.16) + curve((.125, 1.18), (.22, 1.45), (.13, 1.38), 12) + [(.21, 1.462), (0, 1.462)]) + box(.055, .055, .26, 1.58) + box(.20, .055, .055, 1.60),
}
STAUNTON = {"pawn": pawn, "rook": rook, "knight": knight, "bishop": bishop, "queen": queen, "king": king}

# ---------- Export ----------
def triangles(m):
    if isinstance(m, Soup): return m.v, m.f
    mesh = m.to_mesh(); return np.asarray(mesh.vert_properties)[:, :3].astype(float), np.asarray(mesh.tri_verts)
def corner_normals(v, f, crease=38):
    """Normalen je Ecke; Flaechen jenseits des Knickwinkels werden nicht gemittelt."""
    a, b, c = v[f[:, 0]], v[f[:, 1]], v[f[:, 2]]; fn = np.cross(b - a, c - a); area = np.linalg.norm(fn, axis=1, keepdims=True); unit = fn / np.maximum(area, 1e-12)
    inc = [[] for _ in v]
    for i, t in enumerate(f):
        for k in t: inc[k].append(i)
    out = np.zeros((len(f), 3, 3)); lim = np.cos(np.radians(crease))
    for i, t in enumerate(f):
        for j, k in enumerate(t):
            near = np.array(inc[k]); near = near[unit[near] @ unit[i] > lim]
            n = fn[near].sum(0) if len(near) else unit[i]; out[i, j] = n / max(np.linalg.norm(n), 1e-12)
    return out
def write_obj(path, m):
    v, f = triangles(m); e = np.linalg.norm(np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]]), axis=1); f = f[e > 1e-10]
    n = corner_normals(v, f)
    p = v[f][:, :, [0, 2, 1]] * [-1, 1, 1]; n = n[:, :, [0, 2, 1]] * [-1, 1, 1]     # nach Y oben; Unity spiegelt X beim OBJ-Import zurueck
    ang = np.arctan2(p[:, :, 2], p[:, :, 0]) / (2 * np.pi); ang = np.where(ang - ang[:, :1] > .5, ang - 1, np.where(ang - ang[:, :1] < -.5, ang + 1, ang))
    uv = np.stack([ang * 1.0, p[:, :, 1] * .62], 2)
    key = np.round(np.concatenate([p, n, uv], 2).reshape(-1, 8), 5); uniq, idx = np.unique(key, axis=0, return_inverse=True); idx = idx.reshape(-1, 3) + 1
    with open(path, "w", newline="\n") as o:
        o.write(f"# generiert von Tools/generate-pieces.py\no {path.stem}\n")
        o.writelines(f"v {a[0]:.5f} {a[1]:.5f} {a[2]:.5f}\n" for a in uniq); o.writelines(f"vt {a[6]:.5f} {a[7]:.5f}\n" for a in uniq); o.writelines(f"vn {a[3]:.4f} {a[4]:.4f} {a[5]:.4f}\n" for a in uniq)
        o.writelines("f " + " ".join(f"{i}/{i}/{i}" for i in t) + "\n" for t in idx)
    return len(uniq), len(idx)

def raster(m, size, height=1.95, view="front", stretch=1.0):
    """Orthografische Normalenkarte (H, W, 3) und Tiefe."""
    v, f = triangles(m); n = corner_normals(v, f); t = v[f]
    if view == "side": t = t[:, :, [1, 0, 2]] * [1, -1, 1]; n = n[:, :, [1, 0, 2]] * [1, -1, 1]
    s = size / height; X = t[:, :, 0] * s * stretch + size / 2; Y = size - (t[:, :, 2] + .08) * s; Z = -t[:, :, 1]
    depth = np.full((size, size), -9.0); nor = np.zeros((size, size, 3))
    for i in range(len(t)):
        x, y, z = X[i], Y[i], Z[i]; x0, x1 = int(max(0, x.min())), int(min(size - 1, x.max() + 1)); y0, y1 = int(max(0, y.min())), int(min(size - 1, y.max() + 1))
        if x0 > x1 or y0 > y1: continue
        det = (y[1] - y[2]) * (x[0] - x[2]) + (x[2] - x[1]) * (y[0] - y[2])
        if abs(det) < 1e-9: continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + .5, np.arange(y0, y1 + 1) + .5)
        a = ((y[1] - y[2]) * (gx - x[2]) + (x[2] - x[1]) * (gy - y[2])) / det; b = ((y[2] - y[0]) * (gx - x[2]) + (x[0] - x[2]) * (gy - y[2])) / det; c = 1 - a - b
        zz = a * z[0] + b * z[1] + c * z[2]; sub = depth[y0:y1 + 1, x0:x1 + 1]; ok = (a >= -1e-6) & (b >= -1e-6) & (c >= -1e-6) & (zz > sub); sub[ok] = zz[ok]
        nn = a[..., None] * n[i, 0] + b[..., None] * n[i, 1] + c[..., None] * n[i, 2]; nor[y0:y1 + 1, x0:x1 + 1][ok] = nn[ok]
    return depth, nor
ICON_HEIGHT = {"pawn": 1.12, "rook": 1.24, "knight": 1.36, "bishop": 1.55, "queen": 1.76, "king": 1.95}
def icon(m, white, view, kind, size=256):
    # Diagrammfiguren wirken breiter als echte Figuren, daher horizontal gestreckt.
    S = size * 3; d, n = raster(m, S, ICON_HEIGHT[kind], view, 1.0 if kind in ("pawn", "rook", "knight") else 1.25); mask = d > -8
    fill, line = ((244, 236, 220), (38, 32, 28)) if white else ((58, 50, 46), (16, 13, 12))
    light = np.array([-.45, -.55, .70]); light /= np.linalg.norm(light)
    if view == "side": light = np.array([-.45, -.55, .70]) / np.linalg.norm([-.45, -.55, .70])
    lam = np.clip(n @ light, 0, 1); shade = (.80 + .22 * lam) if white else (.75 + .75 * lam ** 1.5)
    rgb = np.clip(np.array(fill)[None, None] * shade[..., None], 0, 255)
    dd = np.where(mask, d, -1); gx, gy = np.gradient(gaussian_filter(dd, 1.0)); edge = np.clip((np.hypot(gx, gy) - .022) * 45, 0, 1) * mask
    inner = np.array(line if white else (150, 136, 122)); amount = (edge * (.85 if white else .55))[..., None]; rgb = rgb * (1 - amount) + inner * amount
    from scipy.ndimage import binary_dilation, binary_erosion
    r = max(2, S // 95); disk = np.hypot(*np.mgrid[-r:r + 1, -r:r + 1]) <= r; outer = binary_dilation(mask, disk)
    out = np.zeros((S, S, 4)); out[outer] = (*line, 255); core = mask & binary_erosion(mask, disk[r // 2:-(r // 2) or None, r // 2:-(r // 2) or None])
    out[core, :3] = rgb[core]
    return Image.fromarray(out.astype(np.uint8), "RGBA").resize((size, size), Image.LANCZOS)

if __name__ == "__main__":
    previews = []
    for name, pieces in (("Staunton", STAUNTON), ("Modern", MODERN)):
        out = ART / "Pieces" / name; out.mkdir(parents=True, exist_ok=True)
        for kind, build in pieces.items():
            m = build(); nv, nt = write_obj(out / f"{kind}.obj", m); print(f"{name}/{kind}: {nv} Ecken, {nt} Dreiecke, Hoehe {m.bounding_box()[5]:.2f}")
            view = "side" if kind in ("knight", "bishop") else "front"
            if name == "Staunton":
                (ART / "Icons").mkdir(exist_ok=True)
                icons = [icon(m, w, view, kind) for w in (True, False)]
                for w, im in zip("wb", icons): im.save(ART / "Icons" / f"{w}_{kind}.png")
                previews += icons
            else:
                previews.append(icon(m, True, view, kind))
    if "--preview" in sys.argv:
        sheet = Image.new("RGB", (256 * 6, 256 * 3), (128, 148, 110))
        order = [0, 2, 4, 6, 8, 10, 1, 3, 5, 7, 9, 11, 12, 13, 14, 15, 16, 17]
        for i, k in enumerate(order): sheet.paste(previews[k], (256 * (i % 6), 256 * (i // 6)), previews[k])
        sheet.save(sys.argv[sys.argv.index("--preview") + 1])
