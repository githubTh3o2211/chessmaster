#!/bin/sh
# Bringt eine mit install.sh eingerichtete Installation auf den neuesten Stand und startet sie. Vorher sichert es die Datenbank.
#   sudo sh update.sh
# Konten, Partien und .env bleiben erhalten. Scheitert der Bau, laeuft die bisherige Version weiter.
set -eu
umask 022
REPO=${CHESS_REPO:-https://github.com/githubTh3o2211/chessmaster.git}

step() { printf '\n== %s\n' "$*"; }
die() { printf '\nFEHLER: %s\n' "$*" >&2; exit 1; }
value() { sed -n "s/^$1=//p" .env | tr -d '\r' | head -n 1; }

backup() {
    step "Datenbank sichern"
    docker compose up -d --wait postgres > /dev/null 2>&1 || die "Die Datenbank startet nicht. Ursache: sudo docker compose logs postgres"
    sh Tools/backup.sh || die "Die Sicherung ist fehlgeschlagen, es wurde nichts veraendert."
}

fetch() {
    step "Neue Version holen"
    if [ ! -d .git ]; then git init -q -b main; git remote add origin "$REPO"; fi
    if git rev-parse -q --verify HEAD > /dev/null; then
        changed=$(git status --porcelain --untracked-files=no)
        [ -z "$changed" ] || die "Diese Dateien wurden von Hand geaendert:
$changed
Aenderungen beiseitelegen mit: cd $PWD && sudo git stash
Danach das Skript erneut starten. Eigene Einstellungen gehoeren in .env, die bleibt immer erhalten."
    fi
    git fetch -q --depth 1 origin main || die "GitHub ist nicht erreichbar, es wurde nichts veraendert."
    git reset -q --hard FETCH_HEAD
}

fetch_web() {
    step "Browser-Version holen"
    git fetch -q --depth 1 origin web || die "Die Browser-Version laesst sich nicht laden (Zweig web)."
    web=$(git rev-parse FETCH_HEAD)
    if [ -e Builds/WebGL/index.html ] && [ "$(cat Builds/version 2>/dev/null)" = "$web" ]; then echo "schon aktuell"; return; fi
    rm -rf Builds/neu
    mkdir -p Builds/neu
    git archive -o Builds/neu.tar FETCH_HEAD WebGL
    tar -xf Builds/neu.tar -C Builds/neu
    rm Builds/neu.tar
    [ -e Builds/neu/WebGL/index.html ] || die "Die Browser-Version ist unvollstaendig."
}

start() {
    step "Dienste bauen (beim ersten Mal etwa 5 bis 15 Minuten)"
    # Mit wenig Arbeitsspeicher nacheinander bauen, sonst bricht der Bau ab.
    [ "$(awk '/^(MemTotal|SwapTotal)/ {s += $2} END {print int(s / 1024)}' /proc/meminfo)" -ge 3500 ] || export COMPOSE_PARALLEL_LIMIT=1
    docker compose build --pull --quiet || die "Der Bau ist fehlgeschlagen. Lief der Server vorher, laeuft die bisherige Version weiter."

    step "Starten"
    if [ -d Builds/neu ]; then
        rm -rf Builds/WebGL
        mv Builds/neu/WebGL Builds/WebGL
        rmdir Builds/neu
        echo "$web" > Builds/version
    fi
    # Nach Aenderungen alles neu anlegen, denn laufende Container sehen ersetzte Dateien und Ordner nicht.
    # Builds/gestartet nennt den zuletzt erfolgreich gestarteten Stand.
    state="$(git rev-parse HEAD) $web"
    force=--force-recreate
    [ "$(cat Builds/gestartet 2>/dev/null)" != "$state" ] || force=
    # shellcheck disable=SC2086
    if ! docker compose up -d $force --wait > /tmp/chessmaster-start.log 2>&1; then
        tail -n 15 /tmp/chessmaster-start.log
        docker compose ps -a --format 'table {{.Service}}\t{{.Status}}'
        docker compose logs --tail 15 migrate gateway
        die "Der Server ist nicht vollstaendig gestartet. Die Ursache steht meist in den Zeilen darueber."
    fi
    rm -f /tmp/chessmaster-start.log
    echo "$state" > Builds/gestartet
    docker image prune -f > /dev/null
}

report() {
    domain=$(value DOMAIN)
    if [ "$(value HTTP_MODE)" != redirect ]; then
        # Adresse, unter der dieser Rechner ins Netz geht; die internen Netze von Docker bleiben so aussen vor.
        ip=$(ip -4 route get 192.0.2.1 2>/dev/null | sed -n 's/.* src \([0-9.]*\).*/\1/p')
        printf '\nDer Schachserver laeuft: http://%s:%s\n' "${ip:-localhost}" "$(value HTTP_PORT)"
        printf 'Verwaltung:              http://%s:%s/admin/\n' "${ip:-localhost}" "$(value HTTP_PORT)"
        return
    fi
    step "Zertifikat pruefen"
    for _ in $(seq 20); do
        if curl -fsS -o /dev/null -m 5 --resolve "$domain:443:127.0.0.1" "https://$domain/" 2>/dev/null; then
            printf '\nDer Schachserver laeuft: https://%s\nVerwaltung:              https://%s/admin/\n' "$domain" "$domain"
            return
        fi
        sleep 3
    done
    printf '\nDer Server laeuft, hat aber noch kein gueltiges Zertifikat fuer %s.\nPruefe den DNS-Eintrag und ob die Ports 80 und 443 beim Anbieter offen sind.\nUrsache: cd %s && sudo docker compose logs gateway | grep -iE "certificate|error"\n' "$domain" "$PWD"
}

main() {
    [ "$(id -u)" = 0 ] || die "Bitte mit sudo ausfuehren."
    cd "$(dirname "$0")"
    [ -e .env ] || die "Hier ist noch nichts eingerichtet. Starte zuerst install.sh."
    case ${1:-} in
        '') backup; fetch; exec sh update.sh --weiter ;; # mit dem gerade geholten Skript weitermachen
        --weiter|--erster-start) fetch_web; start; report ;;
        *) die "Unbekannte Angabe: $1" ;;
    esac
}

main "$@"; exit
