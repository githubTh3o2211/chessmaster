# Multiplayer

## Verbindung

Client und Server sprechen JSON über WebSocket, Pfad `/ws`. Jede Nachricht trägt den Typ im Feld `t`; alle Typen stehen in
`Shared/Protocol/Runtime/Messages.cs`.

1. Der Client sendet `hello` mit Protokollversion und Token. Im Internet ist das ein JWT aus der REST-Schnittstelle, im LAN ein
   geheimer Geräteschlüssel.
2. Der Server antwortet mit `welcome`. Läuft noch eine Partie, folgt sofort deren Stand als `game.state`.
3. Der Client sendet regelmäßig `ping`. Nach 35 Sekunden ohne Nachricht trennt der Server.

Meldet sich dasselbe Konto ein zweites Mal an, übernimmt die neue Verbindung; die alte wird mit `superseded` beendet.

## Partie

| Nachricht | Richtung | Inhalt |
|---|---|---|
| `game.move` | → | Zug in UCI und Halbzugnummer, auf der er aufsetzt |
| `game.moved` | ← | bestätigter Zug mit SAN, FEN und Uhrstand |
| `game.state` | ← | vollständiger Stand nach Start, Wiederverbindung oder abgelehntem Zug |
| `game.draw`, `game.resign` | → | Remis anbieten, annehmen, ablehnen; Aufgabe |
| `game.opponent` | ← | Gegner getrennt oder zurück, mit Restfrist |
| `game.over` | ← | Ergebnis und Grund |
| `game.rating` | ← | neue Wertungszahl nach gewerteten Partien |

**Uhr.** Sie läuft ausschließlich auf dem Server und beginnt mit dem ersten Zug von Weiß. Fällt die Zeit eines Spielers und
kann der Gegner nicht mehr mattsetzen, endet die Partie remis.

**Verbindungsabbruch.** Der Client verbindet sich selbständig neu, bei Internetpartien auch nach Neuladen der Seite oder Neustart
des Programms. Der Gegner sieht die Frist: 60 Sekunden mit Uhr
(`RECONNECT_GRACE_SECONDS`), 300 Sekunden ohne Uhr. Danach verliert der getrennte Spieler. Macht jemand in der ersten Minute
nicht den ersten Zug, wird die Partie ohne Wertung abgebrochen.

## Internet

**Matchmaking.** Gepaart wird bei gleicher Bedenkzeit und gleichem Wertungsmodus. Der erlaubte Wertungsabstand beginnt bei 100
und wächst um 20 je Sekunde Wartezeit. Gäste zählen als 1200 und spielen ungewertet.

**Wertung.** Elo je Klasse (Bullet, Blitz, Schnellschach, Klassisch), Startwert 1200, Untergrenze 100, K-Faktor 40 in den ersten
30 Partien, danach 20, ab 2400 Punkten 10.

**Private Partien.** Ein sechsstelliger Code ohne verwechselbare Zeichen gilt eine Stunde. Freunde lassen sich direkt einladen,
wenn sie verbunden sind; eine Einladung verfällt nach 60 Sekunden.

## LAN

Ein Desktop-Client eröffnet die Partie und startet dabei einen kleinen Server auf Port 47624 (ist der belegt, auf einem freien
Port). Er kündigt sie per mDNS als `_chessmaster._tcp` an. Es gibt drei Wege zum Beitritt:

- aus der Liste gefundener Partien,
- mit dem Einladungscode; der Client fragt damit alle gefundenen Hosts,
- mit der angezeigten Adresse, etwa `192.168.1.20:47624`. Das funktioniert auch ohne mDNS, zum Beispiel in Gäste-WLANs.

Internet und Docker sind dafür nicht nötig. Fragt die Windows-Firewall beim ersten Eröffnen nach, muss der Zugriff für private
Netze erlaubt werden.

LAN-Verbindungen sind unverschlüsselt, weil im Heimnetz kein gültiges Zertifikat verfügbar ist.

## Schutz

- Jeder Zug wird auf dem Server gegen `ChessCore` geprüft; Clients können weder Stellung noch Uhr setzen.
- Tokens sind signiert (HS256), gelten 30 Tage und werden beim Start erneuert, Gasttokens 7 Tage.
- Setzt der Betreiber ein Passwort zurück, gelten alle bisherigen Tokens des Kontos nicht mehr, und eine offene Verbindung wird
  getrennt. Eine laufende Partie bleibt für die Frist bis zur Wiederverbindung bestehen.
- Je Verbindung 10 Nachrichten pro Sekunde mit Spielraum für 30, höchstens 8 KiB je Nachricht, Binärdaten beenden die Verbindung.
- Je Adresse 20 Anmeldeversuche und 300 API-Anfragen pro Minute sowie 40 gleichzeitige Verbindungen, einstellbar in `.env`.
- Passwörter werden mit PBKDF2 gespeichert (ASP.NET Identity). Unbekannte Namen und falsche Passwörter ergeben dieselbe Antwort.
