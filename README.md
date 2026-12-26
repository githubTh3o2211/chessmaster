# ChessMaster

![3D-Schachbrett aus Holz mitten in einer Partie](Documentation/images/titel.webp)

3D-Schach für Browser, Windows und Linux: gegen Stockfish, im lokalen Netzwerk und online über einen eigenen Server.

- Sieben Spielstufen von Anfänger bis Meister, dazu frei einstellbare Stärke, Tipps, Zurücknehmen und Partieanalyse
- LAN-Partien ohne Internet, mit automatischer Suche, Einladungscode oder Adresse
- Onlinepartien mit Gegnersuche, Wertung, Freunden, Ranglisten und Wiederverbindung; Browser, Windows und Linux spielen gemeinsam
- Drei Brettdesigns, zwei Figurensätze, 2D-Ansicht, Maus und Touch

![Animation: die letzten Züge der Unsterblichen Partie bis zum Matt](Documentation/images/mattfinale.webp)

*Das Finale der „Unsterblichen Partie“, Anderssen gegen Kieseritzky, London 1851, nachgespielt in der Browser-Version.*

## Einblicke

| Modernes Brett | Minimalistisches Brett |
|---|---|
| ![Dunkles Brett mit leuchtender Umrandung](Documentation/images/modern.webp) | ![Helles, schlichtes Brett](Documentation/images/minimal.webp) |
| **Partieanalyse mit Bewertungskurve** | **Hauptmenü** |
| ![Analyse mit Bewertungskurve und markierten Fehlern](Documentation/images/analyse.webp) | ![Hauptmenü neben dem Holzbrett](Documentation/images/menue.webp) |

<details>
<summary>Auch im Hochformat mit Touch-Bedienung</summary>
<br>
<img src="Documentation/images/hochformat.webp" alt="Spiel im Hochformat" width="280">
</details>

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

## Server im Internet

Auf einem frischen Server mit Ubuntu oder Debian, dessen Domain schon per DNS-Eintrag (A) auf ihn zeigt:

```sh
curl -fsSL https://raw.githubusercontent.com/githubTh3o2211/chessmaster/main/install.sh -o install.sh
sudo sh install.sh schach.example.org
```

Das Skript installiert Docker, holt Quelltext und Browser-Version, erzeugt alle Passwörter, startet den Server mit HTTPS und richtet
eine tägliche Sicherung ein. Mit `--heimnetz` statt der Domain läuft er nur im eigenen Netz auf Port 8080. Danach gilt:

| Befehl | Wirkung |
|---|---|
| `sudo sh /opt/chessmaster/update.sh` | Datenbank sichern, neueste Version holen und starten |
| `sudo sh /opt/chessmaster/stop.sh` | anhalten, alle Daten bleiben erhalten |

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

## Lizenz

Der Quelltext steht unter der [MIT-Lizenz](LICENSE). Ausgenommen sind die folgenden fremden Bestandteile, für die ihre eigenen
Lizenzen gelten:

| Bestandteil | Lizenz | Quelle |
|---|---|---|
| Stockfish 19 (Windows, Linux) | GPLv3 | [Quelltext](https://github.com/official-stockfish/Stockfish/releases/tag/sf_19) |
| Stockfish.js 19.0.2 (Browser) | GPLv3 | [Quelltext](https://github.com/nmrugg/stockfish.js/tree/v19.0.2) |
| Schriften Marcellus und Barlow | OFL 1.1 | Lizenztexte in `Client/UnityProject/Assets/ChessMaster/Art/Fonts` |
| Holztexturen und Studiolicht | CC0 | [Poly Haven](https://polyhaven.com) |

Stockfish liegt nicht in diesem Repository, sondern nur den fertigen Builds bei, als eigenständiges Programm mit Lizenztext. Wer
Builds weitergibt, muss dafür die GPLv3 einhalten. Figuren, Symbole und Klänge erzeugen die Skripte in `Tools/`.
