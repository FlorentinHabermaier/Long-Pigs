# Balance-Daten (ScriptableObjects)

Alle Kern-Balancewerte von Long Pigs liegen als ScriptableObject-Assets vor. Jeder Wert hat genau eine Quelle. Code, UI-Tooltips und Tutorial-Texte lesen ihn von dort.

## Einstieg: GameConfig

- **Asset:** `Assets/Resources/GameConfig.asset`. Es muss in einem `Resources`-Ordner liegen und genau `GameConfig` heißen, weil der Code es per `Resources.Load<GameConfig>("GameConfig")` lädt.
- **Zugriff im Code:** `GameConfig.Instance.<Bereich>`, z. B. `GameConfig.Instance.PigBalance.marketKg`.
- **Inhalt:** GameConfig verweist auf alle Config-Assets unten. Wer ein anderes Asset verwenden will (z. B. eine zweite Balance-Variante), zieht es im Inspector in das passende Feld von GameConfig.
- **Fallback:**
  - Fehlt `GameConfig.asset`, loggt das Spiel **einen** Fehler und läuft mit den Code-Defaults weiter.
  - Ist ein Feld in GameConfig leer, gibt es **eine** Warnung und der Code-Default dieses Bereichs wird benutzt.
  - Kein Getter liefert je `null`.
- **Assets anlegen:** Menü **Long Pigs → Data → Create Missing Config Assets**.
  - Läuft auch automatisch einmal pro Editor-Sitzung.
  - Legt nur fehlende Assets an, mit exakt den Code-Defaults.
  - Überschreibt **nie** vorhandene Assets und füllt in GameConfig nur leere Referenzen.
  - Ein gelöschtes Asset lässt sich so mit Originalwerten neu erzeugen.

## Wo liegt was

| Asset | Pfad | Steuert |
|---|---|---|
| PigBalanceConfig | `Assets/04_Data/Pigs/` | Gewichtsgrenzen: Marktgewicht 90 kg, untergewichtig 35, fettleibig 120, max. 180, Schlachtminimum 60. Krank-Schwelle 0.4. Start-/Spawn-Gewicht, Health/Stress neuer Pigs, Auto-Ship-Bereich 60–130 kg |
| PenSimulationConfig | `Assets/04_Data/Pigs/` | Sim-Tick, Fütterungsintervall (60 s), Hunger, GrowMax-Dosis, Hunger-/Mangel-Raten, Enge/Erdrücken, Stress-Boden, Kämpfe, Fettleibigkeits- und Untergewichtsschaden |
| PigEconomyConfig | `Assets/04_Data/Pigs/` | Pig-Preis ($40, +6,25 % pro Akt), Sammelkauf (5), Pigs pro Zelle, max. Dichte 1.5 |
| FeedCatalog | `Assets/04_Data/Feed/` | Liste der Futtersorten (Reihenfolge = Feed-Store-Reihenfolge), Preis-Multiplikator pro Akt |
| Feed / GrowMax / Filler | `Assets/04_Data/Feed/` | Je Futter: Name, Icon, Lagerressource, Preis pro Sack, Sackgröße, Wachstumsprofil (kg/min, Health/min, Stress/min), Krisen-Modifikatoren (Kampf-/Krankheitsdruck, Unruhe pro Akt, Behandlungskostenfaktor) |
| ButcheryConfig | `Assets/04_Data/Products/` | Produktliste (Reihenfolge = Order-Reihenfolge), Speed-Bonus pro Level, max. Queue |
| FreshCut / Mince / Sausage / Steak | `Assets/04_Data/Products/` | Je Produkt: Name, Icon, Fresh-Cut-Kosten, Verarbeitungszeit, Order-Menge, Order-Preis pro Einheit, Order-Gewichtung pro Akt |
| HarvestryConfig | `Assets/04_Data/Buildings/` | Schlachtzeit (3 s + 0.04 s/kg), Speed-Bonus, Fleischausbeute-Formel, Belt-Queue-Limit |
| Pen / Harvestry / Butchery / FeedStore / Conveyor / Dispatchery | `Assets/04_Data/Buildings/` | Je Gebäude: Name, fester Preis (Harvestry $250, Feed Store $100, Conveyor $5, Dispatchery $50), Prefab aus `03_Prefabs/Buildings`, optional Preiskurve (Pen, Butchery) |
| BuildingCatalog | `Assets/04_Data/Buildings/` | Baumenü-Reihenfolge = Hotkeys 1–6; hängt am BuildingSystem in `Game.unity` |
| PenCostCurve / ButcheryCostCurve | `Assets/04_Data/Buildings/` | Preiskurven: Grundpreis, Wachstum pro vorhandenem Gebäude, Freianzahl, Faktor pro Akt, Rundung |
| EconomyConfig | `Assets/04_Data/Economy/` | Startgeld ($1000), Startfutter (40 Feed, 4 GrowMax), Abriss-Rückerstattung (50 %), Undo-Fenster (10 s) |
| OrderBalanceConfig | `Assets/04_Data/Economy/` | Order-Timing, erster Vertrag, Variation, Strafe bei Verpassen, Rundungen, Mindestbelohnung |
| AutomationConfig | `Assets/04_Data/Economy/` | Belt-Tempo, Item-Abstand, Stau-Zeiten, Spot-Preis-Faktor (0.5), Auto-Ship-Intervalle |
| RunScheduleConfig | `Assets/04_Data/Economy/` | Akte (Dauer, Ziel-Multiplikator 1 / 1.3 / 1.8 (skaliert Auftragsmengen und Krisenkosten), Order-Deadline, Pay-Faktor, Zwei-Zeilen-Chance), Ankündigungszeit, Zeit-Meilensteine („5 MINUTES LEFT“ …) |
| RunRulesConfig | `Assets/04_Data/Economy/` | Order-Slots (Tutorial 1 / Run 2), Starter-Pigs (4 × 75 kg), Pleite-Regel |
| GameConfig | `Assets/Resources/` | Wurzel, verweist auf alle obigen Assets |

Die Klassen liegen in `Assets/00_Scripts/Data/`, eine Datei pro Typ. Das Editor-Skript ist `Assets/00_Scripts/Editor/LPDataAssets.cs`.

## Tunen

1. Asset im Project-Fenster anklicken und den Wert im Inspector ändern. Jedes Feld hat einen Tooltip und sinnvolle `[Min]`/`[Range]`-Grenzen.
2. Die meisten Werte wirken sofort, auch im Play Mode. Startwerte (Startgeld, Starter-Pigs, Slots) greifen erst beim nächsten Run-Start.
3. Änderungen im Play Mode **bleiben erhalten**, weil es Assets sind und keine Szenen-Objekte. Das ist beim Experimentieren praktisch, aber Vorsicht damit.
4. Assets committen (`.asset` + `.meta`), damit alle dieselbe Balance haben.

Hinweise:
- **Pro Akt:** Arrays „pro Akt“ (Index 0 = Akt 1) dürfen kürzer sein. Spätere Akte nutzen dann den letzten Eintrag.
- **Akt-Multiplikatoren:** In RunScheduleConfig bleiben die Ziel-Multiplikatoren automatisch monoton steigend.
- **Neues Produkt / Futter:** Ein neues Asset allein reicht noch nicht. Die Enums `ResourceType` und `FeedType` sowie die gebackenen UI-Slots sind weiterhin fest im Code.
- **Texte:** Tooltips, End-Screen und Tutorial formatieren ihre Zahlen (z. B. „90 kg“, „20:00“, Rezeptkosten) aus diesen Configs. Einige Texte nennen Zahlen noch fest (Regeltext „survive 20:00“ in GameKeys, „Four fresh arrivals“, Butch-Dialog, Krisen-Texte); sie folgen in Etappe 3.
- **Noch nicht in Configs:** Krisenwerte in `PenCrises` (außer den futterabhängigen Modifikatoren), reine Visual-Settings und Kamera.
