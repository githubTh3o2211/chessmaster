# Stockfish

Die Engine-Dateien liegen nach `Tools/fetch-stockfish.ps1` in `bin/` (nicht versioniert, zusammen etwa 200 MB):

| Ordner | Inhalt | Quelle |
|---|---|---|
| `bin/windows` | Stockfish 19, x86-64 universal | official-stockfish/Stockfish `sf_19` |
| `bin/linux` | Stockfish 19, x86-64 universal | official-stockfish/Stockfish `sf_19` |
| `bin/web` | Stockfish.js 19.0.2, lite, single-threaded | npm `stockfish` |

Stockfish steht unter der GPLv3. Das Spiel startet die Engine als eigenen Prozess (Desktop) beziehungsweise als
Web Worker (Browser) und spricht ausschliesslich UCI. Wer Builds weitergibt, muss die GPLv3 fuer Stockfish
einhalten: Der Lizenztext liegt jedem Build bei, der Quelltext ist unter den genannten Releases verfuegbar.
