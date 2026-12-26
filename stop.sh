#!/bin/sh
# Haelt den Schachserver an. Konten, Partien und Einstellungen bleiben erhalten, laufende Partien gehen nach dem Start weiter.
#   sudo sh stop.sh
set -eu
cd "$(dirname "$0")"
docker info > /dev/null 2>&1 || { echo "Docker antwortet nicht. Bitte mit sudo ausfuehren." >&2; exit 1; }
docker compose stop
echo
echo "Der Schachserver ist angehalten, auch nach einem Neustart des Rechners."
echo "Wieder starten: cd $PWD && sudo docker compose up -d"
