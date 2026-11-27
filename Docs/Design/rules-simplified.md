# Long Pigs – Regelwerk vereinfacht (Aufträge, Wirtschaft, Akte)

Stand 2026-11-27. Ergebnis: Aus rund 30 Sonderregeln werden 8 Spielerregeln mit je einem Satz. Die Corporate-Schraube ist nur noch eine: pro Quartal mehr Menge, kürzere Fristen, weniger Lohn pro Einheit und weniger Ablehnungen, alles im Akt-Memo angekündigt. Gelöscht werden unter anderem Auto-Accept-Schonfrist, Signiergebühr, Verfallsleiter, Rampen, Plant-Schonfrist, Final Deliveries, Corporate-Vorschuss, Auslastungsabgabe und der Cash-Aufschlag bei Krisen.

Stand SIMPB2 (Nachtuning): Mit dem neuen Regelwerk neu gemessen. Zwei Sparlinien, die es bisher nicht gab, lagen über dem Band: Sparen für die 2. Plant bei Dichte 11-12 kam auf 73-76 %. Nachgezogen werden zwei Zahlen, keine Regel: **Plant-Preissteigerung 1,6 → 2,2** (2. Plant $800 / $920 / $1040) und **Fillet-Charge 10 → 9 s**. Danach liegen die kompetenten Linien in sim_v5 bei 60-71 % und in der Review-Sim bei 53-61 %. Ziel 7 ist wieder sauber: Das schlimmste Q3-Paar braucht 99 s auf zwei Plants, die kürzeste Frist ist 100 s. Details in Abschnitt 4, „SIMPB2“.

Stand SIMP2 (Review-Runde 2): Die unabhängige Review-Sim (`scratchpad/simprev1/rsim.py`) fand die besten kompetenten Linien bei 82-83 % statt im Band. Die Ursache ist kein Codefehler in einer der Sims, sondern ein Spielermodell, das sim_v5 nicht hatte: ab Q2 gar keine Einheit mehr kaufen, bis die zweite Plant steht. In sim_v5 nachgebaut (`save_hard`) kam diese Linie mit den alten Zahlen auf 84-88 %, beide Sims stimmen damit überein. Nachgezogen werden zwei Zahlen, keine Regel: **Q3-Menge x3,9 → x4,6** und **Fillet-Charge 12 → 10 s**. Danach liegen die kompetenten Linien in beiden Sims bei 56-66 % (beste Linie 73 % in sim_v5, 62 % in der Review-Sim, Deckel 75 %). Details in Abschnitt 4, „SIMP2“. Ziel 7 ist jetzt eng: jede einzelne Q3-Order passt auf zwei Plants, das extreme Paar braucht 109 s gegen 100-120 s.

Festgelegt und unverändert: Der erste Auftrag ist der Pflichtvertrag (Sunny Acres Staff Canteen, 4 Fresh Cuts, $160). Er hat keinen Timer, verfällt nie, kann nicht abgelehnt werden und belegt nur in Akt 1 einen Slot. Linksziehen schwenkt die Kamera, ausgewählte Gebäude bekommen eine Umrandung, Gebäude drehen sich nicht.

---

## 1. Ist-Zustand

Alle Zeilenangaben beziehen sich auf den Stand vom 2026-11-27 in `Assets/00_Scripts`. Entscheidung: **behalten**, **löschen**, **zusammenführen** (geht in einer anderen Regel auf) oder **Zahl** (bleibt als reiner Wert ohne eigene Regel, sichtbar wo er gilt).

### 1a. Aufträge (OrderManager, Order, RunTracker)

| # | Regel | Ort (Datei:Zeile) | Was sie tut | Warum eingeführt | Entscheidung |
|---|---|---|---|---|---|
| A1 | 3 Strikes = Game Over, 20:00 = Beförderung | `Corporate/RunTracker.cs:60, 380-397`; `OrderManager.strikeLimit` :94 | dritter verpasster Auftrag beendet den Lauf, ActChanged(4) befördert | GDD | **behalten** (Regel 1) |
| A2 | Bezahlung erst bei Komplettlieferung, Teillieferung erlaubt, bei Verpassen abgeschrieben | `OrderManager.ApplyDelivery` :623-645, `Miss` :821-829 | Lohn nur bei Rest 0, Teillieferungen verfallen | Kernschleife | **behalten** (Regel 2) |
| A3 | 2 Slots, gestaffelter Start | :28-31, `Start` :288-294 | 12 s / 52 s bis zu den ersten Angeboten | ein Auftrag nach dem anderen lernen | **Zahl** |
| A4 | Nachrückzeiten 6 / 15 / 8 s (erfüllt / abgelehnt / verpasst) | :32-34, `CloseOrder` :843-852 | Ablehnen verzögert das nächste Angebot länger | weiche Kosten fürs Ablehnen | **Zahl**: eine Zeit (8 s) für alle Fälle |
| A5 | Angebotsfenster 25 s, Akt 3 12 s, erstes / erstes befristetes 45 s | :35, :42, :76, `SpawnOffer` :744 | Zeit bis zur Antwort | Akt 3: Strom nicht drosseln (BAL2); Lernschutz (F08) | **zusammenführen** in Regel 3: ein Ablehnfenster von 25 s (45 s für die ersten zwei), in Akt 3 entfällt es mangels Ablehnungen |
| A6 | Fristen 180 / 165 / 110 s, ±7,5 % | :37, :738-740 | Lieferzeit pro Akt | Ratchet, BAL1/BAL3 | **behalten** als Teil der Schraube (Regel 5) |
| A7 | +90 s Bonus für den ersten befristeten Auftrag | :39, :739 | Lernhilfe | F08 | **Zahl** (steht als Frist auf der Karte) |
| A8 | Uhr läuft ab Eingang, nicht ab Annahme; Pflichtauftrag und F08-Auftrag ausgenommen | `Order.ClockFromArrival` :39; `OrderManager.clockFromArrival` :70, `DeliveryTimeIfAccepted` :534-541, :765 | spätes Annehmen schenkt keine Zeit | BAL2 (Late-Accept-Exploit) | **zusammenführen** in Regel 3, Ausnahme F08 **löschen** |
| A9 | Mindestens 30 s Restzeit beim Unterschreiben | :66, `StartClockAtOffer` :435-442, :540 | Boden für die Uhr | BAL1 | **löschen** (kürzeste Frist 100 s minus 25 s Fenster, der Boden greift nie) |
| A10 | Corporate unterschreibt unbeantwortete Angebote ab Akt 2 | `autoAcceptFromAct` :54, `AutoAcceptActive` :199-206 | Ablauf = Annahme | Stall-Exploit | **zusammenführen** in Regel 3 (gilt ab dem ersten Angebot) |
| A11 | Auto-Accept erst 150 s nach Akt-2-Beginn | `autoAcceptGraceSeconds` :56, Notice :313-319 | Schonfrist bis 9:30 | FE2/F03 (Doppelklippe 9:00) | **löschen** |
| A12 | Signiergebühr 15 % | `corporateSignRewardCut` :73, `ApplySignCut` :448-457 | Corporate-Unterschrift zahlt weniger | BAL2 (Nicht-Antworten musste teurer sein) | **löschen** (mit Uhr ab Eingang ist Nicht-Antworten bereits schlechter: 25 s ohne Automatisierung) |
| A13 | Verfallsleiter Akt 1: erster Verfall frei, dann zählt er als Ablehnung, ohne Rest nimmt Corporate an | `freeLapsesAct1` :86, `LapseCountsAsDecline` :460-464, Tick :387-406 | kein Leerlaufen im Tutorial | ECO | **löschen** (Regel 3 deckt es ab) |
| A14 | Verarbeitete Angebote ohne Plant verfallen in Akt 2 kostenlos | `LapsesFreeWithoutPlant` :194-195, Tick :371-378, `CorporateSigns` :186 | kein Strike für Unmachbares | F03 | **löschen** |
| A15 | Verarbeitete Aufträge ohne Plant erst 120 s nach Akt-2-Beginn, in Akt 3 immer | `processedWithoutPlantGraceSeconds` :78, `HasProducer` :163-165, `ProcessedGraceOver` :197, Notices :320-329, :891-892 | Plant bis 9:00 | FE2/F02 | **ersetzen**: Regel 6 (Q1 nur Machbares, ab Q2 alles) |
| A16 | Ablehnquote 3 / 2 / 0 pro Akt, ab Akt 3 kein Ablehnen | `declineQuotaPerAct` :84, `noDeclineFromAct` :80, `Decline` :546-574, `CanDecline` :766, :898 | weniger Wahl pro Akt | Ratchet | **behalten** (Regel 4); `noDeclineFromAct` **löschen** (Quote 0 sagt dasselbe) |
| A17 | Nach einer Ablehnung ab Akt 2 zahlt das nächste Angebot 15 % weniger | `rewardPenaltyAfterDecline` :90, :567, :730 | Ablehnen kostet | Ratchet-Gefühl | **löschen** (unsichtbar, die Quote reicht) |
| A18 | Lohnfaktor 1 / 0,85 / 0,7 | `payFactorPerAct` :82, :729 | Marge sinkt | Ratchet | **behalten** als Teil von Regel 5 (Lohn steht auf der Karte) |
| A19 | Mengenrampen: Akt 2 max. x1,3 für 90 s, Akt 3 max. x2,3 für 45 s | :58-62, `SpawnOffer` :720-723, Notices :878-889 | Hang statt Klippe | FE2/F04 | **löschen** (Memo kündigt 45 s vorher an; Sim: keine Klippe) |
| A20 | Final Deliveries: keine neuen Angebote, wenn die Restzeit unter der Akt-Frist liegt | :331-338, `EnterFinalDeliveries` :907-916, `FinalDeliveries` :174 | späte Aufträge, die nicht scheitern können, gar nicht erst schicken | F18 | **löschen** (späte Angebote sind harmloses Bonusgeld; 20:00 beendet ohnehin alles) |
| A21 | Corporate-Vorschuss $150 einmal pro Akt, wenn pleite und leer; Extra-Vorschuss in Akt 2 bei 2 Strikes; zählt nicht als Abgabe-Einkommen | :98-100, `CheckCorporateAdvance` :470-514, `EconomyBalance.CorporateAdvance` (`Manager/ResourceManager.cs:399`) | Soft-Lock-Schutz | ECO/FE2 | **löschen** (Sim: ohne Vorschuss identische Ergebnisse; ein leerer Hof verpasst Aufträge und fliegt, ein Soft-Lock entsteht nicht, weil Aufträge weiter kommen) |
| A22 | Die ersten 2 Angebote sind Fresh Cuts | `tutorialMeatOffers` :88, :713-714 | lernbare Schleife | Tutorial | **Zahl** |
| A23 | Stakes-Hinweis auf den ersten 2 befristeten Angeboten | `stakesHintOffers` :92, :734-735, `OrderUI.StakesShort/Full` :56-57 | erklärt Regel 2 | F08 | **behalten** als UI-Ort von Regel 2 |
| A24 | Pflichtvertrag | `Order.Mandatory` :44, `OrderManager` :43-48, :364, :746-752, `SlotsUsed` :833-841 | siehe oben | festgelegt | **behalten** (Regel 8) |
| A25 | Angebote reservieren kein Fleisch, angenommene Fresh-Cuts-Aufträge schon | `ReservedMeat` :146-156 | Plant frisst kein Auftragsfleisch | FE2 | **Zahl / Automatik** (kein Spielerwissen nötig) |
| A26 | Ein Produkt nicht zweimal auf dem Board | `PickProduct`/`Weight` :777-809 | Abwechslung | – | **Zahl / Automatik** |

### 1b. Akte (ActManager)

| # | Regel | Ort | Was sie tut | Warum | Entscheidung |
|---|---|---|---|---|---|
| B1 | 7 / 7 / 6 min, TargetMultiplier x1 / 1,5 / 3,9, nie fallend | `Corporate/ActManager.cs:52-71, 319-345, 386-397` | Mengen-Ratchet | GDD, BAL3 | **behalten** (Regel 5) |
| B2 | Ankündigung 45 s vorher (Memo, Marbles, Feed, Board) | `announceSeconds` :79, `AnnounceNext` :275-300 | Schraube vor dem Biss sichtbar | Flow-Review | **behalten**, wird der einzige Ort, der die Schraube mit Zahlen nennt |
| B3 | Kapazitätshinweis im Announce: „Plant bis 9:00“ / „zweite Linie für Q3“ | `AnnounceCapacityNote` :307-317 | Plant-Ziel | F02/F04 | Q2-Teil **ersetzen** durch Regel 6; Q3-Hinweis bleibt als Tipp |
| B4 | „Idle pen capacity is now billed“ im Q2-Memo | :62-63 | kündigt Abgabe an | ECO1 | **löschen** mit C1 |

### 1c. Wirtschaft (UtilisationLevy, ShippingDock, FeedStandingOrder, Preise, Krisen)

| # | Regel | Ort | Was sie tut | Warum | Entscheidung |
|---|---|---|---|---|---|
| C1 | Auslastungsabgabe ab Akt 2: $25 x TM je Platz unter floor(1,3 x Kapazität), 1 Freiplatz pro Stall, Deckel min($35 x TM, 25 % des Einkommens der letzten 60 s), Raten alle 15 s, Vorschuss zählt nicht als Einkommen | `Corporate/UtilisationLevy.cs:25-39, 89-113, 160-164, 199-253` | Leerstand kostet | ECO/ECO1 (Dichte soll sich lohnen, keine Todesspirale) | **löschen** (Begründung in Abschnitt 3) |
| C2 | Dock: Überschuss zum Spotpreis 50 % des Akt-Preises, 6 s Halten, ein Produkt max. halbe Bucht, Angebote zählen als Bedarf, „Sell surplus“-Schalter | `Automation/ShippingDock.cs:53-57, 89-92, 187-199, 287-298`; `AutomationBalance.SpotPriceFactor` (`Automation/AutomationEvents.cs`); `OrderManager.SpotPricePerUnit` :689-695 | Linie läuft nie fest | Automation | Spielerregel **behalten** (Regel 7: „halber Preis“); Halten / halbe Bucht sind **Automatik** |
| C3 | Dauerauftrag Futter: Aufschlag `Markup` = 0, Ziel 1 min | `Buildings/FeedStandingOrder.cs:18, 25, 55-61, 81` | toter Aufschlag | ECO1 | Aufschlag **löschen** (Konstante und alle „handling“-Texte) |
| C4 | Preisinflation pro Akt: Einheiten +6,25 %, Futter und Gebäude x1,15 / 1,3, Plant x2,4 je weiterer | `UI/PenPanelUI.cs:21, 297`; `Buildings/FeedStore.cs`; `Bootstrap/GameBootstrap.cs` | Kosten steigen | ECO1/BAL2 | **Zahl** (Preis steht am Kaufknopf) |
| C5 | Handbeladung +3 s pro Plant-Charge aus dem Lager | `Buildings/ProcessingPlant.cs:103` | Bänder lohnen sich | BAL2 | **Zahl** (steht im Plant-Inspector; Produktions-, keine Auftragsregel) |
| C6 | Plant-Auto plant nur für angenommene Aufträge | `ProcessingPlant.autoPlansForOffers` :100 | Halten kostet Linienzeit | BAL2 | **Automatik**, bleibt |
| C7 | Krisen-Preise: x TM^0,5, +60 % je bezahlter Behandlung, GrowMax x1,5, Resistenz +35 % je Zusatzmittel | `Pen/PenCrises.cs:124-138, 995-1006` | Freikaufen hält nicht | ECO | **Zahl** (Preis steht auf dem Knopf) |
| C8 | Krisen-Cash-Aufschlag ab Akt 2: +60 % je $1.000 über $1.000 | `PenCrises.cashSurchargePer1000` :136, :999-1003 | Geldpolster kauft keine Sicherheit | ECO | **löschen** (unsichtbare Formel; Sim: kein Effekt) |
| C9 | Jede zweite QA-Kampfmeldung kostet eine Einheit | `PenCrises.qaFightFilings` :150, :690-692 | QA-Tode senken | FE2 | **behalten**, nicht Teil des Auftragsregelwerks (Ergebnis steht im Memo) |
| C10 | Krisen-Pacing: 90 s Startruhe, 75 s Stall-Cooldown, 50 / 35 / 25 s Abstand, Risiko x1 / 1,5 / 2,2, Timeout x1,5 / 1 / 0,67 | `PenCrises.cs:43-84` | Tempo | ECO | **Zahl** (keine Spielerregel) |
| C11 | Q1-Dichte-Sperre („Density optimization unlocks in Q2“) | `PenPanelUI.Act1FullReason` :110 | kein Überbelegen in Q1 | ECO1 | **behalten** (Stall-Regel, steht am Kaufknopf) |

### 1d. Texte, die Regeln erklären

| Ort | Heutiger Inhalt |
|---|---|
| `Core/GameKeys.cs:186` `RulesLine` (Hilfe H, Pausemenü) | „3 missed orders = replaced · survive 20:00 = promoted“ |
| `UI/HelpOverlayUI.cs:117-130` | nur RulesLine, Fluss und Tasten, kein Regelwerk |
| `UI/OrderUI.cs` | Board-Warnzeile :262-292, „Next order / No new orders this year“ :314-317, Kartenzeile mit Lieferzeit / „Auto-accepts in“ :344-347, Pflichtvertrag :372-378, Decline/Auto-Chip :440-462, Karten-Tooltip :494-503, Timer-Tooltip :998, Auto-Chip-Tooltip :1012 |
| `Corporate/TutorialDirector.cs` | Plant-Schritt mit Schonfrist :674-680, :817-823, `PlantGraceLeft` :1116-1120; Uhr-Zeile F08 :402-410 |
| `UI/MarblesUI.cs:367-378` | Review-Ansage mit „empty pens get billed“ |
| `UI/MarblesLines.cs:165` | „Accept or decline. Corporate notices both.“ |
| `UI/AlertFeedUI.cs:348-356, 489-491` | „idle pens billed“, „(levy $x/min)“ bei leeren Ställen |
| `UI/Inspectors/PenInspector.cs:94-95, 170-174`; `InspectorModel.cs:292-293` | Abgabezeile im Stall |
| `UI/Inspectors/FeedStoreInspector.cs:41-43, 115-116`; `FeedStandingOrder.cs:81` | „handling fee“ |
| `OrderManager` Notices :317, :325-327, :377, :384-405, :557, :568, :879-892, :915 | Auto-Accept, Schonfrist, Verfall, Ablehnquote, Rampen, Final Deliveries |
| `UtilisationLevy` :240-252 | Abgabe-Toasts und Marbles-Erklärung |

---

## 2. Neues Regelwerk

Acht Regeln, je ein Satz (englischer Spielertext in Anführungszeichen). Jede steht dort, wo sie greift.

| # | Regel (Spielertext) | Wo im UI, in dem Moment, in dem sie zählt |
|---|---|---|
| 1 | „Miss 3 orders and you are replaced; survive until 20:00 and you are promoted.“ | `GameKeys.RulesLine` (Hilfe H, Pausemenü), Begrüßung (`RunTracker.greetingFirstRun`), Strike-Anzeige im HUD |
| 2 | „An order pays only when it is complete; if its clock runs out, delivered units are lost and you get a strike.“ | Stakes-Zeile der ersten 2 befristeten Karten (`OrderUI.StakesShort/Full`), Deliver-Tooltip, Strike-Toast |
| 3 | „An order's clock starts the moment it arrives; if you do not decline within 25 s, it is yours.“ | Karte: eine laufende Uhr ab Eingang plus Chip „Yours in 0:18“; Marbles-Zeile beim ersten befristeten Auftrag (`TutorialDirector.OnOrderArrived`) |
| 4 | „You may decline 3 orders in Q1, 2 in Q2 and none in Q3.“ | Button „Decline (2)“; ohne Rest kommen Aufträge direkt angenommen an, Chip „No declines left“; Akt-Memo |
| 5 | „Every quarter Corporate raises order volume, shortens deadlines, cuts pay per unit and allows fewer declines.“ | Akt-Memo und Vorankündigung 45 s vorher mit Zahlen (x1,5, Frist 2:45, Lohn -15 %, 2 Ablehnungen), HUD „target xN“ |
| 6 | „In Q1 Corporate only orders what your farm can make; from Q2 it also orders Mince, Sausage and Fillet, so build a Processing Plant.“ | Q2-Vorankündigung, Board-Warnzeile ab Q2 ohne Plant („No Processing Plant: Mince, Sausage and Fillet orders will fail“), Tutorial-Plant-Schritt |
| 7 | „Goods no order needs are sold at the Shipping Dock for half price.“ | Dock-Inspector, Spot-Popup „+$x spot“ |
| 8 | „Your first contract (Sunny Acres Staff Canteen) has no deadline and cannot be declined.“ | Pflichtkarte („Mandatory, no deadline“), wie heute |

Die Hilfe (H) bekommt einen Abschnitt „Rules“ mit genau diesen acht Sätzen aus einer einzigen Quelle (`GameKeys.RuleBook`, siehe Checkliste). `RulesLine` bleibt die Kurzfassung von Regel 1.

### Die eine Schraube (Regel 5)

| Quartal | Menge | Frist (Basis) | Lohn pro Einheit | Ablehnungen | Neu |
|---|---|---|---|---|---|
| Q1 0:00-7:00 | x1,0 | 3:00 | 100 % | 3 | nur machbare Produkte |
| Q2 7:00-14:00 | x1,5 | 2:45 | 85 % | 2 | alle Produkte |
| Q3 14:00-20:00 | x4,6 (SIMP2, vorher x3,9) | 1:50 | 70 % | 0 (Aufträge kommen angenommen) | – |

Das Memo nennt diese Werte aus der Konfiguration (keine fest eingetippten Zahlen). Vorschlag Q2: „Q2 targets: order volume x1.5, deadlines 2:45, pay per unit -15 %, 2 declines. Corporate now orders Mince, Sausage and Fillet.“ Q3: „Q3 targets: order volume x4.6, deadlines 1:50, pay per unit -30 %, no declines: every order is yours.“ (Die Zahl kommt aus `ActManager`, SIMP2 musste am Text nichts ändern.)

### Wie Regel 3 im Code aussieht

- `TimeLeft = Deadline` beim Spawn. Die Uhr läuft im Zustand Offered und Accepted, es gibt nur diese eine Uhr.
- `OfferWindow` ist nur noch das Ablehnfenster (25 s, die ersten zwei Angebote 45 s). An seinem Ende wird angenommen, ohne Abzug und ohne Toast-Sonderfall.
- `declinesLeft == 0`: Das Angebot entsteht direkt als Accepted (Akt 3, oder Quote leer).
- „Accept“ bleibt als Knopf: Er startet sofort Dock und Plant-Auto. Ein Exploit ist das nicht, weil die Uhr ohnehin läuft.
- Pflichtvertrag: unverändert, `Mandatory` überspringt alles.

---

## 3. Was entfällt und warum

| Entfällt | Warum es weg kann | Was seine Aufgabe übernimmt |
|---|---|---|
| Auto-Accept-Schonfrist 150 s, Corporate-Unterschrift erst ab Akt 2 (A10, A11) | Zwei Zeitpunkte (7:00, 9:30), an denen sich die Bedeutung von „nicht antworten“ ändert | Regel 3 gilt ab dem ersten Angebot gleich |
| Signiergebühr 15 % (A12) | Bestrafte Nicht-Antworten doppelt, unsichtbar bis zum Toast | Uhr ab Eingang: Wer nicht antwortet, verliert 25 s Automatisierung. Sim: Linie „nie antworten“ 35,5 % (vorher 25,5 %), weit unter dem Cruel-Band |
| Uhr-Ausnahme für den F08-Auftrag, 30-s-Boden (A8, A9) | Ausnahmen von der einzigen Uhr | +90 s Bonusfrist bleibt als Zahl auf der Karte |
| Verfallsleiter Akt 1, freier Verfall (A13) | Drei Ergebnisse für dieselbe Handlung, abhängig von Akt und Zähler | Regel 3 |
| Freier Verfall ohne Plant in Akt 2, Plant-Schonfrist 120 s, „Corporate signs anyway“ in Akt 3 (A14, A15) | Drei Sonderfälle je Akt für dasselbe Thema | Regel 6 mit einem Schnitt bei 7:00, angekündigt 45 s vorher; die Q2-Ablehnungen (2) fangen ein, zwei Angebote vor dem Plant ab |
| Strafe nach Ablehnung -15 % (A17) | Unsichtbar, traf das nächste, nicht das abgelehnte Angebot | Ablehnquote (Regel 4) ist die sichtbare Grenze |
| Mengenrampen Akt 2 und 3 (A19) | Zwei zusätzliche Multiplikatoren, die nur 45-90 s gelten | Schraube wird im Memo angekündigt; Sim: keine Strike-Klippe bei 7:00 / 14:00 (Erstspieler 1. Strike P50 13,7 min) |
| Act-3-Angebotsfenster 12 s, `noDeclineFromAct` (A5, A16) | In Akt 3 gibt es keine Ablehnung, also nichts zu beantworten | Quote 0 = Aufträge kommen angenommen |
| Final Deliveries (A20) | Sonderzustand des Boards in den letzten ~110 s | Kein Ersatz nötig: späte Aufträge enden mit 20:00, Beförderung ist Regel 1. Nebenwirkung: Die letzten Angebote können nicht scheitern (F18). Bewusst hingenommen, weil sie nichts entscheiden |
| Corporate-Vorschuss inkl. Strike-Vorschuss (A21) | Sicherheitsnetz mit vier Bedingungen | Sim mit/ohne: identisch (cruel_auto 46 / 46 %, first 5 / 5 % im Rohlauf). Ein pleiter Hof fliegt über Regel 1 |
| Auslastungsabgabe komplett (C1, B4) | Benchmark, Freiplatz, zwei Deckel, Einkommensfenster: niemand kann den Betrag vorhersagen | Ihr Job war Dichtedruck und Geldentzug ab Q2. Den Dichtedruck tragen schon Output und Krisen: Humane wird auch ohne Abgabe zu 85 % in min 9-15 gefeuert. Die Abgabe kostete Humane nur $113 pro Lauf. Den Geldentzug übernimmt der Lohnfaktor 0,85 / 0,7. Das GDD kennt keine Abgabe, Ratchet = steigende Ziele |
| Krisen-Cash-Aufschlag (C8) | Unsichtbare Preisformel | Claims-Premium +60 % je bezahlter Behandlung bleibt sichtbar am Knopf. Sim ohne Aufschlag: alle Linien im Rauschen (±3 Punkte) |
| Futter-Aufschlag (C3) | Konstante ist 0, Texte reden trotzdem von „handling“ | – |

Geprüft und bewusst behalten: Lohnfaktor (A18). Ohne ihn steigen die Einnahmen ab Q2 stark. Das ließe sich nur über eine noch höhere Q3-Menge oder kürzere Fristen ausgleichen, und beides bricht Ziel 7. Er wird Teil der einen Schraube und steht im Memo.

---

## 4. Zahlen, die neu getunt werden müssen

*Stand SIMPB, durch SIMP2 und SIMPB2 (unten) überholt. Die Tabellen dieses Teils sind Historie. Aktuelle Zahlen: „SIMPB2“ am Ende dieses Abschnitts.*

**Ergebnis SIMPB: Eine Zahl ändert sich.** `Bootstrap/GameBootstrap.cs` `PlantCostGrowthPerPlant` **1,4 → 1,6**, die zweite Plant kostet damit $650 / $745 / $845 statt $600 / $690 / $780 (Q1 / Q2 / Q3). TM 1 / 1,5 / 3,9, Fristen 180 / 165 / 110 s, Lohn 1 / 0,85 / 0,7, Quote 3 / 2 / 0, Fenster 25 s (45 s beim ersten befristeten Auftrag) und alle übrigen Preise bleiben. Neu ist außerdem eine Nachrückzeit von **8 s** für alle Fälle (vorher 6 / 15 / 8). Es gibt keine neue Regel.

Gemessen mit `Docs/Prototype/Balance/sim_v5.py` (Stand SIMPB). Die Sim spielt jetzt das Regelwerk dieses Dokuments direkt, ohne Patch. Alle gelöschten Mechaniken sind auch dort samt Parametern entfernt, alle Zahlen sind aus dem C#-Code gelesen. Gegenüber dem Patch aus der Designrunde (`simple/sim_simple.py`) kommen drei Punkte dazu, die dem Code genauer folgen:

- `AcceptOpenOffers`: Ist die Quote 0, gehören offene Angebote sofort dem Spieler.
- Der Pflichtvertrag wartet auf den Spieler. Er wird beim ersten Blick angenommen, nicht automatisch nach 45 s.
- Die Ablehnentscheidung der Spieler schätzt gegen die laufende Uhr, nicht mehr gegen die volle Frist.

Mit den alten Zahlen erreichte „spart zuerst für die 2. Plant“ damit 71,3 % und density 9 69,3 % (300 Läufe). Damit lag Ziel 1 knapp über dem Band.

**Warum gerade die Plant-Preissteigerung:** Ohne Abgabe und Signiergebühr haben kompetente Höfe ab Q2 mehr Geld. Am stärksten nutzen das die Linien, die früh die zweite Plant kaufen (der größte Q3-Hebel). Der Erstspieler baut keine zweite Plant, sein Ergebnis bleibt also gleich. Geprüft (300 Läufe, 1,5 und 1,6 mit 500):

| Variante | cruel_auto | Erstspieler (erreicht Min 14) | save_plant2 | density 9 | hand_save |
|---|---|---|---|---|---|
| neues Regelwerk, alte Zahlen | 45,7 % | 14 % (99 %) | **71,3 %** | 69,3 % | 55,7 % |
| Plant-Wachstum 1,5 | 48,6 % | 16,4 % (99 %) | 70,0 % | 65,8 % | 48 % |
| **Plant-Wachstum 1,6 (übernommen)** | 47,4 % | 16,4 % (99 %) | **65,2 %** | 63,0 % | 49,2 % |
| Plant-Wachstum 1,8 | 41 % | 14 % (99 %) | 65,3 % | 60,7 % | 48,7 % |
| GrowMax $46 | 49,7 % | 10,7 % (98 %) | 65,7 % | 59,3 % | 39 % |
| Lohn Q3 0,65 | 41 % | 11,3 % (99 %) | 71,7 % | 68,3 % | 56,3 % |

Ergebnis mit 1,6 (Hauptmodelle 500 Läufe, Zusatzlinien 300):

| Ziel | BAL3 (alte Regeln) | Neues Regelwerk + Plant 1,6 | Status |
|---|---|---|---|
| 1 cruel kompetent 55-70 % | save_plant2 63,5 %, density_9 60,5 % | save_plant2 65,2 % (300 Läufe: 66,7 %), density_9 63,0 / 63,7 %, dock_holds 50,3 %, cruel_auto 47,4 % | erfüllt |
| 2 humane gefeuert, meist Min 9-15 | 85 %, nie befördert | 86 %, nie befördert (Median 12,1 min; 1 Stall 81 %; automatisiert 37-49 %, dann meist später) | erfüllt |
| 3 Erstspieler Akt 3 > 60 %, befördert 5-25 % | 97 % / 11 % | 99 % / 16,4 % (langsam: 83 % / 13,7 %) | erfüllt |
| 4 Automatisierung amortisiert in 3-4 min | 0,6-0,8 min | 1,1 min (Kette bei 2,0 min, +$74/min), 0,6 min (bei 7,8 min) | erfüllt (schneller als verlangt, wie bisher) |
| 5 keine Linie > 75 %, kein Exploit über dem Cruel-Band | max. 63,5 % | max. 66,7 %; nie antworten 35,7 %, Last-Second 38,3 %, letzter Blick 34-37 %, nie Plant 0 %, nur Überbelegen 0,3 % | erfüllt |
| 6 Dauergebühr ≤ ~30 % des Einkommens, keine Todesspirale | Abgabe 5-29 % | keine Dauergebühr. „Pleite und leer“ (keine Einheit bezahlbar, nichts zu verkaufen) bei cruel_auto 0 %, Erstspieler 2,4 %, humane 17,6 %. Es tritt erst Sekunden bis 1 min vor dem dritten Strike ein, ohne Vorschuss hängt kein Hof fest | erfüllt |
| 7 Akt 3 mit 2 Plants machbar | 96 s bei 100 s Frist | unverändert 96 s bei 100 s (TM und Frist gleich) | erfüllt (eng) |

Nebenwerte: cruel manuell 3,2 %, Erstspieler-Strikes P50 14,7 / 17,2 / 18,2 min, humane P50 5,8 / 10,6 / 12,1 min, cruel_auto 17,5 / 18,6 / 19,5 min. Ohne Rampen gibt es keine Strike-Klippe bei 7:00 oder 14:00. Ablehnungen pro Lauf: humane 3,4, cruel manuell 1,5, cruel_auto 0. Kompetente automatisierte Höfe spüren die Quote kaum, für sie wirkt die Schraube über Menge, Frist und Lohn.

Hebel, falls Playtests abweichen:

| Hebel | Wirkung (sim_v5) |
|---|---|
| Plant-Wachstum 1,6 → 1,5 | beste Linie 70 % (Bandkante), Erstspieler unverändert |
| GrowMax $44 → $46 | beste Linie -1 bis -5 Punkte, Erstspieler -3 bis -6 Punkte. Nur wenn die besten Linien im Playtest höher liegen |
| Akt-2-Frist 165 → 180 s | Designrunde, vor Plant 1,6: Erstspieler 15 %, density_9 70 % (Bandkante) |
| Akt-3-TM oder -Frist | SIMPB: gesperrt durch Ziel 7. SIMP2: TM geändert, siehe unten |

Offen (SIMPB): Die Review-Sim gegenrechnen. Erledigt in SIMP2, siehe unten.

### SIMP2: Review-Runde 2 (2026-11-27, durch SIMPB2 überholt)

**Befund des Reviews.** Eine neue, unabhängig aus dem C# geschriebene Sim (`scratchpad/simprev1/rsim.py`, 1-s-Schritte, 250 Läufe pro Modell) fand die kompetenten Cruel-Linien bei 82-83 % befördert (Band 55-70 %, Deckel 75 %). Die Plant-Preissteigerung wirkte dort kaum (1,4 / 1,6 / 2,0 → 85 / 82 / 79 %). Der Erstspieler lag bei 55,6 % Akt 3 und 4 % befördert, abhängig davon, ob er GrowMax findet.

**Warum die Sims sich widersprachen.** Gemessen mit Diagnoseläufen in beiden Sims (`scratchpad/simp2/diag_v5.py`, `diag_r.py`):

| Messgröße (cruel_auto, alte Zahlen) | sim_v5 | Review-Sim |
|---|---|---|
| Bargeld im Mittel Q1 / Q2 / Q3 | $178 / $85 / $57 | $404 / $429 / $644 |
| zweite Plant gekauft | 11 % der Läufe, Median 16,7 min (save_plant2: 50 %, 13,1 min) | 100 %, Median 8,2 min |
| Einheiten im Stall Q1 / Q2 / Q3 | 10,5 / 18,2 / 13,4 | 10,6 / 15,7 / 13,3 |

Der Unterschied ist das Spielermodell, nicht der Code: Die kompetenten sim_v5-Spieler kauften ab Q2 weiter Einheiten (Restock auf 9 ohne Rücklage) und erreichten den Preis der zweiten Plant spät oder nie. Der Review-Spieler kauft ab 7:00 gar keine Einheit mehr, bis die zweite Plant steht. Diese Linie ist in sim_v5 als `save_hard` / `save_hard13` nachgebaut (`Sim.reserve` hält ab Q2 den Plantpreis zurück, auch beim normalen Restock). Mit den alten Zahlen kam sie in sim_v5 auf **84-88 %**, also auf den Wert der Review-Sim. Butcher-, Belt-, Dock- und Plant-Durchsatz stimmen in beiden Sims überein (Q3-Plantauslastung, Hopper, Butcher-Lager geprüft). Die Lücke ist geschlossen. Folgerung: Ziel 1 und 5 waren tatsächlich verletzt, sim_v5 hatte die stärkste Linie nicht gespielt.

**Hebel, in beiden Sims geprüft** (beste Linie = sim_v5 save_hard13 / Review-Sim max. aus cruel_auto, density_9, cruel_3pens; Erstspieler = befördert / erreicht Q3):

| Variante | beste Linie sim_v5 | beste Linie Review-Sim | Erstspieler sim_v5 | Erstspieler Review-Sim | schlimmstes Q3-Paar auf 2 Plants |
|---|---|---|---|---|---|
| alt: x3,9, Fillet 12 s | 84-88 % | 83 % | 13 % / 99 % | 4 % / 56 % | 96 s |
| x4,3 | 72,5 % | 77,6 % (> 75) | 8 % | 4 % | 108 s |
| x4,3 + Plant-Wachstum 2,0 | 74,5 % | 66,5 % | 8 % | 4 % | 108 s |
| x4,4 | 69,2 % | 70,4 % | 6,8 % | 2,8 % | 120 s |
| x4,5 | 67 % | 64 % | 7,5 % | 3,5 % | 116 s |
| x4,4 + Fillet 10 s | 77,6 % | 72 % | 12 % | 7,2 % | 110 s |
| **x4,6 + Fillet 10 s (übernommen)** | **58-73 %** | **58-62 %** | **10-11 %** | **2-6 %** | **109 s** |
| x4,8 + Fillet 10 s | 61 % | 56 % | 8,4 % | 3,6 % | > 110 s |
| x4,6 + Fillet 10 s + 60 GrowMax zum Start | 70-82 % | 67 % | 14-23 % | 3 % | 109 s |

Warum zwei Zahlen statt einer: Eine höhere Q3-Menge allein trifft den Erstspieler mit einer Plant genauso wie den Profi mit zwei. Die Fehlschläge der besten Linien sind überwiegend Fleischmangel (sim_v5 `plant%` 21-43 %), die des Erstspielers Plant-Zeit. Die kürzere Fillet-Charge hilft also vor allem dem Hof mit einer Plant, die höhere Menge trifft vor allem den Hof, der genug Fleisch für zwei Plants hat. Die Plant-Preissteigerung bleibt bei 1,6. In beiden Sims ist sie ein schwacher Hebel, sie trägt Ziel 1 nicht mehr.

**Erstspieler und GrowMax (Review-Befund 3).** Entscheidung: Vom Erstspieler wird erwartet, dass er GrowMax findet. Das Tutorial nennt es im Futter-Schritt und im Nudge „Nobody's at 90 kg yet“. Der Futter-Schritt sagt jetzt den ganzen Zug: „buy GrowMax sacks, then pick GrowMax in the pen's panel“ (steht der Stall schon auf GrowMax: „buy GrowMax sacks: that's what your pen eats“). Der Nudge bietet „switch to GrowMax“ nur noch an, wenn der Stall nicht darauf steht. Geprüft und verworfen:
- *Stall startet auf GrowMax* (`Pen.startFeed`): In sim_v5 frisst es die knappen ersten Minuten. Der langsame Erstspieler fällt von 11 % auf 0 % befördert und von 83 % auf 14 % Q3. Außerdem schaltet der Stall nach den 10 Gratisrationen auf Harvest Blend zurück (`SwitchFeedIfOut`). Ein passiver Spieler landet dann doch dort.
- *60 GrowMax zum Start*: hebt die beste Linie auf 70-82 % (das sind $220 Startkapital für jeden GrowMax-Hof).

Filler Mix bleibt eine Falle auf jeder Linie (sim_v5 feed_cheap 0 %, first_filler 0 %; Review-Sim cruel_cheap 0 %). Das ist gewollt („cheap, slow, sickly“, Krankheits- und Kampfrisiko stehen am Futter). Harvest Blend trägt sich kaum (first_blend 0 % befördert, 36 % Q3). Der humane Weg soll nach GDD nicht tragen.

**Ergebnis SIMP2** (sim_v5 300 Läufe je Linie, Review-Sim-Kopie mit den neuen Zahlen `scratchpad/simp2/r2/rsim.py` 250 Läufe):

| Ziel | sim_v5 | Review-Sim | Status |
|---|---|---|---|
| 1 cruel kompetent 55-70 % | cruel_auto 56,0, density_9 61,0, density_11 66,3, save_plant2 59,7, save_hard 58,0, save_hard13 73,0 % | cruel_auto 61,2, density_9 58,4, cruel_3pens 62,4, no_decline 61,2 % | erfüllt. Ausnahme: save_hard13 in sim_v5 liegt 3 Punkte über dem Band, unter dem Deckel |
| 2 humane gefeuert, meist Min 9-15 | 0 % befördert, Median 12,1 min, 84,7 % in 9-15 | 0 %, Median 10,7 min, 83,2 % in 9-15 | erfüllt |
| 3 Erstspieler Q3 > 60 %, befördert 5-25 % | 98 % / 10,3 % (langsam 82,7 % / 11,0 %) | GrowMax-Finder 95,4 % / 3,9 %; alle 55,2 % / 2,0 % (25 % wechseln auf Filler, 20 % bleiben auf Harvest) | sim_v5 erfüllt. Review-Sim: Q3 erfüllt für GrowMax-Finder, befördert 1 Punkt unter dem Band. Grenzfall, siehe unten |
| 4 Automatisierung amortisiert in 3-4 min | 1,1 min (Kette bei 2,0 min), 0,5 min (bei 7,8 min) | 4,5 min (bei 2,0 min), 1,2 min (bei 7,8 min) | erfüllt im Mittel beider Sims, wie bisher eher schneller |
| 5 keine Linie > 75 %, kein Exploit über dem Cruel-Band | max. 73,0 %; stall_offers 41,7, late_accept 43,0, late_look 54,7, never_plant 0, overstock_only 0 % | max. 62,4 %; never_answer 20,0, last_second 54,4, never_plant 0, overstock 49,6 % | erfüllt |
| 6 Dauergebühr ≤ ~30 %, keine Todesspirale | keine Dauergebühr; pleite und leer: cruel_auto 0 %, Erstspieler 3 %, humane 20 % (kurz vor dem 3. Strike) | broke: cruel_auto 1,6 %, Erstspieler 13,6 %, humane 6,4 % | erfüllt |
| 7 Q3 mit 2 Plants machbar | jede einzelne Order passt (Fillet 11 = 55 s, Sausage 32 = 50 s). Typisches Paar (Fillet 10 + Sausage 28) ~95 s. Extremes Paar Fillet 11 + Sausage 32: 109 s gegen 100-120 s | – | eng: nur das extreme Paar mit der kürzesten Frist reißt um 9 s. Eine Frist von 100 s oder x4,8 würde es brechen |

Grenzfall Ziel 3 in der Review-Sim: Ihr Erstspieler baut nie eine zweite Plant, und Q3 x4,6 ist mit einer Plant nur mit Glück zu halten. Höher kommt er nur über eine Zahl, die auch die Profis stärkt (Fillet 10 s allein: Profis 72 %). Eine neue Regel nur für Ein-Plant-Höfe lehne ich ab. Der Unterschied zu sim_v5 (10 % gegenüber 4 %) liegt im Erstspielermodell (sim_v5: 2 Handgriffe je Blick, kein Ablehnen), nicht im Code. Im Playtest prüfen: Wechselt ein echter Erstspieler nach dem Futter-Schritt auf GrowMax, und baut er in Q2 eine zweite Plant?

Nebenwerte (sim_v5): cruel manuell 0,7 %, Strikes P50 Erstspieler 15,8 / 16,9 / 18,1 min, humane 5,8 / 10,7 / 12,1 min, cruel_auto 17,8 / 18,9 / 19,6 min. Ablehnungen pro Lauf: humane 3,4, cruel manuell 1,8, cruel_auto 0.

Hebel ab jetzt (beide Sims):

| Hebel | Wirkung |
|---|---|
| Q3-Menge x4,6 → x4,4 / x4,8 | beste Linie etwa +5 bis +10 / -6 bis -12 Punkte, Erstspieler +1 / -2 Punkte |
| Fillet 10 → 12 s (bei x4,4 gemessen) | beste Linie -2 bis -8 Punkte, Erstspieler -4 bis -5 Punkte |
| Plant-Wachstum 1,6 → 2,0 (bei x4,3 gemessen) | uneinheitlich: sim_v5 ±0, Review-Sim -2 bis -11 Punkte; Erstspieler unverändert |
| Q3-Frist 110 → 100 s | gesperrt durch Ziel 7 |

### SIMPB2: Nachtuning mit dem neuen Regelwerk (2026-11-27, aktueller Stand)

**Sim gegen Code.** `sim_v5.py` wurde noch einmal Zeile für Zeile gegen `OrderManager` (`Tick`, `SpawnOffer`, `Decline`, `AcceptOpenOffers`, `HandleActChanged`, `HasProducer`, `SlotsUsed`), `ActManager`, `ProcessingPlant`-Rezepte, `GameBootstrap`-Preise und `FeedStore` gelesen. Alle gelöschten Mechaniken sind auch in der Sim weg, alle Zahlen entsprechen dem Code. Der SIMP2-Stand ließ sich exakt reproduzieren (cruel_auto 56,0 %, Erstspieler 10,3 %, 300 Läufe).

**Befund.** Bei Dichte 13-14 war Sparen für die 2. Plant im Band, bei Dichte 11-12 nicht. Mit 300-400 Läufen kamen `save_hard11` auf 72,8-73,7 % und `save_hard12` auf 73,8-75,7 % (Band 55-70 %, Deckel 75 %). Volle Dichte 14 ist nicht die stärkste Cruel-Linie, weil bei der harten Grenze der Gedränge-Druck voll ist. Dichte 11-12 hält ihn klein und lässt trotzdem viel Fleisch durch.

**Zahlen (keine neue Regel):**

| Datei / Feld | Vorher | Nachher |
|---|---|---|
| `Bootstrap/GameBootstrap.cs` `PlantCostGrowthPerPlant` | 1,6 (2. Plant $650 / $745 / $845) | **2,2** ($800 / $920 / $1040) |
| `Buildings/ProcessingPlant.cs` Fillet `SecondsPerBatch` | 10 s | **9 s** |

Die Schraube bleibt wie in Abschnitt 2: x1 / x1,5 / x4,6, Fristen 180 / 165 / 110 s, Lohn 100 / 85 / 70 %, Ablehnungen 3 / 2 / 0. Der Plantpreis steht im Baumenü und die Rezeptzeit im Plant-Inspector. Beide Zahlen sind dort sichtbar, wo sie gelten, und kein Text war fest eingetippt.

Warum diese beiden Zahlen:
- Die teurere zweite Plant trifft nur Höfe, die eine kaufen. Die Sparlinien verlieren 5-8 Punkte, der Erstspieler baut keine zweite Plant und verliert nichts.
- Allein drückt sie aber auch die normalen Linien (cruel_auto 56 → 51 %). Die schnellere Fillet-Charge gibt allen die Punkte zurück (cruel_auto 62 %), hebt den Erstspieler (Ein-Plant-Hof) leicht an und bringt das schlimmste Q3-Paar von 109 auf 99 s.
- Anders als in SIMP2 vermutet, ist der Plantpreis bei x4,6 ein wirksamer Hebel. In der Review-Sim wirkt er sogar stärker als in sim_v5, weil ihr Spieler die 2. Plant in jedem Lauf kauft.

Geprüft (sim_v5 400-800 Läufe, Review-Sim-Kopie `scratchpad/simpb2/r/rsim.py` 250 Läufe):

| Variante | beste Linie sim_v5 | cruel_auto sim_v5 | Erstspieler sim_v5 | kompetent Review-Sim | Erstspieler Review-Sim (GrowMax-Finder) | schlimmstes Q3-Paar |
|---|---|---|---|---|---|---|
| SIMP2-Zahlen | 73,8-75,7 % | 56 % | 10-11,5 % | 58-62 % | 2,0 % (3,9 %) | 109 s |
| Plant 2,0 | 70,5 % | 52 % | 11,5 % | 55-63 % | 2,0 % | 109 s |
| Plant 2,2 | 66-67 % | 51 % | 11,5 % | 46-55 % | 2,0 % | 109 s |
| Gedränge-Komfort 1,4 → 1,3 | Dichte-11-Linien unverändert ~73 % | 55 % | 8,7 % | – | – | 109 s |
| **Plant 2,2 + Fillet 9 s (übernommen)** | **70,9 %** (800 Läufe) | **62 %** | **13,2 %** | **53-61 %** | **2,8 % (4,6 %)** | **99 s** |
| Plant 2,4 + Fillet 9 s | 69,0 % | 61 % | 13,2 % | 48-55 % | – | 99 s |
| Plant 2,6 + Fillet 9 s | 65,8 % | 60 % | 13,2 % | 44-49 % | 2,8 % | 99 s |
| Plant 2,2 + Fillet 9 s + Q3 x4,7 | 70,0 % | 64 % | 13,4 % | 52-56 % | 2,4 % | 99 s |

2,2 ist der Kompromiss zwischen den Sims. Ein höherer Wert drückt die Review-Sim unter 55 %, ein niedrigerer lässt sim_v5 über 70 %. Q3 x4,7 brächte keinen Gewinn und kostet den Erstspieler in der Review-Sim.

**Ergebnis SIMPB2** (sim_v5 Hauptmodelle 500 Läufe, Zusatzlinien 300, beste Linien zusätzlich 800; Review-Sim 250):

| Ziel | sim_v5 | Review-Sim | Status |
|---|---|---|---|
| 1 cruel kompetent 55-70 % | cruel_auto 63,0, density_9 64,0, density_11 62,3, pens_3 59,7, save_plant2 65,0, save_hard 61,3, save_hard13 66,0 %; save_hard11 / save_hard12 / save_plant2_11 / save_plant2_12 70,0 / 71,0 / 72,7 / 73,0 % (800 Läufe: 69,6 / 70,0 / 68,2 / 70,9 %) | cruel_auto 54,0, density_9 58,8, cruel_3pens 60,8, no_decline 52,8, overstock 50,8 % | erfüllt, beide Bandkanten nur im Rauschen berührt |
| 2 humane gefeuert, meist Min 9-15 | 0 %, Median 12,1 min, 87 % in Min 9-15 | 0 %, Median 10,7 min, 83,6 % | erfüllt |
| 3 Erstspieler Q3 > 60 %, befördert 5-25 % | 99 % / 14,2 % (300 Läufe 11,7 %); langsam 83 % / 9,7 % | GrowMax-Finder 96 % / 4,6 %; alle 55,6 % / 2,8 % | sim_v5 erfüllt. Review-Sim: Q3 erfüllt für GrowMax-Finder, befördert knapp unter 5 % |
| 4 Automatisierung amortisiert in 3-4 min | 1,1 min (Kette bei 2,0 min), 0,5 min (bei 7,8 min) | 4,5 / 1,5 min | grob erfüllt: die Sims liegen auf beiden Seiten des Ziels, unverändert seit SIMPB |
| 5 keine Linie > 75 %, kein Exploit über dem Band | max. 73,0 % (300) bzw. 70,9 % (800); stall_offers 48,0, late_accept 45,7, late_look 56,0, never_plant 0, overstock_only 0 % | max. 60,8 %; never_answer 11,2, last_second 46,4, never_plant 0 % | erfüllt |
| 6 Dauergebühr ≤ ~30 %, keine Todesspirale | keine Dauergebühr; „pleite und leer“: cruel_auto 0 %, Erstspieler 3,0 %, humane 19,3 %, jeweils kurz vor dem 3. Strike | broke: cruel_auto 1,2 %, Erstspieler 12,4 %, humane 6,4 % | erfüllt |
| 7 Q3 mit 2 Plants machbar | größte Fillet-Order (11) 50 s auf zwei Plants, typisches Paar ~90 s, schlimmstes Paar Fillet 11 + Sausage 32: 99 s gegen 100-120 s | – | erfüllt (vorher 109 s, eng) |

Nebenwerte (sim_v5): Strikes P50 Erstspieler 15,9 / 17,2 / 18,1 min, humane 5,8 / 10,6 / 12,1 min, cruel_auto 17,8 / 19,2 / 19,7 min. Keine Klippe bei 7:00 oder 14:00. Filler Mix und Harvest Blend bleiben auf jeder Linie bei 0 % befördert. Das ist gewollt.

Ziel 3 in der Review-Sim: Ihr Erstspieler baut nie eine zweite Plant, und ein Viertel wechselt auf Filler Mix. Der Wert stieg von 3,9 auf 4,6 % (GrowMax-Finder). Weiter käme er nur über eine Zahl, die auch die Profis hebt. Eine Regel nur für Ein-Plant-Höfe lehne ich weiterhin ab. Die offene Playtest-Frage aus SIMP2 bleibt.

Hebel ab jetzt:

| Hebel | Wirkung |
|---|---|
| Plant-Wachstum 2,2 → 2,4 (gemessen) | beste Linie sim_v5 -2 Punkte, Review-Sim -5 bis -6. Erstspieler unverändert. Richtung 2,0 entsprechend umgekehrt (nicht mit Fillet 9 s gemessen) |
| Fillet 9 → 10 s | Linien in sim_v5 -5 bis -11 Punkte, Erstspieler -2, schlimmstes Paar 109 s |
| Q3-Menge x4,6 → x4,7 | Review-Sim -3 bis -5 Punkte, sim_v5 im Rauschen, Ziel 7 bleibt bei 99 s; x4,8 bricht Ziel 7 (108 s) |
| Q3-Frist 110 → 100 s | bricht Ziel 7 (99 s gegen eine kürzeste Frist von ~90-95 s) |

---

## 5. Umsetzungs-Checkliste

Umgesetzt am 2026-11-27 (Compile-Check `SIMP1`: 0 Fehler). Kein Unity-Start, keine Szenen-/Prefab-/Asset-YAML angefasst. Keines der gelöschten Felder war in `Game.unity` serialisiert (OrderManager und ActManager entstehen zur Laufzeit im Bootstrap).

### Orders/Order.cs
- [x] Gelöscht: `ClockFromArrival`, `AutoAccepts`, `CanDecline`.
- [x] Kommentare der `OrderState`-Werte angepasst; `TimeFraction` ist in Offered und Accepted `TimeLeft / Deadline`. `OfferWindow == 0` heißt jetzt „kam angenommen an“.

### Orders/OrderManager.cs
- [x] Felder gelöscht wie geplant, dazu ein `refillDelay = 8f` für alle Fälle. Mit `noDeclineFromAct` ist auch `EconomyBalance.CorporateAdvance` weg.
- [x] Alle geplanten Member gelöscht, auch `SecondsIntoAct` und `secondsInAct`, weil sie keinen Leser mehr haben.
- [x] `HasProducer`: `Meat || ProcessingPlant.AnyExists || GameState.Act >= 2`.
- [x] `Tick`: Ankündigungen, Final Deliveries, Verfallsbaum und Vorschuss-Prüfung sind raus. Pro Order (nicht Mandatory) gilt `TimeLeft -= dt` in Offered und Accepted. Endet das Fenster, folgt `Accept` mit dem Notice „Not declined in time: "X" is yours. m:ss left.“. Bei `TimeLeft <= 0` folgt `Miss`. Ein Schutzzweig nimmt ein noch angebotenes Angebot vorher an, er greift bei den heutigen Zahlen nie.
- [x] `Accept`: setzt nur `State = Accepted`, die Zeit bleibt unverändert (Mandatory: `NoDeadline`).
- [x] `Decline`: Notices „Declined. Declines left this quarter: n.“ bzw. „Declined. No declines left this quarter.“, bei leerer Quote „No declines left this quarter.“. Der Pflichtvertrag wird mit „Your first contract cannot be declined.“ abgewiesen, das ersetzt das alte `CanDecline = false`.
- [x] **Zusätzlich**, damit Regel 4 ohne Sonderzustand gilt: `AcceptOpenOffers()`. Ist die Quote auf 0 (nach der letzten Ablehnung und beim Aktwechsel auf Q3), gehören alle offenen Angebote dem Spieler. Ein Angebot ohne Ablehnmöglichkeit gibt es dadurch nicht mehr, darum entfällt der Auto-Chip ganz (siehe OrderUI).
- [x] `SpawnOffer`: Rampen und Strafe sind raus. `TimeLeft = deadline` beim Spawn, Fenster `firstTimed ? firstOfferWindow : offerWindow`. Bei `declinesLeft == 0 && !first` entsteht das Angebot als Accepted (`OfferWindow = 0`, `OrderAccepted` wird gefeuert, Notice „New order: X. No declines left, it is yours.“). Der Pflichtvertrag bekommt `Deadline = TimeLeft = NoDeadline`.
- [x] `HandleActChanged`: eine einzige Notice „Qn targets in effect: …“ aus `RatchetSummary(act, mult)`, dieselben Konfigurationswerte wie im Memo. Die `CanDecline`/`AutoAccepts`-Schleife ist ersetzt durch `AcceptOpenOffers()` bei Quote 0.
- [x] `DeclineAllowed`: `Offered && !Mandatory && declinesLeft != 0`.
- [x] `CloseOrder(o, state)` ohne Delay-Parameter, einheitlich `refillDelay`.
- [x] `firstTimedGiven` bleibt nur für den +90-s-Bonus und das 45-s-Fenster.
- [x] Neue Lese-API: `DeclineQuota(act)`, `PayFactor(act)`, `DeclineWindow`, `FirstContractClient`, `SpotShare`, `RatchetSummary(act, mult)`.

### Corporate/ActManager.cs
- [x] Q2- und Q3-Memo und -Announce wie vorgeschlagen, mit Platzhaltern {4} Frist, {5} Lohnabzug %, {6} Ablehnungen. Die Werte kommen aus dem OrderManager, `FormatActText()` füllt Memo und Announce. „Idle pen capacity“ ist weg.
- [x] `AnnounceCapacityNote`: Q2 ohne Plant hängt „Build a Processing Plant before the review.“ an, der Q3-Hinweis „second processing line“ bleibt.
- [x] Inspector-Tooltips von `memo`/`announce` nennen die neuen Platzhalter.

### Corporate/UtilisationLevy.cs
- [x] Datei und `.meta` gelöscht, `Ensure<UtilisationLevy>` aus `GameBootstrap` entfernt.
- [x] PenInspector: `levyLine` samt Tooltip raus. InspectorModel: nur noch „empty: restock (B, or N for all pens)“. AlertFeedUI: leerer Stall ist Idle ohne Abgabe, Q2-Vorankündigung „, Mince / Sausage / Fillet orders start“. Kommentar in PenPanelUI angepasst.

### Manager/ResourceManager.cs
- [x] `EconomyBalance.CorporateAdvance` gelöscht.

### Debug/AutoPlayBot.cs
- [x] `AdvancePaid`-Abo, `HookOrderManager`, `subscribedOrders` und `summary.advances` entfernt. Den toten Zweig „OfferTimeLeft < 3 → Accept“ habe ich ebenfalls entfernt, weil das Fenster jetzt von selbst annimmt.

### Buildings/FeedStandingOrder.cs, UI/Inspectors/FeedStoreInspector.cs
- [x] `Markup` und der Markup-Parameter von `TopUp` gelöscht, „(incl. handling)“ gestrichen. Tooltip: „… Buys sacks at the normal price. Stops when the budget is empty.“, Preiszeile „ per sack.“.

### Pen/PenCrises.cs
- [x] `cashSurchargePer1000` und der Block in `Cost()` gelöscht.

### UI/OrderUI.cs
- [x] Board-Warnzeile: nur ab Q2 ohne Plant, „No Processing Plant: Mince, Sausage and Fillet orders will fail“. Tooltip „From Q2 Corporate orders every product. Click: place a plant (3).“
- [x] „No new orders this year.“ entfernt.
- [x] Kartenzeile, **abweichend vom Plan**: Die Timer-Spalte zeigt bei Angebot und Auftrag dieselbe eine Uhr (`TimeLeft`). Deshalb trägt die Kundenzeile keine zweite Zeitangabe, sondern das, was sich unterscheidet:
  - Angebot: „<rot>Yours in 0:18</rot> · Client“ (Regel 3)
  - angenommen angekommen: „Client · no declines left“ (Regel 4)
  - sonst: nur der Kunde
- [x] Auto-Chip vollständig entfernt (Feld, Aufbau, Tooltip). Der Zustand „angeboten, aber nicht ablehnbar“ existiert für normale Aufträge nicht mehr. Der Pflichtvertrag zeigt wie bisher keinen Chip.
- [x] Decline-Tooltip: „Declines left this quarter: n. Declining is free.“
- [x] Karten-Tooltip, angeboten: „The clock started when the order arrived: m:ss left. Not declined within m:ss, it is yours.“ plus StakesFull. Angenommen: „x/y delivered, m:ss left.“ plus ggf. „It arrived accepted: no declines left this quarter.“
- [x] Timer-Tooltip: „Time left to deliver. The clock starts when the order arrives and stops while the game is paused.“
- [x] Accept-Tooltip: „Take the order now: docks and plants start working for it. The clock already runs.“
- [x] Machbarkeitschip: `horizon = o.TimeLeft`. `StakesFull` bleibt.

### Corporate/TutorialDirector.cs
- [x] `PlantGraceLeft` gelöscht. Plant-Schritt ab Q2 ohne Plant: „From Q2 Corporate orders Mince, Sausage and Fillet! Build a Processing Plant (key).“ (in beiden Textvarianten).
- [x] Uhr-Zeile: „This one has a clock, and it is already running! Decline within N s or it's yours. Miss it and Corporate writes a strike.“ N ist das tatsächliche Fenster der Karte (45 s beim ersten befristeten Auftrag).

### UI/MarblesUI.cs, UI/MarblesLines.cs
- [x] Review-Ansage: „empty pens get billed“ ersetzt durch die Plant-Zeile, nur ohne Plant.
- [x] MarblesLines: „New order in. Decline it now or it's yours. Corporate notices both.“

### Core/GameKeys.cs, UI/HelpOverlayUI.cs, UI/PauseMenuUI.cs
- [x] `GameKeys.RuleBook` (`string[8]`) und `GameKeys.RuleBookText()`. Die Zahlen (Strike-Limit, Fenster, Quoten, Dock-Anteil, Pflichtkunde) kommen aus dem OrderManager.
- [x] HelpOverlayUI: Block „Rules“ mit den acht nummerierten Sätzen unter dem Fluss. Er wird bei jedem Öffnen neu gefüllt. Das Panel wächst von 640 auf 860 px, Tasten und Legende rücken um 220 px nach unten. `RulesLine` bleibt die Kopfzeile.
- [x] PauseMenuUI unverändert.

### UI/Inspectors/DockInspector.cs (zusätzlich, Regel 7)
- [x] Surplus-Tooltip: „Goods no order needs are sold at the Shipping Dock for half price, after a few seconds. …“. Preiszeile beginnt mit „Surplus sells for half price: …“.

### Docs und Sim (offen, nicht Teil dieser Code-Runde)
- [x] `Docs/Prototype/Balance/sim_v5.py` spielt das neue Regelwerk direkt (gelöschte Mechaniken auch dort entfernt), README-Abschnitt „Regeln vereinfacht (SIMPB)“. Nachgetunt: `PlantCostGrowthPerPlant` 1,4 → 1,6 in `Bootstrap/GameBootstrap.cs` (Compile-Check `SIMPB1`: 0 Fehler).
- [x] Gegengerechnet mit der neuen Review-Sim (`scratchpad/simprev1/rsim.py`, spielt das neue Regelwerk; `bal2rev/ind.py` ist damit ersetzt). Ergebnis und Abweichungen in Abschnitt 4, „SIMP2“.
- [ ] `Docs/UI/ui-spec.md` (Order-Karte ohne Auto-Chip, Hilfe mit Rules-Block) und `Docs/Review/flow-review.md` (F02, F03, F04, F18) nachziehen.
- [ ] Playtest im Editor: Hilfe-Panel bei 860 px Höhe und großer UI-Skalierung prüfen; Kundenzeile „Yours in 0:18 · MegaMart Regional“ neben dem Stock-Chip auf Abschneiden prüfen.
- [x] Compile-Check: `check.sh SIMP1` → „0 Fehler“.

### SIMP2 (Review-Runde 2, Compile-Check `SIMP2`)
- [x] Sim-Lücke gefunden und geschlossen: kein Codeunterschied, sondern die fehlende Spar-Linie in sim_v5 (Abschnitt 4, „SIMP2“). `sim_v5.py`: neue Linien `save_hard`, `save_hard13` (`Sim.reserve` hält ab Q2 den Plantpreis zurück), `first_blend`, `first_filler`; Parameter `pen_start_feed` (= `Pen.startFeed`).
- [x] `Corporate/ActManager.cs`: Q3 `targetMultiplier` 3,9 → **4,6**. Memo, Vorankündigung, `RatchetSummary` und HUD lesen den Wert aus der Konfiguration, kein Text war fest eingetippt (`grep 3.9` in `00_Scripts`: nur Kommentare, angepasst).
- [x] `Buildings/ProcessingPlant.cs`: Fillet `SecondsPerBatch` 12 → **10 s**. Plant-Inspector und Tooltips lesen die Rezeptzeit, nichts fest eingetippt.
- [x] `Orders/OrderManager.cs`: Tooltip von `deadlinePerAct` korrigiert („Time to deliver … counted from the order's arrival (rule 3)“; vorher noch „once accepted“), Kommentar mit dem neuen schlimmsten Paar (109 s). Frist bleibt 180 / 165 / 110 s.
- [x] `Bootstrap/GameBootstrap.cs`: `PlantCostGrowthPerPlant` bleibt 1,6, Kommentar: schwacher Hebel, trägt Ziel 1 nicht mehr.
- [x] `Corporate/TutorialDirector.cs`: Futter-Schritt nennt den ganzen GrowMax-Zug (kaufen und im Stall wählen), bzw. nur Nachkauf, wenn der Stall schon auf GrowMax steht. Der SendReady-Nudge bietet „switch to GrowMax“ nur an, wenn der Stall nicht darauf steht.
- [x] Geprüft und verworfen, Kommentar an der Stelle: `Pen.startFeed` = GrowMax (bleibt Standard) und 60 GrowMax zum Start (`ResourceManager.startingAmounts` bleibt 500 / 60 / 60 / 10).
- [x] Keine neue Regel, kein neuer UI-Text außer den zwei Tutorial-Zeilen. Regelbuch (`GameKeys.RuleBook`), Hilfe, Memos und Karten unverändert. Pflichtvertrag, Kamera-Pan und Auswahl-Umrandung nicht berührt. Kein Unity-Start, keine Szenen-/Prefab-Änderung.
- [x] Compile-Check: `check.sh SIMP2` → „0 Fehler“.
- [ ] Playtest: Wechselt ein echter Erstspieler nach dem Futter-Schritt auf GrowMax, und baut er in Q2 eine zweite Plant? Davon hängt ab, ob Ziel 3 auch im Review-Modell (befördert 2-4 %) hält.

### SIMPB2 (Nachtuning, Compile-Check `SIMPB2`)
- [x] `sim_v5.py` erneut gegen den C#-Code geprüft (Regelwerk und Zahlen). Neue Zahlen `plant_growth` 2,2 und Fillet 9 s, neue Linien `save_hard11`, `save_hard12`, `save_plant2_11`, `save_plant2_12`.
- [x] `Bootstrap/GameBootstrap.cs`: `PlantCostGrowthPerPlant` 1,6 → **2,2** (2. Plant $800 / $920 / $1040), Kommentar und Summary angepasst.
- [x] `Buildings/ProcessingPlant.cs`: Fillet `SecondsPerBatch` 10 → **9 s**.
- [x] Nur Kommentare: `Corporate/ActManager.cs`, `Orders/OrderManager.cs` (schlimmstes Paar 99 s), `Buildings/FeedStore.cs`.
- [x] Keine neue Regel, kein neuer Spielertext. Regelbuch, Hilfe, Memos, Karten, Pflichtvertrag, Kamera-Pan und Auswahl-Umrandung unverändert. Kein Unity-Start, keine Szenen-/Prefab-/Asset-Änderung, kein Commit.
- [x] Compile-Check: `check.sh SIMPB2` → „0 Fehler“.
- [ ] Playtest wie SIMP2: Findet ein Erstspieler GrowMax? Kauft ein guter Spieler die $800-Plant in Q2?
