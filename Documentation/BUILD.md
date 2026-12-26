# Builds

## Voraussetzungen

- Unity 6000.3.29f1 mit den Modulen Windows, Linux (Mono) und WebGL. Der Pfad steht in `Tools/env.ps1` und lässt sich über die
  Umgebungsvariable `UNITY_EDITOR` ändern.
- Stockfish, einmalig: `.\Tools\fetch-stockfish.ps1` (lädt feste Versionen und prüft SHA-256).

## Client

```powershell
.\Tools\build-client.ps1 -Target Windows
.\Tools\build-client.ps1 -Target Linux
.\Tools\build-client.ps1 -Target WebGL
.\Tools\build-client.ps1                    # alle drei
```

Ergebnis in `Builds/<Ziel>`, Protokoll in `Logs/build-<ziel>.log`. Unity öffnet ein Projekt nur einmal; das Skript wartet auf eine
laufende Instanz. Bleibt Unity beim Start nach der Lizenzprüfung stehen, startet das Skript es bis zu zweimal neu. Der erste WebGL-Build dauert deutlich länger als die folgenden, weil IL2CPP allen Code übersetzt.

Nach Änderungen an `Assets/ChessMaster/Editor/ProjectSetup.cs`, an Texturen oder Figuren zuerst die Unity-Inhalte neu erzeugen:

```powershell
.\Tools\unity.ps1 -Method ChessMaster.EditorTools.ProjectSetup.Run -Log setup
```

### Browser-Version

Die Dateien in `Build/` sind mit Gzip vorkomprimiert. Der Webserver muss dafür `Content-Encoding: gzip` senden; das `Caddyfile`
enthält die passende Konfiguration. Brotli wäre kleiner, Browser akzeptieren es aber nur über HTTPS. Das Gateway bindet
`Builds/WebGL` direkt ein: Nach einem neuen Build genügt Neuladen. Wurde der Ordner dabei gelöscht und neu angelegt, sieht das Gateway
ihn unter Linux erst nach `docker compose up -d --force-recreate gateway`.

`install.sh` und `update.sh` holen die Browser-Version aus dem Zweig `web`. Nach einem neuen Build:

```powershell
.\Tools\publish-web.ps1
git push --force origin web
```

Der Zweig enthält immer nur einen Commit, damit das Repository klein bleibt; deshalb `--force`.

### Spielprotokoll

Die Desktop-Version schreibt kein `Player.log`, weil Unity es unter C: ablegt. Bei Bedarf:

```powershell
.\Builds\Windows\ChessMaster.exe -logFile F:\chess.log
```

## Backend

```powershell
.\Tools\build-backend.ps1      # lokal, .NET 10 SDK aus Tools\bin\dotnet
docker compose build           # Images
```
