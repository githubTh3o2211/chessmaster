# Docker

## Dienste

| Dienst | Aufgabe | Von außen erreichbar |
|---|---|---|
| `gateway` | Caddy: TLS, Browser-Version, Verteilung auf die Dienste | `HTTP_PORT`, `HTTPS_PORT` |
| `api` | REST-Schnittstelle, Verwaltung | nein |
| `multiplayer` | WebSocket, laufende Partien | nein |
| `matchmaking` | Paarungen | nein |
| `migrate` | bringt beim Start das Datenbankschema auf Stand und endet | nein |
| `postgres` | dauerhafte Daten | nein |
| `redis` | Warteschlange, Anwesenheit | nein |

Alle Dienste außer dem Gateway liegen in einem internen Netz ohne Internetzugang. Die eigenen Container laufen ohne Root, ohne
Capabilities und mit schreibgeschütztem Dateisystem.

## Befehle

```powershell
docker compose up -d                 # starten
docker compose up -d --build         # nach Änderungen am Backend
docker compose ps -a                 # Zustand
docker compose logs -f multiplayer   # Protokoll
docker compose down                  # anhalten, Daten bleiben
```

`docker compose down -v` löscht auch die Datenbank.

## Konfiguration

Alle Werte stehen in `.env`, erklärt in `.env.example`. `POSTGRES_PASSWORD` gilt nur beim ersten Anlegen der Datenbank; wer es
später ändert, muss es auch in PostgreSQL ändern. Ein neues `JWT_SECRET` meldet alle Spieler ab.

Ist `ADMIN_PASSWORD` gesetzt, gibt es unter `http://localhost:8080/admin/` ein Verwaltungskonto. Ein geändertes Passwort gilt nach
dem nächsten `docker compose up -d`.

PostgreSQL: `Infrastructure/Database/postgresql.conf`. Redis: `Infrastructure/Config/redis.conf`. Gateway:
`Infrastructure/Config/Caddyfile`.

## Speicherort der Daten

Die Volumes `chessmaster_postgres`, `chessmaster_redis` und `chessmaster_caddy` liegen im Datenspeicher von Docker Desktop. Auf
diesem Rechner ist das `F:\docker\DockerDesktopWSL` (Docker Desktop: **Settings → Resources → Disk image location**), auf C: landet
also nichts.

Benannte Volumes sind Absicht: Ein direkt eingebundener Windows-Ordner ist für PostgreSQL langsam und unterstützt die nötigen
Dateirechte nicht.

## Sicherung

```powershell
docker compose exec -T postgres pg_dump -U chessmaster -Fc -f /tmp/chess.dump chessmaster
docker compose cp postgres:/tmp/chess.dump .\chess.dump
```

Unter Linux erledigt das `sudo sh Tools/backup.sh`, mit Aufbewahrung für 14 Tage.

Zurückspielen ersetzt die ganze Datenbank:

```powershell
docker compose stop gateway api multiplayer matchmaking
docker compose cp .\chess.dump postgres:/tmp/chess.dump
docker compose exec -T postgres dropdb -U chessmaster --force chessmaster
docker compose exec -T postgres createdb -U chessmaster chessmaster
docker compose exec -T postgres pg_restore -U chessmaster -d chessmaster --exit-on-error /tmp/chess.dump
docker compose up -d
```
