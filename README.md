# ChessMaster

3D-Schach für Browser, Windows und Linux: gegen Stockfish, im lokalen Netzwerk und online über einen eigenen Server.

- Sieben Spielstufen von Anfänger bis Meister, dazu frei einstellbare Stärke, Tipps, Zurücknehmen und Partieanalyse
- LAN-Partien ohne Internet, mit automatischer Suche, Einladungscode oder Adresse
- Onlinepartien mit Gegnersuche, Wertung, Freunden, Ranglisten und Wiederverbindung; Browser, Windows und Linux spielen gemeinsam
- Drei Brettdesigns, zwei Figurensätze, 2D-Ansicht, Maus und Touch

## Schnellstart

```powershell
.\Tools\new-env.ps1        # .env mit zufälligen Geheimnissen anlegen
docker compose up -d       # Server auf http://localhost:8080
.\Builds\Windows\ChessMaster.exe
```

Unter Windows genügt statt der ersten beiden Zeilen ein Doppelklick auf `Server-Starten.cmd`: Das Skript legt bei Bedarf die `.env` an,
startet Docker Desktop und den Server und zeigt die Adresse für das Heimnetz.

Der Server liefert unter `http://localhost:8080` auch die Browser-Version aus und unter `/admin/` die Verwaltung. Einzelspieler
und LAN brauchen weder Server noch Konto. Fehlt `Builds/`, zuerst den Client bauen, siehe [BUILD.md](Documentation/BUILD.md).

## Dokumentation

| Datei | Inhalt |
|---|---|
| [Server-Anleitung.pdf](Documentation/Server-Anleitung.pdf) | Schritt für Schritt: eigener Server im Internet, Konten, Sicherung, Fehlersuche |
| [INSTALLATION.md](Documentation/INSTALLATION.md) | Spielen und Server einrichten, Kurzfassung |
| [DEVELOPMENT.md](Documentation/DEVELOPMENT.md) | Entwicklungsumgebung, Ordner, typische Änderungen |
| [BUILD.md](Documentation/BUILD.md) | Windows-, Linux- und Browser-Builds |
| [DOCKER.md](Documentation/DOCKER.md) | Dienste, Konfiguration, Daten, Sicherung |
| [ARCHITECTURE.md](Documentation/ARCHITECTURE.md) | Aufbau, Entscheidungen, Grenzen |
| [MULTIPLAYER.md](Documentation/MULTIPLAYER.md) | Protokoll, LAN, Matchmaking, Schutz |
| [AI.md](Documentation/AI.md) | Spielstufen und Analyse |
| [TESTING.md](Documentation/TESTING.md) | Tests und letzte Ergebnisse |

## Fremde Bestandteile

Stockfish (GPLv3) liegt jedem Build als eigenständiges Programm mit Lizenztext bei. Holztexturen und Studiolicht stammen von
Poly Haven (CC0), die Schriften Marcellus und Barlow stehen unter der OFL. Figuren, Symbole und Klänge erzeugen die Skripte in
`Tools/`.
