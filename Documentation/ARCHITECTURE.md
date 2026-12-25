# Architektur

## Überblick

```
 Unity-Client (Windows, Linux, WebGL)
 ├─ Oberfläche und 3D-Brett        Client/UnityProject/Assets/ChessMaster/Scripts
 └─ gemeinsame Bibliotheken        Shared/  (dieselben Quelltexte wie im Backend)
      │ REST /api      │ WebSocket /ws          │ WebSocket im LAN
      ▼                ▼                        ▼
 ┌─────────── Gateway (Caddy, TLS) ──────┐   LAN-Host im Client eines Spielers
 │ api            multiplayer            │   (derselbe GameHub, ohne Internet)
 │  │                │      matchmaking   │
 │  ├─ PostgreSQL ───┤          │        │
 │  └───────── Redis ┴──────────┘        │
 └───────────────────────────────────────┘
```

| Baustein | Ort | Aufgabe |
|---|---|---|
| ChessCore | `Shared/ChessCore` | Regeln, FEN, PGN, SAN, UCI |
| ChessAI | `Shared/ChessAI` | UCI-Anbindung, Spielstufen, Partieanalyse |
| Protocol | `Shared/Protocol` | Nachrichten zwischen Client und Server |
| GameServer | `Shared/GameServer` | Verbindliche Partien: Uhr, Zugprüfung, Räume, Einladungen, Fristen |
| GameClient | `Shared/GameClient` | Verbindung mit Heartbeat und Wiederverbindung, Abbild einer Serverpartie |
| Lan | `Shared/Lan` | mDNS/DNS-SD und eingebetteter LAN-Host |
| Api | `Backend/Api` | Konten, Profile, Freunde, Ranglisten, Archiv, Verwaltung |
| Multiplayer | `Backend/Multiplayer` | WebSocket-Endpunkt, laufende Partien, Wertung |
| Matchmaking | `Backend/Matchmaking` | Paarungen aus der Warteschlange |
| Data | `Backend/Data` | Datenmodell, Migrationen, Tokens, gemeinsame Einrichtung |

## Leitlinien

**Eine Quelle für Regeln.** Client, Server, KI-Anbindung und LAN-Host verwenden `ChessCore`. Die Oberfläche fragt nur nach
legalen Zügen und zeigt fertige `MoveRecord`s an; `BoardView` enthält keine Schachregeln.

**Der Server entscheidet.** Der Client zeigt eigene Züge sofort an, verbindlich ist die Antwort des Servers. Jeder Zug nennt
die Halbzugnummer, auf der er aufsetzt. Doppelte, verspätete und gleichzeitige Züge werden dadurch erkannt und abgelehnt;
der Client erhält danach den vollständigen Stand.

**Internet und LAN sind derselbe Code.** `GameHub` kennt weder ASP.NET noch die Datenbank. Der Internet-Dienst bindet ihn über
`IHubBackend` an Redis und PostgreSQL, der LAN-Host an eine kleine Implementierung ohne Speicherung.

## Entscheidungen

| Entscheidung | Grund |
|---|---|
| Eigene Regel-Engine statt Bibliothek | Gera.Chess unterstützt nur .NET 6/8 und lässt sich in Unity nicht laden, ChessDotNet wird nicht mehr gepflegt. Gera.Chess dient im Test als unabhängige Referenz, dazu kommen Perft-Zahlen. |
| Bibliotheken als `netstandard2.1`, C# 9 | Gemeinsamer Nenner von Unity 6 und .NET 10. Unity bindet die Ordner als lokale Pakete ein, es gibt keine kopierten DLLs. |
| Mono auf dem Desktop, IL2CPP im Browser | Stockfish läuft als eigener Prozess; `System.Diagnostics.Process` gibt es unter IL2CPP nicht. |
| Stockfish als getrenntes Programm | Klare Trennung zur GPLv3, Abstürze der Engine reißen das Spiel nicht mit. |
| JSON über WebSocket | In Browser, Mono und .NET ohne Zusatzbibliothek verfügbar und gut zu prüfen. Eine Partie überträgt nur wenige kleine Nachrichten je Zug. |
| Eigene mDNS-Implementierung | Kein gepflegtes Paket für Unitys Mono; benötigt wird nur ein kleiner Teil von DNS-SD. Gegen die unabhängige Python-Bibliothek `zeroconf` geprüft. |
| Warteschlange in Redis, Partien im Speicher | Matchmaking ist zustandslos und darf jederzeit neu starten. Laufende Partien werden spätestens eine Sekunde nach jedem Zug in PostgreSQL gesichert, der Uhrenstand zusätzlich alle zehn Sekunden und beim Herunterfahren. Nach einem Neustart geht die Partie weiter; die Ausfallzeit kostet keine Bedenkzeit. |
| Prozedural erzeugte Figuren und Klänge | Reproduzierbar, ohne Lizenzfragen, wenige Polygone. Holz, Licht und Schriften stammen aus CC0- und OFL-Quellen, siehe `Tools/fetch-art.py`. |
| Unity-Inhalte per Skript | `ProjectSetup` erzeugt Szene, Materialien, Themen und Renderpipelines. Änderungen sind im Quelltext nachvollziehbar. |

## Daten

PostgreSQL: `Users`, `Ratings` (je Konto und Bedenkzeitklasse), `Games` (abgeschlossene Partien), `LiveGames` (Zwischenstände),
`Friendships`. Gäste haben keinen Datenbankeintrag; ihre Kennung steckt im Token.

Redis enthält nur Vergängliches: Warteschlange, Paarungen, Anwesenheit, Kennzahlen, Aufträge zum Trennen.

Lokal speichert der Client Einstellungen und Partien als JSON: auf dem Desktop in `UserData` neben dem Programm, im Browser in
IndexedDB.

**Anmeldung widerrufen.** Tokens werden nicht gespeichert. Jedes Konto-Token nennt den Stand von `Users.TokenVersion` bei seiner
Ausstellung; das Zurücksetzen des Passworts zählt den Wert hoch. Die API vergleicht ihn bei jeder angemeldeten Anfrage, der
Multiplayer-Dienst beim Verbindungsaufbau. Tokens ohne diese Angabe stammen aus älteren Versionen und zählen als 0.
An denselben Stellen werden gesperrte und gelöschte Konten abgewiesen.

**Start und Abbruch.** Der Multiplayer-Dienst wartet beim Start, bis Datenbank und Redis antworten. Unbehandelte Fehler beenden einen
Dienst mit der Zeile `Abbruch: …` und Code 1 (`Hosting.ReportFatalErrors`), damit kein Speicherabbild mit Geheimnissen entsteht.

## Grenzen

- **Browser und LAN:** Browser dürfen weder mDNS verwenden noch Verbindungen annehmen. Im Browser ist LAN deshalb nur als Beitritt
  über eine Adresse möglich, und nur wenn die Seite über `http://` geladen wurde.
- **Ein Multiplayer-Dienst:** Laufende Partien liegen im Speicher einer Instanz. Mehrere Instanzen bräuchten eine Zuordnung von
  Spielern zu Instanzen.
- **Remis:** Dreifache Stellungswiederholung und 50-Züge-Regel beenden die Partie automatisch, ohne Antrag.
- **Profilbilder:** Auswahl aus zwölf Figuren, kein Hochladen. Das erspart Speicherung und Moderation fremder Bilder.
- **Betrug:** Der Server verhindert ungültige Züge und Zeitmanipulation. Er erkennt nicht, ob jemand nebenbei eine Engine fragt.
- **Konten:** Es gibt keine E-Mail-Adressen. Ein vergessenes Passwort kann deshalb nur der Betreiber in der Verwaltung zurücksetzen,
  und Spieler können ihr Passwort nicht selbst ändern.
