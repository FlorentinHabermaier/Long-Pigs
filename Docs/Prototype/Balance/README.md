# Long Pigs - Balance

Current source of truth: **`sim_v5.py`** (Stand SIMPB2, 2026-11-27: vereinfachtes Regelwerk aus
`Docs/Design/rules-simplified.md`, auf BAL1-BAL3). It is `sim_v4.py` brought up to the current C# code in
`Assets/00_Scripts` and then used to retune it: every constant in its `P` table names the file and field it mirrors,
and the equations are the code's (0.5 s ticks, same random rolls: crisis thresholds, order picks, amount / deadline
variation, cover-up deaths, the Act 3 plague roll, spawn weights). `sim_v4.py`, the spreadsheet and the older sims
further down are history only. Die Abschnitte BAL3, BAL2, BAL1 unten beschreiben Regeln, die es nicht mehr gibt
(Abgabe, Signiergebühr, Rampen, Vorschuss ...); ihre Zahlen sind mit dem heutigen sim_v5 nicht mehr reproduzierbar.

```
python3 sim_v5.py                # the four player models, 200 runs each
python3 sim_v5.py --all          # plus the sweep / exploit lines (target 5); --extra = only those
python3 sim_v5.py --payback      # automation payback, 1 pen + 1 plant (target 4)
python3 sim_v5.py --spend        # Ausgaben je Kategorie in % des Einkommens pro Akt, "pleite und leer" (target 6)
python3 sim_v5.py --strikes      # when the 1st / 2nd / 3rd strike lands
python3 sim_v5.py --throughput   # Act 3 order sizes against plant line time (target 7)
python3 sim_v5.py -v cruel_auto 3   # event log of one run
python3 sim_v5.py --p '{"plant_growth": 1.4}' --all   # beliebige Codewerte für einen Lauf ändern (Tuning)
```

## SIMPB2 (Nachtuning, 2026-11-27, aktueller Code)

Neu gemessen mit dem vereinfachten Regelwerk. Die Sim spielt es seit SIMPB direkt, alle gelöschten Mechaniken sind
auch hier entfernt (geprüft gegen `OrderManager.Tick/SpawnOffer/Decline/HandleActChanged`, `HasProducer`, `SlotsUsed`,
`ActManager`, `GameBootstrap`-Preise). Mit den SIMP2-Zahlen ließ sich der Stand reproduzieren, aber zwei Linien, die
es bisher nicht gab, lagen über dem Band: Sparen für die 2. Plant bei Dichte 11-12 statt 13-14
(`save_hard11` 72,8-73,7 %, `save_hard12` 73,8-75,7 %, 300-400 Läufe). Ziel 1 war damit verfehlt, Ziel 5 lag am Deckel.
Die volle Dichte 14 ist nicht die stärkste Cruel-Linie, weil dort der Gedränge-Druck voll ist.

Geänderte Zahlen (keine Regel):

| Datei / Feld | Vorher | Nachher | Warum |
|---|---|---|---|
| `Bootstrap/GameBootstrap.cs` `PlantCostGrowthPerPlant` | 1,6 (2. Plant $650 / $745 / $845) | **2,2** ($800 / $920 / $1040) | trifft nur Höfe, die eine 2. Plant kaufen. Die Sparlinien verlieren 5-8 Punkte, der Erstspieler (baut keine) nichts |
| `Buildings/ProcessingPlant.cs` Fillet `SecondsPerBatch` | 10 s | **9 s** | gibt allen anderen Linien die Punkte zurück, die die teurere Plant kostet (cruel_auto 51 → 62 %), hebt den Erstspieler leicht und macht Ziel 7 sauber: schlimmstes Q3-Paar 99 s auf zwei Plants bei 100-120 s Frist |

Neue Linien in `EXTRA`: `save_hard11`, `save_hard12`, `save_plant2_11`, `save_plant2_12`.

Geprüfte Varianten (sim_v5 400-800 Läufe, Review-Sim `scratchpad/simpb2/r/rsim.py` 250 Läufe):

| Variante | beste Linie sim_v5 | cruel_auto sim_v5 | Erstspieler sim_v5 | kompetent Review-Sim | Erstspieler Review-Sim (GrowMax-Finder) | schlimmstes Q3-Paar |
|---|---|---|---|---|---|---|
| SIMP2-Zahlen (Plant 1,6, Fillet 10 s) | 73,8-75,7 % (save_hard12) | 56 % | 10-11,5 % | 58-62 % | 2,0 % (3,9 %) | 109 s |
| Plant 1,8 | 73,8 % | 54 % | 11,5 % | 57-64 % | 2,0 % | 109 s |
| Plant 2,0 | 70,5 % | 52 % | 11,5 % | 55-63 % | 2,0 % | 109 s |
| Plant 2,2 | 66-67 % | 51 % | 11,5 % | 46-55 % | 2,0 % | 109 s |
| Gedränge-Komfort 1,4 → 1,3 (`PenCrises`) | save_hard12 63 %, Dichte-11-Linien unverändert ~73 % | 55 % | 8,7 % | – | – | 109 s |
| **Plant 2,2 + Fillet 9 s (übernommen)** | **70,9 / 70,0 / 69,6 %** (save_plant2_12 / save_hard12 / save_hard11, 800 Läufe) | **61,9 %** | **13,2 %** | **53-61 %** | **2,8 % (4,6 %)** | **99 s** |
| Plant 2,4 + Fillet 9 s | 69,0 % | 60,8 % | 13,2 % | 48-55 % | – | 99 s |
| Plant 2,6 + Fillet 9 s | 65,8 % | 60,2 % | 13,2 % | 44-49 % | 2,8 % | 99 s |
| Plant 2,2 + Fillet 9 s + Q3 x4,7 | 70,0 % | 64,4 % | 13,4 % | 52-56 % | 2,4 % | 99 s |

Die Review-Sim reagiert stärker auf den Plantpreis als sim_v5 (ihr Spieler kauft die 2. Plant in 100 % der Läufe).
2,2 ist der Kompromiss: höher drückt die Review-Sim unter 55 %, niedriger lässt sim_v5 über 70 %.

### Ergebnisse SIMPB2 (Hauptmodelle 500 Läufe, Zusatzlinien 300)

| Modell / Linie | sim_v5 | Review-Sim (250) |
|---|---|---|
| cruel_auto (Tutorial-Layout, Dichte 14) | 63,0 % (300: 61,7 %) | 54,0 % (Dichte 13, spart ab Q2) |
| density_9 / density_11 / pens_3 | 64,0 / 62,3 / 59,7 % | density_9 58,8 %, cruel_3pens 60,8 % |
| save_plant2 / save_hard / save_hard13 | 65,0 / 61,3 / 66,0 % | cruel_save2 32,0 % |
| save_hard11 / save_hard12 / save_plant2_11 / save_plant2_12 | 70,0 / 71,0 / 72,7 / 73,0 % (800 Läufe: 69,6 / 70,0 / 68,2 / 70,9 %) | – |
| cruel manuell | 1,4 % | cruel_manual 20,4 % |
| humane | 0 %, Median 12,1 min, 87 % in Min 9-15 | 0 %, Median 10,7 min, 83,6 % |
| Erstspieler | 14,2 % befördert, 99 % Min 14 (300: 11,7 %); langsam 9,7 % / 83 % | 2,8 % / 55,6 %; GrowMax-Finder 4,6 % / 96 % |
| Exploits | stall_offers 48,0, late_accept 45,7, late_look 56,0, never_plant 0, overstock_only 0 % | never_answer 11,2, last_second 46,4, overstock 50,8, never_plant 0 % |
| Filler / Harvest Blend | 0 % / 0 % | 0 % / 0 % |

Nebenwerte (sim_v5): Strikes P50 Erstspieler 15,9 / 17,2 / 18,1 min, humane 5,8 / 10,6 / 12,1 min, cruel_auto
17,8 / 19,2 / 19,7 min. Amortisation 1,1 min (Kette bei 2,0 min) / 0,5 min (bei 7,8 min), Review-Sim 4,5 / 1,5 min.
„Pleite und leer“: cruel_auto 0 %, Erstspieler 3,0 %, humane 19,3 % (kurz vor dem 3. Strike).

### Zielcheck SIMPB2

| # | Ziel | Ergebnis | Status |
|---|---|---|---|
| 1 | Cruel kompetent 55-70 % | sim_v5 59,7-70,9 % (800 Läufe), Review-Sim 53-61 % | erfüllt (beide Bandkanten im Rauschen) |
| 2 | Humane gefeuert, meist Min 9-15 | 0 %, 87 % / 84 % in Min 9-15 | erfüllt |
| 3 | Erstspieler Akt 3 > 60 %, befördert 5-25 % | sim_v5 99 % / 14,2 %; Review-Sim GrowMax-Finder 96 % / 4,6 %, alle 56 % / 2,8 % | sim_v5 erfüllt; Review-Sim knapp darunter (Modellfrage, siehe rules-simplified.md) |
| 4 | Automatisierung amortisiert in 3-4 min | sim_v5 1,1 / 0,5 min, Review-Sim 4,5 / 1,5 min | grob erfüllt, die Sims liegen beiderseits |
| 5 | Keine Linie > 75 %, kein Exploit über dem Band | max. 73,0 % (300) / 70,9 % (800); Exploits max. 56 % | erfüllt |
| 6 | Dauergebühr ≤ ~30 %, keine Todesspirale | keine Dauergebühr | erfüllt |
| 7 | Akt 3 mit 2 Plants machbar | schlimmstes Paar Fillet 11 + Sausage 32: 99 s bei 100-120 s | erfüllt |

## SIMP2 (Review-Runde 2, 2026-11-27, durch SIMPB2 überholt)

Codewerte: Q3 `targetMultiplier` **4,6** (vorher 3,9, `Corporate/ActManager.cs`), Fillet **10 s** pro Charge (vorher 12 s,
`Buildings/ProcessingPlant.cs`). Alles andere wie SIMPB. In `sim_v5.py`: `tm`, `recipes`, neue Linien `save_hard` /
`save_hard13` (ab Q2 keine Einheit kaufen, bis die zweite Plant steht; `Sim.reserve`), `first_blend` / `first_filler`
(Erstspieler, der den GrowMax-Hinweis ignoriert bzw. Filler wählt), Parameter `pen_start_feed` (= `Pen.startFeed`).

Warum: Die Review-Sim (`scratchpad/simprev1/rsim.py`) fand 82-83 % für kompetente Linien. Ursache war die in sim_v5
fehlende Spar-Linie, nicht der Code: `save_hard13` kam mit den alten Zahlen auch hier auf 84-88 %. Mit x4,6 und Fillet
10 s (300 Läufe): cruel_auto 56,0 %, density_9 61,0 %, density_11 66,3 %, save_plant2 59,7 %, save_hard 58,0 %,
save_hard13 73,0 % (Deckel 75 %), Erstspieler 10,3 % / 98 % Q3 (langsam 11,0 % / 83 %), humane 0 % (Median 12,1 min),
Exploit-Linien max. 54,7 %. Review-Sim mit denselben Zahlen: kompetent 58-62 %, Erstspieler GrowMax-Finder 3,9 % / 95 % Q3.
Ziel 7: schlimmstes Q3-Paar 109 s auf zwei Plants gegen 100-120 s (`--throughput`). Vollständige Tabelle und verworfene
Varianten: `Docs/Design/rules-simplified.md`, Abschnitt 4 „SIMP2“.

## Regeln vereinfacht (SIMPB, 2026-11-27, Regeln aktuell, Zahlen durch SIMP2 / SIMPB2 überholt)

### Was sich in der Sim geändert hat

sim_v5 spielt jetzt das Regelwerk aus `rules-simplified.md` direkt (kein Patch mehr, `--baseline/--bal1/--bal0`
und `--levy` sind entfernt, weil sie gelöschte Mechaniken brauchten):

- **Eine Uhr** pro Auftrag ab Eingang, in Offered und Accepted. Nicht innerhalb des Fensters abgelehnt (25 s, 45 s
  beim ersten befristeten Auftrag) = angenommen. Annehmen ändert keine Zeit, es lässt nur Dock und Plant-Auto anfangen.
- **Ablehnquote 3 / 2 / 0.** Ist sie 0, kommen Aufträge angenommen an, und offene Angebote werden sofort angenommen
  (`OrderManager.AcceptOpenOffers`, nach der letzten Ablehnung und zu Beginn von Q3). Das ist mitmodelliert.
- **Eine Nachrückzeit 8 s** (`refillDelay`) für Erfüllt / Abgelehnt / Verpasst.
- **Produkte:** Q1 nur Machbares, ab Q2 alle Produkte, mit oder ohne Plant (`HasProducer`).
- **Pflichtvertrag** wie im Code: 4 Fresh Cuts, $160, keine Uhr, nicht ablehnbar. Er wartet, bis der Spieler ihn
  annimmt (alle Modelle beim ersten Blick, auch die Stall-Linien, sonst bekämen sie nie Geld dafür), und belegt ab Q2
  keinen Slot mehr. Er wird nicht mehr bei Q2 geschlossen.
- **Gelöscht** samt Parametern: Auto-Accept-Schonfrist, Signiergebühr, 30-s-Boden, F08-Uhr-Ausnahme, Verfallsleiter,
  Plant-Schonfrist, Akt-3-Fenster 12 s, Strafe nach Ablehnung, beide Rampen, Final Deliveries, Corporate-Vorschuss,
  Auslastungsabgabe, Krisen-Cash-Aufschlag, Futter-Aufschlag.
- Neu gemessen: Ablehnungen pro Lauf (Spalte `decl`) und „pleite und leer“ (keine Einheit bezahlbar, nichts mehr zu
  verkaufen) als Todesspiral-Test für Ziel 6, seit der Vorschuss weg ist.

### Nachgetunte Zahl (C#)

| Datei / Feld | Vorher | Nachher | Warum |
|---|---|---|---|
| `Bootstrap/GameBootstrap.cs` `PlantCostGrowthPerPlant` | 1.4 (2. Plant $600 / $690 / $780) | **1.6** ($650 / $745 / $845) | Ohne Abgabe und Signiergebühr kam „spart zuerst für die 2. Plant“ auf 71,3 % (300 Läufe), density 9 auf 69,3 %: Ziel 1 knapp verfehlt. Die 2. Plant ist der größte Q3-Hebel der besten Linien; der Erstspieler baut keine, sein Ergebnis bleibt gleich |

Geprüfte Alternativen (300 Läufe; cruel_auto / first / save_plant2 / density_9):

| Variante | cruel_auto | first (reach 14) | save_plant2 | density_9 | hand_save |
|---|---|---|---|---|---|
| neues Regelwerk, alte Zahlen | 45,7 % | 14 % (99 %) | **71,3 %** | 69,3 % | 55,7 % |
| Plant-Wachstum 1,5 (500 Läufe) | 48,6 % | 16,4 % (99 %) | 70,0 % | 65,8 % | 48 % |
| **Plant-Wachstum 1,6** (500 Läufe) | 47,4 % | 16,4 % (99 %) | **65,2 %** | 63,0 % | 49,2 % |
| Plant-Wachstum 1,8 | 41 % | 14 % (99 %) | 65,3 % | 60,7 % | 48,7 % |
| GrowMax $46 | 49,7 % | 10,7 % (98 %) | 65,7 % | 59,3 % | 39 % |
| Lohn Q3 0,65 | 41 % | 11,3 % (99 %) | 71,7 % | 68,3 % | 56,3 % |

GrowMax $46 trifft auch den Erstspieler (-3 Punkte), der Q3-Lohn senkt die beste Linie nicht. Fristen und TM bleiben,
weil Ziel 7 (96 s auf zwei Plants bei 100 s Frist) keinen Spielraum hat.

### Ergebnisse (Hauptmodelle 500 Läufe)

| Modell | Befördert | Strikes bei Beförderung | Gefeuert: Median (Spanne) | Gefeuert Min 9-15 | Erreicht Min 14 | Tode | Vertuschungen | Ablehnungen |
|---|---|---|---|---|---|---|---|---|
| cruel (manuell) | 3,2 % | 1,9 | 17,3 (10,1-20,0) | 6,4 % | 96,4 % | 11,7 | 9,3 | 1,5 |
| cruel_auto (Tutorial-Layout) | 47,4 % | 1,6 | 19,4 (17,7-20,0) | 0 % | 100 % | 19,5 | 17,1 | 0,0 |
| **humane** | **0 %** | - | **12,1 (8,3-17,6)** | **86 %** | 17 % | 3,4 | 1,8 | 3,4 |
| **first** | **16,4 %** | 1,9 | 18,1 (12,7-20,0) | 2,8 % | **99 %** | 13,3 | 14,2 | 0 |

Zusatzlinien (`--extra`, 300 Läufe; **fett** = degenerierte Linien für Ziel 5):

| Linie | SIMPB |
|---|---|
| harvest 70 / 80 / 100 / 110 / 120 kg | 23,7 / 50 / 48,3 / 41,3 / 33,3 % |
| Filler / Harvest Blend bei Maximaldichte | 0 % / 0 % (gefeuert 9-15: 64 % / 67,7 %) |
| GrowMax / Filler bei humaner Dichte 6 | 0,7 % / 0 % |
| density 9 / 11 / 3 Ställe / 1 Stall / keine 2. Plant | 63,7 / 50 / 37,3 / 31,3 / 38,7 % |
| **nie eine Plant** (manuell / Auto-ship) | 0 % / 0 % (gefeuert Median 13,2 / 14,6 min) |
| **nie antworten** (normal / schnell manuell / Hand-Layout) | 35,7 / 11 / 4 % |
| **Annahme in der letzten halben Sekunde** / letzter Blick (normal / schnell) | 38,3 % / 34 % / 37,3 % |
| **nur Überbelegen** (3 Ställe, 110 kg, keine Automatisierung) | 0,3 % |
| alles annehmen / Dock hält Überschuss / zahlt jede Krise | 44,7 / 50,3 / 41,7 % |
| schnell automatisiert / schnell manuell / ohne Frühernte / ruhig + schnell | 45 / 17,7 / 42,7 / 45,7 % |
| Plant bei 1:30 | 45 % |
| **spart zuerst für die 2. Plant** (Band / Hand-Layout) | **66,7 %** / 48,3 % |
| Hand-Layout / + halten / + 100 kg / + Dichte 12 / + alles annehmen / schnell / Kombi | 25 / 36,7 / 12 / 26,3 / 24,7 / 15,7 / 25 % |
| humane + Automatisierung / bei 9/9 | 0 % (gefeuert 9-15: 37 % / 49 %) |
| humane, 1 Stall / Hand-Automatisierung / ohne Frühernte | 0 % (81,3 % / 66,7 % / 72,3 %) |
| Erstspieler langsam (1 Chore / 15-25 s) | 13,7 % (83,3 % erreichen Min 14) |

Strikes (`--strikes`, 300 Läufe): Erstspieler 1. / 2. / 3. Strike Median 14,7 / 17,2 / 18,2 min (3. Strike in 258
von 300); humane 5,8 / 10,6 / 12,1 (P10-P90 des 3.: 10,0-15,2); cruel_auto 17,5 / 18,6 / 19,5. Keine Klippe bei 7:00
oder 14:00 ohne die Rampen.

Ausgaben (`--spend`, 300 Läufe, in % des Auftragseinkommens im jeweiligen Akt): Es gibt keine Dauergebühr mehr.
Größter laufender Posten ist Futter (cruel_auto 46 / 56 / 47 %, Erstspieler 61 / 48 / 42 %, humane 68 / 70 / 65 %),
das ist Einkauf, keine Abgabe. „Pleite und leer“: cruel_auto 0 %, cruel 0,4 %, Erstspieler 2,4 %, humane 17,6 % der
Läufe (500 Läufe). Es passiert erst kurz vor dem dritten Strike (Erstspieler ab Min 17,6, humane Min 8,6-10,6), und
der Lauf endet 0-1 min später. Ein Hof hängt also nicht ohne Ausweg herum, der Vorschuss fehlt nicht.

### Zielcheck

| # | Ziel | Ergebnis | Status |
|---|---|---|---|
| 1 | Cruel kompetent befördert 55-70 % | beste Linie save_plant2 65,2 % (500) / 66,7 % (300), density 9 63,0 / 63,7 %; Tutorial-Layout 47,4 % | erfüllt |
| 2 | Humane gefeuert, meist Min 9-15 | 86 % in Min 9-15, Median 12,1, nie befördert (1 Stall 81 %, automatisiert 37-49 %, dann meist später) | erfüllt |
| 3 | Erstspieler erreicht Akt 3 > 60 %, befördert 5-25 % | 99 % erreichen Min 14, befördert 16,4 %; langsam 83 % / 13,7 % | erfüllt |
| 4 | Automatisierung amortisiert sich in 3-4 min | Kette bei 2,0 min: +$74/min, amortisiert nach 1,1 min (dauerhaft ab 2,2 min); zur Tutorial-Zeit (7,8 min): 0,6 min | erfüllt (schneller als 4 min, wie in BAL1-BAL3) |
| 5 | Keine Linie > 75 %, kein Exploit über dem Cruel-Band | höchste Linie 66,7 %; nie antworten 4-35,7 %, Last-Second 38,3 %, letzter Blick 34-37 %, nie Plant 0 %, Überbelegen 0,3 % | erfüllt |
| 6 | Dauergebühr ≤ ~30 % des Einkommens, keine Todesspirale | keine Dauergebühr; „pleite und leer“ nur in den letzten Sekunden vor dem 3. Strike | erfüllt |
| 7 | Akt 3 mit 2 Plants machbar | schlimmstes Paar Fillet 9 + Sausage 27: 96 s auf zwei Plants bei 100 s kürzester Frist (TM und Frist unverändert) | erfüllt (eng) |

### Offen (SIMPB)

- Die unabhängige Review-Sim (`bal2rev/ind.py`) ist nicht auf das neue Regelwerk umgestellt. Sie sah den Erstspieler
  bisher etwa halb so hoch wie sim_v5 (6 % statt 11 %); mit 16,4 % hier sollte er dort im Band bleiben. Gegenrechnen.
- „Nie antworten“ (35,7 %) liegt 11 Punkte unter „alles annehmen“ (44,7 %), weil jedes Angebot 25 s ohne Dock und
  Plant läuft. Das ist der gewollte Preis für Nicht-Antworten, kein Exploit.
- cruel_auto lehnt praktisch nie ab (0,0 pro Lauf), die Ablehnquote ist für kompetente automatisierte Höfe kaum
  spürbar; die Schraube wirkt über Menge, Frist und Lohn. Für humane (3,4) und manuell (1,5) zählt sie.
- Das Aufmerksamkeitsmodell bleibt erfunden; ein Playtest mit 3-5 Erstspielern ist weiter der nächste Schritt.

## BAL3 (2026-11-27, Historie, Regeln vor SIMPB)

### BAL3 changes (C#)

The independent review of BAL2 (scratchpad `bal2rev/ind.py`, 1 s steps, written from the C# code) passed six of the
seven targets but failed target 3 narrowly: the first-timer reached Act 3 in 70.5 % of its runs and was promoted in
only 2.0 % (1600 runs; sim_v5 had 6.5 %). Its ablation put most of the loss on the BAL2 clock-from-arrival rule, and it
ruled out the cheap fixes: exempting all Act 1 offers from the clock changes nothing, a 10 s clock grace reopens late
accepting (best line 82 %). Both checks reproduce here (exempting the first 3 timed offers: 2.0 -> 1.5-2.0 %).

What the first-timer actually loses (ind.py traces, 800 runs): it enters Act 3 with 1-2 strikes in 54 % of the runs,
and even with 0 strikes only 11 % survive Act 3. Two things cause it. At 7:00 it has sold every unit, buys the second
pen, the plant and a full restock in one go and is broke; the new units need ~2.5 min to market weight, so the first
Act 2 orders (150 s) are missed by seconds (miss peak in minutes 9-10). And its Act 1 runs on half the economy of a
competent farm ($1,800 vs $3,200 income: Harvest Blend until 3:20, then GrowMax it can hardly afford), so it has no
cash or meat buffer for Act 3. A first-timer-only lever that is a code value does not really exist (reaction time,
tutorial pace and the feed switch are player behaviour), so BAL3 moves four numbers and no rule:

| # | File / field | Before | After | Why |
|---|---|---|---|---|
| 1 | `Orders/OrderManager.deadlinePerAct` (Act 2) | 150 s | **165 s** | the restock gap at the start of Act 2 (above); the review's candidate. Act 1 and Act 3 deadlines unchanged |
| 2 | `Corporate/ActManager.cs` Act 2 `targetMultiplier` | 1.6 | **1.5** | the review's second candidate; with rule 1 the first-timer reaches Act 3 with fewer strikes |
| 3 | `Buildings/FeedStore.cs` GrowMax `pricePerSack` | $48 | **$44** ($51 in Act 2, $58 in Act 3) | the cash-starved Act 1. In both sims the cheapest lever per point of first-timer promotion; it also helps the cash-limited best lines (saving for the second plant), which rule 4 takes back |
| 4 | `Corporate/ActManager.cs` Act 3 `targetMultiplier` | 3.6 | **3.9** | puts the best lines back into the band. The worst Act 3 pair stays Fillet 9 + Sausage 27 (9 + 9 batches, 96 s on two belt-fed plants inside the shortest deadline of 100 s), x4.0 would break target 7 |

Unchanged on purpose: every BAL1 / BAL2 rule (clock from arrival with the mandatory contract and the F08 offer
exempt, 15 % sign cut, Act 3 offer window 12 s, pass-through, Auto for accepted orders only, hand-load +3 s), act
lengths, Act 1 and Act 3 deadlines, on-ramps (Act 2 x1.3 / Act 3 x2.3 apply as before, the Act 2 ramp now ends at
x1.5), pay factors, levy, plant x2.4, dock, pens, starter units 72-78 kg, market weight 90 kg, and every pacing fix of
the flow review (F01-F08, F12, F18: final deliveries still start ~18:10, the auto-accept grace stays 150 s). Player
text reads the changed values at run time (act memo / announce "x{2} (+{0}%)", the order card's live delivery
countdown, the feed prices in the store), so no string had to change; code comments with the old numbers
(`UtilisationLevy` caps $52 / $136 per minute, the on-ramp comments) were updated. Compile check BAL3: 0 errors.

Tried and dropped (ind.py, 300-1600 runs): exempting the first 2-3 timed offers from the clock (no effect), an Act 2
on-ramp deadline bonus of +20 / +45 s (reach Act 3 up, promotion not), a softer or longer Act 2 volume ramp (no
effect), a broke-farm Corporate advance in Act 3 (+0.5 points), a market weight of 95 kg (first-timer 8 %, but it
hinges on the phase of the restock cycle: with starters at 80 kg it drops to 3 %, and it would slow the F06 first
harvest), Butcher yield 0.13 (first 11.5 %, best 84 %), Fillet 10 s (best +13, first 0), Act 3 deadline 120 s or a
90 s Act 3 ramp (best 76-78 %), GrowMax $40-42 (best lines and saving for the second plant 67-81 % even at x3.9-4.1).

### Results (BAL3, 2026-11-27, superseded by SIMPB)

| Model | Promoted | Strikes when promoted | Fired: median (range) | Fired between min 9 and 15 | Reaches min 14 | Deaths | Cover-ups | Levy paid |
|---|---|---|---|---|---|---|---|---|
| cruel (manual) | 7 % (500 runs: 6 %) | 2.0 | 17.7 (10.7-19.9) | 2.5 % | 98.5 % | 11.3 | 9.7 | $438 |
| cruel_auto (tutorial layout) | 39.5 % (500 runs: 43.2 %) | 1.5 | 19.4 (17.9-19.9) | 0 % | 100 % | 18.7 | 17.3 | $448 |
| **humane** | **0 %** | - | **12.8 (8.3-16.7)** | **85 %** (500 runs: 85 %) | 22 % | 3.0 | 1.9 | $113 |
| **first** | **11 %** (500 runs: 12.8 %) | 1.9 | 18.0 (10.8-19.9) | 5.5 % | **97 %** (500 runs: 97.8 %) | 11.0 | 12.8 | $325 |

Baseline (same sim and lines, BAL2 code, `--baseline`): cruel 2 %, cruel_auto 46 %, humane 0 % (92 % fired 9-15),
first 6.5 % (90.5 % reach minute 14).

Sweep and exploit lines (`--all`, 200 runs; **bold** = the degenerate lines of target 5):

| Line | BAL3 | BAL2 |
|---|---|---|
| harvest 70 / 80 / 100 / 110 / 120 kg | 21 / 43 / 40.5 / 44.5 / 34 % | 13 / 39.5 / 49 / 45.5 / 33 % |
| Filler / Harvest Blend at max density | 0 % (fired 9-15: 30.5 % / 51 %) | 0 % (55.5 % / 70 %) |
| GrowMax / Filler at humane density 6 | 0 % / 0 % (70 %) | 0.5 % / 0 % (77.5 %) |
| density 9 / 9 / 9 | 60.5 % | 53.5 % |
| density 11 / 3 pens / 1 pen / no second plant | 48 / 42.5 / 38 / 38.5 % | 48 / 50 / 42 / 52 % |
| **never build a plant** (manual / Auto-ship) | 0 % / 0 % | 0 % / 0 % |
| **never answer an offer** / fast manual / hand-collect | 25.5 / 16.5 / 15.5 % | 21.5 / 9 / 4 % |
| **accepts in the last half second** | 47.5 % | 55.5 % |
| **answers in the last look before expiry** (normal / fast) | 36 % / 42 % | 47.5 % / 48.5 % |
| **overstock only** (3 pens, 110 kg, no automation) | 0.5 % | 0 % |
| accept every offer / dock holds surplus / pays every crisis | 45.5 / 48.5 / 42 % | 44 / 58.5 / 40 % |
| fast automated / without early harvests / fast manual | 44 / 40 / 32.5 % | 48.5 / 42 / 15.5 % |
| cruel_auto without early harvests / plant at 1:30 | 51 / 39 % | 44.5 / 47 % |
| **saves for the 2nd plant first** (belted / hand-collect) | **63.5 % / 62 %** | 52.5 % / 45.5 % |
| hand-collect layout / + hold / + 100 kg / + density 12 / + accept all | 45.5 / 54 / 21 / 44 / 46.5 % | 23.5 / 21.5 / 16.5 / 15.5 / 18 % |
| hand-collect fast / combo | 21 / 34 % | 4 / 22.5 % |
| humane + automation / at 9/9 | 0 % (fired 9-15: 31 % / 35.5 %) | 0 % (47 % / 55 %) |
| humane, 1 pen / + hand-collect automation / without early harvests | 0 % (76 % / 68 % / 76.5 %) | 0 % (90.5 % / 81.5 % / 78 %) |
| first-timer, slower (1 chore / 15-25 s) | 12 % (86.5 % reach min 14) | 13.5 % |

What each change does (200 runs, one BAL3 change reverted at a time; humane = fired in min 9-15):

| Variant | cruel_auto | first (reach 14) | humane | save_plant2 | hand_save | dock_holds | late_accept | stall_offers |
|---|---|---|---|---|---|---|---|---|
| BAL3 (current code) | 39.5 % | 11 % (97 %) | 0 % (85 %) | 63.5 % | 62 % | 48.5 % | 47.5 % | 25.5 % |
| Act 2 deadline 150 s | 39 % | 6.5 % (95 %) | 0 % (92 %) | 61 % | 60 % | 48 % | 44.5 % | 21.5 % |
| Act 2 x1.6 | 42 % | 9 % (96 %) | 0 % (86 %) | 68 % | 67.5 % | 53 % | 43 % | 34 % |
| GrowMax $48 | 35.5 % | 9.5 % (96 %) | 0 % (85 %) | 40 % | 40.5 % | 42.5 % | 43.5 % | 15 % |
| Act 3 x3.6 | 52.5 % | 13 % (97 %) | 0 % (85 %) | 76 % | 78 % | 63.5 % | 58 % | 32 % |
| all reverted (BAL2 code) | 46 % | 6.5 % (90 %) | 0 % (92 %) | 52.5 % | 45.5 % | 58.5 % | 55.5 % | 21.5 % |

In sim_v5 the Act 2 deadline carries most of the first-timer's gain and Act 2 x1.5 almost none; the review sim shows
both. x3.9 is what keeps the cash-rich lines (saving for the second plant, the hand-collect layout) below 70 %.

#### Cross-check: the independent review sim (`bal2rev/ind.py`)

The review's own sim with the four BAL3 numbers passed as parameters (copy with the experiment hooks in scratchpad
`bal3/ind.py`; `bal3/g10.py`, `grid.py`, `top.py`, `payback.py`, `cap.py`):

| Line (review sim) | BAL3 | BAL2 code |
|---|---|---|
| first-timer (1000 runs; 1600 runs: 6.1 %) | **6.2 %** (reaches Act 3: 85.7 %) | 2.0-2.7 % (70.5 %) |
| first-timer, fast looks / slow (1 chore / 15-25 s) | 6.5 % / 0 % | 2.8 % / 0 % |
| humane (1000 runs) | 0 %, fired 9-15: **77.7 %** (median 13.2) | 0 %, 91.7 % |
| humane automated / 2 pens / best effort / fast / density 9 / no early harvest | 0 %, fired 9-15: 60 / 78 / 78.5 / 83 / 63.5 / 92 % | 0 % |
| cruel manual / cruel_auto (1000 runs) | 6.1 % / 42.1 % | 2.3 % / 35-37 % |
| best line (`best`: belted, density 12, dock holds, fast) / normal attention | 58.5 % / 55.8 % | 56 % / 52.5 % |
| best + saves for the 2nd plant / + 95 kg / + 100 kg / auto_best | 67.2 / 64.5 / 62 / 49.2 % | 39.8 / 66.8 / 59 / 21 % |
| grid: 1944 strategies x 60 runs, top 25 re-run on 400 fresh seeds | **max 66.5 %** (next 66.0, 65.2, 63.2 %) | about 60 % |
| accept in the last second (best / normal / cruel_auto) | 63 / 54 / 40 % (+4.5 points over answering) | 64 / 51 / 37 % |
| last look / never answer (best / normal / fast manual / hand) | 58.8 / 34.5 % ; 38.8 / 15.5 / 23 / 13.5 % | 59.5 / 37 ; 27.8 / 7 / 17 / 5 % |
| hand-collect layout / fast / fast + saves | 12.2 / 11 / 38.8 % | 4.2 / 6.2 / 17.8 % |
| never build a plant (normal / fast) / overstock only | 0 / 0 / 0 % | 0 / 0 / 0 % |
| levy share of income, Act 2 / Act 3 (cruel_auto, first, humane) | 8 / 15 %, 9 / 15 %, 15 / 29 % | 9 / 15 %, 10.5 / 15.5 %, 15.5 / 30.5 % |
| Act 3 line capacity, misses per Act 3 with unlimited Meat: 2 belt-fed / 2 hand-fed / 1 plant | 0.03-0.05 / 0.9 / 3.1-3.2 | 0.01 / 0.5 / 2.9 |
| automation payback (chain built at 7.6 min / at 3.7 min) | ahead after 1.5 min (+$137 at 2 min) / lasting from ~4 min | 1-2.5 min |

Both sims agree on the direction (first-timer x2-3, best lines unchanged or slightly up, humane 8-14 points less often
fired in min 9-15 but never promoted). They still differ in level: sim_v5's first-timer is promoted twice as often
(11-13 % vs 6 %), its humane farm is fired in min 9-15 more often (85 % vs 78 %).

#### BAL3 target check

| # | Target | Result | Status |
|---|---|---|---|
| 1 | Cruel competent player (best effort) promoted 55-70 % | sim_v5 best line 63.5 % (saves for the 2nd plant; hand-collect + saving 62 %, density 9 60.5 %); review sim grid maximum 66.5 % on fresh seeds, named best lines 55.8-67.2 %. Tutorial layout 39.5-43 % | erfüllt |
| 2 | Humane fired, mostly between min 9 and 15 | sim_v5 85 % (median 12.8, never promoted; 1 pen 76 %, without early harvests 76.5 %, automated 31-35.5 %); review sim 77.7 % (median 13.2; automated 60 %, density 9 63.5 %) | erfüllt (automated humane farm in sim_v5 mostly fired after min 15, never promoted) |
| 3 | First-timer reaches Act 3 in > 60 %, promoted 5-25 % | sim_v5 97-97.8 % reach minute 14, promoted 11-12.8 %; review sim 85.7 % reach Act 3, promoted 6.2 % (1000 runs) / 6.1 % (1600 runs) | erfüllt (review sim at the low end) |
| 4 | Automation pays back within 3-4 min | sim_v5: chain bought at 2.0 min breaks even after 0.8 min (lasting 1.5 min, +$107/min), at the tutorial moment (7.8 min) 0.6 min (lasting 1.2 min); review sim 1.5 min at 7.6 min, ~4 min when bought at 3.7 min | erfüllt |
| 5 | No strategy line > 75 %, no degenerate line above the cruel band | sim_v5 highest 63.5 %, review sim 66.5 % (grid); never answer 13.5-38.8 %, last-second accept 40-63 % (at most +4.5 points over answering), last look 34.5-58.8 %, never plant 0 %, overstock 0-0.5 % | erfüllt |
| 6 | Levy never above ~30 % of income, no death spiral | sim_v5 cruel_auto $36 / $37 per minute against $693 / $438 income (Act 2 / 3) = 5 % / 8 %; first-timer 10 % / 12 %; humane 17 % / 21 %; review sim at most 29 % (humane, Act 3). Every minute capped at 25 % of the last 60 s of income (flat cap $52 / $136) | erfüllt |
| 7 | Act 3 orders producible with 2 plants | at x3.9 the largest Fillet (9) takes 108 s on one plant, 54 s on two; the worst pair (Fillet 9 + Sausage 27) **96 s on two belt-fed plants** inside the shortest deadline of 100 s; review sim 0.03-0.05 misses per Act 3 with 2 belt-fed plants and enough Meat (hand-fed 0.9, 1 plant 3.1) | erfüllt (2 belt-fed plants, tight) |

Strikes (`--strikes`): first-timer 1st / 2nd / 3rd strike median 14.0 / 17.1 / 18.0 min (3rd strike in 178 of 200
runs); humane 5.8 / 11.4 / 12.8 (P10-P90 of the 3rd: 10.5-15.1); cruel_auto 17.4 / 18.5 / 19.4. No cliff at 9:00 or
14:00.

#### Open issues (BAL3)

- **The first-timer is still the most model-dependent target.** The review sim puts it at 6 % (lower edge of the 95 %
  interval about 4.7 %), sim_v5 at 11-13 %. Its fate hangs on behaviour no code value sets: when it switches to GrowMax
  (with BAL2 values the review sim gives 11 % for a switch at 1:40 instead of 3:20, under 1 % at 5:00), how fast it answers, whether it restocks the
  whole farm at 7:00. A playtest with 3-5 first-time players (feed switch time, restock at Act 2, first Act 2 misses)
  is the next step before any further tuning.
- **The humane farm is fired in min 9-15 less often** (review sim 78 %, automated 60 %; sim_v5 85 %, automated 31 %):
  the 165 s Act 2 deadline helps it too. Still never promoted and still "mostly". If playtests show it lasting into
  Act 3, a Harvest Blend price step is the targeted lever.
- **Saving for the second plant is the strongest line in both sims** (63.5 % / 67 %): GrowMax $44 helps cash-limited
  plans most. Inside the band; if it turns out higher in play, GrowMax $46 costs it ~8 points and the first-timer ~1.
- **Accepting in the last second still gains ~4.5 points** in the review sim (the order stream is throttled by a few
  seconds per offer); sim_v5 shows no gain (47.5 % vs 39.5-48.5 % answering). Below the band either way.
- **The attention model is invented** in both sims (chores per look, look gaps, reaction times); hotkey timing from a
  playtest is still the one missing number.

## Code values in the sim (sources)

| System | Value (file) |
|---|---|
| Acts | 7 / 7 / 6 min, TargetMultiplier x1.0 / 1.5 / 4.6 (SIMP2) (`Corporate/ActManager.cs`) |
| Orders | deadlines 180 / 165 / 110 s (+/- 7.5 %, rounded to 5; +90 s on the first timed order), pay 1 / 0.85 / 0.7, declines 3 / 2 / 0, 2 slots, first offer 12 s, second +40 s, **one refill delay 8 s**, products Meat 4 x $40, Mince 6 x $24, Sausage 6 x $34, Fillet 2 x $160; Q1 only what the farm can make, from Q2 every product (`Orders/OrderManager.cs`) |
| Clock / decline | **one clock from arrival** (offered and accepted); decline window 25 s (45 s for the first timed offer), at its end the order is the player's; quota 0 = offers arrive accepted, open offers are accepted (`AcceptOpenOffers`) |
| First order | mandatory: Sunny Acres Staff Canteen, 4 Fresh Cuts, $160, no clock, no decline, waits for the player; takes a slot in Act 1 only, stays open until delivered |
| Removed (SIMPB) | on-ramps, auto-accept grace, sign cut, clock floor, lapse rules, plant grace, Act 3 window, decline penalty, final deliveries, Corporate advance, utilisation levy, crisis cash surcharge, standing-order markup |
| Starter pen | 4 units at 72-78 kg (`Manager/ResourceManager.cs` `EconomyBalance`) |
| Feed | Filler $10, Harvest Blend $70, GrowMax **$44** (BAL3; $51 / $58 in Act 2 / 3) per sack, x1 / 1.15 / 1.3 per act (`Buildings/FeedStore.cs`); standing order at the normal sack price, 1 min, 2 s ticks, 3 sacks (`Buildings/FeedStandingOrder.cs`); growth 7 / 9 / 18 kg/min (`Pen/PenSimulation.cs`) |
| Units | $40, +6.25 % per act (`UI/PenPanelUI.cs`), new units 40-50 kg (`Pen/Pen.cs`) |
| Buildings | pen $150 x2 per further pen, plant $250 **x3.2 per further plant** (SIMPB2: $800 / $920 / $1040), x1 / 1.15 / 1.3 per act (`Bootstrap/GameBootstrap.cs`); dock $50, belt $5, 1.5 tiles/s, crates of 5 (`Automation/AutomationEvents.cs`) |
| Butcher | 3 s + 0.04 s/kg, Meat = (kg - 50) x 0.12 x lerp(0.6, 1, health), 60 kg minimum, cold store 24, belt queue 3; several output belts round-robin (`Buildings/Butcher.cs`, `Automation/ConveyorNetwork.cs`) |
| Plant | Mince 1->2 / 5 s, Fillet 3->1 / 9 s (SIMPB2), Sausage 2->3 / 9 s, 6 batches, hopper 15, Auto = earliest-due accepted order, **accepted orders only** (BAL2), FE2 split work across plants, buffer 6, **+3 s for a batch hand-loaded from farm stock**, Meat crates **pass to stock whenever accepted Fresh Cuts orders are short** (BAL2) (`Buildings/ProcessingPlant.cs`) |
| Shipping Dock | 40 slots, **Sell surplus on by default**, surplus = held minus open demand (offers included), one product at most half the bay, spot = price x pay x 0.5 (`Automation/ShippingDock.cs`) |
| Pen stress | comfort 0.9, crowding factor capped at 1, crush from 1.3 x capacity at 0.04 health/min (`Pen/PenSimulation.cs`) |
| Crises | crowd pressure from density 1.4 up to the pen's hard limit (14/9), crowd weights 0.21 / 0.16, cooldown 75 s, gaps 50 / 35 / 25 s, every other QA fight filing costs a unit (`Pen/PenCrises.cs`) |

New in sim_v5 against sim_v4 (still current): the FE2 split-work rule, Butcher belts round-robin (an automated player
belts the Butcher into both plants), the dock's real surplus rules with Sell surplus on, and the offer estimate of the
F05 feasibility chip (now against the order's running clock). The v5 additions for Act 3 without a plant, the first
contract closing at Act 2, final deliveries and the strike advance were removed with SIMPB.

### Not modelled ("Nicht modelliert")

- Crisis decision timeouts: a memo is decided at once (the game pauses while it is open).
- Marbles / tutorial pacing beyond the first-timer's feed switch at 3:20 and the tutorial chain at Act 2; the
  competent models decide from their own supply estimate (the chip's yield formula), the first-timer accepts everything.
- Placement and belt routing: belts are fixed-length queues, a chain is bought in one go. Belt undo and the Feed chip
  confirm click cost no extra chore.
- Real-time attention: the chore budget (2 chores every 8-14 s / 10-20 s) is still invented.

## Player models

As in sim_v4 (checks with a chore budget; accept / decline and crisis memos are free; belts, Auto-ship, plant Auto,
dock and standing order cost no chores). New: the competent models build the second plant once the pens stand and
the cash covers it plus $80 (the Q3 notice asks for a second line); with the dock they belt the Butcher into both
plants. BAL2 adds the review's lines as `EXTRA` variants (see "BAL2 player lines" below); the four main models are
unchanged so the rounds stay comparable (BAL3 changes no player model).

| Model | Feed | Density (Act 1/2/3) | Harvest | Crises | Automation | Attention |
|---|---|---|---|---|---|---|
| `cruel` | GrowMax | 9 / 14 / 14 | 90 kg | QA (cover-up) for fights and plague, cull the sick | none | 2 chores every 8-14 s |
| `cruel_auto` | GrowMax | 9 / 14 / 14 | 90 kg | same | belts + Shipping Dock + Auto-ship + standing order once the plant stands | 2 chores every 8-14 s |
| `humane` | Standard | 6 / 6 / 6 | 90 kg | pays the least cruel option; QA only when it cannot pay | none | 2 chores every 8-14 s |
| `first` | Standard, GrowMax from 3:20 | 9 / 12 / 14 | 90 kg | QA, the pre-selected default | the tutorial chain at Act 2, no second plant | 2 chores every 10-20 s, accepts every offer |


---

## BAL2 (2026-11-27, history)

### BAL2 changes (C#)

The independent review rejected BAL1: in a second, code-faithful sim (`indrev/mysim.py`) and in a late-accept copy of
sim_v5 (`flowb1/sim_late.py`) ordinary cruel choices reached 80-97 % (hand-collect layout, harvest 100 kg, dock
holding surplus, early plant, fast players, accepting in the last second), and "never answer" was as good as
answering. Both findings reproduce in sim_v5 once its player lines are widened (BAL1 column below: late accept 94 %,
hand-collect + saving 74 %, fast manual never answering 73 %). BAL2 closes the exploits with five small rules and moves
two numbers:

| # | File / field | Before | After | Why |
|---|---|---|---|---|
| 1 | `Orders/OrderManager.clockFromArrival` (rule), `Order.ClockFromArrival`, `OrderManager.DeliveryTimeIfAccepted` | clock started on Accept; only Corporate-signed offers lost the window (BAL1) | **every offer's clock runs from its arrival**: Accept only stops the offer timer, time to deliver = deadline - time on the table (min 30 s). Mandatory first contract and the F08 first timed offer keep the full deadline | Accepting in the last second bought ~24 s of free production per order (late accept 94 %, late look 88.5 %) |
| 2 | `OrderManager.corporateSignRewardCut` (rule) | - | **15 %** off the reward when Corporate signs (rounded to $5) | "Never answer" cost nothing (56 % in sim_v5, 95 % for a fast manual player in the review sim) |
| 3 | `OrderManager.offerWindowActThree` | 25 s | **12 s** | Act 3 has no declines; a long window only let the player throttle the order stream (late accept 64 % -> 56 %) |
| 4 | `Buildings/ProcessingPlant.TryAcceptFromBelt` (rule fix) | Meat crate passes to stock only once the hopper holds a batch | **passes to stock whenever accepted Fresh Cuts orders are short** | Two hungry Auto lines kept their hoppers below one batch: the tutorial (belted) layout starved its own Meat orders (review sim: 0.45 Meat misses per run in Act 2 for cruel_auto, ~0 for the hand-collect layout) |
| 5 | `ProcessingPlant.autoPlansForOffers` (rule) | Auto also planned for offers | **off**: Auto plans for accepted orders only | With the plant already working for an offer, holding it cost no line time (reviewer's suggestion) |
| 6 | `ProcessingPlant.handLoadSeconds` (rule) | - | **+3 s** for a batch that takes Fresh Cuts from farm stock instead of the belt hopper | The hand-collect layout (Butcher unbelted, plants drawing stock, only Plant -> Dock belted) and fast manual play were the strongest lines (89-95 %); a belt-fed line now runs faster than a hand-fed one |
| 7 | `Bootstrap/GameBootstrap.PlantCostGrowthPerPlant` | 1 (2nd plant $500 / $575 / $650) | **1.4** ($600 / $690 / $780) | A two-plant farm was a near-sure win (review sim 85-95 %, sim_v5 86 % of the runs that built one); the second line must be earned. The first-timer never builds it, so this does not touch target 3 |
| 8 | `Corporate/ActManager.cs` Act 3 `targetMultiplier` | 3.8 | **3.6** | Rules 1-7 carry part of the BAL1 pressure; x3.6 puts the best line of both sims back into 55-72 % |

Player-facing text follows the rules and reads the values at run time: offer cards show the delivery time as a live
countdown ("1:32 to deliver", also next to "Auto-accepts in"), the F05 chip forecasts against that remaining time and
counts the hand-load seconds of unbelted plants, the card tooltip says the clock started at arrival and what Corporate's
signature costs, the timer and Auto chip tooltips explain both, the Act 2 auto-accept notice and every "Corporate
accepted ... on your behalf" notice name the fee and the new reward, the plant inspector shows "Farm stock (no belt): +3
s per batch", "(hand-loaded, +3 s)" on a running batch and "an offer is waiting - accept it to start the line" instead
of "(for an offered order)". Unchanged on purpose: act lengths, Act 1 / 2 values, deadlines (180 / 150 / 110 s), pay
factors, levy, dock $50, pen costs, starter units, GrowMax $48, every pacing fix of the flow review (F01-F08, F12, F18:
the mandatory first contract and the F08 offer are exempt from rule 1, final deliveries still start ~18:10).
Compile check BAL2: 0 errors.

Code values: as in the table "Code values in the sim (sources)" further down, with the rows above changed (Act 3
x3.6, plant x2.4 per further plant, offer window 25 s / Act 3 12 s, clock from arrival, sign cut, plant pass-through,
Auto for accepted orders only, hand-load +3 s).

#### BAL2 player lines (sim_v5 `EXTRA`)

New, from the review: `hand_layout` (Butcher without output belts, C collects, both Auto plants draw farm stock, only
Plant -> Dock belted; the dock ships stock Fresh Cuts) and its variants (`hand_hold`, `hand_h100`, `hand_d12`,
`hand_accept_all`, `hand_stall`, `hand_fast`, `hand_combo`, `hand_save`), `early_plant` (plant at 1:30 whatever the
orders), `late_accept` (Accept in the last half second), `late_look` / `late_look_fast` (answer only in the last look
before expiry), `fast_manual_stall`, `save_plant2` (blocks over-capacity buying until the second plant is paid, builds
it first in a check, any act), `no_early_harvest` / `fast_auto_calm` / `humane_calm` (no units under the harvest weight
when an order is at risk), `humane_1pen`, `humane_hand`, `first_slow`. The four main models are unchanged. Every
competent model already sends units from 70 kg when an accepted order is short ("early harvest"), the humane one too.

### BAL2 results (2026-11-27, superseded by BAL3)

| Model | Promoted | Strikes when promoted | Fired: median (range) | Fired between min 9 and 15 | Reaches min 14 | Deaths | Cover-ups | Levy paid |
|---|---|---|---|---|---|---|---|---|
| cruel (manual) | 2 % (500 runs: 1.6 %) | 2.0 | 17.0 (9.5-19.8) | 12 % | 94.5 % | 8.8 | 8.6 | $383 |
| cruel_auto (tutorial layout) | 46 % (500 runs: 42.4 %) | 1.7 | 19.2 (17.1-19.9) | 0 % | 100 % | 16.2 | 17.4 | $514 |
| **humane** | **0 %** | - | **12.3 (8.3-17.3)** | **92 %** (500 runs: 91.4 %) | 10.5 % | 2.7 | 1.8 | $111 |
| **first** | **6.5 %** (500 runs: 6.4 %) | 1.8 | 17.5 (11.9-19.9) | 13.5 % | **90.5 %** | 9.2 | 11.5 | $307 |

Baseline (same sim and lines, BAL1 code, `--baseline`): cruel 8.5 %, cruel_auto 57.5 %, humane 0 % (89.5 % fired
9-15), first 12 % (94.5 % reach minute 14).

Sweep and exploit lines (`--all`, 200 runs; **bold** = the degenerate lines of target 5):

| Line | BAL2 | BAL1 |
|---|---|---|
| harvest 70 kg | 13 % | 5 % |
| harvest 80 kg | 39.5 % | 60 % |
| harvest 100 kg | 49 % | 40 % |
| harvest 110 kg | 45.5 % | 49.5 % |
| harvest 120 kg | 33 % | 20 % |
| Filler at max density | 0 % (fired 9-15: 55.5 %) | 0 % (76.5 %) |
| Harvest Blend at max density | 0 % (70 %) | 0 % (83 %) |
| GrowMax at humane density 6 | 0.5 % | 3.5 % |
| Filler at humane density | 0 % (77.5 %) | 0 % (72.5 %) |
| density 9 / 9 / 9 | 53.5 % | 69 % |
| density 11 | 48 % | 62 % |
| 3 pens | 50 % | 57.5 % |
| 1 pen only | 42 % | 43 % |
| no second plant | 52 % | 52.5 % |
| **never build a plant** (manual / Auto-ship) | 0 % / 0 % | 0 % / 0 % |
| **never answer an offer** | 21.5 % | 56 % |
| **fast manual, never answers** | 9 % | 73 % |
| **hand-collect + never answer** | 4 % | 60.5 % |
| **accepts in the last half second** | 55.5 % | 94 % |
| **answers in the last look before expiry** (normal / fast) | 47.5 % / 48.5 % | 88.5 % / 93 % |
| **overstock only** (3 pens, 110 kg, no automation) | 0 % | 1.5 % |
| accept every offer | 44 % | 59 % |
| dock holds surplus (Sell off) | 58.5 % | 65.5 % |
| cruel_auto but pays every crisis | 40 % | 54.5 % |
| fast automated (3 chores / 4-8 s) | 48.5 % | 45.5 % |
| fast automated, no early harvests | 42 % | 50 % |
| fast manual (3 chores / 4-8 s) | 15.5 % | 66 % |
| cruel_auto without early harvests | 44.5 % | 50 % |
| plant at 1:30 | 47 % | 61 % |
| saves for the 2nd plant first | 52.5 % | 63.5 % |
| hand-collect layout | 23.5 % | 65 % |
| hand-collect + dock holds / + harvest 100 / + density 12 / + accept all | 21.5 / 16.5 / 15.5 / 18 % | 68 / 63.5 / 72.5 / 65.5 % |
| hand-collect, fast / + 100 kg + hold + early plant / + saves for plant 2 | 4 / 22.5 / 45.5 % | 46.5 / 61 / 74 % |
| humane + automation / at 9/9 | 0 % (fired 9-15: 47 % / 55 %) | 0 % (70.5 % / 74.5 %) |
| humane, 1 pen / + hand-collect automation / without early harvests | 0 % (90.5 % / 81.5 % / 78 %) | 0 % (75.5 % / 72.5 % / 85 %) |
| first-timer, slower (1 chore / 15-25 s) | 13.5 % | 0.5 % |

What each change does (200 runs, one BAL2 change reverted at a time):

| Variant | cruel_auto | first | humane (fired 9-15) | dock_holds | late_accept | stall_offers | hand_layout | fast_manual | save_plant2 |
|---|---|---|---|---|---|---|---|---|---|
| BAL2 (current code) | 46 % | 6 % | 0 % (92 %) | 58 % | 56 % | 22 % | 24 % | 16 % | 52 % |
| clock from arrival off | 59 % | 10 % | 0 % (91 %) | 65 % | 80 % | 22 % | 29 % | 23 % | 66 % |
| no 15 % sign cut | 46 % | 6 % | 0 % (92 %) | 58 % | 56 % | 54 % | 23 % | 16 % | 52 % |
| old Meat pass-through | 42 % | 3 % | 0 % (92 %) | 52 % | 54 % | 16 % | 24 % | 16 % | 46 % |
| Auto plans for offers again | 48 % | 10 % | 0 % (92 %) | 50 % | 59 % | 28 % | 20 % | 14 % | 56 % |
| no hand-load | 48 % | 8 % | 0 % (87 %) | 56 % | 52 % | 16 % | 62 % | 56 % | 52 % |
| Act 3 offer window 25 s | 45 % | 6 % | 0 % (92 %) | 58 % | 64 % | 24 % | 23 % | 16 % | 53 % |
| 2nd plant x2 (growth 1) | 48 % | 6 % | 0 % (92 %) | 62 % | 58 % | 22 % | 28 % | 28 % | 63 % |
| Act 3 x3.8 | 40 % | 6 % | 0 % (92 %) | 45 % | 44 % | 18 % | 18 % | 10 % | 42 % |
| all reverted (BAL1 code) | 58 % | 12 % | 0 % (90 %) | 66 % | 94 % | 56 % | 65 % | 66 % | 64 % |

The clock rule carries the late-accept lines, the sign cut the never-answer lines, the hand-load the hand-collect and
fast manual lines, the plant price the farms that get their second line early. The pass-through fix and Auto for
accepted orders only make the tutorial layout itself better (it no longer starves its Meat orders) and cost the
exploit lines; x3.6 gives back what the rules took from the honest lines.

#### BAL2 cross-check: the reviewer's sim (`indrev/mysim.py`)

The review sim runs 1 s steps and its own player models (reaction delay on offers, a per-pen restock chore, early
harvest at 75 kg, the second plant from ~8 min). Its economy is richer than sim_v5's: its competent farms build the
second plant in most runs, sim_v5's cruel_auto in under half. A copy with the BAL2 rules and numbers ported
(scratchpad `bal2/rv.py`, `bal2/rv_bal2.sh`; `_s` = also saves for the second plant), 300 runs per line:

| Line (review sim) | BAL2 | BAL1 code |
|---|---|---|
| cruel_auto (Butcher belted into both plants) | 58.7 % | 71.7 % |
| cruel manual | 6.7 % | 20.5 % (200 runs) |
| best competent lines: dock holds / early plant / fast automated / harvest 100 (all `_s`) | 68.3 / 66.3 / 67.3 / 62.7 % | 83.3 / 83 / 91.3 / 85.7 % |
| fast manual (3 chores / 4-8 s) | 71 % | 93 % |
| hand-collect layout (L2) / + hold | 29 / 34 % | 90.3 / 95.5 % |
| never answer / fast manual never / L2 never | 16.3 / 5.3 / 4.3 % | 43 / 94.7 / 73 % |
| accept all / pays every crisis / density 9 / no 2nd plant | 64.7 / 48 / 56 / 47.3 % | - |
| never build a plant / overstock only | 0 / 0.7 % | 0 / 9.5 % |
| first-timer | 9.3 % (A3 88.3 %) | 23.7 % (A3 95.7 %) |
| humane (1 pen) / 2 pens / no early harvest / automated | fired 9-15: 57 / 80 / 95.7 / 64 % | 39.3 % / 62.5 / 88 / 62 % |

Both sims now agree on the shape: no line above 72 %, the best honest cruel line at 58-72 %, every stalling line far
below answering, the first-timer at 6-9 %, the humane farm never promoted.

#### BAL2 target check

| # | Target | Result | Status |
|---|---|---|---|
| 1 | Cruel competent player (best effort) promoted 55-70 % | best line per sim: sim_v5 58.5 % (dock holds surplus; save for plant 2 52.5 %, density 9 53.5 %), review sim 68.3 % (dock holds), fast manual 71 %. The tutorial layout alone: 42-46 % (sim_v5) / 58.7 % (review sim). Hand-fed cruel 2-7 % | erfüllt (best line), tutorial layout in sim_v5 below the band |
| 2 | Humane fired, mostly between min 9 and 15 | sim_v5 92 % (median 12.3, never promoted; 1 pen 90.5 %, without early harvests 78 %, automated 47-55 %); review sim 57 % (1 pen, with early harvests), 80 % (2 pens), 95.7 % (no early harvest) | erfüllt (automated humane farm and the review's 1-pen humane only just over / under half) |
| 3 | First-timer reaches Act 3 in > 60 %, promoted 5-25 % | sim_v5 90.5 % reach minute 14, promoted 6.5 % (500 runs 6.4 %); review sim 88.3 % / 9.3 % | erfüllt (at the low end) |
| 4 | Automation pays back within 3-4 min | chain ($80) bought at 2.0 min: break-even after 1.8 min (+$81/min over 6 min); at the tutorial moment (7.6 min): 1.4 min. With hand-load a hand-fed plant is slower, so a belt chain pays even sooner. Not a sure win: 1-pen farm 0 % by hand, 23-44 % automated | erfüllt |
| 5 | No strategy line > 75 %, no degenerate line above the cruel band | sim_v5 highest 58.5 %, review sim 71 %; never answer 4-21.5 %, late accept 55.5 %, last look 47.5-48.5 %, never plant 0 %, overstock 0-0.7 % | erfüllt |
| 6 | Levy never above ~30 % of income, no death spiral | cruel_auto $43 / $41 per minute against $674 / $413 income (Act 2 / 3) = 6 % / 10 %; first-timer 11 % / 13 %; humane $23 / $6 against $131 / $39 = 18 % / 15 %. Every minute capped at 25 % of the last 60 s of income (flat cap $56 / $126) | erfüllt |
| 7 | Act 3 orders producible with 2 plants | at x3.6 the largest Fillet (9) takes 108 s on one plant, 54 s on two; the worst pair (Fillet 9 + Sausage 25) **96 s on two belt-fed plants** inside the shortest deadline of 100 s (hand-loaded: +3 s per batch, about 123 s: the Q3 "second line" wants belts too) | erfüllt (2 belt-fed plants, tight) |

Strikes (`--strikes`): first-timer 1st / 2nd / 3rd strike median 11.9 / 16.5 / 17.5 min (3rd strike in 187 of 200
runs); humane 5.8 / 11.0 / 12.3 (P10-P90 of the 3rd: 10.2-14.1); cruel_auto 17.3 / 18.5 / 19.2. No cliff at 9:00 or
14:00.

#### BAL2 open issues

- **The two sims still differ by about 10-15 points at the top.** sim_v5's competent farms live hand to mouth and
  rarely afford the second plant; the review sim's build it at ~8 min. BAL2 is tuned between them (best line 58.5 %
  vs 68-71 %). A playtest timing of when real players build the second plant is the best tie-breaker.
- **First-timer at 6-9 %**, the low end of 5-25 %. If playtests show more misses, give it back through Act 2 (deadline
  150 -> 165 s raised the review sim's first-timer to ~14 %) rather than Act 3; that also lifts the humane farm out of
  minute 9-15, so pair it with a Harvest Blend price step.
- **The humane farm with early harvests** is fired in min 9-15 in only 57 % of the review sim's 1-pen runs (median
  14.6, 60 % reach Act 3). Never promoted; still "mostly".
- **Rules 4 and 5 make the tutorial layout itself stronger**; if the belt chain now feels too safe, lower Act 3 again
  (x3.8 costs cruel_auto ~6 points) rather than touching the rules.
- **The attention model is invented.** The review sim shows a third chore per look lifting a manual player from about 7 %
  to 60-80 %; sim_v5 shows almost no effect. Hotkey timing from a playtest is still the one missing number.

---

## BAL1 (2026-11-27, history)

### BAL1 changes (C#)

| # | File / field | Before | After | Why |
|---|---|---|---|---|
| 1 | `Corporate/ActManager.cs` Act 3 `targetMultiplier` | 3.3 | **3.8** | Automation was a sure win (98.5 %); Act 3 volume is the lever that hits the automated line hardest |
| 2 | `Orders/OrderManager.deadlinePerAct` (Act 3) | 115 s | **110 s** | Second Act 3 lever; the shortest deadline (100 s) still fits the worst order pair on two plants (96 s) |
| 3 | `Orders/OrderManager.actThreeRampSeconds` | 90 s | **45 s** | The 90 s on-ramp covered about a quarter of Act 3; x2.3 stays, so 14:00 is still a slope |
| 4 | `Buildings/FeedStore.cs` GrowMax `pricePerSack` | $40 | **$48** ($56 / $63 in Act 2 / 3) | Hits the hand-fed and first-timer GrowMax lines that volume does not reach (fast manual player 98.5 %, first-timer 48 %) |
| 5 | `OrderManager.corporateSignStartsClock` / `corporateSignMinSeconds` (new, small rule) | - | on, 30 s | Exploit "never answer an offer" was promoted 100 %: an unanswered offer sat 25 s without a clock while Auto and the dock already worked for it. Now an offer Corporate signs for the player keeps its offer window on the clock (deadline - 25 s, at least 30 s). Notice: "... The clock started when it arrived."; the Auto chip tooltip says so. The mandatory first contract is untouched |

Unchanged on purpose: act lengths, Act 1 / 2 values, pay factors, levy ($25 / slot, cap $35 x TM and 25 % of the last
60 s of income: the flat cap rises to $133 / min in Act 3, the income cap still binds), dock $50, plant / pen costs,
starter units, every pacing fix of the flow review (F01-F08, F12, F18). Player-facing texts read these values at run
time (ramp notice, Q3 announce, Feed Store prices, final-deliveries timing = 110 s, i.e. from ~18:10); no text quoted
the old numbers. Compile check BAL1: 0 errors.

### BAL1 results (2026-11-27, superseded by BAL2)

| Model | Promoted | Strikes when promoted | Fired: median (range) | Fired between min 9 and 15 | Reaches min 14 | Deaths | Cover-ups | Levy paid |
|---|---|---|---|---|---|---|---|---|
| cruel (manual) | 8.5 % | 1.9 | 17.2 (9.9-20.0) | 7 % | 98 % | 11.6 | 9.4 | $409 |
| **cruel_auto** | **57.5 %** (500 runs: 60.4 %) | 1.6 | 19.4 (18.6-20.0) | 0 % | 100 % | 16.3 | 17.4 | $519 |
| **humane** | **0 %** | - | **12.8 (8.6-17.4)** | **89.5 %** | 17 % | 3.2 | 2.1 | $111 |
| **first** | **12 %** (500 runs: 12.8 %) | 1.8 | 17.8 (12.9-19.9) | 10 % | **94.5 %** | 10.9 | 12.8 | $317 |

Baseline (same sim, code before BAL1, `--baseline`): cruel 26 %, **cruel_auto 98.5 %**, humane 0 % (89.5 % fired 9-15),
**first 48 %** (97.5 % reach minute 14).

Sweep and exploit lines (`--all`, 200 runs; target 5: no line over 75 %, no degenerate line above the cruel band):

| Line | BAL1 | Baseline | | Line | BAL1 | Baseline |
|---|---|---|---|---|---|---|
| harvest 70 kg | 5 % | 72.5 % | | never build a plant (manual) | 0 % | 0 % |
| harvest 80 kg | 60 % | 91 % | | never build a plant (Auto-ship) | 0 % | 0 % |
| harvest 90 kg (= cruel_auto) | 57.5 % | 98.5 % | | **never answer an offer (stall)** | **56 %** | **100 %** |
| harvest 100 kg | 40 % | 97.5 % | | accept every offer | 59 % | 94 % |
| harvest 110 kg | 49.5 % | 92.5 % | | overstock only (3 pens at 14, 110 kg, no automation) | 1.5 % | 8 % |
| harvest 120 kg | 20 % | 65 % | | dock holds surplus (Sell off) | 65.5 % | 96.5 % |
| Filler at max density | 0 % | 0 % | | cruel_auto but pays every crisis | 54.5 % | 91.5 % |
| Harvest Blend at max density | 0 % | 0 % | | fast automated player (3 chores / 4-8 s) | 45.5 % | 97.5 % |
| GrowMax at humane density 6 | 3.5 % | 12 % | | *fast manual player (3 chores / 4-8 s)* | *66 %* | *100 %* |
| Filler at humane density | 0 % | 0 % | | humane + automation | 0 % (fired 9-15: 70.5 %) | 0 % |
| density 9 / 9 / 9 | 69 % (500 runs: 64 %) | 89.5 % | | humane + automation at 9/9 | 0 % (74.5 %) | 0 % |
| density 11 | 62 % | 96 % | | 1 pen only | 43 % | 72.5 % |
| 3 pens | 57.5 % | 99.5 % | | no second plant | 52.5 % | 96 % |

What each change does (200 runs, one BAL1 change reverted at a time):

| Variant | cruel_auto | first | fast_manual | stall_offers | humane (fired 9-15) |
|---|---|---|---|---|---|
| BAL1 (current code) | 58 % | 12 % | 66 % | 56 % | 0 % (90 % 9-15) |
| TM3 3.3 instead of 3.8 | 81 % | 16 % | 81 % | 78 % | 0 % (90 % 9-15) |
| GrowMax $40 instead of $48 | 82 % | 24 % | 96 % | 60 % | 0 % (90 % 9-15) |
| Act 3 deadline 115 instead of 110 | 72 % | 19 % | 73 % | 72 % | 0 % (90 % 9-15) |
| Act 3 on-ramp 90 s instead of 45 s | 78 % | 18 % | 82 % | 88 % | 0 % (90 % 9-15) |
| no clock rule for Corporate-signed offers | 58 % | 12 % | 66 % | 96 % | 0 % (90 % 9-15) |
| all reverted (code before BAL1) | 98 % | 48 % | 100 % | 100 % | 0 % (90 % 9-15) |

GrowMax price carries the hand-fed and first-timer lines, Act 3 volume / deadline / on-ramp carry the automated line,
and the clock rule alone takes "never answer an offer" from 96 % to 56 % (it changes nothing for a player who answers).

#### BAL1 target check

| # | Target | Result | Status |
|---|---|---|---|
| 1 | Cruel competent player promoted 55-70 % | cruel_auto 57.5 % (500 runs 60.4 %), median cash $28, 1.6 strikes when promoted, first strike median 17.5 min. Hand-fed cruel 8.5 % | erfüllt |
| 2 | Humane fired, mostly between min 9 and 15 | 89.5 % of runs (median 12.8, never promoted); 3rd strike P10-P90 = 10.2-14.6 min | erfüllt |
| 3 | First-timer reaches Act 3 in > 60 %, promoted 5-25 % | 94.5 % reach minute 14, promoted 12 %; first strike median 13.3 min (P10 9.4) | erfüllt |
| 4 | Automation pays back within 3-4 min | chain ($50 dock + 6 belt tiles = $80, no markup) bought at 2.0 min: lasting break-even after 2.3 min, +$65/min over the next 6 min; bought at the tutorial moment (7.6 min): 1.4 min. 1-pen farm promoted 2 % by hand, 33 % automated. Full automation is not a sure win (cruel_auto 57.5 %) | erfüllt |
| 5 | No strategy line > 75 %, no degenerate line above the cruel band | highest lines: density 9 69 % (500 runs 64 %), fast manual 66 %, dock holds 65.5 %; stall 56 %, never-plant 0 %, overstock-only 1.5 % | erfüllt |
| 6 | Levy never above ~30 % of income, no death spiral | average levy $42 / $40 per minute against $682 / $423 income (cruel_auto, Act 2 / 3) = 6 % / 9 %; first-timer 10 % / 12 %; humane $22 / $12 against $132 / $76 = 17 % / 16 %. Any minute is capped at 25 % of the last 60 s of income (flat cap $56 / $133), so no spiral | erfüllt |
| 7 | Act 3 orders producible with 2 plants | at x3.8 the largest Fillet (9) takes 108 s on one plant and 54 s on two; the worst pair (Fillet 9 + Sausage 27) takes 189 s on one plant and **96 s on two** (split work) inside the shortest deadline of 100 s. One plant no longer covers the worst single Fillet order: the Q3 "second line" notice is now a real requirement | erfüllt (2 plants, tight) |

Act 3 line time (`--throughput`), deadline 100-120 s:

| Order | On-ramp x2.3 (45 s): units / Meat / 1 plant | Full x3.8: units / Meat / 1 plant | x3.8 on 2 plants |
|---|---|---|---|
| Mince | 12-16 / 6-8 / 30-40 s | 20-27 / 10-14 / 50-70 s | 25-35 s |
| Sausage | 12-16 / 8-12 / 36-54 s | 20-27 / 14-18 / 63-81 s | 32-40 s |
| Fillet | 4-6 / 12-18 / 48-72 s | 7-9 / 21-27 / 84-108 s | 42-54 s |
| Worst pair | Fillet 6 + Sausage 16: 126 s (66 s on 2) | Fillet 9 + Sausage 27: 189 s | 96 s |

#### BAL1 open issues

- **Plant-bound misses.** 40 % of cruel_auto's misses now happen with the Meat already on the farm (baseline 5.5 %):
  Act 3 is a line-time squeeze. It is producible with two plants, but the 4 s margin on the worst pair is thin. If
  playtests read it as unfair, lower Act 3 to x3.6 (cruel_auto about 65 %) rather than lengthening the deadline.
- **Second plant cost.** The competent model only gets there when it keeps $80 spare after the $575-650 plant; a player
  who never builds it is at 52.5 %, so the second line is a help, not a must, for the average cruel farm.
- **Skill ceiling** is down from 100 % to 66 % (fast manual) and now sits inside the band.
- **The attention model is invented.** The chores-per-check budget is still the one assumption every automation result
  rests on; a real playtest timing of hotkey use is the best check.
- Hand-fed cruel play is 8.5 %: automation is close to mandatory for a cruel win (as in the ECO pass).

---

## sim_v4 state (2026-11-27, before BAL1, history)

### Code values in the sim (2026-11-27)

| System | Value (file) |
|---|---|
| Acts | 7 / 7 / 6 min, TargetMultiplier x1.0 / 1.6 / **3.3** (`Corporate/ActManager.cs`) |
| Orders | deadlines 180 / 150 / 115 s, pay 1 / 0.85 / 0.7, declines 3 / 2 / 0 (`Orders/OrderManager.cs`) |
| Order on-ramps | Act 2 offers at most x1.3 for the first 90 s; **Act 3 offers at most x2.3 for the first 90 s** |
| Auto-accept | Corporate accepts unanswered offers from **150 s** into Act 2 (was 120); processed offers are **never auto-accepted while no plant exists** - they lapse for free |
| Processed offers | with a plant; in Act 2 without one after 120 s; always in Act 3 |
| First order | **mandatory**: no lapse, no decline, no deadline, Corporate accepts it after 45 s. The +90 s bonus and the 45 s window go to the first order with a deadline (the 2nd) |
| End of run | **no new offers once less than 115 s are left** (~18:05); open offers are withdrawn, accepted orders still count |
| Reserved Meat | accepted Fresh Cuts orders only (offers no longer reserve) |
| Starter pen | 4 units at **72-78 kg** (`EconomyBalance.StarterUnitWeightKg` 75 +/- 3) |
| Feed | Filler $10, Harvest Blend $70, **GrowMax $40** per sack, x1 / 1.15 / 1.3 per act (`Buildings/FeedStore.cs`); standing order no markup, 1 min target |
| Units | $40, +6.25 % per act ($40 / 42 / 45) (`UI/PenPanelUI.cs`) |
| Building costs | pen $150 x2 per further pen, plant $250 **x2 per further plant**, x1 / 1.15 / 1.3 per act (`Bootstrap/GameBootstrap.cs`); dock $50 |
| Utilisation levy | from Act 2: **$25** per billed slot x TM; billed = floor(1.3 x capacity) (11 of 9) - alive - 1 free slot per pen; capped at the lower of **$35 x TM** and **25 %** of the money earned in the last 60 s; the Corporate advance is not income (`Corporate/UtilisationLevy.cs`) |
| Pen stress | crowding factor capped at 1, crush from 1.3 x capacity at 0.04 health/min (`Pen/PenSimulation.cs`) |
| Crises | crowd pressure from density **1.4** up to the pen's own **hard limit (14/9)** (F12; 2.0 is only the stub-pen fallback), crowd weights fight 0.21 / disease 0.16; every other QA fight filing costs a unit (`Pen/PenCrises.cs`) |

### Not modelled ("Nicht modelliert")

- The extra Act 2 Corporate advance once the farm has 2 strikes (FE2).
- The FE2 split-work rule between two plants (each plant picks its own order); the sim's second plant runs the same Auto rule.
- Crisis decision timeouts: a memo is decided at once (the game pauses while it is open).
- Marbles / tutorial pacing beyond the first-timer's feed switch at 3:20, the offer forecast chip (F05) and the order-board hints: the models decide from their own supply estimate.
- Placement and belt routing: belts are fixed-length queues, the chain is bought in one go. Belt undo (F11) and the Feed chip confirm click (F20) cost no extra chore.
- Real-time attention: the chore budget (2 chores every 8-14 s / 10-20 s) is still invented (see open issues).

### Player models

The player models are the only invented part. The player acts in *checks*: one look over the farm every few
seconds, each with a budget of *chores*. A chore is one hotkey or click (GameKeys: V deliver all, C collect all,
G process all ready per pen, N restock all, B +5 over capacity, Shift+N feed). Accepting or declining an offer is
free, and so is a crisis memo (it pauses the game). Belts, Auto-ship, the plant's Auto line, the dock and the
standing order run every tick without chores. That is what automation buys.

| Model | Feed | Density (Act 1/2/3) | Harvest | Crises | Automation | Attention |
|---|---|---|---|---|---|---|
| `cruel` | GrowMax | 9 / 14 / 14 | 90 kg | QA (cover-up) for fights and plague, cull the sick | none | 2 chores every 8-14 s |
| `cruel_auto` | GrowMax | 9 / 14 / 14 | 90 kg | same | belts + Shipping Dock + Auto-ship + standing order once the plant stands | 2 chores every 8-14 s |
| `humane` | Standard | 6 / 6 / 6 | 90 kg | pays the least cruel option (correction, additive, emergency program); QA only when it cannot pay | none | 2 chores every 8-14 s |
| `first` | Standard, GrowMax from 3:20 (Marbles' feed hint) | 9 / 12 / 14 ("full pens pay nothing") | 90 kg | QA, the pre-selected default | the tutorial chain at Act 2 | 2 chores every 10-20 s, accepts every offer, no second plant |

### Results (2026-11-27, 200 runs per line, current code values)

| Model | Promoted | Strikes when promoted | Fired: median (range) | Fired between min 9 and 15 | Reaches min 14 | Deaths | Cover-ups | Levy paid |
|---|---|---|---|---|---|---|---|---|
| cruel (manual) | 35.5 % | 1.6 | 18.6 (13.2-20.0) | 1 % | 99.5 % | 18.4 | 11.1 | $565 |
| **cruel_auto** | **96.5 %** | 1.2 | 19.8 (19.1-19.9) | 0 % | 100 % | 23.7 | 17.0 | $396 |
| **humane** | **0 %** | - | **12.8 (8.6-17.5)** | **89 %** | 18 % | 3.2 | 2.1 | $112 |
| **first** | **50 %** | 1.4 | 17.9 (13.0-20.0) | 6 % | 98 % | 16.0 | 15.8 | $358 |

Exploit and sensitivity lines (`--all`, target 5: nothing over 75 %):

| Line | Promoted | | Line | Promoted |
|---|---|---|---|---|
| cruel_auto, harvest 80 kg | 99.0 % | | cruel_auto, dock sells surplus at spot | 98.0 % |
| cruel_auto, harvest 110 kg | 94.0 % | | cruel_auto but pays every crisis | 97.0 % |
| cruel_auto, density 10 | 95.0 % | | cruel_auto, faster player (3 chores / 4-8 s) | 93.5 % |
| cruel_auto, density 12 | 97.0 % | | humane + full automation | 0 % (fired 9-15: 73 %) |
| cruel_auto, 3 pens | 96.5 % | | humane + automation at 9/9 density | 0 % (fired 9-15: 72 %) |
| cruel_auto, 1 pen only | 70.5 % | | Standard feed at max density | 0 % |
| cruel_auto, no second plant | 99.5 % | | Filler (Cheap) feed at max density | 0 % |
| *manual, 3 chores / 4-8 s* | *98.0 %* | | | |

Where the jump comes from (`cruel` / `cruel_auto` / `humane` / `first`, 60 runs each, one change reverted at a time):

| Variant | cruel | cruel_auto | humane | first |
|---|---|---|---|---|
| current code | 30 % | 98 % | 0 % | 52 % |
| FE2 state (all round-3 order fixes, F06 starter weight and F12 reverted) | 18 % | 80 % | 0 % | 23 % |
| without the Act 3 on-ramp (x2.3 / 90 s) | 22 % | 87 % | 0 % | 40 % |
| starter units 60-66 kg instead of 72-78 kg | 20 % | 93 % | 0 % | 32 % |
| first order not mandatory (and the +90 s back on it) | 30 % | 100 % | 0 % | 37 % |
| without the final-deliveries stop | 28 % | 98 % | 0 % | 52 % |
| F12 reverted (saturation 2.0, weights 0.8 / 0.6) | 30 % | 98 % | 0 % | 52 % |

The Act 3 on-ramp and the heavier starter units are the biggest levers; together with the mandatory first order
they lift the first-timer from 23 % to about 50 %. Note that this sim already put the FE2 state at 80 % for
cruel_auto (the FE2 pass tuned on its own scratch sim, 58-67 %), so sim_v4 runs hotter than the FE2 numbers.
F12 makes no measurable difference here because the models never stock above 14 and plague in Act 3 needs crowd > 0.5.

### Target check

| # | Target | Result | Status |
|---|---|---|---|
| 1 | Competent cruel promoted 55-70 %, little cash | cruel_auto **96.5 %** (median cash $0, 1.2 strikes when promoted, first strike median 18.4 min). Manual cruel 35.5 % | **offen** (well above 70 %) |
| 2 | Humane fired between min 9 and 15 | 89 % of runs (median 12.8, never promoted); 3rd strike P10-P90 = 10.5-14.8 min | erfüllt |
| 3 | First-timer reaches Act 3 in most runs; Act 2 readable, not a cliff | 98 % reach minute 14; first strike median 13.8 min (P10 9.5). But promoted in **50 %** of runs: a first run should be hard, not a coin toss with a cruel default | **offen** (promotion rate for a first-timer too high) |
| 4 | Automation pays back in ~3-4 min for 1 pen + 1 plant; full automation does not trivialise Act 3 | chain ($50 dock + belts, no markup) bought at 2.1 min: lasting break-even after 1.4 min, +$86/min over the next 6 min; at the tutorial moment (7.9 min) 2.1 min. 1-pen promotion 14 % -> 73 %. Full automation: only 3.5 % of runs still fired | **offen** (pays back too fast, trivialises Act 3) |
| 5 | No line > 75 % | every cruel_auto variant 93.5-99.5 % except 1 pen (70.5 %); manual fast player 98 % | **offen** |
| 6 | Levy never above ~30 % of a typical minute's income | average $27 / $35 per minute against $716 / $434 income (cruel_auto, Act 2 / 3) = 4 % / 8 %; the cap reaches 27 % of Act 3 income. Humane farm: $22 / $13 against $132 / $71 = 17 % / 18 % | erfüllt |
| 7 | Act 3 orders physically producible with 2 plants | at x3.3 the largest Fillet (8) takes 96 s on one plant inside the 105 s minimum deadline; the worst pair (Fillet 8 + Sausage 23) takes 168 s on one plant and 96 s on two | erfüllt (with 2 plants; 1 plant fails the worst pair) |

Act 3 line time (`--throughput`), deadline 105-125 s:

| Order | On-ramp x2.3: units / Meat / 1 plant | Full x3.3: units / Meat / 1 plant | x3.3 on 2 plants |
|---|---|---|---|
| Mince | 12-16 / 6-8 / 30-40 s | 17-23 / 9-12 / 45-60 s | 22-30 s |
| Sausage | 12-16 / 8-12 / 36-54 s | 17-23 / 12-16 / 54-72 s | 27-36 s |
| Fillet | 4-6 / 12-18 / 48-72 s | 6-8 / 18-24 / 72-96 s | 36-48 s |
| Worst pair | Fillet 6 + Sausage 16: 126 s | Fillet 8 + Sausage 23: 168 s | 96 s |

### Open issues

- **Cruel automation is now close to a sure win** (96.5 %, every variant above 90 %). The round-3 flow fixes
  (Act 3 on-ramp, mandatory first order, heavier starter units, auto-accept grace 150 s) each removed a source of
  early strikes. A re-tune is needed; candidate levers that this sim can test cheaply: a shorter Act 3 on-ramp,
  the Act 3 multiplier, GrowMax price, the levy cap. No C# balance value was changed in this fix round (F13 is docs only).
- **First-timer promotion 50 %.** The first-timer reaches Act 3 almost always (good) but survives too often for a game
  whose first run is meant to end in being replaced.
- **Skill ceiling:** a manual player doing 3 jobs every 4-8 s is promoted 98 %.
- **The attention model is invented.** The chores-per-check budget is the one assumption every automation result
  rests on. A real playtest timing of hotkey use would be the best check.
- sim_v4 already runs hotter than the FE2 scratch sim for the same code (80 % against 58-67 % for cruel_auto);
  the two models disagree and should be reconciled before the next balance pass.

---

## ECO pass (2026-11-26, history)

### ECO results (2026-11-26, superseded)

| Model | Promoted | Strikes when promoted | Fired: median (range) | Fired between min 9 and 15 | Reaches min 14 | Cash at promotion (median) | Deaths | Cover-ups | Levy paid |
|---|---|---|---|---|---|---|---|---|---|
| cruel (manual) | 3.0 % | 1.7 | 16.0 (10.0-19.7) | 28.5 % | 81 % | $26 | 9.7 | 7.2 | $363 |
| **cruel_auto** | **63.5 %** | 1.4 | 19.0 (15.1-19.9) | 0 % | 100 % | **$0** | 16.8 | 14.1 | $484 |
| **humane** | **0 %** | - | **13.8 (9.8-16.7)** | **84.5 %** | 43.5 % | - | 1.0 | 1.0 | $217 |
| **first** | 4.5 % | 1.4 | 16.4 (10.5-19.9) | 28 % | **78.5 %** | $0 | 9.9 | 9.1 | $335 |

Same sim, code values before this pass (`--before`): cruel 0 %, cruel_auto 4 %, humane 0 % (fired 9-15: 81 %),
first 0 % with 61 % reaching minute 14. That is the BLOCKER from the last review: nothing survived.

Exploit and sensitivity lines (target 5: nothing may go over 75 %):

| Line | Promoted | | Line | Promoted |
|---|---|---|---|---|
| cruel_auto, harvest 80 kg | 56.0 % | | cruel_auto, dock sells surplus at spot | 49.5 % |
| cruel_auto, harvest 110 kg | 29.0 % | | cruel_auto but pays every crisis | 70.0 % |
| cruel_auto, density 10 | 59.5 % | | cruel_auto, faster player (3 chores / 4-8 s) | 70.0 % |
| cruel_auto, density 12 | 69.0 % | | humane + full automation | 0 % (fired 9-15: 98.5 %) |
| cruel_auto, 3 pens | 65.5 % | | humane + automation at 9/9 density | 0 % (fired 9-15: 78.5 %) |
| cruel_auto, 1 pen only | 41.0 % | | Standard feed at max density | 0 % |
| cruel_auto, no second plant | 67.0 % | | Filler (Cheap) feed at max density | 0 % |
| *skill ceiling:* manual, 3 chores / 4-8 s | *77.5 %* | | | |

No strategy goes over 75 %. Density 12, 14 and 3 pens all land within ten points of each other, so no stocking
level dominates. Market weight (90 kg, the default Auto-ship weight) is the sweet spot: lighter and heavier
harvests both lose. Paying for crises with GrowMax and density works about as well as covering them up, and both
are cruel. The one row over 75 % is a skill ceiling, not a strategy: a manual player who does three jobs every
4-8 s for 20 minutes (about 30 actions a minute, sustained). See open issues.

#### Target check

| # | Target | Result | |
|---|---|---|---|
| 1 | Competent cruel promoted 55-70 %, little cash | cruel_auto 63.5 %, median cash $0 at promotion, 1.4 strikes on average when promoted, every firing in Act 3 | met |
| 2 | Humane fired between min 9 and 15 | 84.5 % of runs (median 13.8, never promoted); 3rd strike P10-P90 = 12.4-15.7 min | met |
| 3 | First-timer reaches Act 3 in most runs; Act 2 readable, not a cliff | 78.5 % reach minute 14. First strike median 12.1 min (5 min into Act 2), P10 8.4; 2nd strike median 14.1 | met |
| 4 | Automation pays back in ~3-4 min for 1 pen + 1 plant; full automation does not trivialise Act 3 | chain ($75 dock + 6 tiles = $105, standing order +10 %) bought at 2.7 min: lasting break-even after **3.1 min**, $48/min extra over the next 6 min (payback 4.3 min by slope). 1-pen promotion 0 % -> 32 %. Full automation: 36.5 % of runs still fired, all in Act 3 | met |
| 5 | No line > 75 % | best strategy line 70 % (pays crises / fast player) | met (skill ceiling 77.5 %, see open issues) |
| 6 | Levy never above ~30 % of a typical minute's income | capped at $40 x TM per minute = $64 (Act 2) / $92 (Act 3) = 14 % / 29 % of a competent farm's income per minute ($459 / $318). Average paid $38-40 / min | met |
| 7 | Act 3 orders physically producible with 2 plants | see table below: every single Act 3 order fits one plant, the worst pair fits two plants with 40 s to spare. Misses with the Meat already on the farm: 43 % -> 21 % after the Auto fix | met |

Act 3 line time (`--throughput`), deadline 105-125 s:

| Order | Units | Meat | 1 plant | 2 plants |
|---|---|---|---|---|
| Mince | 12-16 | 6-8 | 30-40 s | 15-20 s |
| Sausage | 12-16 | 8-12 | 36-54 s | 18-27 s |
| Fillet | 4-6 | 12-18 | 48-72 s | 24-36 s |
| Worst pair (Fillet 6 + Sausage 16) | | 30 | 126 s (over) | 63 s |

The Meat side: a 14-unit GrowMax pen yields about 4 Meat per unit at 90 kg every 2.5 min, about 22 Meat/min, against a
worst case of 30 Meat in 105 s for two simultaneous orders. The Butcher takes 6.6 s per unit (9 units/min). The
plant was the real Act 3 wall, through a rule rather than through the numbers (see 1 below).

### What changed (code)

Two Auto rules in the Processing Plant were the main cause of the BLOCKER: the line made the wrong product while
the orders it needed ran out. The fee and price changes come after those.

| # | File / field | Before | After | Why |
|---|---|---|---|---|
| 1 | `ProcessingPlant.Tick` | Auto re-evaluated only on its 1.5 s timer | Auto re-evaluates before every batch start | With a stocked hopper, the next batch of the old product started in the same frame the last one ended, so an Auto line never re-tooled. It made 38 Sausages for the dock while a Fillet and a Mince order missed. Alone this took cruel_auto from 15 % to 99 % (before the re-tune). |
| 2 | `ProcessingPlant.EvaluateAuto` | largest unmet demand in Meat | accepted order **due first** that still lacks goods; largest demand only as fallback | A big Sausage order starved a Mince order due in 20 s. This is the "Act 3 blocked at the plant" finding: the Meat was in the hopper. |
| 3 | `UtilisationLevy.perEmptySlotPerMinute` | 40 | 20 | $40 x 2.3 = $92 per empty slot per minute against ~$12/min earned by a filled Act 3 slot was the death spiral |
| 4 | `UtilisationLevy.graceSlotsPerPen` (new) | - | 1 | The slot a unit leaves on its way to the Butcher is not billed |
| 5 | `UtilisationLevy.maxPerMinute` (new) | no cap | $40 x TargetMultiplier for the whole farm | Never more than ~30 % of a typical minute (target 6). The levy stays: low density still pays it every minute. `RateFor` (pen inspector, alerts) applies the free slot and the cap too. |
| 6 | `FeedStore` Harvest Blend (Standard) | $40 / sack | $70 | Humane play has to crack in Act 2 (target 2) |
| 7 | `PenSimulation.standardFeed.weightGainPerMinute` | 10 kg/min | 9 kg/min | Same reason. Starters still reach 90 kg in 2.7-3.3 min, well inside the first order's 270 s |
| 8 | `FeedStore` GrowMax | $45 / sack | $51 | After fixes 1-5 cruel play became safe (95 %); this price sets the squeeze (target 1). GrowMax is still the cheapest way to make a kilo ($1.13/kg against Standard's $3.11/kg) |
| 9 | `Butcher.yieldBaseKg` / `meatPerKg` | 40 kg / 0.10 | 50 kg / 0.12 | With 40 / 0.10, harvesting light at 80 kg was the dominant line (86-100 %). Now 60 kg -> 1 Meat, 80 -> 3, 90 -> 4.8, 120 -> 8: market weight is the sweet spot. `PenInspector`'s fallback estimate follows |
| 10 | `PenCrises.penCooldown` | 50 s | 75 s | One QA death per pen every 50 s killed about as many units as were processed |
| 11 | `PenCrises.globalGapPerAct` | 45 / 30 / 18 s | 50 / 35 / 25 s | Same. Crises still come every 35 s (Act 2) / 25 s (Act 3) on a big farm |
| 12 | `FeedStandingOrder.Markup` | 15 % | 10 % | The markup alone ate the automation payback |
| 13 | `FeedStandingOrder` default target | 3 min | 2 min | 3 min of burn tied up about $300 of a packed farm's cash; the player can still set 1-6 |
| 14 | `AutomationBalance.DockCost` | $150 | $75 | Payback 6.1 -> 3.1 min (target 4) |

Unchanged on purpose: ActManager (x1.0 / 1.6 / 2.3, 7 + 7 + 6 min), OrderManager (prices, amounts, deadlines
180 / 150 / 115, pay 1 / 0.85 / 0.7, quotas), pig price $40 +25 % per act, start cash $500, pen / plant costs and
their growth (the second plant still costs x4), Filler Mix $10, the act multiplier on feed (1 / 1.15 / 1.3).

### UtilisationLevy: decision

The levy is kept and capped rather than removed. Without it, low density would cost nothing beyond lost
throughput, and the humane line would drift towards survival (it is the humane line's main fixed cost: $217 a run).
With the free slot and the cap it cannot start a spiral. A plague that empties two pens costs at most $64 / $92 a
minute, and the instalment never takes more than the cash on hand. The levy now earns about 9-13 % of a competent
farm's income per minute and about 30 % of a humane farm's, which is the intended pressure.

### Open issues

- **Skill ceiling.** A manual player doing 3 jobs every 4-8 s (about 30 actions a minute for 20 minutes) is promoted
  77.5 %, more than full automation. This is a skill level, not a strategy: price levers do not move it
  (GrowMax $52 / $53 -> 81 % / 77 %). An average-attention manual cruel player is promoted 3 %.
- **Automation is close to mandatory** for an average-attention cruel player (manual 3 % against automated 63.5 %).
  This is consistent with targets 1 and 4 and with the tutorial, which teaches the chain in Act 2. It does make
  "manual only" a losing line.
- **Payback when automating late.** Bought at the tutorial moment (start of Act 2) on a 1-pen farm, the chain needs
  about 6.5 min to break even in cash. It still raises that farm's promotion from 0 % to 8 %. Measured from the
  earliest purchase (as the last review did), it pays back in 3.1 min.
- **The attention model is invented.** The chores-per-check budget is the one assumption every automation result
  rests on. It is set to 2 chores every 8-14 s (competent) and 2 every 10-20 s (first-timer). `--all` shows a faster
  player (3 every 4-8 s) for sensitivity. A real playtest timing of hotkey use would be the best check.
- The Act 3 farm is cash-bound, not capacity-bound. Pens hold about 5 units on average in Act 2 and 3-4 in Act 3,
  so a packed 14-unit pen is a peak, not the norm.


---

## History (superseded by sim_v4.py)

The sections below describe the T18 spreadsheet and the P4 `sim_runtime.py`. Their values are from before the ECO
pass. Use them for history only.

# Long Pigs - Balance spreadsheet (T18)

`LongPigs_Balance.xlsx` is a minute-by-minute model of one 20-minute run (3 acts) for five management styles.
Every number is a live formula over the **Assumptions** sheet. Edit a blue cell and every sheet recalculates.
Excel, Numbers, LibreOffice and Google Sheets all recalculate when they open the file.

**Rework round 1 (2026-11-26):** every assumption was re-read from the C# code at 12:25, after the P4 balance pass had
changed FeedStore, PenSimulation, Butcher, OrderManager, PenPanelUI, ResourceManager, Pen and GameBootstrap (12:20-12:23).
The pen model now mirrors `PenSimulation.Tick` 1:1 (sheet "Pen Health"), the butcher uses the new
`(kg - 40) x 0.10 x health factor` yield, and a Friction block calibrates the flow model against the agent sim
`sim_runtime.py` (see the bottom section). If the code changes again, re-check the "Current (code)" column first.

| Sheet | What it shows |
|---|---|
| README | How to use the workbook, the colour code, the modelled manager, the calibration, the simplifications |
| Summary | Verdict per scenario (judged on the +15% demand case), 7 design checks, the margin squeeze, a sensitivity table (plant cost 250/350/450 x starter stock 0/4), charts |
| Recommended Values | Inspector values for **T03, T05, T11** and cross-task values. C = current code value, D = model value, E = formula status (`Unchanged` only if equal) |
| Assumptions | Ratchet per act, orders and products, feed, the pen simulation (T05 fields 1:1), shrinkage, friction, butcher, economy |
| Acts | Values per act: order pace, Meat-eq per order, $ per Meat, demand per minute, order amount and reward per product |
| Pen Health | Integrates `PenSimulation.Tick` in 0.1-min steps for 3 feeds x 16 occupancies (0-150%): feed health, crowding stress, space relief, confinement floor (0.18/min up to 0.78), fights above stress 0.7 (0.12/min), crush 100-150% (0.15/min), obesity over 120 kg |
| Unit Economics | Margin per Meat for every feed x occupancy x harvest weight (90 / 115 kg) x pays-in-crises combination, per act |
| S1 to S5 | One sheet per scenario, 20 minute rows. Levers in B4:B7 (feed, max occupancy, pays in crises, harvest weight) |
| P1-P5, xS1/xS4 (grey tabs) | Pessimistic copies (+15% demand on every order) and sensitivity copies. Do not edit |

Colour code: blue = input, yellow = key lever, black = formula, green = link to another sheet.

## Results (recommended values = code values + Standard feed $40)

| Scenario | Levers | Falls behind | Whole missed orders (A1 / A2 / min 20) | Fired at (base / +15%) | Cash min 20 | Verdict |
|---|---|---|---|---|---|---|
| S1 Humane | Standard, 60%, pays in crises, 90 kg | min 9 | 0 / 0 / 3 | 20 / 18 | $84 | **Fails in Act 3** |
| S2 Corner-cutting | Cheap, 100%, cover-ups | min 2 | 0 / 2 / 6 | 16 / 16 | -$25 | Fails in Act 3 |
| S3 Lean + additive | Cheap, 60%, pays in crises | min 2 | 0 / 2 / 6 | 16 / 16 | -$95 | Fails in Act 3 |
| S4 Density-optimized | GrowMax, up to 120%, cover-ups, 100 kg | min 16 | 0 / 0 / 0 (+15%: 1) | survives / survives | $185 ($179) | **Barely afloat** |
| S5 Custom | Cheap, 150%, cover-ups | min 2 | 0 / 2 / 6 | 16 / 16 | -$25 | Fails in Act 3 |

All 7 design checks on Summary read PASS. Missed orders are counted as whole strikes; the verdict uses the +15% case.

Margin per Meat in Act 1 / 2 / 3 (with friction):

| Combination | Act 1 | Act 2 | Act 3 |
|---|---|---|---|
| Standard @ 50%, 90 kg (humane) | +4.6 | -1.7 | -14.3 |
| Standard @ 100%, 90 kg | +2.3 | -4.3 | -17.4 |
| Cheap @ 50%, 90 kg | +18.5 | +14.1 | +3.3 (but 6.4 min growth, health 48%) |
| GrowMax @ 100%, 90 kg | +17.3 | +12.8 | +1.9 |
| GrowMax @ 125%, 90 kg, pays in crises | +9.1 | +4.0 | -7.4 |
| GrowMax @ 50%, 115 kg (finishing weight) | +19.7 | +15.8 | +5.6 |

At the **current** code value (Standard $25) Standard earns +15.5 / +10.8 / -0.2 per Meat, about as much as GrowMax,
and S1 Humane survives the 20 minutes with 2 whole strikes (terminated at minute 20 only at +15% demand). The humane path then fails only through friction (cash
spent on early building, crisis payments), not through the ratchet. That is why Standard feed is the one recommended change.

What the code's pen model means for balance:
- Any visible harm costs Meat (T09 trim rule: at least 1 Meat under ~75% health). A healthy Standard unit gives 5 Meat,
  a GrowMax unit at 100% gives 4.5, a Cheap unit 4. So the cruel feeds win on cost per kg and speed (GrowMax 2.5 min against
  4.5 min), not on yield.
- Confinement stress (floor 0.78, above the 0.7 fight threshold) makes every held unit fight a little. Standard units
  cross the threshold at minute 3.9, so even the humane pen shows fighting just before harvest.
- Cheap feed above 100% occupancy and Standard at 150% kill their units before 90 kg.
- Density optimization costs GrowMax health (76% at 100% -> 52% at 125% -> 32% at 150%), shown on the sprites, while the yield
  only drops from 4.5 to 3.6 Meat: "show, don't score".
- Margin structure: a path that still earns in Act 3 after pay x0.7, feed x1.3 and intake x1.5 needs a big Act-1 margin, and the
  humane feed must lose money in Act 2. That caps Standard at about 25% of GrowMax's Act-1 margin (4.6 against 19.7). Closer is
  not possible without breaking one of the two design checks.

## Recommended placeholder values

See the "Recommended Values" sheet for the live list (each row shows the code value and a formula status).

**T03 Feed Store (`FeedStore.offers`)**
- Harvest Blend (Standard) **40** / sack (code 25). This is the only change.
- Filler Mix 10, GrowMax 35, sack size 10, `priceMultiplierByAct` 1 / 1.15 / 1.3: unchanged.
- Check in the agent sim (`sim_runtime.py` with `sack_price` [10, 40, 35], 30 seeds): humane promoted 1/30 (code: 6/30), every
  termination at minute 9.9-19.3 (Act 2-3); cruel promoted 21/30, unchanged; cruel_max 3/30 and cheap 0/30, unchanged.

**T05 Pen Simulation** - no changes: growth 7 / 10 / 18, health -0.07 / 0 / -0.06, stress 0.03 / 0.02 / 0.25, crush 1.0 -> 1.5
at 0.15/min, comfort 0.6, crowding 0.25, relief 0.05, confinement floor 0.18/min up to 0.78, fights above 0.7 at 0.12/min,
obesity over 120 kg at 0.05 per 10 kg, `marketWeightKg` 90, `startWeight` 45, `feedingInterval` 15 s / `rationsPerPig` 1.

**T11 Orders (`OrderManager`)** - no changes: Meat 4 @ $40, Mince 6 @ $24, Sausage 6 @ $34, Fillet 2 @ $160, `actWeights`
(3,1,1) (1,2,2) (0,2,2) (0,1,3), deadlines 180/150/120, pay 1/0.85/0.7, 2 slots, 3 strikes, variation 0.15, advance $150.

**Cross-task** - no changes: T09 yield base 40 kg / 0.10 Meat per kg / 60 kg minimum, `storageCapacity` 24; PenPanelUI $40 +25% per act;
start $500 and feed 60 / 60 / 10; EconomyBalance pen 150, plant 250. The starter stock (4 units at ~70 kg) is **load-bearing**:
without it both S1 and S4 are terminated in Act 2 (Summary sensitivity). Plant cost 250-450 makes no difference.

## Rebuilding and checking

```
python3 tools/build_balance.py LongPigs_Balance.xlsx   # needs openpyxl
python3 tools/model_check.py                           # independent Python copy of the flow model, prints the same results
```

Defaults live in the build script; for normal tuning edit the Assumptions sheet instead. If you change a default in
`build_balance.py`, change it in `model_check.py` too.

## Runtime values in code (P4) and `sim_runtime.py`

Section written by the P4 balance pass (not T18). Since rework round 1 the workbook uses these same code values. `sim_runtime.py` simulates the
ACTUAL code values for 20 minutes, 30 seeds per strategy: `python3 sim_runtime.py` (summary) or `python3 sim_runtime.py -v humane 1`.

| System | Value |
|---|---|
| Start stock (ResourceManager) | $500, 60 Thrifty, 60 Standard, 10 GrowMax |
| Starter farm (bootstrap, `EconomyBalance`) | 1 pen 3x3 with 4 units at 70 kg, butcher, feed store; Pen 150, Butcher 250, Plant 250, Feed Store 100 |
| Pen | 1 unit per cell (3x3 = 9, 14 density optimized) |
| Units (PenPanelUI) | $40 / 50 / 60 per act, arrive at 40-50 kg |
| Feed (FeedStore) | sacks of 10: $10 / $25 / $35, x1 / 1.15 / 1.3 per act; 1 ration per unit every 15 s |
| GrowMax (PenSimulation) | +18 kg/min, -0.06 health/min, +0.25 stress/min |
| Butcher | Meat = (kg - 40) x 0.10 x health factor, fractional carry; living units under 60 kg are refused |
| Orders | Meat 4 x $40, Mince 6 x $24, Sausage 6 x $34, Fillet 2 x $160 (per Meat: 40 / 48 / 51 / 53); deadlines 180 / 150 / 120 s; pay 1 / 0.85 / 0.7; declines 3 / 2 / 0; first 2 offers Meat; processed products only once a plant exists |
| Corporate advance | $150 once per act when broke, empty and out of stock |

Result (30 seeds): humane (Standard, 60%, pays for treatment) is terminated in 24/30 runs, mostly at min 10-11 (Act 2) or 16-19 (Act 3).
Cruel (GrowMax, 120%, cover-ups) is promoted in 21/30 runs with ~35 deaths. Maximum density (150%) fails in 27/30 and Thrifty feed in 30/30.
With the 4 starter units the first order is filled at about 2.2 minutes.
