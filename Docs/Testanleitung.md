# Long Pigs – Testanleitung (Playtest 2)

## Start
1. Szene `Assets/Scenes/Game.unity` öffnen → **Play**. Alles baut sich per Code auf (Bootstrap).
2. Du startest mit $500, etwas Futter, 1 Gehege mit 4 Bewohnern, 1 Butcher, 1 Feed Store und einem Band-Stück Gehege → Butcher.
3. Marbles und das Tutorial führen dich durch die ersten Schritte. **H** zeigt jederzeit alle Tasten.

## Steuerung
| Taste / Aktion | Wirkung |
|---|---|
| WASD / Pfeile | Kamera |
| Space | Pause / weiter |
| F1 / F2 / F3, Tab | Tempo 1x / 2x / 3x, durchschalten (Mac: ggf. fn) |
| Esc / Rechtsklick | Einen Schritt zurück; wenn nichts offen ist: Pausenmenü |
| 1 – 6 | Bauen: Gehege, Butcher, Plant, Feed Store, **Förderband**, **Dock** |
| Ziehen (mit 5) / R | Band als Strecke legen / Teil drehen |
| Shift + Klick | Mehrere platzieren |
| Entf, Cmd+Z | Abreißen (mit Nachfrage), letzte Platzierung rückgängig (10 s, volle Erstattung) |
| B / Shift+B | Gehege: 1 / 5 Einheiten kaufen |
| G | Gehege: alle fertigen verarbeiten |
| T | Gehege / Plant: Auto an / aus |
| Q / E | Plant: Produkt wechseln (Hack, Filet, Wurst, Auto) |
| X | Plant-Linie / Dock: Überschuss verkaufen an / aus |
| C, N, Shift+N, V | Alles einsammeln, Gehege auffüllen, Futter auffüllen, alle Aufträge beliefern |
| J / L | Zum neuesten Alarm springen / Alarm-Log |
| Krise | Antwort mit 1–4 oder Klick |

Gebäude anklicken öffnet rechts den **Inspektor**. Dort stellst du Futter, Produkt und Auto ein.

## Kette zum Ausprobieren
Gehege →(Band)→ Butcher →(Band)→ Processing Plant →(Band)→ Shipping Dock.
Ein Band, das vom Gebäude weg zeigt, ist dessen **Ausgang**. Ein Band, das hinein zeigt, ist sein **Eingang**.
Die Plant auf **Auto** stellen: Sie produziert dann, was offene Aufträge brauchen.

## Worauf achten (erste ~5 Minuten)
- Ist klar, was als Nächstes zu tun ist? Wo hast du gezögert?
- Lässt sich das Band ohne Erklärung legen? Erkennst du die Richtung?
- Bleiben Alarm-Feed, Marbles, Aufträge und Inspektor überlappungsfrei? Bitte Fenstergröße notieren.
- Meldet „Conveyor jammed“ nur echte Fehler und nicht normalen Rückstau?
- Kommt die Ankündigung „Review in 0:45“ rechtzeitig vor Akt 2?

## Freeze-Fix prüfen
- Mit **F3** auf 3x spielen, bis **zwei Krisen direkt nacheinander** kommen (meist ab Minute 5–8).
- Erwartet:
  - Jede Krise erscheint als Memo mit dem Banner „PAUSED“.
  - Nach der Antwort läuft das Spiel normal weiter.
  - Kamera, Auswahl und Baumenü reagieren wieder.
- Wenn es doch hängt, bitte die Console-Ausgabe kopieren (Zeilen mit `[PauseWatchdog]`, `[CrisisUI]`, `[InputGate]`).

## Bekannte offene Punkte
- **Balance (Stand FIX3):**
  - Akt 3 hat jetzt 115 s Frist (etwa 6 s Luft beim schwersten Auftragspaar), die 2. Plant kostet ab $1000.
  - Gute Spieler werden laut Simulation in 70–75 % der Läufe befördert (Ziel 55–70 %), Einsteiger in ~17 %.
  - Die unabhängige Prüfer-Simulation sieht Einsteiger in Q2 öfter pleite gehen. Bitte darauf achten: Wird das Geld zu Beginn von Q2 knapp?
- **Bänder:** Laufen zwei Bänder in eines zusammen, kann eine Seite dauerhaft leer ausgehen. Ein geschlossener Band-Ring wird nicht als Fehler erkannt.
- **Menüs:**
  - Während einer Krise oder auf dem End-Screen gibt es keinen Weg ins Pausenmenü oder zum Beenden.
  - Nach dem Ändern einer Tastenbelegung zeigen die Hinweise erst nach einem Neustart die neue Taste.
- **Layout:** Bei 21:9 mit 125 % UI-Skalierung kann der Inspektor die Auftragsspalte leicht überdecken.
