# Code-Review Long Pigs – Stand 17.12.2026

Umfang: `Assets/00_Scripts` (~27k Zeilen C#), sechs Bereiche (Bootstrap/Core, Pen, Buildings/Automation, Corporate/Orders, UI-Kit/HUD, UI-Module).
Die wichtigsten Befunde wurden stichprobenartig im Code geprüft (u. a. LPUIModules-Rekursion, FeedStats 10 vs. 9 kg/min, FocusDistance-Klassenname, Building1.asset, Debug-Multiplier 2.25 vs. 4.6, AddComponent-Ketten in GameBootstrap, Tooltip-Rezeptzahlen, „20:00“ im End-Screen).

---

## 1. Gesamturteil

Auf Methodenebene ist der Code ordentlich: Er ist gründlich kommentiert und defensiv geschrieben, Statics werden meist per `SubsystemRegistration` zurückgesetzt, Events werden wieder abgemeldet, und Placement-Previews sind abgesichert. Auf Architekturebene ist er **nicht clean**. Mehrere God-Classes (GameBootstrap 909, PenCrises 1332, OrderManager 798, Butcher 672 Zeilen) mischen Simulation, Ökonomie, UI-Texte, Popups und Debug-Tasten. Datengetrieben ist er **praktisch gar nicht**: `BuildingData` ist das einzige ScriptableObject, und seine zwei Assets sind tote Tutorial-Reste. Weil GameBootstrap alle Gebäude und Manager zur Laufzeit per `AddComponent` erzeugt, sind die rund 300 `[SerializeField]`-Tunables (mit `[Tooltip]`/`[Range]`) in Wahrheit Code-Konstanten im Inspector-Kostüm, die kein Designer erreicht. Balance-Werte stehen mehrfach im Code und sind bereits auseinandergelaufen: Standard-Feed 9 vs. 10 kg/min, Marktgewicht 90 an fünf Stellen, Akt-3-Multiplier 4.6 vs. 2.25 im Debug-Pfad, Rezeptkosten und „20:00“ hart in UI-Texten. Hinzu kommen viel toter Code (Cheap-Feed, Crates, ~60 ungenutzte Events/APIs, drei Stub-Pens) und die durchgehende Namensverwirrung Butcher=Harvestry / ProcessingPlant=Butchery / ShippingDock=Dispatchery. **Akut kritisch:** `LPUIModuleInfo.Of<T>` ruft sich endlos selbst auf (StackOverflow), die UI wurde nie gebacken, und `UI2/` ist in Git ungetrackt, teils ohne `.meta`-Dateien.

---

## 2. ScriptableObjects

### Aktueller Stand
- **Einziger SO-Typ:** `BuildingData` (Description/Cost/Model). „Description“ enthält in Wirklichkeit den Anzeigenamen.
- **Assets:** `Assets/04_Data/Building1.asset`, `Building2.asset` mit „This is building1“, Cost 0 und den nicht mehr existierenden Feldern `ProductionAmount`/`ProductionInterval`. Game.unity referenziert sie über `BuildingSystem.buildingData1/2`, aber `GameBootstrap.SetCatalog` ersetzt den Katalog bei jedem Laden durch `BuildingData.CreateRuntime(...)`. Genutzt werden sie nur noch, um in `FindSourceMaterial` ein Material herauszusuchen. **Faktisch tot.**
- **Ersatzmechanismen heute:** `const`-Klassen (`EconomyBalance`, `AutomationBalance`), `static readonly`-Tabellen (Rezepte, Clients, Namen), Switch-Tabellen (`LPNames`, `LPStyle`), JSON-String-Overwrites (`JsonUtility.FromJsonOverwrite`) und Reflection über Feldnamen-Strings.

### Vorgeschlagene SO-Typen

| Name | Inhalt | ersetzt was (Datei:Zeile) | Nutzen |
|---|---|---|---|
| **BuildingDefinition** (aus BuildingData) | kind, displayName, tooltip, icon, baseCost, footprint, colliderHeight, modelPrefab (+yaw/scale), costCurve-Ref, behaviourConfig-Ref | GameBootstrap.cs:72-79, 367-372, 475-652; LPNames.cs:71-101; LPBuildEntry.cs:67-93; ModelLibrary.cs:44-64 | Gebäude ohne Code anlegen, umbepreisen und skalieren |
| **BuildingCatalog** | geordnete Liste von BuildingDefinitions (Hotkey-/Menü-Reihenfolge) | GameBootstrap.cs:374-380; BuildingSystem.cs:17-18, 223-228; GameKeys.cs:215 („1 - 6“) | Eine Quelle für Build-Menü, Hotkeys und Hilfetext |
| **BuildingCostCurve** | growthPerOwned, actFactors[], roundTo | GameBootstrap.cs:387-388, 402, 407, 418-419 | Häufig getunte Preiskurven als Asset statt const + Changelog-Kommentar |
| **EconomyConfig** | Startbestand, Starter-Units/-Gewicht, Demolish-Refund, Undo-Fenster | ResourceManager.cs:26-35, 389-402; BuildingSelection.cs:14; PlacementUndo.cs:13 | Startbedingungen ohne Feld-Umbenennungstrick |
| **FeedDefinition** (+FeedCatalog) | FeedType, ResourceType, Name, Icon, Preis, FeedProfile, Crisis-Modifikatoren | PenSimulation.cs:76-84, 806; BuildingInfo.cs:312-321; FeedStore.cs:31-47, 163; LPNames.cs:61-67; ResourceManager.cs:214 | Beseitigt die driftende Kopie (9 vs. 10 kg/min) und drei Mapping-Switches |
| **PigBalanceConfig** | marketKg 90, underweight 35, obese 120, sick 0.4, Spawn-Gewicht, AutoShip-Range, minSlaughterKg | PenSimulation.cs:133-146, 723-727; Pen.cs:106, 265, 274; PenPanelUI.cs:23-29; LongPigView.cs:21-33; Butcher.cs:42, 81 | Ring, Panel, Simulation und Auto-Ship nutzen dieselben Grenzen (behebt den Ready-Ring-Bug) |
| **PenSimulationConfig** | Tick, fedDuration, Hunger, Hunger-/Dichte-/Kampf-Werte | PenSimulation.cs:53-129 | ~35 Balance-Werte tunebar und versionierbar |
| **PigEconomyConfig** | pigBasePrice, priceRisePerAct, bulkBuyCount, pigsPerCell, maxDensity | PenPanelUI.cs:18-22; Pen.cs:92-110; LPPenPanel.cs:67, 180; LPButcheryPanel.cs:111 | Preise/Limits an einer Stelle; UI-Texte ziehen die Werte daraus |
| **CrisisConfig** | Pacing, Risiko pro Akt, Kosten, Timeouts (ActCurve statt Vector3) | PenCrises.cs:40-162 | ~50 Werte editierbar, keine x/y/z=Akt-Hacks |
| **CrisisDefinition** (je Fight/Disease/Plague) | affectedShare, health/stress-Hits, Optionen mit Kosten/Effekten, Texte je Akt | PenCrises.cs:630-858, 1113-1133; LPCrisisPrompt.cs:213, 343, 393-401 | ~400 Zeilen Content/Magic Numbers raus aus der God-Class |
| **HarvestryConfig** | Sekunden/Pig, Sekunden/kg, Yield-Formel, minSlaughterKg, Queue-Limit | Butcher.cs:29-52, 81 | Kern-Ökonomie erreichbar; kein Instance→Static-Schreiben |
| **ProductDefinition** + **ButcheryConfig** | ResourceType, Name, Icon, freshCutCost, Sekunden, Order-Preis, actWeights; speedBonus | ProcessingPlant.cs:17-21, 60-65, 87-88, 200; OrderManager.cs:22-29, 73-80; LPInventoryBoard.cs:120-122; ShippingDock.cs:41 | Neues Produkt = neues Asset; Tooltips lügen nicht mehr |
| **AutomationConfig** | beltCost, dockCost, beltSpeed, itemSpacing, spotPriceFactor, Jam-Zeiten, Conveyor-Prefabs | AutomationEvents.cs:8-21; ConveyorBelt.cs:60-62, 125-137; ConveyorNetwork.cs:150, 282 | Kein Recompile für Tuning, keine String-Model-IDs |
| **OrderBalanceConfig** | Slots, Timings, Ratchet, Strafe, Rundung, minReward | OrderManager.cs:32-93, 178, 545-550 | Zentraler Wirtschafts-Tuningblock |
| **RunScheduleConfig** (mit ActDefinition) | je Akt: Dauer, Multiplier, Deadline, PayFactor, TwoLineChance; Milestones | ActManager.cs:49-62; OrderManager.cs:43-63, 783; RunFlow.cs:43-44; LPEndScreen.cs:148 | Eine Akt-Definition für alle; Aktzahl variabel |
| **RunRulesConfig** | Tutorial-/Run-Slots, Starter-Pigs, BrokeRule-Werte | RunFlow.cs:35-40; TutorialDirector.cs:51-52; BrokeRule.cs:25-31 | Entfernt die drei Slot-Owner |
| **OrderClientCatalog** | Clients/Memos pro Akt, First Contract | OrderManager.cs:51-55, 205-217 | Narrative-Content ohne Programmierer |
| **ButchDialogue** + **TutorialScript** | Lines (id, text, mood, priority) mit `{placeholders}`; Tutorial-Steps | LPButchLines.cs:25-59, 131-138; TutorialDirector.cs:59-71, 451-529; ActManager.cs:69-72 | Eine Textquelle, lokalisierbar, Zahlen folgen der Balance |
| **CameraSettings** | Pitch, Zoom, Pan, Drag-Schwellen, Referenzauflösung | CameraRig.cs:28-65, 185, 329, 363, 393; BuildingSystem.cs:294; GameBootstrap.cs:752, 842 | Pitch nicht mehr doppelt (Plaques) |
| **GrassSettings** | alle GrassField-Felder | GrassField.cs:21-64 | Laufzeit-erzeugtes Gras endlich authorbar |
| **WorldPalette** / **PigVisualConfig** / **WorldFeedbackStyle** | Farben, Tints, Popup-Stil, Visual-Settings | PlaceholderArt.cs:16-62; LongPigView.cs:17-70, 458-462; Butcher/ProcessingPlant/ShippingDock-Popups | Art-Direction ohne Recompile, ersetzt JSON-Hack GameBootstrap.cs:488 |
| **LPUITheme** + **LPUISpriteCatalog** | Farben, TextStyles, Font, Button-/Banner-Feel; Sprite-Referenzen | LPStyle.cs:20-127; LPSprites.cs:23-146; LPButton.cs:37, 241-247 | UI-Look tunebar, kein Resources-String-Laden |
| **UIStrings / HelpTexts** (oder Unity Localization) | End-Screen, Banner, Regeltexte, Key-Beschreibungen | GameKeys.cs:174-229; LPEndScreen.cs:144-152; LPTopBoard.cs:100-105, 208 | Voraussetzung für Lokalisierung |

### Empfohlene Ordnerstruktur

```
Assets/04_Data/
  Buildings/      BuildingCatalog.asset, Pen.asset, Harvestry.asset, Butchery.asset,
                  FeedStore.asset, Conveyor.asset, Dispatchery.asset, CostCurves/
  Economy/        EconomyConfig.asset, OrderBalanceConfig.asset, AutomationConfig.asset,
                  RunScheduleConfig.asset, RunRulesConfig.asset
  Products/       ProductCatalog.asset, FreshCut.asset, Mince.asset, Sausage.asset, Steak.asset
  Feed/           FeedCatalog.asset, Feed.asset, GrowMax.asset
  Pigs/           PigBalanceConfig.asset, PenSimulationConfig.asset, PigEconomyConfig.asset,
                  PigVisualConfig.asset, PigNameList.asset
  Crises/         CrisisConfig.asset, Fight.asset, Disease.asset, Plague.asset
  Narrative/      ButchDialogue.asset, TutorialScript.asset, OrderClientCatalog.asset, UIStrings.asset
  Presentation/   CameraSettings.asset, GrassSettings.asset, WorldPalette.asset,
                  WorldFeedbackStyle.asset, LPUITheme.asset, LPUISpriteCatalog.asset
  GameConfig.asset   (Root: referenziert alle obigen; hängt am Bootstrap-Objekt in Game.unity)
```
SO-Klassen gehören nach `Assets/00_Scripts/Data/` (eine Datei pro Typ). Validierung kommt in `OnValidate` des SO statt in die Runtime.

---

## 3. Top-Probleme nach Priorität

| Prio | Kategorie | Datei:Zeile | Problem | Vorschlag |
|---|---|---|---|---|
| 1 | Bug | UI2/Kit/LPUIModules.cs:33 | `Of<T>` ruft sich endlos selbst auf. Jeder Zugriff auf `LPUIModules.All` endet im StackOverflow (Bootstrap, Baker). | `=> new LPUIModuleInfo(typeof(T), layer, name);` |
| 1 | Bug/Repo | UI2/Kit/LPUIModules.cs:93 | UI nie gebacken (kein `03_Prefabs/UI`, kein `Resources/UI/Generated`, kein „LP UI“ in Game.unity). Ohne Runtime-Fallback gibt es keine HUD. `UI2/` ist ungetrackt, mehrere `.meta` fehlen. | Bug fixen, „Build UI Prefabs“ ausführen, Szene, Prefabs und alle `.meta` committen |
| 1 | Bug | Camera/FocusDistance.cs:3 | Die Klasse heißt `DepthOfFieldController`, die Datei aber FocusDistance.cs, und die Komponente ist in Game.unity angehängt. Kein Null-Check auf `profile`. | Datei oder Klasse umbenennen, Null-Check ergänzen |
| 1 | Datengetrieben | Bootstrap/GameBootstrap.cs:367-652 | Der komplette Gebäudekatalog und die Behaviours werden per Code und `AddComponent` gebaut, alle SerializeFields sind unerreichbar | BuildingDefinition + BuildingCatalog + Prefabs (Etappe 1/3) |
| 1 | Bug | Pen/PenSimulation.cs:375/709 | „Market ready“ ist doppelt definiert: Der Ring nutzt fix 90 kg, Panel und Auto-Ship nutzen `AutoShipWeightKg`. Ring und Klasse widersprechen sich. | `GetCondition` nutzt das Pen-Gewicht; PigBalanceConfig |
| 1 | Bug/Drift | Core/BuildingInfo.cs:316 | Die statische Kopie der FeedStats sagt Standard 10 kg/min, die Sim sagt 9. Das Feed-Store-Panel zeigt falsche Zahlen. | FeedDefinition als einzige Quelle |
| 1 | Bug | Orders/OrderManager.cs:783 | Debug F7 setzt Multiplier 2.25 statt 4.6 und desynchronisiert `GameState` vom ActManager | `ActManager.SkipToNextAct()` nutzen |
| 1 | Gameplay-Regression | Pen/PenCrises.cs:423 | `Pen.Feed` ist immer Standard. Alle GrowMax-Krisenboni sind tot, die Designregel „GrowMax erhöht Krisen“ greift nicht. | GrowMax-Anteil aus der Sim in PenStats einspeisen |
| 1 | Bug | Automation/ConveyorBelt.cs:313 | `OnDisable` meldet das Tile ab und kippt die Items aus. Kein Re-Register in `OnEnable`, daher ist jedes Disable/Enable dauerhaft kaputt. | Gameplay-Logik nach `OnDestroy`/Demolish verschieben |
| 2 | Duplikation | PenSimulation.cs:723-727, Pen.cs:274, PenPanelUI.cs:27, LongPigView.cs:33 | Die Werte 90/35/120/0.4 und das Spawn-Gewicht stehen jeweils an 4-5 Stellen | PigBalanceConfig |
| 2 | Duplikation | Manager/ResourceManager.cs:389 | `EconomyBalance.*Cost` doppelt zu GameBootstrap (ohne Leser), Namen doppelt in LPNames, Feed→Resource dreifach | Eine Quelle pro Wert, Rest löschen |
| 2 | Hardcoded | GameBootstrap.cs:387-419 | Preiskurven als const, im Kommentar ein Balance-Changelog mit ~1000 Zeichen, veralteter Doc-Kommentar (2.2) | BuildingCostCurve-SO; Historie nach Docs/git |
| 2 | God-Class | Bootstrap/GameBootstrap.cs:46 | 909 Zeilen, ~12 Aufgaben (Katalog, Pricing, Placeholder-Geometrie, Plaques, Debug-Reflection …) | Installer aufteilen (Etappe 4) |
| 2 | God-Class | Pen/PenCrises.cs:30 | 1332 Zeilen: Simulation, Texte, Ökonomie, Cue-View, IMGUI, StubPen | CrisisPressure/Director/Catalog/WarningCue |
| 2 | God-Class | Orders/OrderManager.cs:15 | 798 Zeilen: Generierung, Allokation, Versand, Strafe, Banner, Spot-Preis, Stub, Debug | OrderGenerator/Allocator/Pricing |
| 2 | God-Class | Buildings/Butcher.cs:23 | 672 Zeilen: Router, Queue, Yield, Indicator-UI (~170 Z.), Debug | Router/Harvestry/HarvestYield/IndicatorView |
| 2 | Fragil | GameBootstrap.cs:304, 488, 856-908 | Konfiguration per JSON-String und Reflection über Feldnamen. `autoCreateHud` existiert nicht mehr, Fehler bleiben still. | Config-SO-Referenzen bzw. typisierte `Configure(...)` |
| 2 | Hardcoded | UI2/Butch/LPButchLines.cs:25-59 | Dialog als const, mit veralteten Zahlen („45 seconds“, „90 kg“, „20:00“, „Four fresh arrivals“). Dazu Kopien in TutorialDirector, ActManager, BrokeRule und RunFlow. | ButchDialogue-SO mit Platzhaltern |
| 2 | Hardcoded | UI2/Hud/LPInventoryBoard.cs:120-122, LPEndScreen.cs:148 | Rezeptkosten 2/4/6 und „20:00“ fest im UI-Text | Aus ProductDefinition / `ActManager.TotalRunSeconds` formatieren |
| 2 | Naming | durchgehend (BuildingKind, Butcher, ProcessingPlant, ShippingDock, Meat, Fillet) | Code-Namen ≠ Spielnamen. „Butcher“ ist die Harvestry, nicht die Butchery. | Gesammelter Rename (Etappe 5) |
| 3 | Totcode | PenSimulation.cs:76-90, 796-814; BeltItem.cs:34-197 | Cheap-Feed/Malnutrition und Crates komplett tot | Löschen |
| 3 | Totcode | div. (PenSimulation.cs:160-168, Pen.cs, ActManager.cs:33-39, OrderManager.cs:185-187, ShippingDock.cs:48) | ~60 öffentliche Events/APIs ohne Aufrufer; drei Stub-Pens, vier Debug-Key-Schemata | Löschen; ein `DebugCheats` (nur Dev-Build) |
| 3 | Totcode | Assets/04_Data/Building1.asset | Veraltete Tutorial-Assets plus `buildingData1/2`/RebuildLegacyCatalog | Löschen bzw. durch echte Definitionen ersetzen |
| 3 | Performance | UI2/Build/LPPanelHost.cs:435 | `DemolishBlocker` jeden Frame: GetComponentInChildren + String-Format | Auf 0,25 s drosseln oder cachen |
| 3 | Performance | Pen/LongPigView.cs:605 | Pro Pig und Frame String-Allokationen und 2× lineare Sim-Suche | Label cachen, Sim über Pen-Referenz |
| 3 | Performance | Corporate/RunTracker.cs:394; TutorialDirector.cs:327; RunFlow.cs:96 | `FindObjectsByType<MonoBehaviour>` alle 2 s, Building-Scan alle 0,5 s, `FindAnyObjectByType` jeden Frame | Statische Register / Events / Injection |
| 3 | Performance | World/GrassField.cs:208 | ~20 String-Property-Sets + GetComponent pro Chunk jeden Frame | PropertyIDs cachen, nur bei Änderung pushen |
| 3 | Kopplung | Core/InputGate.cs:53 | Core pollt UI-Statics (LPCrisis, LPConfirm, EndScreen) statt Push/Pop | Modals registrieren sich selbst |
| 3 | Bug | Orders/OrderManager.cs:653 | Ab Akt 2 sind 3 Orders bei MaxSlots=2 möglich (Mandatory-Contract), die UI kennt nur Slot 0..1 | Contract bei Akt 2 schließen oder UI auf `orders.Count` |
| 3 | Bug | UI2/Build/LPPenPanel.cs:265 | Logik hängt an Fehlertext (`StartsWith("This pen is full")`) | `TryBuyUnits` liefert ein Enum `BuyResult` |

---

## 4. Refactor-Plan in Etappen

Grundregel: Jede Etappe kompiliert eigenständig, das Spiel läuft danach unverändert (gleiche Werte), und erst danach wird getunt. SO-Defaults werden 1:1 aus den aktuellen Code-Defaults übernommen. Fehlt eine Config-Referenz, wird ein Fehler geloggt und auf `CreateInstance`-Defaults zurückgefallen.

**Etappe 0 – Notfixes (vorab)** – **erledigt**
- Stand: `LPUIModuleInfo.Of<T>` repariert, UI gebacken (`03_Prefabs/UI`), FocusDistance.cs → `Camera/DepthOfFieldController.cs`, Debug-F7 liest die Multiplier jetzt aus `RunScheduleConfig`.
- Ziel: Spiel startet sauber mit UI.
- Dateien: LPUIModules.cs:33, FocusDistance.cs, OrderManager.cs:783, UI2-`.meta` und Bake, LongPigsBuild.cs (absoluter Pfad).
- Risiko: gering. Größe: S (≤ 1 Tag).

**Etappe 1 – Balance-Werte in SOs (größter Designer-Nutzen)** – **erledigt**
- Stand: 13 Config-Typen unter `Assets/00_Scripts/Data/`, Zugriff zentral über `GameConfig.Instance` (Asset in `Assets/Resources/GameConfig.asset`, Code-Default-Fallback). Statt `[SerializeField] config` pro Komponente lesen die Komponenten direkt aus `GameConfig.Instance`. Assets erzeugt `Long Pigs/Data/Create Missing Config Assets` (läuft beim Editor-Start automatisch). Drift-Bugs (Ready-Ring, FeedStats 9/10, Debug-Multiplier, Rezept-Tooltips, „20:00“, GrowMax-Krisenwerte doppelt) behoben. Details: `Docs/Data.md`. Offen für spätere Etappen: CrisisConfig, Texte (Etappe 3), Building1/2.asset (Etappe 2).
- Ziel: Alle Kern-Tuningwerte als Assets in `04_Data`, eine Quelle pro Wert. Komponenten erhalten je ein `[SerializeField] XyzConfig config`. GameBootstrap holt sich ein `GameConfig`-Asset (SerializeField am Bootstrap-Objekt, Fallback `Resources.Load`) und reicht die Configs per `Configure(config)` statt per JSON weiter.
- SOs: PigBalanceConfig, PenSimulationConfig, PigEconomyConfig, FeedDefinition/Catalog, HarvestryConfig, ProductDefinition/ButcheryConfig, AutomationConfig, EconomyConfig, OrderBalanceConfig, RunScheduleConfig, BuildingCostCurve.
- Dateien: PenSimulation, Pen, PenPanelUI, LongPigView, BuildingInfo (FeedStats), FeedStore, Butcher, ProcessingPlant, ShippingDock, AutomationEvents (AutomationBalance), ResourceManager (EconomyBalance), OrderManager, ActManager, RunFlow, BrokeRule, GameBootstrap (Ensure/JSON-Teil).
- Nebeneffekt: Die Drift-Bugs (Ready-Ring, FeedStats 9/10, Debug-Multiplier, Tooltip-Zahlen, „20:00“) verschwinden, weil alle dieselbe Quelle lesen.
- Risiko: mittel. Wertabweichungen beim Übertragen; vorher die aktuellen Werte per Test oder Log-Dump festhalten. Größe: L (3-5 Tage, pro Config einzeln committbar).

**Etappe 2 – Gebäudekatalog als Assets** – **großteils erledigt**
- Stand: 6 BuildingData-Assets (Preis, Prefab, optionale Preiskurve) und `BuildingCatalog` in `Assets/04_Data/Buildings`, am BuildingSystem in `Game.unity`. Building1/2.asset, `buildingData1/2`, RebuildLegacyCatalog, `CreateRuntime`, `CostOverride` und die Gebäudepreise in Economy-/AutomationConfig sind weg. Offen: Tooltip/Icon/Kind im Asset, LPNames-Gebäudeteil und GameKeys „1 - N“ aus dem Katalog.
- Ziel: BuildingData → BuildingDefinition (kind, displayName, tooltip, icon, cost, costCurve, footprint, colliderHeight, modelPrefab, config-Ref) plus BuildingCatalog. GameBootstrap liest den Katalog statt `CreateRuntime`. Building1/2.asset, `buildingData1/2`, RebuildLegacyCatalog, `EconomyBalance.*Cost` und `LPBuildEntry.Description/KindOf` werden entfernt. LPNames-Gebäudeteil und GameKeys „1 - N“ werden aus dem Katalog erzeugt.
- Dateien: BuildingData, GameBootstrap, BuildingSystem, LPBuildEntry, LPHammerMenu, LPNames, GameKeys, ModelLibrary, Game.unity.
- Risiko: mittel (Szene-Referenzen, Hotkey-Reihenfolge). Größe: M (2-3 Tage).

**Etappe 3 – Texte und Narrative als Daten**
- Ziel: ButchDialogue/TutorialScript, CrisisDefinition-Texte, OrderClientCatalog, UIStrings/HelpTexts mit `{placeholders}`, die aus den Etappe-1-Configs gefüllt werden. Die const-Kopien in LPButchLines/TutorialDirector werden gelöscht.
- Dateien: LPButchLines, TutorialDirector, ActManager, BrokeRule, RunFlow, OrderManager:205-217, PenCrises (Textteile), LPEndScreen, LPTopBoard, GameKeys.
- Risiko: gering bis mittel (fehlende Keys → Fallback-Text loggen). Größe: M.

**Etappe 4 – Prefabs statt AddComponent, GameBootstrap aufteilen** – **erledigt (ohne Installer)**
- Stand: GameBootstrap ist gelöscht statt aufgeteilt. Gebäude-Prefabs in `03_Prefabs/Buildings`, Namensschild-Prefab in `03_Prefabs/World`, Boden, Gras, Manager und Kamera-Rig liegen in `Game.unity`. Placeholder-Gebäude und Reflection-Debug-Killer sind weg, PlaceholderArt ist auf Belt-Vorschau und Kisten reduziert. Offen: CameraSettings, WorldPalette, PigVisualConfig; Long Pigs und Belt-Kisten werden noch per Code aus den Modellen gebaut.
- Ziel: echte Gebäude-Prefabs (Pen + Sim + Crises + Visuals usw.) in den BuildingDefinitions. GameBootstrap wird in BuildingCatalogInstaller, WorldInstaller (Floor/Grass mit GrassSettings), NameplateFactory, PlaceholderBuildings (Editor-Fallback) und DebugKeyPolicy aufgeteilt. Der Reflection-Debug-Killer entfällt. CameraSettings, WorldPalette und PigVisualConfig kommen hinzu.
- Dateien: GameBootstrap, GrassField, CameraRig, PlaceholderArt, PenVisuals, neue Prefabs unter `03_Prefabs/Buildings`.
- Risiko: mittel bis hoch (Initialisierungsreihenfolge, Preview-Erkennung). Darum zuerst ein einzelnes Gebäude umstellen und erst dann die anderen. Größe: L.

**Etappe 5 – Aufräumen: toter Code und Renames**
- Ziel: Cheap-Feed, Crates, Stub-Pens, FeedStoreStubResources und ~60 ungenutzte Events/APIs löschen. Debug-Tasten in ein `DebugCheats` (nur Dev-Build) bündeln. Gesammelter Rename Butcher→Harvestry, ProcessingPlant→Butchery, ShippingDock→Dispatchery, BuildingKind/ResourceType (Meat→FreshCut, Fillet→Steak), PenPanelUI→PenService, mit `[FormerlySerializedAs]`/`[MovedFrom]`.
- Risiko: gering (Komponenten werden per Code erzeugt, kaum Szenen-GUIDs). IDE-Rename benutzen. Größe: M.

**Etappe 6 – God-Classes und Performance**
- Ziel: PenCrises → CrisisPressure/CrisisDirector/PenWarningCue; OrderManager → Generator/Allocator/Pricing; Butcher → Router/Harvestry/HarvestYield/IndicatorView; ein gemeinsames WorldPopup. Dazu: Pen als Aggregate-Root mit O(1)-Lookup, ein einziger Death-Pfad (`Kill`), GameEvents als `event` mit Reset, InputGate-Registrierung für Modals. Per-Frame-Allokationen beseitigen (LongPigView, LPPanelHost, GrassField, Belt-Tool, Clipboards) und Find-Polling durch Injection ersetzen.
- Risiko: mittel. Verhalten muss gleich bleiben, daher vorher Play-Mode-Smoke-Test (Tutorial plus ein Akt). Größe: L, in Einzel-PRs pro Klasse.
