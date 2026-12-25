#!/bin/sh
# Erzeugt .env mit zufaelligen Geheimnissen (Gegenstueck zu new-env.ps1). Eine vorhandene Datei bleibt unangetastet.
#   sh Tools/new-env.sh                      Heimnetz: HTTP auf 8080, HTTPS auf 8443
#   sh Tools/new-env.sh schach.example.org   Internet: Ports 80 und 443, HTTP leitet auf HTTPS um
set -eu
cd "$(dirname "$0")/.."
domain=${1:-}
case $domain in
    *[!A-Za-z0-9.-]*) echo "Nur den Namen angeben, ohne https:// und ohne Pfad: $domain" >&2; exit 1 ;;
esac
if [ -e .env ]; then echo ".env ist schon vorhanden und bleibt unveraendert."; exit 0; fi

secret() { od -An -v -N"$1" -tx1 /dev/urandom | tr -d ' \n'; }
set_value() { sed -i "s|^$1=.*|$1=$2|" .env.neu; }

umask 077
tr -d '\r' < .env.example > .env.neu
set_value POSTGRES_PASSWORD "$(secret 24)"
set_value REDIS_PASSWORD "$(secret 24)"
set_value JWT_SECRET "$(secret 48)"
set_value ADMIN_PASSWORD "$(secret 12)"
if [ -n "$domain" ]; then
    set_value DOMAIN "$domain"
    set_value HTTP_PORT 80
    set_value HTTPS_PORT 443
    set_value HTTP_MODE redirect
fi
mv .env.neu .env
echo ".env angelegt. Das Verwaltungspasswort steht dort unter ADMIN_PASSWORD."
