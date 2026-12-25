# Entwicklung

## Umgebung

```powershell
. .\Tools\env.ps1
```

Das Skript gilt für die aktuelle Shell. Es lenkt TEMP, NuGet, npm, pip und den Unity-Paketcache nach `.cache/` um und stellt das
.NET 10 SDK aus `Tools/bin/dotnet` voran. Alle Skripte in `Tools/` rufen es selbst auf. Fehlt das SDK:

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile .cache\downloads\dotnet-install.ps1
.\.cache\downloads\dotnet-install.ps1 -Channel 10.0 -InstallDir Tools\bin\dotnet -NoPath
```

## Ordner

```
AI/Stockfish        Engine-Dateien (per Skript geladen)
Backend             Dienste und Datenmodell
Client/UnityProject Unity-Projekt
Client/SourceArt    Rohdaten, die nicht in den Build gehören
Shared              gemeinsame Bibliotheken für Client und Backend
Infrastructure      Konfiguration für PostgreSQL, Redis, Caddy
Tests               Unit-, Engine-, LAN-, Integrations- und Plattformtests
Tools               Skripte
artifacts, .cache, Logs, Builds    erzeugt, nicht versioniert
```

## Typische Änderungen

**Neues Brettdesign.** In `ProjectSetup.Assets()` einen Eintrag in `a.Themes` ergänzen und das Setup ausführen. Die Einstellungen
zeigen es automatisch an.

**Neuer Figurensatz.** Sechs OBJ-Dateien (`pawn`, `knight`, `bishop`, `rook`, `queen`, `king`) in `Art/Pieces/<Name>` ablegen, ein Feld
ist eine Einheit breit, Figuren blicken nach +Z. Den Namen in `a.PieceSets` und in der Auswahl in `Screens.cs` ergänzen.

**Spielstärke anpassen.** `Shared/ChessAI/Runtime/Difficulty.cs`, danach `.\Tools\test-engine.ps1`.

**Neue Nachricht.** Klasse und Name in `Shared/Protocol/Runtime/Messages.cs`, Verarbeitung in `GameHub.Handle`. Ändert sich eine
bestehende Nachricht unverträglich, `ProtocolInfo.Version` erhöhen; alte Clients erhalten dann eine verständliche Meldung.

**Datenmodell ändern.**

```powershell
. .\Tools\env.ps1
dotnet build Backend\Data -c Release
.\Tools\bin\ef\dotnet-ef.exe migrations add <Name> --project Backend\Data --startup-project Backend\Data --configuration Release --no-build
```

Fehlt das Werkzeug: `dotnet tool install dotnet-ef --version 10.0.16 --tool-path Tools\bin\ef`. Die Migration läuft beim nächsten
`docker compose up -d --build`.

**Grafiken und Klänge neu erzeugen.** `Tools/generate-*.py` und `Tools/fetch-art.py` mit `Tools\bin\venv\Scripts\python.exe` ausführen.
Benötigt werden `numpy scipy scikit-image pillow manifold3d fast-simplification`.

## Regeln im Code

- `Shared/` bleibt bei C# 9 und `netstandard2.1`, sonst lässt es sich in Unity nicht übersetzen.
- Die Oberfläche entscheidet nie, ob ein Zug erlaubt ist.
- `IHubBackend`-Methoden laufen unter der Sperre des Hubs und dürfen nicht blockieren.
- Im Browser gibt es keine Threads: keine blockierenden Wartezeiten auf `Task`.

## Dateien außerhalb des Projektordners

Quelltext, Builds, Caches und Werkzeuge liegen vollständig im Projektordner. Unvermeidbar sind:

| Ort | Inhalt | Verursacher |
|---|---|---|
| `F:\unity\editoren\6000.3.29f1` | nachinstalliertes WebGL-Modul | Unity-Editor |
| `F:\docker\DockerDesktopWSL` | Images und Volumes | Docker Desktop |
| `C:\ProgramData\Unity`, `%LOCALAPPDATA%\Unity`, `%APPDATA%\Unity` | Lizenz, Editor-Einstellungen und -Protokolle | Unity-Editor |
| Registry `HKCU\Software\ChessMaster` | Fenstergröße | Unity-Laufzeit |
| `%USERPROFILE%\AppData\LocalLow\ChessMaster` | meist leerer Ordner | Unity-Laufzeit |
