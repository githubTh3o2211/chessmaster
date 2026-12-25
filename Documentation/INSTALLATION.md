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

Voraussetzung ist Docker mit Compose.

```powershell
.\Tools\new-env.ps1
docker compose up -d --build
docker compose ps          # alle Dienste "healthy", migrate "exited (0)"
```

Unter Linux stattdessen `.env.example` nach `.env` kopieren und die Geheimnisse mit `openssl rand -hex 32` füllen.

Die Desktop-Version verbindet sich mit `http://localhost:8080`. Andere Rechner tragen unter **Einstellungen → Server** die Adresse
des Servers ein, etwa `http://192.168.1.10:8080`.

### Im Internet betreiben

1. DNS-Eintrag auf den Server zeigen lassen, Ports 80 und 443 freigeben.
2. In `.env` setzen: `DOMAIN=schach.example.org`, `HTTP_PORT=80`, `HTTPS_PORT=443`.
3. `docker compose up -d`. Caddy holt und erneuert das Zertifikat selbst.
4. Die Spieler verwenden `https://schach.example.org`.

HTTP bleibt daneben erreichbar, damit Browser LAN-Partien beitreten können. Auf einem öffentlichen Server gehen Anmeldungen über
HTTP unverschlüsselt durchs Netz. Dort deshalb im `Caddyfile` den Block `http://` und die Zeile `auto_https disable_redirects`
entfernen; Caddy leitet dann alles auf HTTPS um.
