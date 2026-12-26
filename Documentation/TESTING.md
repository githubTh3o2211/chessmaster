# Tests

| Befehl | Prüft | Voraussetzung |
|---|---|---|
| `.\Tools\test-unit.ps1` | Regeln, Perft, Vergleich mit einer unabhängigen Engine, Partielogik, Paarung | – |
| `.\Tools\test-engine.ps1` | Stockfish: alle Stufen, Antwortzeiten, Stärkeordnung, Analyse | `fetch-stockfish.ps1` |
| `.\Tools\test-engine.ps1 -Long` | Stärkevergleich Experte gegen Schwer, Meister gegen Experte | wie oben, rund eine Viertelstunde |
| `.\Tools\test-lan.ps1` | LAN-Host, mDNS, Codes, Wiederverbindung | – |
| `.\Tools\test-integration.ps1` | Backend: mehrere Internetspieler, Wertung, Freunde, Manipulation, Neustart | Docker |
| `.\Tools\test-e2e.ps1` | echte Builds: Eingabe, Engine, Windows/Linux/Browser gegeneinander | drei Builds, laufender Stack, Chrome |

`test-integration.ps1` startet einen eigenen Stack (`chessmaster-test`, Ports 18080 und 18443) mit flüchtiger Datenbank und entfernt
ihn danach. Der normale Stack bleibt unberührt.

Einzelne Tests: `.\Tools\test-unit.ps1 --filter Matcher`. Einzelne Plattformgruppen: `.\Tools\test-e2e.ps1 online`
(`input`, `engine`, `online`, `lan`, `tour`). Einzelne Plattformtests nach Namen:

```powershell
$env:E2E_ONLY = 'Browser gegen'; .\Tools\test-e2e.ps1 online; Remove-Item Env:E2E_ONLY
```

Die Verwaltungsseite prüft `node Tests\EndToEnd\admin.mjs` gegen den laufenden Stack. Das Skript liest die Zugangsdaten aus `.env`.
Das Zurücksetzen eines Passworts prüft es nur gegen den Teststack, weil dafür ein Testkonto entsteht:

```powershell
.\Tools\test-integration.ps1 -Keep      # setzt CHESS_SERVER und die Zugangsdaten für diese Shell
node Tests\EndToEnd\admin.mjs
docker compose -p chessmaster-test down -v
```

Warte vor `admin.mjs` eine Minute: Der letzte Integrationstest löst absichtlich die Anmeldesperre aus, und solange sie gilt, scheitert
auch die Anmeldung des Skripts.

Die Internetpartien von `test-e2e.ps1` landen als Gastpartien in der Datenbank des laufenden Stacks.
Bilder aller Oberflächentests liegen danach in `Logs\screenshots`.

Die Bilder der README entstehen mit `node Tests\EndToEnd\readme-images.mjs` und danach `python Tools\readme-images.py`.

## AutoPilot

Die Plattformtests steuern die ausgelieferten Builds über einen eingebauten Testtreiber. `--quality=0` (niedrig), `1` (mittel) oder `2` (hoch) legt dabei die Grafikstufe fest, `--server=<url>`
den Spielserver:

```powershell
.\Builds\Windows\ChessMaster.exe --autopilot=ai:hard --userdata=F:\tmp\chess -logFile F:\tmp\chess.log
```

Im Browser: `http://localhost:8080/?autopilot=ai:hard`. Die Ergebnisse erscheinen als `AUTOPILOT …` im Protokoll beziehungsweise in
der Konsole.

| Szenario | Ablauf |
|---|---|
| `ai:<stufe>` | Partie gegen eine Stufe |
| `engine` | Antwortzeit, Suchtiefe und Bildrate aller Stufen |
| `queue:<sekunden>+<inkrement>` | Gastanmeldung und Partie über das Matchmaking |
| `lanhost`, `lanjoin[:adresse]` | LAN-Partie eröffnen oder beitreten, ohne Adresse per mDNS |
| `input` | meldet Feldpositionen, damit ein äußerer Test echte Eingaben senden kann |
| `tour` | öffnet alle wichtigen Ansichten; mit `--shots=<ordner>` als Bilder |

Der AutoPilot macht nur Züge, die auch ein Mensch machen könnte, und besitzt keine Sonderrechte gegenüber dem Server.

## Letzte Ergebnisse (25.12.2026)

Gemessen auf einem Windows-11-Rechner mit acht Threads. Nebenher liefen andere Programme.

| Bereich | Ergebnis |
|---|---|
| Unit-Tests | 96 von 96 |
| Engine | 24 von 24 |
| LAN | 6 von 6 |
| Backend | 24 von 24; 20 gleichzeitige Partien mit 800 Zügen, Antwortzeit im Median 16 ms, 95 % unter 23 ms |
| Verwaltungsseite | 12 von 12 gegen den Teststack |
| Plattformen | 12 von 12: Internet Windows–Browser, Browser–Linux, Windows–Linux; LAN Windows–Windows (mDNS), Linux–Windows und Browser–Windows (Adresse); Maus; Touch im Hochformat; Engine auf drei Plattformen; Rundgang |
| Stärkeordnung | jede Stufe holt gegen die nächstniedrigere mehr als die Hälfte der Punkte: sechs Partien je Paar bis „Schwer“, acht bei „Experte“ und „Meister“. Das zeigt die Reihenfolge, nicht den genauen Abstand. |

Antwortzeit und Suchtiefe der Stufen in den ausgelieferten Builds. Die Zeit für Anfänger enthält das Laden der Engine.

| Stufe | Windows | Browser | Linux |
|---|---|---|---|
| Anfänger | 1,5 s, Tiefe 1 | 1,2 s, Tiefe 1 | 2,1 s, Tiefe 1 |
| Leicht | 0,04 s, Tiefe 3 | 0,05 s, Tiefe 2 | 0,5 s, Tiefe 3 |
| Normal | 0,05 s, Tiefe 6 | 0,05 s, Tiefe 6 | 0,5 s, Tiefe 6 |
| Fortgeschritten | 0,08 s, Tiefe 9 | 0,08 s, Tiefe 9 | 0,5 s, Tiefe 9 |
| Schwer | 0,35 s, Tiefe 13 | 0,5 s, Tiefe 13 | 0,7 s, Tiefe 13 |
| Experte | 2,1 s, Tiefe 17 | 2,1 s, Tiefe 18 | 2,4 s, Tiefe 17 |
| Meister | 3,0 s, Tiefe 23 | 3,1 s, Tiefe 22 | 3,5 s, Tiefe 24 |

Windows und Browser liefen dabei mit rund 60 Bildern je Sekunde. Linux lief in einem Container ohne Grafikkarte; Bildrate und
Zeiten sagen dort nichts über echte Linux-Rechner aus.

**Nicht geprüft:** Linux auf echter Hardware mit Grafikkarte, andere Browser als Chrome, echte Mobilgeräte (nur Chrome mit
nachgebildeter Touch-Eingabe), LAN zwischen zwei getrennten Rechnern und Spiel über das offene Internet mit eigener Domain.
