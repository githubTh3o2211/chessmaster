"""Erzeugt alle Soundeffekte prozedural (44.1 kHz, mono, 16 bit)."""
import pathlib, wave
import numpy as np
OUT = pathlib.Path(__file__).resolve().parent.parent / "Client/UnityProject/Assets/ChessMaster/Art/Audio"
R = 44100; rng = np.random.default_rng(64)
def t(d): return np.arange(int(R * d)) / R
def knock(f=310, d=.22, hard=1.0):
    """Filzunterlegtes Holz auf Holz: gedaempfte Eigenschwingungen plus kurzer Anschlag."""
    x = t(d); y = sum(a * np.sin(2 * np.pi * f * m * x + p) * np.exp(-x * k) for m, a, k, p in
                      ((1, 1, 34, 0), (2.32, .55, 52, .6), (3.87, .30, 80, 1.1), (5.9, .16 * hard, 130, .3)))
    n = np.convolve(rng.normal(size=len(x)), np.ones(7) / 7, "same") * np.exp(-x * 260) * 1.4 * hard
    return y + n
def bell(freqs, d, k=5.0):
    x = t(d); return sum(a * np.sin(2 * np.pi * f * x) * np.exp(-x * k * (1 + i * .5)) for i, (f, a) in enumerate(freqs)) * np.minimum(1, x / .006)
def mix(*parts):
    n = max(int(o * R) + len(p) for o, p, _ in parts); y = np.zeros(n)
    for o, p, g in parts: i = int(o * R); y[i:i + len(p)] += p * g
    return y
def chord(notes, gap=.09, d=1.5): return mix(*[(i * gap, bell([(f, 1), (2 * f, .35), (3.01 * f, .12)], d, 3.2), .5) for i, f in enumerate(notes)])
S = {
    "move": (knock(), .60), "capture": (mix((0, knock(420, .12, 1.6), .8), (.045, knock(255, .26, 1.2), 1)), .75),
    "castle": (mix((0, knock(300), 1), (.13, knock(345), .9)), .65), "check": (mix((0, knock(330), .8), (.02, bell([(784, 1), (1568, .3)], .7, 7), .45)), .60),
    "promote": (chord([523.25, 659.25, 783.99], .06, .8), .45), "victory": (chord([392, 493.88, 587.33, 783.99], .11), .50),
    "defeat": (chord([392, 349.23, 311.13, 261.63], .16), .42), "draw": (chord([392, 440, 392], .14, 1.1), .42),
    "start": (mix((0, knock(260), .8), (.10, knock(330), .9), (.20, bell([(587.33, 1), (1174.7, .3)], .8, 6), .35)), .55),
    "tick": (knock(980, .06, .4), .30), "click": (knock(640, .07, .3), .22), "illegal": (mix((0, knock(150, .16, .2), 1), (.08, knock(135, .16, .2), .8)), .40),
}
OUT.mkdir(parents=True, exist_ok=True)
for name, (y, peak) in S.items():
    y = y / np.abs(y).max() * peak; f = min(400, len(y) // 4); y[-f:] *= np.linspace(1, 0, f)
    with wave.open(str(OUT / f"{name}.wav"), "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(R); w.writeframes((y * 32767).astype("<i2").tobytes())
print(len(S), "Sounds")
