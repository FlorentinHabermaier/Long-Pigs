# Code-Bereinigung – 18.12.2026

Der aktuelle Code wurde gegen C#-Aufrufer und die serialisierten Szenen, Prefabs und Datenassets geprüft. Der ältere `Docs/Code-Review.md` beschreibt teilweise einen bereits abgelösten Projektstand.

## Entfernt

- Über 100 ungenutzte Methoden und Eigenschaften: alte Platzierungs-APIs, Fortschrittsanzeigen, UI-Texthelfer, Abfragen für frühere Produktionsabläufe und doppelte Ressourcen-Zugriffe.
- Lokale Testkonten in FeedStore und OrderManager sowie das DebugWallet des BuildingSystem. Beide Shops nutzen den gemeinsamen Ressourcen-Service; fehlt er, greifen ihre vorhandenen Fehlerpfade.
- Die künstlichen Testgehege in PenCrises und PenVisuals. Die Suche nach echten IPen-Komponenten bleibt bestehen.
- Den nicht mehr erzeugten Förderband-Kistentyp einschließlich Kistenmodellen, Farben, Bestandszählung und Anzeigezweigen. Förderbänder transportieren Long Pigs; Produktionsware geht weiterhin direkt ins gemeinsame Lager.
- Ereignisse ohne Empfänger. Verwendete zentrale Benachrichtigungen wie GameEvents, LPGameEvents und AutomationEvents bleiben erhalten.
- Die nur dafür gepflegte Zustandserkennung pro Schwein, den ungenutzten Gewichtsverlauf, die Versandhistorie und manuelle Grafik-Overrides ohne Aufrufer.
- Den Filler-Mangelernährungszähler: Er wurde nie erhöht und konnte nur von 0 auf 0 zurückgehen. Die dazugehörigen Balance-Felder wurden ebenfalls entfernt.
- Veraltete Inspector-Felder in Game.unity, der Recovery-Szene, den betroffenen Gebäude-Prefabs und dem Simulations-Asset.

## Abgrenzung

Unity-Lebenszyklusmethoden, EventSystem-Interfaces, Editor-Menüs, RuntimeInitializeOnLoad-Hooks und serialisierte Referenzen wurden berücksichtigt. Die GUID des gelöschten FeedStoreStubResources-Scripts hat keine Referenz in Szenen, Prefabs oder Datenassets.

Die Enum-Werte von FeedType, ResourceType, BuildingKind und OrderState bleiben bestehen: Unity speichert sie als Zahlen. Einzelne derzeit nicht angebotene Werte zu löschen würde die Bedeutung bestehender Asset-Daten verschieben. Auch optionale Audio-/Grafikfelder und verwendete Debug-Funktionen wurden erhalten.

## Prüfung

- Spielcode mit Unity 6000.3.25f1 und den tatsächlichen Assembly-Referenzen kompiliert: keine Fehler.
- Editor-Assembly gegen die bereinigte Spiel-Assembly kompiliert: keine Fehler.
- Spielcode ohne UNITY_EDITOR-Schalter kompiliert: keine Fehler; Warnungen zu ausschließlich für Entwicklung verwendeten Debug-Feldern.
- Laufzeitprüfung in einer separaten Projektkopie mit eigenem Produktnamen: Szenenstart, UI und Dienste, Gebäudekatalog, Futterkauf, Schweinekauf, Füttern, GrowMax, Ernte, Förderband-Ansicht und -Zählung, Harvestry-Verarbeitung, Butchery-Produktion, Dispatchery-Verkauf, Uhr und RunTracker, Auftragsannahme und -versand sowie Krisenanzeige und -entscheidung bestanden. Der Test endet mit `CLEANUP SMOKE SUCCEEDED`.
- Unity Search meldete beim Aufbau des kopierten Editor-Indexes einen internen `ArgumentOutOfRangeException` in `UnityEditor.Search.SearchDatabase`. Dieser Editor-Fehler wurde separat behandelt; im abschließenden Lauf gab es keine Fehler oder Exceptions aus dem Spielcode.
- `git diff --check`: bestanden.

Die Laufzeitprüfung ist ein Integrationstest der betroffenen Spielpfade, kein vollständiger visueller Playtest und kein exportierter Player-Build.
