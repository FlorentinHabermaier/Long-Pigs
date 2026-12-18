# Long Pigs – Testanleitung (Playtest 3, UI 1.0)

## Vor dem ersten Start (einmalig)
- Unity öffnen und warten, bis alles importiert ist.
- Wenn Bilder verzerrt, unscharf oder mit gestreckten Ecken aussehen: bitte mit Screenshot melden.

## UI (liegt in der Szene, wird im Editor bearbeitet)
Die Oberfläche liegt als echtes Unity-Canvas **„LP UI“** in `Assets/Scenes/Game.unity` (Ebenen „Layer Hud“, „Layer Menu“ …),
mit einem Prefab pro Modul in `Assets/03_Prefabs/UI` (HUD, OrderBoard, BuildUI, BuildingPanel, Butch, Menüs …). Die UI wird
**nicht mehr per Code gebaut**; Prefabs und Szene sind die einzige Quelle.
- UI **im Inspector bearbeiten**: Positionen, Größen, Sprites, Texte und Farben in den Prefabs unter `Assets/03_Prefabs/UI`
  ändern. Diese Werte überschreibt das Spiel zur Laufzeit nicht.
- Wenn Bilder verzerrt aussehen oder 9-Slice-Kanten fehlen: **Long Pigs → UI → Reimport UI sprites** (oder
  **Long Pigs → Setup Project (reimport assets)** für Modelle + Sprites).
- Fehlt ein Modul in der Szene, meldet die Konsole „UI module missing from the scene …“: das Prefab aus
  `Assets/03_Prefabs/UI` wieder unter die passende Ebene von „LP UI“ ziehen und die Szene speichern.

## Start
1. Szene `Assets/Scenes/Game.unity` öffnen → **Play**. Boden, Gras, Manager und UI liegen in der Szene, die Gebäude
   sind Prefabs in `Assets/03_Prefabs/Buildings` (Katalog: `Assets/04_Data/Buildings/BuildingCatalog`).
2. Zuerst kommt das **Hauptmenü** (Holz-Hintergrund, „LONG PIGS“, Butch). Dort gibt es NEW GAME, TUTORIAL: ON/OFF, SETTINGS und QUIT.
   Beim allerersten Start steht das Tutorial auf ON.
3. Die Farm ist am Anfang **leer**. Du hast $1.000, 40 Feed und 4 GrowMax.
   Mit dem ersten Pen schickt Corporate 4 Long Pigs gratis.
4. Mit Tutorial führt **Butch** (unten rechts) durch die ersten Schritte, ein pulsierender Ring zeigt, wohin du klicken sollst:
   Pen bauen → Feed Store bauen → Feed kaufen → Harvestry bauen → im Pen HARVEST drücken → Auftrag annehmen → Auftrag verschicken.
   Im Tutorial gibt es nur **einen** Auftragsplatz. Danach sind es zwei, und die 20:00-Uhr beginnt.

## Steuerung
| Taste / Aktion | Wirkung |
|---|---|
| WASD / Pfeile, Ziehen, Mausrad, Home | Kamera bewegen, zoomen, zurück zur Mitte |
| Space | Pause / weiter (schließt auch das Pausenmenü) |
| F1 / F2 / F3, Tab | Tempo 1x / 2x / 3x, Tab schaltet durch (Mac: ggf. fn). Der Play-Knopf oben zeigt das Tempo. |
| Esc / Rechtsklick | Einen Schritt zurück (Platzieren abbrechen, Baumenü / Panel / Menü schließen); wenn nichts offen ist: Pausenmenü |
| H | „How to play“ (Spielkette und Regeln) |
| Q | Baumenü (Hammer links) auf / zu |
| 1 – 6 | Bauen: Pen, Harvestry, Butchery, Feed Store, Conveyor, Dispatchery |
| Shift + Klick | Mehrere platzieren |
| Ziehen / R | Conveyor als Strecke legen / Teil drehen |
| Cmd/Strg + Z | Letzte Platzierung rückgängig (10 s, volle Erstattung) |
| Entf / Backspace | Ausgewähltes Gebäude abreißen (mit Nachfrage) |
| F | Kamera wieder auf das ausgewählte Gebäude |
| V | Alle fertigen Aufträge verschicken |
| B / Shift+B | Pen offen: 1 / 5 Long Pigs kaufen |
| G | Pen offen: fertige Long Pigs zur Harvestry schicken |
| N | Pen offen: füttern (eine Ration Feed pro hungrigem Long Pig, hält 1 Minute) |
| M | Pen offen: GrowMax geben (eine Dosis pro Long Pig) |
| Enter / Klick auf Butch | Nächste Zeile |
| Krise | Antwort mit 1–4 oder Klick auf eine Option |

Ein Klick auf ein Gebäude öffnet sein **Holz-Panel** (mit Pfeil zum Gebäude), die Kamera fährt hin.
Das Panel schließt sich bei Klick daneben, mit Esc oder wenn die Kamera weit wegbewegt wird.
Unter jedem Panel gibt es den Reiter **Demolish**.

## Kette zum Ausprobieren
1. **Pen** bauen → die 4 Gratis-Long-Pigs kommen hungrig an. Sie fressen **nur, wenn du im Pen-Panel FEED drückst** (oder N). Eine Mahlzeit hält 1 Minute, danach hungern sie (Banner „… IS STARVING – FEED IT“). Futter wird nie automatisch gekauft oder verfüttert.
2. **Feed Store** bauen und anklicken → Feed ($5) oder GrowMax ($15) kaufen, je 1x / 5x / 10x.
3. **Harvestry** bauen. Im Pen-Panel **HARVEST** drücken: Long Pigs ab 90 kg gehen zur Harvestry.
   Alternativ einen **Conveyor** vom Pen zur Harvestry legen. Dann gehen sie von selbst, sobald sie 90 kg haben.
   Conveyors gibt es nur von Pen zu Harvestry.
4. Die Harvestry macht **Fresh Cut**, das sofort im Inventar oben rechts landet.
5. **Butchery** bauen und anklicken. Mit Klick auf Mince / Sausage / Steak stellst du Aufträge in die Warteschlange.
   Shift+Klick nimmt 5, Rechtsklick nimmt 1 zurück. Die Kosten sind 2 / 4 / 6 Fresh Cut.
6. **Aufträge** (Klemmbretter oben rechts): mit dem grünen Haken annehmen, mit dem X ablehnen.
   Sobald alle Zahlen grün sind, verschickt der Haken den Auftrag, und erst dann gibt es Geld.
   Ein angenommener Auftrag, der abläuft, kostet eine Strafe.
7. Optional die **Dispatchery**: Sie verschickt fertige Aufträge selbst und verkauft Überschuss zum halben Preis (Sell 1 / Sell 5).
8. **Ende:** Pleite (unter $5, nichts mehr zu verkaufen, nichts in Arbeit und kein Long Pig mehr, das noch Geld werden kann) → **FIRED**.
   Bis 20:00 durchhalten → **PROMOTED**. Danach gibt es TRY AGAIN (sofort neuer Lauf ohne Tutorial) oder MAIN MENU.

## Neue UI 1.0 – worauf achten
- **Bilder:** Sitzen Main_Board, Products_Board, Klemmbretter, Holz-Panel, Pfeil und Butch-Box wie in den Designs (`Docs/UI/design`)?
  Sind die Rahmen-Ecken sauber? Bitte Fenstergröße notieren und zusätzlich 1280x720 und 2560x1440 ausprobieren.
- **Oberer Balken:** Stimmen Geld, Feed und GrowMax? Wackelt die Münze, wenn das Geld nicht reicht, und kommt dann „NOT ENOUGH MONEY“?
  Wechseln Pause / Play / 2x / 3x richtig?
- **Inventar:** Erscheinen „+1“ / „-2“ über Fresh Cut, Mince, Sausage und Steak, wenn sich etwas ändert?
- **Banner:** Wichtige Ereignisse kommen als großes Banner in der Mitte (SHIPPED, ORDER MISSED, OUT OF FEED, A LONG PIG DIED, TARGETS RAISED,
  5 MINUTES LEFT …). Ist ein Banner zu oft oder zu lang zu sehen, oder verdeckt es etwas Wichtiges?
- **Butch:** Kommt er nur bei etwas Neuem und verschwindet danach wieder? Ist der Text lesbar, und kommt man mit Klick / Enter weiter?
- **Tutorial:** Funktioniert jeder Schritt? Zeigt der Ring immer auf das Richtige? Gibt es nur einen Auftragsplatz und danach zwei?
  „Skip tutorial“ im Pausenmenü testen.
- **Baumenü:** Fährt der Hammer aus? Werden Preise rot, wenn das Geld nicht reicht? Ist der Eintrag beim Platzieren hervorgehoben?
- **Panels:** Pen (Klassen-Bilder Starved bis Ill, Buy, Harvest, Feed, GrowMax), Feed Store, Harvestry, Butchery (Warteschlange, Fortschrittsbalken),
  Dispatchery (Auto-ship, Sell), Conveyor. Fährt die Kamera richtig hin? Schließt das Panel beim Klick daneben?
- **Klemmbretter:** Läuft der Annahme-Balken? Werden die Zahlen grün, wenn die Ware da ist? Ist der Haken grau, solange etwas fehlt,
  und kommt dann „MISSING: …“?
- **Krisen:** Erscheinen sie in Butchs Box mit Knöpfen? Ist das Spiel dabei pausiert? Entscheidet „Quality Assurance“ nach Ablauf der Zeit?
- **Pleite:** Absichtlich pleitegehen (alles verbauen, kein Futter). Kommt „YOU'RE BROKE“, dann „FIRED!“ und der End-Screen?
  Kommt die Pleite zu früh oder zu spät?
- **Menüs:** Pausenmenü (Esc) mit Uhrzeit „12:41 / 20:00“, Settings (Lautstärke, UI-Größe 80–120 %, Tastenliste), Main menu mit Nachfrage.
  Funktioniert der Esc-Stapel immer genau einen Schritt?
- **Texte:** Nirgends dürfen Marbles, Processing Plant, Shipping Dock, Fillet, Quartale / Jahreszeiten, Strikes oder Alarm-Log auftauchen.
  Bitte jeden Fund mit Screenshot melden.

## Bekannte offene Punkte
- **Ungetestet:** Die UI 1.0 wurde komplett neu geschrieben und bisher nur offline kompiliert (0 Fehler, 0 Warnungen).
  Unity wurde dabei nie gestartet. Es gab **keinen separaten Review-Durchgang**. Layout-Fehler (Position, Größe, Überlappung) sind also wahrscheinlich.
- **Bilder-Import:** Wenn „Reimport UI sprites“ nicht gelaufen ist, laden die Bilder als Texturen. Sie werden dann zur Laufzeit zu Sprites umgebaut.
  Das funktioniert, aber die Kanten können unscharf sein.
- **Schätzwerte:** Ein paar Werte sind geschätzt und müssen im Playtest justiert werden:
  - 9-Slice-Ränder der Rahmen.
  - Kamera-Zielpunkt der Panels (830, 770) und der Radius, ab dem ein Panel beim Wegbewegen der Kamera schließt (160 px).
  - Größe und Position von Butch.
- **Balance ist neu:**
  - Preise: Fresh Cut 40, Mince 100, Sausage 200, Steak 330.
  - Butchery: 2 / 4 / 6 Fresh Cut, 4 / 7 / 10 s.
  - Strafe für verpasste Aufträge: 20 % (mindestens $10).
  - Startgeld $1.000.
  - Die Pleite-Regel greift erst nach 3 s und ist im Tutorial aus.
- **Feed:** Long Pigs fressen das Feed aus dem Lager selbst. Gekauft wird es aber immer von Hand.
  Wenn das Team „von Hand füttern pro Pen“ meinte, fehlt noch ein Feed-Knopf im Pen-Panel.
- **Run verlassen:** „Main menu“ mitten im Lauf zählt beim nächsten Start als Abbruch (wie früher „Restart“).
- **Tasten:** Die Tastenliste in Settings ist nur zum Lesen. Umbelegen geht in 1.0 nicht.
- **Bänder:** Laufen zwei Bänder in eines zusammen, kann eine Seite dauerhaft leer ausgehen. Ein geschlossener Band-Ring wird nicht als Fehler erkannt.
- **Debug-Bot:** Der alte AutoPlayBot wurde mit der alten UI gelöscht.
- **Füttern per Knopf:** Ist 1 Minute pro Mahlzeit zu stressig oder zu leicht? (Wert `fedDuration` an PenSimulation.)
- **Tasten neu belegen:** Settings → Taste anklicken → neue Taste drücken (Esc bricht ab), RESET KEYS setzt zurück.
- **Hauptmenü mitten im Lauf:** zählt nicht mehr als Kündigung, die Manager-Nummer bleibt gleich.
