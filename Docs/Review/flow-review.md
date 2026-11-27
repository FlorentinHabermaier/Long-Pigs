# Long Pigs – Flow-Review (GameFlow-Heuristiken)

Stand: 2026-11-27 · Grundlage: 4 heuristische Code-Reviews (GameFlow nach Sweetser & Wyeth, Erstspieler/Onboarding nach PLAY & Pinelle, UI-Usability nach Pinelle & Nielsen, Challenge/Balance). Kein Live-Play, alle Befunde aus dem Code nachvollzogen. Duplikate wurden zusammengeführt, Kernbelege vom Lead stichprobenartig gegengeprüft.

## Kurzfazit

Der Flow ist **noch nicht clean**, aber das Fundament stimmt. Die Immersion (Marbles' Tonwechsel, Euphemismen, eskalierende Memos, Ratchet unabhängig von der Leistung) ist die klare Stärke und trägt das Spielgefühl. Das Problem liegt im Pacing: Der Lauf hat drei harte Kanten statt einer stetigen Kurve. Das sind ein Leerlauf von ca. 3 Minuten zu Beginn, ein doppelter Klippensturz um 9:00 (verarbeitete Bestellungen ohne Plant **und** Auto-Accept in derselben Sekunde) und ein Act-3-Einstieg ohne Rampe (Volumen x2,06, Deadline -23 %, keine Ablehnungen). Dazwischen fehlt dem Spieler Feedback, ob ein Angebot überhaupt erfüllbar ist. Strikes fühlen sich dadurch eher zufällig als selbstverschuldet an. Das Tutorial ist ereignisgetrieben und gut gebaut. Es überspringt aber genau beim Act-2-Start den Plant-Schritt, also die Lektion, die in diesem Moment Pflicht wird. Außerdem schützt es die falsche Bestellung, denn die Pflicht-Erstbestellung bekommt Bonuszeit, die sie nicht braucht. Hinzu kommt ein Exploit: Wer die Pflichtbestellung nie annimmt, blockiert für den ganzen Lauf einen von zwei Slots und hebelt damit den Ratchet aus. Ein gutes Spielerlebnis entsteht derzeit für Spieler, die das System schon kennen. Für Erstspieler entstehen Frust-Spitzen an Stellen, an denen das Spiel Spannung aufbauen will.

## Bewertung pro Heuristik

| Element | Note (1-5) | Begründung |
|---|---|---|
| Concentration | 3 | Ein Inspector zur Zeit und pausierende Krisen sind gut. Dagegen stehen der Leerlauf am Anfang und die Nachrichtenflut bei 7:00 (4 Feed-Zeilen, 20 s Lebensdauer). |
| Challenge | 2 | Act 2 hat eine echte Rampe, aber 9:00 und 14:00 sind Klippen. Der Act-1-Restock-Gap hängt nicht vom Können ab. |
| Player Skills | 3 | Das Tutorial liest Live-Status. Es lehrt aber „90 kg = ready“, was nach dem Restock nicht trägt, und überspringt den Plant in Act 2. |
| Control | 3 | Hotkeys, Speed und Undo sind vorhanden. Act 3 nimmt fast alle Verben weg, das End-Screen bietet nur Restart, und Belt-Undo ist unzuverlässig. |
| Clear Goals | 3 | Strike-Zeile und Review-Uhr sind gut. Für die Act-2-Ziele (Plant bis 9:00, Auto-Accept) gibt es keinen persistenten Countdown. |
| Feedback | 3 | Order-Karten sind gut lesbar, haben aber keine Machbarkeitsprognose. Der Stakes-Hinweis wird nie angezeigt, und die Crowding-Ursache wird nie genannt. |
| Immersion | 4 | Die stärkste Säule: Marbles, Memos, Glitch-Text in Act 3, Namen werden zu IDs. |
| Social | n/a | Einzelspieler |
| Usability: Konsistenz / Terminologie | 3 | Tutorial-Begriffe und hartkodierte Tasten weichen von der UI ab, und „Harvest“ hat drei Bedeutungen. |
| Usability: Fehlervermeidung / Recovery | 3 | Bestätigungen und Gründe für deaktivierte Buttons sind gut. Ein Feed-Chip-Klick kauft sofort, und Ziffern-Tasten können Krisenoptionen auslösen. |
| Usability: Lesbarkeit / Skalierung | 3 | Kein Overlap bei 16:9, aber bei 720p sind es ca. 10,7 px Mindestschrift, und das Krisenmemo ignoriert die UI-Skalierung. |

## Probleme (nach Schwere)

### F01 – Unangenommene Pflicht-Erstbestellung blockiert dauerhaft einen Slot
- **Schwere:** Blocker
- **Heuristik:** Challenge (keine dominante Strategie)
- **Wann:** ganzer Lauf, ab 0:12
- **Problem:** Die erste Bestellung läuft nie ab, wird nie auto-akzeptiert und hat keine Deadline. Wer nie „Accept“ klickt, hält damit einen von zwei Slots für alle drei Akte belegt. Corporate kann dann nur eine Bestellung gleichzeitig schieben, und der Ratchet bricht weg. Im Sim steigt cruel_auto von 48,8 % auf 96 % Promotion, Erstspieler von 0 % auf 30 %. Die Karte („Corporate waits – patiently“) macht den Trick leicht auffindbar.
- **Beleg:** Orders/OrderManager.cs:298 (`if (o.Mandatory) continue;`), :624 (AutoAccepts = !first), :627 (Mandatory = first), :733-734, Refill nur bei `orders.Count < slotCount` (:278/:285).
- **Lösungsvorschlag:** Die Pflichtbestellung behält ihr Angebotsfenster (45 s). Läuft es ab, wird sie automatisch angenommen und bleibt Mandatory mit NoDeadline. Es gibt also kein Lapse und keinen Strike, aber der Slot bleibt nicht ewig im Status „Offered“.

### F02 – Act-2-Ziel „Plant bis 9:00“ ist nur ein 20-s-Toast, und das Tutorial überspringt den Plant-Schritt
- **Schwere:** Major (zusammengeführt aus 3 Reviews)
- **Heuristik:** Clear Goals, Player Skills, Concentration
- **Wann:** 7:00-9:00
- **Problem:** Das wichtigste Zwischenziel wird einmal angekündigt und konkurriert mit ca. 4 anderen Meldungen um 4 Feed-Zeilen. Es gibt keinen Countdown. Das Q2-Announce erwähnt den Plant nicht. `TutorialDirector.OnActChanged(2)` springt auf AutoShip/BeltOut, wodurch „Plant bauen“ hinter die Belts rutscht. PlantChoice verweist auf einen Plant, der vielleicht nicht existiert.
- **Beleg:** OrderManager.cs:727-728, AlertFeedUI.cs:41-42, Corporate/TutorialDirector.cs:422-425, :742-746, ActManager.cs:61.
- **Lösungsvorschlag:** Ist in Act 2 kein Plant vorhanden, springt das Tutorial auf den Plant-Schritt (mit Countdown im Text). Dazu kommt eine persistente Zeile „Processing line required in m:ss“ im Order-Board, und der Plant wird in den Q2-Announce-Text aufgenommen.

### F03 – Doppel-Klippe 9:00: verarbeitete Bestellungen ohne Plant und Auto-Accept gleichzeitig
- **Schwere:** Major
- **Heuristik:** Challenge
- **Wann:** 9:00
- **Problem:** Beide Act-2-Gnadenfristen sind 120 s lang und laufen zusammen ab. Ohne Plant sind ca. 5 von 6 Angeboten unerfüllbar. Sind die 2 Ablehnungen verbraucht, nimmt Corporate sie an, und ca. 150 s später folgen Strikes. Ein überlesener Toast kann so den Lauf beenden.
- **Beleg:** OrderManager.cs:49, :54, :139-153, :315-326, :60.
- **Lösungsvorschlag:** Verarbeitete Angebote werden nie auto-akzeptiert, solange `!ProcessingPlant.AnyExists`. Sie verfallen dann als kostenlose Ablehnung, ohne Strike und ohne Verbrauch der Quote. Zusätzlich wird die Auto-Accept-Frist auf 150 s gestaffelt.

### F04 – Act 3 ohne Rampe: Volumen x2,06, Deadline -23 %, keine Ablehnungen, kein Kapazitätshinweis
- **Schwere:** Major (zusammengeführt aus 2 Reviews)
- **Heuristik:** Challenge, Feedback
- **Wann:** 14:00
- **Problem:** Um 14:00 ziehen alle Hebel in derselben Sekunde an. Mit einem einzigen Plant sind typische Act-3-Bestellpaare physisch nicht in 115 s machbar, und nichts sagt dem Spieler, dass er eine zweite Linie braucht. 91 % der ersten Strikes fallen in die letzten 3,6 Minuten.
- **Beleg:** ActManager.cs:61/:67 (1.6 → 3.3), OrderManager.cs:593 (Rampe nur bei act == 2), :37, :56, :60; ProcessingPlant.cs:74-78 (Rezeptzeiten).
- **Lösungsvorschlag:** Die Rampe wird verallgemeinert, für Act 3 auf ca. x2,3 in den ersten 90 s. Wenn das Act-3-Announce kommt und weniger als 2 Plants stehen, folgen ein Hinweis von Marbles und Corporate sowie eine Notice „a second processing line is needed“. Der Ratchet bleibt monoton.

### F05 – Angebote ohne Machbarkeitssignal
- **Schwere:** Major
- **Heuristik:** Feedback, Control
- **Wann:** jedes Angebot, besonders 3:40-7:00 und ab 9:00
- **Problem:** Die Karte zeigt nur „Lager / benötigt“. Nach einem Restock steht dort fast immer 0/N, und Accept/Decline wird zum Glücksspiel.
- **Beleg:** UI/OrderUI.cs:288-300, :411-418; OrderManager.cs:35.
- **Lösungsvorschlag:** Ein Prognose-Chip auf der Karte (grün/gelb/rot, „~N in 3:00“) aus Lager, Butcher-Meat, Dock und Belts sowie den Einheiten im Pen, die innerhalb der Deadline das Ship-from-Gewicht erreichen. Der Chip erscheint auch im Accept-Tooltip.

### F06 – Leerlauf am Anfang: ca. 3 Minuten Zuschauen
- **Schwere:** Major (zusammengeführt mit Erstspieler-Befund „nur Warten, Early-Send wirft Fleisch weg“)
- **Heuristik:** Concentration, Challenge
- **Wann:** 0:12-3:00
- **Problem:** Die Starter-Einheiten wiegen 60-66 kg und brauchen ca. 3 min bis 90 kg. „Harvest all“ ist bis dahin deaktiviert. Feed- und Build-Lektionen kommen erst nach der Lieferung, und 2x/3x wird nie erwähnt. Der Nudge „send someone early“ verschweigt den Ertragsverlust (70 kg → 2 Cuts statt 5). Die Designkonstante (70 kg, ca. 2 min) ist veraltet und unbenutzt.
- **Beleg:** Bootstrap/GameBootstrap.cs:874-884, Manager/ResourceManager.cs:393-395, PenSimulation.cs:70, TutorialDirector.cs:589, :627, :688-695.
- **Lösungsvorschlag:** Starter auf 72-78 kg setzen (erste Ernte bei ca. 1:30). Den SendReady-Text an ReadyCount koppeln („about Ns to go, speed up with F2“). Den Early-Send-Nudge mit Ertragshinweis ergänzen. Die veraltete Konstante korrigieren.

### F07 – Act-1-Restock-Lücke: neue Einheiten brauchen 5-6,5 min, während 180-s-Bestellungen weiterlaufen
- **Schwere:** Major
- **Heuristik:** Challenge, Player Skills
- **Wann:** 3:40-7:00
- **Problem:** Der eigentliche Hebel, also eine niedrigere Erntegrenze, versteckt sich als „Ship from“ im Automation-Block. Sein Tooltip beschreibt nur Auto-Ship, obwohl er auch G steuert. Das Tutorial lehrt „90 kg = ready“.
- **Beleg:** UI/PenPanelUI.cs:24, :175-181; UI/Inspectors/PenInspector.cs:108-113; PenSimulation.cs:330-340; OrderManager.cs:32, :37.
- **Lösungsvorschlag:** Den Stepper neben „Harvest all“ legen („Harvest from 75 kg“) und den Tooltip ehrlich formulieren. Nach dem ersten Restock folgt eine Tutorial- bzw. Marbles-Zeile zu leichteren Einheiten.

### F08 – Die erste Bestellung mit echter Deadline bekommt keinen Lernschutz, und der Stakes-Hinweis wird nie gezeichnet
- **Schwere:** Major (zusammengeführt mit „Order-Memos/Stakes-Hint erreichen die Karte nie“)
- **Heuristik:** Player Skills (sicherer Lernraum), Feedback
- **Wann:** 0:52-4:00
- **Problem:** `firstOrderBonusTime` und `firstOfferWindow` hängen an `first`, also an der Pflichtbestellung ohne Deadline, und verpuffen dort. Die zweite Bestellung ist die erste, die einen Strike kosten kann, und bekommt keinen Schutz und keine Erklärung. `ShowStakesHint` wird von keiner UI gelesen. Auch die Memos (Euphemismus-Stimme) erscheinen nur im Tooltip.
- **Beleg:** OrderManager.cs:603-627, :414; Orders/Order.cs:33; grep: kein Leser von ShowStakesHint; OrderUI.cs:375.
- **Lösungsvorschlag:** Bonuszeit und langes Angebotsfenster gehen an die erste nicht-pflichtige Bestellung. Bei gesetztem ShowStakesHint zeigt die Karte eine Stakes-Zeile, sonst das Memo kursiv. Dazu kommt eine einmalige Marbles-Zeile beim ersten Deadline-Auftrag.

### F09 – Deliver-Schritt empfiehlt V, aber V beliefert zuerst die andere Bestellung
- **Schwere:** Major
- **Heuristik:** Feedback (der Hinweis zeigt auf das Falsche)
- **Wann:** ca. 3:00, erste Lieferung
- **Problem:** Deliver all sortiert nach TimeLeft, und die Pflichtbestellung hat 99999. V beliefert also Karte 2, und der Hinweis kippt auf „have 0“.
- **Beleg:** TutorialDirector.cs:593, :632, :704-712, :828-831; UI/OrderUI.cs:483-490.
- **Lösungsvorschlag:** Im Deliver-Schritt auf den Karten-eigenen Button verweisen. V nur nennen, wenn genau eine angenommene Bestellung existiert.

### F10 – Game Over markiert das Tutorial als gesehen, ohne Replay oder Skip
- **Schwere:** Major
- **Heuristik:** Help on demand, Recovery
- **Wann:** zweiter Lauf nach einem frühen Scheitern
- **Problem:** `Finish(false)` setzt immer `TutorialSeen`. Genau der Spieler, der gescheitert ist, bekommt danach den stillen Modus. `SkipTutorial()` hat keinen Aufrufer.
- **Beleg:** TutorialDirector.cs:420, :447-449, :509-514, :547-550; PauseMenuUI.cs (kein Tutorial-Eintrag).
- **Lösungsvorschlag:** Seen nur bei `completed` oder ab dem Plant-Schritt setzen. Im Pausemenü kommen „Replay tutorial“ und „Skip tutorial“ hinzu.

### F11 – Belt-Undo kann Umleitungen nicht rückgängig machen und löscht ggf. den vorherigen Run
- **Schwere:** Major
- **Heuristik:** User Control & Freedom
- **Wann:** beim ersten Umrouten eines Bands und Strg+Z innerhalb von 10 s
- **Problem:** Ein Drag, der nur umleitet, zeichnet nichts auf. Strg+Z löscht dann den letzten gebauten Run, und Richtungen werden nie wiederhergestellt.
- **Beleg:** Automation/BuildingSystem.Belts.cs:226-238; Core/PlacementUndo.cs:52-60, :72-99.
- **Lösungsvorschlag:** Umgeleitete Tiles mit ihrer vorherigen Richtung aufzeichnen. RecordRun ersetzt den Datensatz immer, und Undo stellt die Richtungen wieder her.

### F12 – Crowding-Krisen sind praktisch tot (Ursache wird nie genannt, Act-3-Plague feuert nie)
- **Schwere:** Major
- **Heuristik:** Feedback (nachvollziehbare Konsequenzen)
- **Wann:** ganzer Lauf, sobald überbelegt wird
- **Problem:** Die Dichte endet bei 14/9 (1,556), Crowd also maximal bei 0,26. Die Ursachenzeile braucht > 0,3 und Plague > 0,5. Bis 12/9 gilt ein Pen sogar als „calm“, und Überbelegung wirkt dadurch kostenlos.
- **Beleg:** Pen/PenCrises.cs:91-94, :447-449, :491, :517-518, :1109; Pen/Pen.cs:96, :321.
- **Lösungsvorschlag:** Den Crowd-Span auf den realen Bereich messen (HardLimit/Capacity − comfortableDensity), sodass das Hard-Limit Crowd = 1 ergibt. Die Ursachenzeile ab Dichte > 1,0 einblenden.

### F13 – Balance-README und sim_v4.py beschreiben ein älteres Spiel
- **Schwere:** Major (Prozess)
- **Heuristik:** Challenge-Balance
- **Wann:** n/a
- **Problem:** Act 3 steht dort auf x2,3 statt 3,3, GrowMax auf $51 statt $40, außerdem weichen Levy, Preissteigerung, Dichte und Plant-Kosten ab. Die „erfüllt“-Marken gelten für alte Zahlen.
- **Beleg:** Docs/Prototype/Balance/README.md:116; sim_v4.py:63, :74; ActManager.cs:67; FeedStore.cs:52; UtilisationLevy.cs:9-17; PenPanelUI.cs:21; GameBootstrap.cs:617.
- **Lösungsvorschlag:** Die P-Tabelle des Sims auf den aktuellen Stand inklusive der Fixes dieser Runde bringen, neu laufen lassen und die Zieltabelle aktualisieren.

### F14 – Pflicht-Erstbestellung: Marbles sagt „check the deadline“, Tutorial sagt „before the clock runs out“, Timer zeigt „must“
- **Schwere:** Minor (zusammengeführt aus 2 Reviews)
- **Heuristik:** Konsistente Regelkommunikation
- **Wann:** 0:12-3:00
- **Beleg:** MarblesUI.cs:381, MarblesLines.cs:157-160, TutorialDirector.cs:593, OrderUI.cs:310.
- **Lösungsvorschlag:** Eine eigene Marbles-Zeile für die Pflichtbestellung, Tutorial-Text ohne Uhr-Warnung, „no limit“ statt „must“ und kein voller Fortschrittsbalken.

### F15 – Tutorial-Begriffe und Hotkeys passen nicht zur UI, und „Harvest“ hat drei Bedeutungen
- **Schwere:** Minor (zusammengeführt: Terminologie, rebindbare Tasten, Harvest-Mehrdeutigkeit)
- **Heuristik:** Konsistenz, Customizable Controls
- **Beleg:** TutorialDirector.cs:589-816 und :935; PenInspector.cs:90, :102, :122, :125, :240, :366; InspectorModel.cs:210-213; OrderUI.cs:238, :425, :428; MarblesLines.cs:264; ConveyorBelt.cs:394-395; GameKeys.cs:199.
- **Lösungsvorschlag:** Tastennamen über `GameKeys.Name(...)` beziehen, Tutorialtexte aus den UI-Labels bauen und das Feed-Segment „Blend“ statt „Harvest“ nennen.

### F16 – Plant-Schritt sagt „The Plant is working…“, obwohl der Plant im Zustand Reserved/Off steht
- **Schwere:** Minor
- **Beleg:** TutorialDirector.cs:728-733; ProcessingPlant.cs:45.
- **Lösungsvorschlag:** Eigene Texte für Reserved, Off und AwaitingInput. „Working“ nur bei Processing.

### F17 – Restock-Lektion erscheint nur bei komplett leerem Pen, und die Wachstumszeit ist zu knapp angegeben
- **Schwere:** Minor
- **Beleg:** TutorialDirector.cs:467, :716-717.
- **Lösungsvorschlag:** Auslösen ab weniger als 3 lebenden Einheiten. Die Zeit aus dem aktuellen Feed-Profil berechnen.

### F18 – Jahresende abrupt: späte Bestellungen können nicht mehr scheitern
- **Schwere:** Minor
- **Heuristik:** Feedback, Clear Goals
- **Wann:** 18:05-20:00
- **Beleg:** RunTracker.cs:259-265, :394-397; OrderManager.cs:707-719.
- **Lösungsvorschlag:** Keine neuen Angebote mehr, wenn RunTimeLeft kleiner als die Act-3-Deadline ist. Dazu eine Notice „Final deliveries“.

### F19 – End-Screen nur mit Restart, und der Promoted-Button verspricht eine Fortsetzung, die es nicht gibt
- **Schwere:** Minor (zusammengeführt)
- **Beleg:** EndScreenUI.cs:68-71, :248-265, :705.
- **Lösungsvorschlag:** Einen Quit-Button ergänzen und den Promoted-Text ehrlich formulieren („Report to your new farm“).

### F20 – Feed-Chip in der Statusleiste kauft mit einem Klick für $350-700, ohne Bestätigung
- **Schwere:** Minor
- **Beleg:** UI/ResourceUI.cs:17, :508-530.
- **Lösungsvorschlag:** Zweiklick-Bestätigung und keine Teilkäufe.

### F21 – Krisenmemo ignoriert die UI-Skalierung, und Ziffern-Tasten können 0,45 s nach dem Öffnen eine Option wählen
- **Schwere:** Minor (zusammengeführt)
- **Beleg:** UI/CrisisUI.cs:99, :121, :427, :520-534, :939-943; PauseMenuUI.cs:316-322.
- **Lösungsvorschlag:** Den Scaler beim Öffnen aus `PauseMenuUI.StoredUiScale` setzen. Arm-Delay für Tasten 1,2 s, für Maus weiterhin 0,45 s.

### F22 – Kleinste Schrift bei 1280x720 ca. 10,7 px
- **Schwere:** Minor
- **Beleg:** UI/UITheme.cs:184-188, :2023-2027.
- **Lösungsvorschlag:** Ohne gespeicherte Einstellung die UI-Skalierung bei Bildschirmhöhe < 900 px standardmäßig auf 115 % setzen.

### F23 – Automatisierter Act 3 lässt kaum Verben übrig
- **Schwere:** Minor
- **Heuristik:** Control
- **Problem:** Wer voll automatisiert, schaut im Finale vor allem zu (vgl. Testanleitung: cruel_auto ist zu oft promoted).
- **Lösungsvorschlag:** Ein aktiver Risiko-gegen-Durchsatz-Hebel in Act 3 (z. B. Line-Speed-Push oder Rush-Order). **Nicht in dieser Fix-Runde**, weil es eine Design-Erweiterung ist und erst nach dem Re-Balancing (F13) entschieden werden sollte.

## Was gut funktioniert

- **Immersion:** Marbles wechselt den Ton pro Akt, Namen werden ab Act 2 zu IDs, Act 3 bringt Glitch-Text, und die Memos eskalieren. Der Ratchet läuft unabhängig von der Leistung, und es gibt keinen ethischen Siegpfad. Die Botschaft kommt an.
- **Ereignisgetriebenes Tutorial:** Es hat Live-Status, überspringt bereits erledigte Schritte und zeigt Pointer in der Welt und am Bildschirmrand.
- **Act-2-Rampe:** x1,3 für 90 s, Auto-Accept-Gnadenfrist, Corporate-Vorschuss gegen Soft-Locks und eine Levy, die bei 25 % des Einkommens gedeckelt ist (keine Todesspirale).
- **Order-Karten:** Lager-Chip, Urgent-Puls, Begründung bei deaktiviertem Deliver und Dock-Chip. Deliver all, Dock und Plant-Auto arbeiten konsistent nach Deadline.
- **UI-Grundlagen:** Esc/Back-Stack, PauseService, adaptives HudLayout, Abriss-Bestätigung mit Rückerstattung und rebindbare Tasten mit generierter Hilfe-Tabelle.
- **Krisen:** Sie pausieren die Uhr, haben einen globalen Mindestabstand und einen sichtbaren QA-Countdown.

## Fix-Status

Verifikation am 2026-11-27 (Code-Trace, kein Live-Play). Compile-Check (Tag VERIFY) vor und nach den Nachbesserungen: 0 Fehler.

| ID | Status | Was geändert wurde (Dateien) | Anmerkung |
|---|---|---|---|
| F01 | behoben | Orders/OrderManager.cs, Orders/Order.cs, UI/OrderUI.cs | Pflicht-Angebot signiert sich nach 45 s selbst. **Nachbesserung Verify:** Eine angenommene, aber nie belieferte Pflichtbestellung hielt weiter dauerhaft einen Slot (Exploit „annehmen, nie liefern“, Docks/V liefern sie zuletzt). Corporate schließt sie jetzt beim Wechsel in Act 2 ohne Strike (Notice „closed your first contract ... at quarter end“). |
| F02 | behoben | OrderManager.cs, UI/OrderUI.cs, Corporate/ActManager.cs, Corporate/TutorialDirector.cs | Board-Zeile mit Countdown, Q2-Announce, Tutorial springt auf Plant. **Nachbesserung Verify:** Tutorial nutzt jetzt OrderManager.ProcessedGraceSeconds statt hartkodierter 120 s; Board-Zeile in Act 3 sagt „Corporate signs processed orders anyway“. |
| F03 | behoben | OrderManager.cs, UI/OrderUI.cs | **Nachbesserung Verify (Regression):** Der kostenlose Verfall verarbeiteter Angebote ohne Plant galt für den ganzen Rest des Laufs. Damit war „nie einen Plant bauen“ eine dominante Strategie: In Act 3 sind ca. 7/8 der Angebote verarbeitet und wären alle folgenlos verfallen, der Ratchet greift nur noch über seltene Fresh-Cuts-Bestellungen. Neu: OrderManager.LapsesFreeWithoutPlant() gilt nur in Act 2; ab Act 3 signiert Corporate wieder (angekündigt seit 7:00, Act-3-Notice ohne Plant: „Corporate now signs processed orders anyway. Build a plant.“). Chip und Board-Zeile folgen derselben Regel. |
| F04 | behoben | OrderManager.cs, ActManager.cs | Rampe x2,3 für 90 s, TargetMultiplier bleibt 3,3. Hinweis auf zweite Linie bei < 2 Plants. |
| F05 | behoben | UI/OrderUI.cs, OrderManager.cs | Prognose-Chip „Make ~N in m:ss“, gecacht. Offer-Karten verlieren den Timer-Balken (Text bleibt). |
| F06 | behoben | Bootstrap/GameBootstrap.cs, Manager/ResourceManager.cs, TutorialDirector.cs | Starter 72-78 kg, SendReady mit Restzeit + F2, Early-Send mit Ertrag. |
| F07 | teilweise | UI/Inspectors/PenInspector.cs, TutorialDirector.cs | Stepper „Harvest from“ immer sichtbar im Occupancy-Block, ehrlicher Tooltip, Marbles-Zeile nach Restock. Nicht neben dem Button (Footer in InspectorUI ohne Platz). |
| F08 | behoben | OrderManager.cs, Order.cs, UI/OrderUI.cs, TutorialDirector.cs | Bonuszeit/langes Fenster an erste Deadline-Bestellung, Stakes-Kurzzeile auf der Karte, einmalige Marbles-Zeile. |
| F09 | behoben | TutorialDirector.cs | Verweist auf den Karten-Button, V nur bei genau einer Bestellung. |
| F10 | behoben | TutorialDirector.cs, UI/PauseMenuUI.cs | Seen nur bei Abschluss/Plant-Schritt/Skip; Replay und Skip im Pausemenü. |
| F11 | behoben | Automation/BuildingSystem.Belts.cs, Core/PlacementUndo.cs | Umlenkungen werden aufgezeichnet und beim Undo zurückgedreht. |
| F12 | behoben | Pen/PenCrises.cs | Crowd-Span bis HardLimit, Gewichte skaliert; Plague nur bei echter Überbelegung. Balance neu prüfen. |
| F13 | behoben (BAL1, BAL2, BAL3) | Docs/Prototype/Balance/sim_v5.py, README.md; Corporate/ActManager.cs, Orders/OrderManager.cs, Orders/Order.cs, Buildings/FeedStore.cs, Buildings/ProcessingPlant.cs, Bootstrap/GameBootstrap.cs, UI/OrderUI.cs, UI/Inspectors/PlantInspector.cs, Corporate/UtilisationLevy.cs (Kommentar) | Doku aktuell, aber Ziele verfehlt (cruel_auto 96,5 %, Exploit-Linien 93-99 %). Re-Tune offen. Die F03-Nachbesserung (Act 3 ohne Plant wieder mit Auto-Accept) ist im Sim noch nicht nachgezogen. **BAL1 (Balance-Runde 1):** sim_v5.py auf aktuellem Code (inkl. F03-/F01-Nachbesserung), Re-Tune Act-3-TM 3,3 -> 3,8, Act-3-Deadline 115 -> 110 s, Act-3-Rampe 90 -> 45 s, GrowMax $40 -> $48, neue Kleinregel „von Corporate signierte Angebote: Uhr läuft ab Eingang“; cruel_auto 60 %, Erstspieler 13 % (95 % bis Min. 14), humane 89,5 % gefeuert in Min. 9-15, keine Linie über 70 %, Stall-Exploit 100 -> 56 %; alle 7 Ziele erfüllt. **BAL2 (nach Review-Ablehnung):** Uhr jedes Angebots läuft ab Eingang (Pflichtauftrag und F08 ausgenommen, Live-Countdown auf der Karte und im F05-Chip), Corporate-Signatur kostet 15 %, Act-3-Angebotsfenster 12 s, Meat-Pass-through ohne Hopper-Bedingung, Plant-Auto nur für angenommene Aufträge, Hand-Beladung aus dem Lager +3 s/Batch, 2. Plant x2,4 ($600/690/780), Act-3-TM 3,8 -> 3,6; beste Linie 58,5 % (sim_v5) / 68-71 % (Review-Sim), keine Linie über 72 %, Never-answer 4-21,5 %, Late-Accept 55,5 %, Erstspieler 6,5 % / 9 %, humane nie befördert; Compile-Check BAL2: 0 Fehler. **BAL3 (Ziel 3 nach Review):** nur Zahlen, keine Regel: Act-2-Deadline 150 -> 165 s, Act-2-TM 1,6 -> 1,5, GrowMax $48 -> $44, Act-3-TM 3,6 -> 3,9; Erstspieler 11-12,8 % (sim_v5) / 6,2 % (Review-Sim, vorher 2 %), beste Linie 63,5 % / Grid-Maximum 66,5 %, humane nie befördert (85 % / 78 % gefeuert in Min. 9-15), Pacing-Fixes unverändert; Compile-Check BAL3: 0 Fehler. |
| F14 | behoben | OrderUI.cs, Order.cs, MarblesUI.cs, MarblesLines.cs, TutorialDirector.cs | „no limit“, eigene Marbles-Zeile FirstContract, Tutorial ohne Uhr-Warnung. |
| F15 | behoben | TutorialDirector.cs, GameKeys.cs, MarblesLines.cs, OrderUI.cs, PenInspector.cs, InspectorModel.cs, ConveyorBelt.cs | Tasten über GameKeys.Name, Feed-Segment „Blend“. Bau-Ziffer „(3)“ bleibt (nicht rebindbar). |
| F16 | behoben | TutorialDirector.cs | Plant-Note nach PlantState. |
| F17 | behoben | TutorialDirector.cs | Restock ab < max(3, Kapazität/3), Zeit aus Futterprofil. |
| F18 | behoben | OrderManager.cs, UI/OrderUI.cs | „Final deliveries“ ab RunTimeLeft < Act-Deadline (ca. 18:05), offene Angebote zurückgezogen. Nebeneffekt: kein Corporate-Vorschuss mehr in den letzten 115 s (unkritisch). |
| F19 | behoben | UI/EndScreenUI.cs | Quit-Button, ehrlicher Promoted-Text. |
| F20 | behoben | UI/ResourceUI.cs | Zweiklick-Bestätigung, keine Teilkäufe. |
| F21 | behoben | UI/CrisisUI.cs | Skalierung beim Öffnen, Tasten-Arm-Delay 1,2 s, gehaltene Ziffern ignoriert. |
| F22 | behoben | UI/PauseMenuUI.cs | Default 115 % bei Höhe < 900 px. |
| F23 | offen | – | Bewusst nicht in dieser Runde (Design-Erweiterung nach Re-Balancing). |

### Verbleibende offene Probleme
- **F13 / Balance (Major, Prozess):** Laut sim_v4 sind die Corporate-Ziele nach dieser Runde zu leicht (cruel_auto 96,5 % befördert, Ziel 55-70 %; Erstspieler 50 %). Hauptursachen laut Ablation: Act-3-Rampe und schwerere Starter. Ein Re-Tune der C#-Werte (z. B. Act-3-Rampe kürzer/höher, Deadlines, Levy) steht aus; das Sim sollte vorher die F03-Nachbesserung (Act 3 ohne Plant = Auto-Accept) und das Schließen der Pflichtbestellung zu Act 2 übernehmen. Kein Flow-Blocker, aber das Spiel bietet derzeit zu wenig Druck im Finale.
- **F07 (Minor):** Stepper steht nicht direkt neben „Harvest all“ (Footer-Layout in InspectorUI).
- **F23 (Minor):** Kaum aktive Verben im automatisierten Act 3, verstärkt durch die leichtere Balance.

### Im Live-Playtest prüfen
- Order-Spalte: Kartenhöhe 160 px + Board-Warnzeile + Plant-Warnung; Unterkante gegen Inspector (Grenze 556) bei 1280x720 und 115 % UI-Skalierung.
- Prognose-Chip „Make ~N“: Plausibilität der Schätzung gegen echte Produktion (v. a. verarbeitete Produkte, mehrere Plants), Lesbarkeit der Farben.
- 0:00-3:00: erste Ernte ca. 1:30, Pflicht-Angebot signiert sich bei Nicht-Klick, Tutorial-Schritte Accept/SendReady/Deliver in richtiger Reihenfolge.
- 7:00: Wechsel in Act 2 mit noch offener Pflichtbestellung (neue Schließung), Tutorial-Sprung auf Plant, Meldungsflut im Feed (Q2-Announce + Plant-Zeile + ggf. Schließungs-Notice).
- 9:00/9:30: verarbeitete Angebote ohne Plant verfallen kostenlos, Auto-Accept ab 9:30.
- 14:00: Act-3-Notice ohne bzw. mit einem Plant; Auto-Accept verarbeiteter Angebote ohne Plant.
- ab ca. 18:05: „Final deliveries“-Notice, leere Karten, sauberer Übergang zum End-Screen (Quit/Restart).
- Krisenmemo bei UI-Skalierung 115 %/130 %; gehaltene Ziffern beim Öffnen.
- Pausemenü: Replay/Skip tutorial, Layout im 660-px-Panel.
- Belt-Undo nach reinem Umrouten; Feed-Chip-Zweiklick.

### Fixer-Protokoll (Einträge der Fix-Pakete)
- F06 (Paket C): behoben - Starter-Einheiten wiegen jetzt 72-78 kg (EconomyBalance.StarterUnitWeightKg = 75 +/- 3, in GameBootstrap verwendet, Anzahl aus StarterUnits); erste Ernte nach ca. 1:30.
- F07 (Paket C): behoben - Gewichts-Stepper aus dem Automation-Abschnitt in den Occupancy-Abschnitt direkt unter die Ready-Zeile verschoben, immer sichtbar, Label "Harvest from" / "Process from", Tooltip nennt Harvest all (G-Taste via GameKeys) und Hands-free-Versand. Wert und Setter unverändert. Abweichung: nicht in der Footer-Zeile selbst, weil der 64-px-Footer (InspectorUI, nicht in Paket C) neben drei Buttons keinen Platz für einen 150-px-Stepper hat.
- F12 (Paket C): behoben - Crowd wird pro Pen gegen HardLimit/Capacity statt gegen saturatedDensity 2.0 gerechnet (volles Pen = Crowd 1; saturatedDensity nur noch Fallback für Stub-Pens). fightCrowdWeight 0.8 -> 0.21, diseaseCrowdWeight 0.6 -> 0.16, damit die Krisenrate bei vollem Pen etwa gleich bleibt. Ursachenzeile erscheint auch bei Density > 1. Act-3-Plague (Crowd > 0.5) nur bei echter Überbelegung. Balance neu simulieren.
- F15 (Paket C, Pen-Seite): behoben - Futter-Segment und FeedShort heißen jetzt "Blend" (Vollname bleibt "Harvest Blend"); "(B)" im leeren Pen-Hinweis kommt aus GameKeys.Name(Buy).
- F19 (Paket C): behoben - End-Screen hat neben Restart einen Quit-Button im gleichen Stil mit derselben Einblend-Sperre (gemeinsame CanvasGroup; Application.Quit bzw. Play-Mode-Stopp im Editor). Promoted-Text: Button "Report to your new farm", Subline "Your old farm has been reassigned. A fresh one awaits - same targets, same smile."
- F21 (Paket C): behoben - Krisenmemo übernimmt beim Öffnen die UI-Skalierung (referenceResolution / StoredUiScale). Ziffern-Tasten erst nach 1,2 s (Maus weiter 0,45 s), und Ziffern, die beim Öffnen gedrückt sind, zählen erst nach dem Loslassen.
- F02 (Paket B, Tutorial-Seite): behoben - OnActChanged(2) springt ohne Plant auf den Plant-Schritt (nur die früheren Schritte werden übersprungen), mit Plant weiter auf AutoShip. In Act 2 ohne Plant zeigen Note und Marbles-Zeile einen Countdown aus OrderManager.SecondsIntoAct gegen die 120-s-Gnadenfrist ("processed orders arrive in 1:12" bzw. "arriving now").
- F06 (Paket B, Tutorial-Seite): behoben - SendReady-Zeile und Note hängen an ReadyCount (jetzt Pen.ReadyCount, also am "Harvest from"-Gewicht): ohne fertige Einheit "about Ns to go" aus schwerster Einheit, Futter-Zuwachs (PenSimulation-Profil) und Erntegewicht, plus Hinweis auf F2 (GameKeys.SpeedUpKey). Early-Send-Nudge nennt den Ertrag, berechnet über Butcher.EstimateMeat (z. B. "70 kg gives 2, 90 kg gives 4").
- F07 (Paket B, Tutorial-Seite): behoben - nach dem ersten Restock einmalige Marbles-Zeile "Lighter units yield less but ship sooner: lower Harvest from when orders are due."
- F08 (Paket B, Tutorial-Seite): behoben - bei der ersten nicht-pflichtigen Bestellung (OrderManager.OrderArrived) einmalige Marbles-Zeile zu Uhr und Strikes, ohne Schrittwechsel; die generische OrderReceived-Zeile wird dafür kurz stummgeschaltet.
- F09 (Paket B): behoben - Deliver-Schritt verweist auf den Deliver-Button der Karte (mit Kundenname). V nur, wenn genau eine Bestellung angenommen ist; sonst der Hinweis, dass V zuerst die früheste Deadline beliefert. Ziel-Bestellung und Rand-Pointer nutzen die angenommene Bestellung mit Lagerbestand.
- F10 (Paket B): behoben - TutorialSeen wird nur gesetzt bei Abschluss, ab dem Plant-Schritt oder bei bewusstem Skip. Neu: TutorialDirector.ResetSeen() und CanSkip. Pausemenü hat eine Zeile "Replay tutorial" (Bestätigung wie Restart, löscht den Key und startet neu) und "Skip tutorial" (nur sichtbar, solange das Tutorial läuft).
- F14 (Paket B, Tutorial/Marbles-Seite): behoben - Deliver-Text bei Pflichtbestellung "No rush on this one, but Corporate is watching!", Accept-Text "No rush on this one". MarblesUI spricht bei Pflichtbestellung den neuen Trigger FirstContract ("Your first contract! No rush. Corporate is very patient. This once."), außer das Tutorial hat OrderReceived gerade stummgeschaltet und erklärt die Bestellung selbst.
- F15 (Paket B, Tutorial-Seite): behoben - alle Tasten im Tutorial über K(GameKeys.Action) bzw. die Ziffern aus dem Build-Katalog; Begriffe wie in der UI: "Hands-free harvesting" / "Auto-dispatch" / "OUTFLOW", "Welcome $x" / "Acquire $x", "Harvest all" / "Process all" (InspectorNames.ProcessVerb), Butcher ab Act 2 "Station". Marbles-Tipp nutzt Token {collectKey}. GameKeys-Hilfetext aktabhängig ("Harvest all ready" / "Process all ready", Auto-Toggle-Name), neues Event GameKeys.Changed bei Rebind/Reset.
- F16 (Paket B): behoben - Plant-Note nach ProcessingPlant.State: Reserved, Off, StorageFull, AwaitingInput (keine Cuts / Auto ohne passende Bestellung / zu wenig Input) mit eigenen Texten; "working" nur bei Processing.
- F17 (Paket B): behoben - Restock-Schritt greift, wenn weniger als max(3, Kapazität/3) lebende Einheiten übrig sind. Wachstumszeit aus dem aktuellen Futterprofil und 40-50 kg Startgewicht berechnet (z. B. "4.5-5.5 min on Harvest Blend").
- F22 (Paket B): behoben - PauseMenuUI.StoredUiScale liefert ohne gespeicherten Wert 115 % bei Bildschirmhöhe < 900 px, sonst 100 %. Gespeicherte Werte bleiben unverändert.
- F01 (Paket A): behoben - Die Pflicht-Erstbestellung behält ihr Angebotsfenster (45 s). Läuft es ab, ruft OrderManager Accept() auf: Mandatory bleibt, NoDeadline, kein Strike, keine Ablehnung verbraucht, kein Lapse. Notice "Corporate signed your first contract for you. No deadline - but they're watching." Die Karte zeigt "Signs itself in m:ss" (Notizzeile + Timer), der Tooltip zeigt den Countdown statt "Corporate waits - patiently". Accept feuert dieselben Events (Tutorial-Schritt AcceptOrder bleibt intakt).
- F02 (Paket A, Orders-Seite): behoben - Neue Getter OrderManager.ProcessedGraceSeconds / AutoAcceptGraceSeconds. Das Order-Board zeigt unter dem Header eine persistente Zeile "Processing line required in m:ss" (Act 2, kein Plant), danach "No processing line: processed orders cannot be filled". Die Zeile ist klickbar (Plant platzieren bzw. auswählen), die Spalte wächst dafür. Das Q2-Announce in ActManager ergänzt ohne Plant "Corporate also expects a processing line by 9:00" (Zeit aus Act-Ende + Grace).
- F03 (Paket A): behoben - Angebote für verarbeitete Produkte werden ohne Plant nie auto-akzeptiert (CorporateSigns). Am Fensterende verfallen sie als kostenlose Ablehnung: kein Strike, keine Quote, kein "No declines left"-Accept. Der Auto-Chip zeigt dann "Lapses m:ss". autoAcceptGraceSeconds 120 -> 150.
- F04 (Paket A): behoben - actThreeRampSeconds = 90 / actThreeRampMultiplier = 2.3 kappen das Angebotsvolumen in den ersten 90 s von Act 3; GameState.TargetMultiplier bleibt 3.3 (Ratchet monoton). Die Act-3-Notice nennt die Rampe, bei weniger als 2 Plants zusätzlich "Q3 volumes need a second processing line." (ebenso im 45-s-Announce von ActManager).
- F05 (Paket A): behoben - Angebotskarten zeigen einen Prognose-Chip "Make ~N in m:ss" (grün >= Bedarf, gelb >= 60 %, rot darunter; rot "No plant" ohne Plant bei verarbeiteten Produkten). Gerechnet aus Lager, Dock, Belts, Butcher-Lager und -Queue, Plant-Hopper/-Lager und Pen-Einheiten, die das Ship-from-Gewicht innerhalb der Deadline erreichen (Ertrag (kg-50)*0.12*Gesundheit, min 1), für verarbeitete Produkte über das Plant-Rezept inkl. Zeitdeckel. Bedarf anderer angenommener Bestellungen wird abgezogen. Gecacht, max. 2x/s pro Bestellung. Die Zeile steht auch im Accept- und Karten-Tooltip. Der Balken entfällt dafür auf Angebotskarten (Timer bleibt).
- F08 (Paket A): behoben - Bonuszeit (+90 s) und langes Angebotsfenster gehen an die erste NICHT-pflichtige Bestellung (firstTimedGiven); ShowStakesHint nur noch auf den ersten Bestellungen mit Deadline. Neue Notizzeile auf jeder Karte: bei ShowStakesHint die Kurzform "Paid on completion · late = +1 strike" (eine Zeile bei SizeSmall; der volle Satz "Paid on completion. Miss the deadline: ..." steht im Tooltip der Zeile, im Accept- und Karten-Tooltip), sonst das Memo kursiv. Kartenhöhe 136 -> 160 (Spaltenunterkante max. ca. 504 < 556 aus InspectorUI). Die einmalige Marbles-Zeile ist nicht Teil von Paket A.
- F14 (Paket A, Orders-Seite): behoben - Angenommene Pflichtbestellung zeigt "no limit" (gedimmt, ohne Pause-/Sanduhr-Icon), der Timer-Balken ist ausgeblendet. Order.TimeFraction liefert für eine angebotene Pflichtbestellung jetzt das Angebotsfenster.
- F15 (Paket A, Orders-Seite): behoben - "(C)" in Deliver-all-Grund und NeedReason über GameKeys.Name(GameKeys.Action.CollectAll). Die Bau-Ziffer "(3)" ist nicht rebindbar und bleibt.
- F18 (Paket A): behoben - Wenn ActManager.RunTimeLeft kleiner als die Basis-Deadline des aktuellen Akts ist (Act 3: 115 s, also ab ca. 18:05), stoppt OrderManager das Spawnen (spawning = false, Refill-Timer gelöscht, offene Nicht-Pflicht-Angebote zurückgezogen) und meldet einmal "Final deliveries: Corporate sends no new orders this year. Close what you signed." Leere Karten zeigen "No new orders this year." RunTracker unverändert.
- F11 (Paket D): behoben - CommitBeltPath merkt sich für jede umgelenkte Kachel (ConveyorBelt, alte Richtung) vor SetDirection. Neue Überladung PlacementUndo.RecordRun(neue Kacheln, Umlenkungen) ersetzt den Eintrag immer, sobald eine der Listen nicht leer ist (die alte RecordRun(List) bleibt und ruft sie auf). Strg/Cmd+Z reißt neue Kacheln mit voller Rückerstattung ab und dreht noch vorhandene umgelenkte Kacheln zurück; Label z. B. "belt run (3 new, 2 turned back)" bzw. "belt re-route (2 tiles turned back)". 10-s-Fenster unverändert. Eine reine Umlenkung macht damit nicht mehr den vorherigen Run rückgängig.
- F20 (Paket D): behoben - Feed-Chip in der Statusleiste: erster Klick schaltet scharf und zeigt unter dem Chip "Buy 5 for $350? Click again" (Preis aus FeedStore.GetSackPrice, Shift = 10), zweiter Klick innerhalb von 3 s kauft, sonst erlischt die Abfrage. Ist der volle Betrag nicht bezahlbar, kommt die InlineError-Meldung "Need $X more for N sacks ($Y)." statt eines Teilkaufs. Tooltip: "Click twice ... Only full orders: no partial buys."
- F15 (Paket D, Belt-Seite): behoben - "collect (C)" in den Belt-Blockiergründen (Butcher-Kühllager, Plant voll) kommt aus GameKeys.Name(GameKeys.Action.CollectAll).
- F13 (Paket D): behoben (Doku), Balance-Ziele offen - sim_v4.py liest jetzt die aktuellen Code-Werte (TM 1.0/1.6/3.3, GrowMax $40, Levy $25/Slot mit Benchmark 1.3, Cap $35 x TM und 25 % des Einkommens der letzten 60 s, Einheiten +6,25 %/Akt, Krisen-Crowd 1.4 bis HardLimit mit Gewichten 0.21/0.16, Plant x2, Dock $50, Standing Order ohne Aufschlag/1 min, Crush 1.3/0.04, Starter 72-78 kg, Deadlines 180/150/115) und modelliert die Fixes dieser Runde (Act-2-Rampe x1.3/90 s, Act-3-Rampe x2.3/90 s, Auto-Accept ab 150 s, verarbeitete Angebote ohne Plant verfallen kostenlos, Pflicht-Erstbestellung ohne Deadline mit Auto-Accept nach 45 s und +90 s für die zweite Bestellung, kein neues Angebot in den letzten 115 s, Reserve nur aus angenommenen Bestellungen, jede zweite QA-Kampfakte kostet eine Einheit). README neu: Werte-Tabelle, Liste "Nicht modelliert", Ergebnisse und Zielprüfung. Neue Kennzahlen (200 Läufe): cruel_auto 96,5 % befördert (Ziel 55-70 %: offen), cruel manuell 35,5 %, humane 0 % (89 % zwischen Min. 9 und 15 gefeuert: erfüllt), first-timer 50 % befördert bei 98 % bis Min. 14 (offen), alle cruel_auto-Varianten 93,5-99,5 % außer 1 Pen 70,5 % (Ziel <= 75 %: offen), Levy 4-8 % des Einkommens (erfüllt). Haupttreiber laut Ablation: Act-3-Rampe und schwerere Starter-Einheiten. C#-Balance-Werte unverändert; ein Re-Tune ist nötig.
- F13 (BAL1, Balance-Runde 1): behoben - sim_v5.py spiegelt den aktuellen Code (Pflichtbestellung schließt zu Act 2, kostenloser Verfall ohne Plant nur in Act 2, Final Deliveries ab Act-Deadline, Strike-Vorschuss, Split-Work zweier Plants, Dock mit Sell surplus an) und enthält die Exploit-/Sweep-Linien. Re-Tune: Act-3-TM 3,8, Act-3-Deadline 110 s, Act-3-Rampe 45 s, GrowMax $48, von Corporate signierte Angebote verlieren ihr Angebotsfenster von der Deadline (min. 30 s). Ergebnis (200 Läufe): cruel_auto 57,5 % (500 Läufe 60,4 %), Erstspieler 12 % befördert bei 94,5 % bis Min. 14, humane 0 % / 89,5 % gefeuert in Min. 9-15, höchste Linie 69 %, Stall 56 %, Levy 6-17 % des Einkommens, Automation amortisiert nach 2,3 min, schlimmstes Act-3-Paar 96 s auf 2 Plants (Deadline min. 100 s). Compile-Check BAL1: 0 Fehler.
- F13 (BAL2, Balance-Runde 2): Review-Befunde (Hand-Collect-Layout, Late-Accept, Never-answer, schnelle Spieler 80-97 %) in sim_v5.py nachgebaut und behoben: Uhr ab Eingang für alle Angebote außer Pflichtauftrag/F08, 15 % Abzug bei Corporate-Signatur, Act-3-Fenster 12 s, Meat-Pass-through-Fix, Auto nur für angenommene Aufträge, Hand-Beladung +3 s, 2. Plant x2,4, Act-3-TM 3,6. Ergebnis (200 Läufe): beste cruel-Linie 58,5 % (Review-Sim 68-71 %), cruel_auto 46 %, Erstspieler 6,5 % bei 90,5 % bis Min. 14, humane 92 % gefeuert in Min. 9-15, Exploits 0-55,5 %, Levy 6-18 % des Einkommens, Amortisation 1,4-1,8 min, schlimmstes Act-3-Paar 96 s auf 2 Plants mit Band. Pacing-Fixes unverändert. Compile-Check BAL2: 0 Fehler.
- F13 (BAL3, Balance-Runde 3): Review-Befund Ziel 3 (Erstspieler im Review-Sim nur 2 % befördert) behoben, nur über Zahlen: Act-2-Deadline 165 s und TM 1,5 (Restock-Lücke zu Beginn von Act 2), GrowMax $44 (Cash-Engpass in Act 1), Act-3-TM 3,9 (holt den Effekt bei den besten Linien zurück; schlimmstes Act-3-Paar weiter 96 s auf 2 Plants mit Band). Ergebnis: Erstspieler 11 % (500 Läufe 12,8 %, 97 % bis Min. 14) in sim_v5, 6,2 % (85,7 % bis Act 3) im Review-Sim; beste Linie 63,5 % / Grid-Maximum 66,5 %; humane 0 %, 85 % / 78 % gefeuert in Min. 9-15; Exploits 0-63 %; Levy 5-21 % des Einkommens; Amortisation 0,6-4 min. Pacing-Fixes (F01-F08, F12, F18) unverändert. Compile-Check BAL3: 0 Fehler.
