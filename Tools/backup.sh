#!/bin/sh
# Sichert die Datenbank und .env des laufenden Servers. Sicherungen, die aelter als 14 Tage sind, werden geloescht.
#   sudo sh Tools/backup.sh [Zielordner]
set -eu
target=${1:-/var/backups/chessmaster}
umask 077
mkdir -p "$target"
target=$(cd "$target" && pwd)
cd "$(dirname "$0")/.."

file=$target/chess-$(date +%Y-%m-%d_%H%M%S).dump
trap 'rm -f "$file.teil"' EXIT
docker compose exec -T postgres pg_dump -U chessmaster -Fc chessmaster > "$file.teil"
mv "$file.teil" "$file"
cp .env "$target/env.sicherung"
find "$target" -name 'chess-*.dump' -mtime +14 -delete
echo "Gesichert: $file"
