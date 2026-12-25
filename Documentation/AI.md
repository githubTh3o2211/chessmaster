# Künstliche Intelligenz

Das Spiel verwendet Stockfish 19. Auf Windows und Linux läuft es als eigener Prozess, im Browser als WebAssembly
(Stockfish.js 19.0.2, eine kleinere Variante ohne Threads) in einem Web Worker. Beides braucht keinen Server; nach dem Laden der
Seite rechnet auch der Browser lokal.

## Stufen

Jede Stufe besteht aus echten Engine-Grenzen in `Shared/ChessAI/Runtime/Difficulty.cs`. Es endet, was zuerst erreicht ist.

| Stufe | Skill Level | Tiefe | Knoten | Höchstzeit | Streuung | Absichtliche Fehler |
|---|---|---|---|---|---|---|
| Anfänger | 0 | 1 | 400 | 0,3 s | 60 cp | 35 %, bis 500 cp |
| Leicht | 1 | 3 | 3 000 | 0,4 s | 40 cp | 15 %, bis 250 cp |
| Normal | 4 | 6 | 20 000 | 0,6 s | 25 cp | – |
| Fortgeschritten | 9 | 9 | 80 000 | 0,8 s | 18 cp | – |
| Schwer | 14 | 13 | 300 000 | 1,2 s | 12 cp | – |
| Experte | 18 | 18 | 1 500 000 | 2 s | 8 cp | – |
| Meister | 20 | – | – | 3 s | – | – |
| Eigene | 0–20 | 1–24 | – | 1–20 s | 12 cp, bei Skill 20 keine | – |

**Streuung:** Die Engine berechnet mehrere Kandidaten. Züge, die höchstens um den genannten Wert (Hundertstel Bauern)
schlechter sind, gelten als gleichwertig; einer davon wird zufällig gewählt. So verlaufen Partien unterschiedlich.

**Absichtliche Fehler** gibt es nur auf den beiden unteren Stufen, weil Stockfish selbst auf Skill Level 0 für Einsteiger noch zu
stark ist.

Die Knotengrenze hält die Stärke bis „Schwer“ weitgehend unabhängig vom Rechner. Experte und Meister hängen von dessen Tempo ab
und sind im Browser schwächer als auf dem Desktop.

## Analyse

Die Partieanalyse bewertet jede Stellung und ordnet Züge nach dem Verlust an Gewinnwahrscheinlichkeit ein: bester Zug, gut,
ungenau, Fehler, Patzer. Dazu kommen Bewertungskurve, Genauigkeit je Seite und der bessere Zug.

Für Fehler und Patzer versucht `GameAnalyzer.Explain`, den Grund zu benennen: zugelassenes oder verpasstes Matt, eingestellte
Figur, Gabel, verpasster Materialgewinn. Findet es kein bekanntes Muster, nennt es nur den besseren Zug. Tiefere strategische
Erklärungen gibt es nicht.

## Austausch der Engine

`IUciTransport` hat drei Aufgaben: Zeile senden, Zeile empfangen, Ausfall melden. Jede UCI-Engine lässt sich darüber anbinden.
