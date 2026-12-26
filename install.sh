#!/bin/sh
# Richtet ChessMaster auf einem Server mit Ubuntu oder Debian vollstaendig ein: Docker, Quelltext, Browser-Version,
# Konfiguration mit zufaelligen Passwoertern, Start und taegliche Sicherung.
#
#   curl -fsSL https://raw.githubusercontent.com/githubTh3o2211/chessmaster/main/install.sh -o install.sh
#   sudo sh install.sh schach.example.org     Server im Internet: HTTPS mit Zertifikat, Ports 80 und 443
#   sudo sh install.sh --heimnetz             nur im eigenen Netz: HTTP auf Port 8080
#
# Erneutes Ausfuehren ist unschaedlich: Konten, Partien und .env bleiben erhalten.
set -eu
umask 022
REPO=${CHESS_REPO:-https://github.com/githubTh3o2211/chessmaster.git}
DIR=${CHESS_DIR:-/opt/chessmaster}
export DEBIAN_FRONTEND=noninteractive

step() { printf '\n== %s\n' "$*"; }
warn() { printf 'HINWEIS: %s\n' "$*" >&2; }
die() { printf '\nFEHLER: %s\n' "$*" >&2; exit 1; }
# Auf frischen Servern belegt die automatische Aktualisierung apt oft noch einige Minuten.
apt() {
    log=$(mktemp)
    if apt-get -o DPkg::Lock::Timeout=600 -qq "$@" > "$log" 2>&1; then rm -f "$log"; return; fi
    tail -n 15 "$log" >&2
    rm -f "$log"
    return 1
}
packages() { apt install -y --no-install-recommends "$@"; }

ask_mode() {
    [ $# -eq 0 ] || { mode=$1; return; }
    ( : < /dev/tty ) 2>/dev/null || die "Bitte die Domain angeben: sudo sh install.sh schach.example.org (oder --heimnetz)"
    printf 'Unter welcher Domain soll das Spiel erreichbar sein (zum Beispiel schach.example.org)?\nOhne Eingabe: nur im Heimnetz. Domain: ' > /dev/tty
    read -r mode < /dev/tty
    [ -n "$mode" ] || mode=--heimnetz
}

check_domain() {
    ips=$(getent ahostsv4 "$1" | awk '{print $1}' | sort -u | tr '\n' ' ') || true
    own=$(hostname -I 2>/dev/null || true)
    [ -n "$ips" ] || die "Die Domain $1 hat noch keinen DNS-Eintrag. Lege beim Anbieter einen A-Eintrag auf die IP-Adresse dieses Servers an ($own), warte einige Minuten und starte das Skript erneut."
    found=
    for ip in $ips; do case " $own " in *" $ip "*) found=1 ;; esac; done
    [ -n "$found" ] || warn "$1 zeigt auf $ips, dieser Server hat $own. Stimmt das nicht, bekommt er kein Zertifikat."
    if getent ahostsv6 "$1" | grep -v '::ffff:' | grep -q :; then warn "$1 hat auch einen AAAA-Eintrag (IPv6). Entferne ihn, sonst kann das Zertifikat scheitern."; fi
}

check_ports() {
    command -v ss > /dev/null || return 0
    for port in "$@"; do
        user=$(ss -Hltnp "sport = :$port" 2>/dev/null | sed -n 's/.*users:(("\([^"]*\)".*/\1/p' | head -n 1)
        case $user in ''|docker-proxy) ;; *) die "Port $port belegt schon das Programm $user. Beende es zuerst, zum Beispiel: sudo systemctl disable --now $user" ;; esac
    done
}

install_docker() {
    if command -v docker > /dev/null; then
        docker compose version > /dev/null 2>&1 && docker buildx version > /dev/null 2>&1 && return
        apt update
        packages docker-compose-plugin docker-buildx-plugin 2>/dev/null || packages docker-compose-v2 docker-buildx ||
            die "Docker ist da, aber ohne Compose und Buildx. Installiere beide von Hand: https://docs.docker.com/engine/install/"
        return
    fi
    . /etc/os-release
    case $ID in ubuntu|debian) ;; *) die "Docker laesst sich hier nicht von selbst einrichten ($ID). Installiere es von Hand und starte das Skript erneut: https://docs.docker.com/engine/install/" ;; esac
    install -m 0755 -d /etc/apt/keyrings
    curl -fsSL "https://download.docker.com/linux/$ID/gpg" -o /etc/apt/keyrings/docker.asc
    chmod a+r /etc/apt/keyrings/docker.asc
    echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/$ID $VERSION_CODENAME stable" > /etc/apt/sources.list.d/docker.list
    apt update
    packages docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
}

start_docker() {
    docker info > /dev/null 2>&1 && return
    systemctl enable --now docker > /dev/null 2>&1 || service docker start > /dev/null 2>&1 || true
    for _ in $(seq 30); do docker info > /dev/null 2>&1 && return; sleep 1; done
    die "Docker startet nicht. Ursache: sudo journalctl -u docker"
}

main() {
    [ "$(id -u)" = 0 ] || die "Bitte mit sudo ausfuehren."
    ask_mode "$@"
    case $mode in
        --heimnetz) domain= ;;
        -*|*[!A-Za-z0-9.-]*|*..*|.*) die "Ungueltige Domain: $mode. Nur den Namen angeben, ohne https:// und ohne Pfad." ;;
        *.*) domain=$mode ;;
        *) die "Ungueltige Domain: $mode" ;;
    esac
    fresh=; [ -e "$DIR/.env" ] || fresh=1
    if [ -z "$fresh" ]; then
        old=$(sed -n 's/^DOMAIN=//p' "$DIR/.env" | tr -d '\r')
        [ "$old" = "${domain:-localhost}" ] || die "Es gibt schon eine Installation fuer \"$old\". Zum Aendern DOMAIN in $DIR/.env anpassen, dann: cd $DIR && sudo docker compose up -d"
    fi

    step "Voraussetzungen pruefen"
    command -v apt-get > /dev/null || die "Dieses Skript braucht Ubuntu oder Debian."
    if [ -n "$domain" ]; then check_domain "$domain"; fi
    apt update
    packages ca-certificates curl git cron iproute2
    if [ -n "$fresh" ]; then if [ -n "$domain" ]; then check_ports 80 443; else check_ports 8080 8443; fi; fi
    [ "$(df -Pk /opt | awk 'NR==2 {print int($4 / 1048576)}')" -ge 8 ] || warn "Auf der Festplatte sind weniger als 8 GB frei."

    step "Docker einrichten"
    install_docker
    start_docker

    step "ChessMaster nach $DIR holen"
    mkdir -p "$DIR"
    cd "$DIR"
    if [ ! -d .git ]; then
        [ -n "$fresh" ] && [ -n "$(ls -A)" ] && die "$DIR ist nicht leer, enthaelt aber keine Installation. Bitte nachsehen."
        git init -q -b main
        git remote add origin "$REPO"
    fi
    if [ -n "$fresh" ]; then
        git fetch -q --depth 1 origin main
        git reset -q --hard FETCH_HEAD
        sh Tools/new-env.sh "$domain"
        sh update.sh --erster-start
    else
        # Bestehende Installation, auch eine aus dem Serverarchiv: wie eine Aktualisierung behandeln.
        [ -e update.sh ] || { git fetch -q --depth 1 origin main; git show FETCH_HEAD:update.sh > update.sh; }
        sh update.sh
    fi

    if [ ! -e /etc/cron.d/chessmaster ]; then
        echo "0 3 * * * root sh $DIR/Tools/backup.sh 2>&1 | logger -t chessmaster" > /etc/cron.d/chessmaster
        echo "Taegliche Sicherung um 3 Uhr nach /var/backups/chessmaster eingerichtet."
    fi

    cat <<EOF

Verwaltungskonto anzeigen:  sudo grep ADMIN_ $DIR/.env
Aktualisieren:              sudo sh $DIR/update.sh
Anhalten:                   sudo sh $DIR/stop.sh
EOF
}

# Erst ganz am Ende aufrufen: So laeuft bei einem abgebrochenen Download nichts.
main "$@"; exit
