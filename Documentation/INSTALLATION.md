# Installation

## Spielen

**Windows 10/11:** Ordner `Builds/Windows` an einen beliebigen Ort kopieren und `ChessMaster.exe` starten.

**Linux (x86-64):** Ordner `Builds/Linux` kopieren, dann:

```sh
chmod +x ChessMaster.x86_64
./ChessMaster.x86_64
```

Benötigt wird eine Grafikkarte mit Vulkan oder OpenGL 4.5. Das Ausführungsrecht der Engine setzt das Spiel bei Bedarf selbst.

**Browser:** Adresse des Servers öffnen, lokal `http://localhost:8080`. Nötig ist ein aktueller Browser mit WebGL 2.

Einstellungen und Partien speichert die Desktop-Version in `UserData` neben dem Programm. Ist der Ordner schreibgeschützt, weicht
sie auf das Benutzerprofil aus. Ein anderer Ort lässt sich mit `--userdata=F:\Pfad` festlegen.

## Eigener Server

Ausführlich, auch ohne Vorwissen zu Docker: [Server-Anleitung.pdf](Server-Anleitung.pdf). Hier die Kurzfassung.

Voraussetzung ist Docker mit Compose. `Builds/WebGL` muss vorhanden sein, sonst gibt es keine Browser-Version.

```powershell
.\Tools\new-env.ps1
docker compose up -d --build
docker compose ps -a       # alle Dienste "healthy", migrate "Exited (0)"
```

Unter Windows erledigt `Server-Starten.cmd` das per Doppelklick, auch bei jedem späteren Start. Nach Änderungen am Quelltext der
Dienste ist weiterhin `docker compose up -d --build` nötig. Unter Linux legt `sh Tools/new-env.sh` die `.env` an.

Die Desktop-Version verbindet sich mit `http://localhost:8080`. Andere Rechner tragen unter **Einstellungen → Server** die Adresse
des Servers ein, etwa `http://192.168.1.10:8080`.

### Im Internet betreiben

Am einfachsten mit `install.sh`, siehe [README](../README.md#server-im-internet). Ohne GitHub geht es von Hand:

1. DNS-Eintrag auf den Server zeigen lassen, Ports 80 und 443 freigeben.
2. Auf dem PC `.\Tools\pack-server.ps1` ausführen und `Builds\ChessMaster-Server.tar.gz` auf den Server kopieren. Darin ist alles
   Nötige, auch die Browser-Version. Entpacken mit `sudo tar --no-same-owner --no-same-permissions -xzf …`, damit die Dateirechte
   stimmen.
3. Auf dem Server `sudo sh Tools/new-env.sh schach.example.org`. Das setzt `DOMAIN`, `HTTP_PORT=80`, `HTTPS_PORT=443` und
   `HTTP_MODE=redirect`.
4. `sudo docker compose up -d --build`. Caddy holt und erneuert das Zertifikat selbst.
5. Die Spieler verwenden `https://schach.example.org`.

Voreingestellt ist `HTTP_MODE=open`: HTTP bleibt neben HTTPS erreichbar, damit Browser LAN-Partien beitreten können. Auf einem
öffentlichen Server gingen Anmeldungen dann auch unverschlüsselt durchs Netz. Mit `HTTP_MODE=redirect` leitet HTTP auf HTTPS um, und
Anfragen von Clients mit einer `http://`-Adresse werden abgelehnt.

### Server-Anleitung ändern

Quelle sind `Server-Anleitung.html` und `Server-Anleitung.css`. `python Tools/build-guide.py` erzeugt daraus das PDF; nötig sind Google
Chrome und `pip install pypdf`.
