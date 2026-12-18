# Aktuelle 3D-Assets

Stand: Inventar aller 3D-Objekte (die neuen, von Hand aus den gemalten Ansichten gebauten und texturprojizierten Blender-Modelle sind eingebaut, siehe "Neues Modell"; nach dem ersten Öffnen in Unity einmal den Ordner Assets/Resources/Models reimportieren, Menü "Long Pigs/Reimport 3D models"), die im Spiel aktuell aus Platzhalter-Geometrie im Code gebaut werden (Gras und reine UI ausgenommen).

Allgemein:
- Zellgröße: `BuildingSystem.CellSize = 1` (1 Zelle = 1 Unity-Einheit = 1 m). Footprints aus `GameBootstrap.BuildCatalog()` (`MakeData(..., w, h)`).
- Alle Gebäude-Templates entstehen in `GameBootstrap.NewTemplate()` (Assets/00_Scripts/Bootstrap/GameBootstrap.cs): Pivot = Mitte des Footprints auf Bodenhöhe (y = 0), x = Breite, z = Tiefe, Vorderseite zeigt nach -z (zur Kamera). Kinder `Cell_i_j` (BuildingShapeUnit, eine pro Zelle) und ein BoxCollider (Footprint minus 0,08, Höhe je Gebäude) werden dort erzeugt und müssen bleiben.
- Gebäude werden nie rotiert (GDD). Geometrie muss komplett im Footprint bleiben.
- Geometrie-Helfer: `PlaceholderArt.Box/Cylinder/GableRoof` (Assets/00_Scripts/Bootstrap/PlaceholderArt.cs), Farben = Palette oben in PlaceholderArt.
- Gemeinsame Abhängigkeiten aller Gebäude:
  - Namensschild (`GameBootstrap.AddNameLabel`) wird nach dem Platzieren über die Renderer-Bounds gesetzt (Mitte oben, vordere Kante +0,28). Ein Modell sollte also keine weit überstehenden Teile haben.
  - Platzierungs-Ghost (`BuildingPreview.SetPreviewMaterial`) ersetzt alle Materialien jedes Renderers durch das Preview-Material, daher: wenige Materialslots, keine Logik in Materialien.
  - Auswahl-Umriss (`SelectionOutline`) baut pro MeshFilter eine vergrößerte Hülle, nur MeshRenderer (keine SkinnedMeshRenderer), möglichst wenige, geschlossene Meshes.
  - Ports für Förderbänder: jede Footprint-Kante ist Ein-/Ausgang (`BeltPorts` in ConveyorNetwork.cs, Port-Pfeile in `BeltPortMarkers`), es gibt keine festen Port-Seiten. Kanten sollten frei und gut lesbar bleiben.
  - Im Ordner Assets/03_Prefabs liegen alte Prefabs (Building, BuildingModel_Farm, BuildingModel 1, BuildingPreview, BuildingShapeUnit) und in Assets/02_Materials alte Materialien. Sie werden zur Laufzeit nicht mehr sichtbar genutzt (der Bootstrap ersetzt den Katalog). Lit.mat vom Boden `FloorTest` dient nur als Shader-Quelle.

## Modelle, Texturen und Import (Stand Dezember 2026)

- Alle Modelle wurden in Blender von Hand nach den gemalten Ansichten (Art/Concepts/Views) gebaut; die Ansichten sind per Planarprojektion als Textur-Atlas aufgebracht. Pro Modell 1 Material `LP_<Id>` (Principled BSDF, Rauheit 0,85, Specular 0) + 1 Atlas `Assets/Resources/Models/Textures/<Id>_Albedo.png` (2048 x 2048). Ausnahmen: LongPig hat 2 Materialien (`LP_LongPig`, `LP_Skin`, beide auf `LongPig_Albedo`), der Props-Boden behält seine 3 Flachfarben-Materialien (`LP_Ground`, `LP_GroundLine`, `LP_Soil`).
- Die FBX verweisen relativ auf `Textures/<Id>_Albedo.png` (Export mit `path_mode='RELATIVE'`, keine `.fbm`-Ordner).
- Vorne = Blender -Y, Pivot = Bodenmitte (z = 0), 1 Blender-Meter = 1 Unity-Einheit. Alte prozedurale Modelle: Art/Backup/procedural/. Übersicht aller Vorschauen: Art/Previews/_Overview.png.
- Import (Assets/00_Scripts/Editor/LPModelImporter.cs, Version 2):
  - Modelle: Materialien `ImportViaMaterialDescription`, eingebettet (`InPrefab`), Suche `RecursiveUp`, Name nach Material. `OnPostprocessMaterial` setzt bei texturierten `LP_`-Materialien Grundfarbe weiß, Smoothness 0,1, keine Spekular-Highlights und hängt den Atlas nach Namenskonvention an, falls die FBX-Verknüpfung fehlt.
  - Texturen unter Models/Textures: sRGB, Mipmaps (Kaiser), trilinear, Aniso 4, Clamp, max. 2048, Kompression `CompressedHQ` (BC7), Qualität 100.
  - Menü "Long Pigs/Reimport 3D models" importiert erst die Texturen, dann die Modelle neu.
- Laufzeit-Absicherung (`ModelLibrary.EnsureTextures`, aufgerufen in `ModelLibrary.Spawn`): Jedes Material `LP_<Id>` ohne Base Map bekommt `Resources/Models/Textures/<Id>_Albedo` als `_BaseMap`, weiße `_BaseColor`, Smoothness 0,1 (`LP_Skin`/`LP_LongPig` -> LongPig). Pro Quellmaterial wird genau eine geteilte Kopie angelegt (keine Material-Lecks pro Instanz). Materialien ohne Atlas bleiben unverändert.
- Einfärben (Kistendeckel, Pig-Zustände) läuft weiter über MaterialPropertyBlocks auf `_BaseColor`, multipliziert also jetzt die Textur.

## Pen

- Was: Gehege, in dem die Long Pigs leben, fressen und wachsen. Muss Stall/Koppel mit Stroh, Zaun und Futtertrog vermitteln.
- Größe: 3 x 3 Zellen; ca. 3,0 x 0,62 x 3,0 m (B x H x T).
- Aufbau: Stroh-Platte (0,04 hoch, Stroh-Textur), Pfosten an jeder Zellkante rundum (0,09 x 0,62), zwei Querlatten pro Seite (y 0,26 und 0,52), Futtertrog mit Futterbrei an der hinteren Seite (+z). Komponenten: Pen, PenSimulation, PenCrises, PenVisuals.
- Code-Stelle: `GameBootstrap.BuildPenTemplate()` (GameBootstrap.cs ca. Zeile 444).
- Einschränkungen: Die Laufzone der Schweine ist der BoxCollider minus `edgePadding` 0,3 (`PenVisuals.RecomputeArea`), Laufhöhe `groundOffset` 0,06, d. h. der Boden muss flach sein und unter 0,06 liegen; innen keine hohen Hindernisse (Trog bleibt flach an der Rückwand). Zaun niedrig halten, damit die Sprites von oben lesbar bleiben. Collider-Höhe 0,62.
- Neues Modell: Assets/Resources/Models/Pen.fbx (Blend: Art/Blender/Pen.blend)
  - Vorschau: Art/Previews/Pen.png
  - Größe: 2,85 x 0,70 x 2,83 m (B x H x T), 3.164 Tris, 1 Material `LP_Pen` + Atlas `Textures/Pen_Albedo.png`. Ein Mesh "Pen". 16 Pfosten, Plankentor mit Diagonalstrebe vorne, grüner Futtertrog an der Rückwand (Höhe 0,24), Wassereimer hinten links (0,34), Strohboden flach mit Oberkante 0,046 (unter der Laufhöhe 0,06). Innenkanten der Pfosten bei ca. ±1,19, Laufzone ±1,16. Zaun 0,70 hoch (Collider bleibt 0,62, `FitColliderHeight` wird beim Pen nicht aufgerufen).
  - Eingebaut in: `GameBootstrap.BuildPenTemplate()` -> `ModelLibrary.AttachBuilding` (Collider + Cell_i_j bleiben); Platzhalter bleibt als Fallback, falls das Modell fehlt. Ausrichtung/Skalierung: Tabelle `ModelLibrary.Tunes` (Assets/00_Scripts/Bootstrap/ModelLibrary.cs).
  - Status: integriert (Code kompiliert), in Unity noch nicht geprüft (nach dem Reimport Textur und Ausrichtung prüfen).

## Harvestry

- Was: Schlachthaus (Gameplay-Name "Harvestry", Klasse Butcher). Nimmt schlachtreife Long Pigs aus dem Pen und macht Fleisch. Cartoonig, nie blutig: rote Scheune mit gestreifter Markise.
- Größe: 2 x 2 Zellen; ca. 2,0 x 1,4 x 2,0 m.
- Aufbau: Betonplatte, roter Körper 1,6 x 0,94 x 1,45, weiße Sockelleiste, Satteldach (Schiefer, 28 Grad, First auf 1,32), dunkle Tür und Fenster vorne, rosa-weiß gestreifte Markise über der Tür.
- Code-Stelle: `GameBootstrap.BuildButcherTemplate()` (ca. Zeile 494), Logik in Assets/00_Scripts/Buildings/Butcher.cs.
- Einschränkungen: Butcher skaliert das Modell-Root für einen "Squash"-Effekt (Pivot unten in der Mitte). Status-Anzeige (Ready-Badge, Fortschrittsbalken) sitzt über `ComputeAnchorOffset()` auf der höchsten Renderer-Kante, daher keine hohen dünnen Spitzen. Collider-Höhe 1,45.
- Neues Modell: Assets/Resources/Models/Harvestry.fbx (Blend: Art/Blender/Harvestry.blend)
  - Vorschau: Art/Previews/Harvestry.png
  - Größe: 1,94 x 2,12 x 1,53 m (B x H x T), 1.640 Tris, 1 Material `LP_Harvestry` + Atlas. Ein Mesh "Harvestry". Mansarddach-Scheune mit Dachreiter und Kugel (höchster Punkt 2,12 = Sitz der Status-Anzeige), Schinkenschild, gestreifte Markise, Schiebetor, Kiste und Fass vorne links. Collider wächst über `FitColliderHeight` auf ca. 2,12.
  - Eingebaut in: `GameBootstrap.BuildButcherTemplate()` -> `ModelLibrary.AttachBuilding` + `FitColliderHeight`; Platzhalter bleibt als Fallback, falls das Modell fehlt. Ausrichtung/Skalierung: Tabelle `ModelLibrary.Tunes` (Assets/00_Scripts/Bootstrap/ModelLibrary.cs).
  - Status: integriert (Code kompiliert), in Unity noch nicht geprüft (nach dem Reimport Textur und Ausrichtung prüfen).

## Butchery

- Was: Verarbeitungsanlage (Klasse ProcessingPlant). Macht aus Fleisch Hack, Filet und Wurst. Industriehalle mit Silo und Schornstein.
- Größe: 3 x 2 Zellen; ca. 3,0 x 1,8 x 2,0 m.
- Aufbau: Betonplatte, stahlblaue Halle 2,0 x 1,0 x 1,6 (links), Flachdach, gestreiftes Rolltor, Silo (Zylinder 0,62 x 1,4) mit Kappe rechts hinten, dunkler Schornstein (bis 1,8), kurzes Förderband mit Warnstreifen vorne rechts.
- Code-Stelle: `GameBootstrap.BuildPlantTemplate()` (ca. Zeile 521), Logik in Assets/00_Scripts/Buildings/ProcessingPlant.cs.
- Einschränkungen: Collider-Höhe 1,5. Popups (ButcheryPopup) sind UI und hängen nicht an Mesh-Namen.
- Neues Modell: Assets/Resources/Models/Butchery.fbx (Blend: Art/Blender/Butchery.blend)
  - Vorschau: Art/Previews/Butchery.png
  - Größe: 2,91 x 2,50 x 1,83 m (B x H x T), 3.646 Tris, 1 Material `LP_Butchery` + Atlas. Ein Mesh "Butchery". Zweistufige Ziegelfabrik mit Sägezahndach (Dach 1,86), Fleischschild, Rolltor, Schornstein (2,50), Silo mit grüner Kuppel (2,28), kurzes Förderband. `FitColliderHeight` nimmt jetzt 2,50 (Schornstein).
  - Eingebaut in: `GameBootstrap.BuildPlantTemplate()` -> `ModelLibrary.AttachBuilding` + `FitColliderHeight`; Platzhalter bleibt als Fallback, falls das Modell fehlt. Ausrichtung/Skalierung: Tabelle `ModelLibrary.Tunes` (Assets/00_Scripts/Bootstrap/ModelLibrary.cs).
  - Status: integriert (Code kompiliert), in Unity noch nicht geprüft (nach dem Reimport Textur und Ausrichtung prüfen).

## FeedStore

- Was: Futterladen ("Feed Store"). Liefert Futter an die Pens, inkl. dem verdächtig grünen "GrowMax".
- Größe: 2 x 2 Zellen; ca. 2,0 x 1,2 x 2,0 m.
- Aufbau: Betonplatte, senfgelber Körper 1,6 x 0,8 x 1,3 (nach hinten versetzt), braunes Satteldach (26 Grad, First 1,16), dunkle Tür vorne rechts, drei Säcke vorne links (einer grün = GrowMax).
- Code-Stelle: `GameBootstrap.BuildFeedStoreTemplate()` (ca. Zeile 551), Logik in Assets/00_Scripts/Buildings/FeedStore.cs.
- Einschränkungen: Collider-Höhe 1,3. Keine Namen-Lookups.
- Neues Modell: Assets/Resources/Models/FeedStore.fbx (Blend: Art/Blender/FeedStore.blend)
  - Vorschau: Art/Previews/FeedStore.png
  - Größe: 1,94 x 2,33 x 1,63 m (B x H x T), 5.724 Tris, 1 Material `LP_FeedStore` + Atlas. Ein Mesh "FeedStore". Rotes Ziegeldach mit Firstbalken und Weizensack obenauf (Hütte bis ca. 1,9), Fenster mit Läden, rotes X-Tor, Kiste mit 3 Getreidesäcken vorne. Collider wächst über `FitColliderHeight` auf ca. 2,33 (die Angabe "Collider-Höhe 1,3" oben ist nur noch der Platzhalter-Wert).
  - Eingebaut in: `GameBootstrap.BuildFeedStoreTemplate()` -> `ModelLibrary.AttachBuilding` + `FitColliderHeight`; Platzhalter bleibt als Fallback, falls das Modell fehlt. Ausrichtung/Skalierung: Tabelle `ModelLibrary.Tunes` (Assets/00_Scripts/Bootstrap/ModelLibrary.cs).
  - Status: integriert (Code kompiliert), in Unity noch nicht geprüft (nach dem Reimport Textur und Ausrichtung prüfen).

## Conveyor

- Was: Förderband-Kachel ("Conveyor"). Transportiert Kisten und Long Pigs zwischen Gebäuden, wird per Ziehen verlegt.
- Größe: 1 x 1 Zelle; ca. 1,0 x 0,1 x 1,0 m (Band 0,8 breit).
- Aufbau: Kind "Visual" mit Gummiband "Bed", Seitenschienen RailL/RailR, Füße LegL/LegR, drei Lamellen Slat0..Slat2, Pfeil-Chevron ArrowL/ArrowR (gelb), rote Fläche "Flash" (standardmäßig inaktiv). Ghost beim Verlegen: `BuildGhost` mit "Plate" und zwei Pfeilen.
- Code-Stelle: `ConveyorBelt.BuildVisuals()` und `ConveyorBelt.BuildGhost()` (Assets/00_Scripts/Automation/ConveyorBelt.cs ca. Zeile 77-113), Template in `GameBootstrap.BuildBeltTemplate()`.
- Einschränkungen: Laufrichtung ist lokal +z, "Visual" wird pro Kachel gedreht (`SetDirection`). Per Name gesucht: "Visual", "Slat0".."Slat2" (werden animiert verschoben), "Flash" (Stau-Blinken), beim Ghost "Plate" (eingefärbt). Items liegen auf ca. y 0,09, daher flach bleiben. Muss nahtlos an Nachbar-Kacheln anschließen. Collider-Höhe 0,16.
- Neue Modelle: Assets/Resources/Models/ConveyorStraight.fbx (Conveyor.fbx = identische Kopie, Fallback), ConveyorCurveLeft.fbx, ConveyorCurveRight.fbx (Blend: Art/Blender/Conveyor.blend, eine Collection pro Teil), gemeinsamer Atlas `Textures/Conveyor_Albedo.png`, Material `LP_Conveyor`.
  - Vorschau: Art/Previews/Conveyor.png, ConveyorCurveLeft.png, ConveyorCurveRight.png, Conveyor_Chain.png
  - Gerade: 0,98 x 0,14 x 1,00 m, 562 Tris, Objekte Frame, Slat0..Slat2, Flash. Kurven: 0,97 x 0,14 x 0,97 m, je 1.330 Tris, Objekte Frame + Flash (keine Slats). Höhen überall gleich: Füße 0-0,022, Schienen bis 0,14, Bandoberkante 0,092. Items liegen jetzt auf y 0,09 (vorher 0,08).
  - Eingebaut in: `ConveyorBelt.BuildModelVisuals()`: unter "Visual" liegen "Model" (Gerade, per FitInto), Slat0..2 + Flash der Geraden direkt unter Visual, dazu inaktiv "CurveFromRight" (ConveyorCurveLeft.fbx, Yaw -90) und "CurveFromLeft" (ConveyorCurveRight.fbx, Yaw +90), beide in der Zellmitte mit Skalierung 1 (kein FitInto, da die Kurvenkontur ein paar mm außermittig ist), jeweils mit eigenem "Flash". Platzhalter bleibt als Fallback, falls das Modell fehlt. Ausrichtung/Skalierung: Tabelle `ModelLibrary.Tunes` (Assets/00_Scripts/Bootstrap/ModelLibrary.cs).
  - Achtung Namen: ConveyorCurveLeft (Blender: rein +Y, raus -X) ist im Spiel eine Rechtskurve für das Item; der Code ordnet deshalb nach Zulauf-Seite zu, nicht nach Dateinamen.
  - Kurven-Logik (nur Optik, Spiellogik bleibt gerade Kacheln mit `Direction`): Eine Kachel zeigt eine Kurve, wenn genau ein Band seitlich (links oder rechts, relativ zur Laufrichtung) in sie hineinläuft und von hinten weder ein Band hineinläuft noch ein Gebäude steht (dann ist sie Ausgang dieses Gebäudes); sonst die Gerade (auch bei T-Zusammenführung von beiden Seiten). Zulauf von rechts -> CurveFromRight, von links -> CurveFromLeft. `ConveyorBelt.ComputeShape()/RefreshShape()`, ausgelöst von `ConveyorNetwork` nach jeder Änderung (Band gesetzt/entfernt/gedreht/umgekehrt über `NotifyChanged`, Gebäude gesetzt/entfernt über `BuildingGrid.OccupancyChanged`), einmal pro Frame für alle Kacheln. Auf Kurven werden die Slats ausgeblendet und das Stau-Blinken nutzt das "Flash" der Kurve. Items, die auf einer Kurvenkachel abbiegen, folgen einem Viertelkreis (Radius 0,5 um die Innenecke) statt der Ecke über die Kachelmitte.
  - Status: integriert (Code kompiliert), in Unity noch nicht geprüft (nach dem Reimport Textur und Ausrichtung prüfen).

## Dispatchery

- Was: Versanddock (Klasse ShippingDock). Nimmt Produktkisten vom Band und erfüllt Bestellungen. Laderampe mit Büro und fröhlichem Lieferwagen.
- Größe: 2 x 2 Zellen; ca. 2,0 x 1,15 x 2,0 m.
- Aufbau: Betonplatte, Ladedeck mit Warnstreifen-Kante, blaues Büro mit Dach, dunkles Rolltor mit rosa Streifen, weißer LKW-Aufbau mit rosa Logo und blauem Führerhaus (rechts), zwei Holzkisten auf dem Deck.
- Code-Stelle: `GameBootstrap.BuildDockTemplate()` (ca. Zeile 585), Logik in Assets/00_Scripts/Automation/ShippingDock.cs.
- Einschränkungen: Collider-Höhe 1,2. LKW muss im 2 x 2 Footprint bleiben (das Führerhaus ragt aktuell bis z 1,13, also 0,13 über die Footprint-Kante hinaus). Popup (DockPopup) ist UI.
- Neues Modell: Assets/Resources/Models/Dispatchery.fbx (Blend: Art/Blender/Dispatchery.blend)
  - Vorschau: Art/Previews/Dispatchery.png
  - Größe: 1,86 x 1,70 x 1,94 m (B x H x T), 4.018 Tris, 1 Material `LP_Dispatchery` + Atlas. Ein Mesh "Dispatchery". Schuppen mit rotem Dach (First entlang X), Schinkenschild, Laterne, Holzdeck auf Stelzen (Oberkante 0,27) mit Kisten, Sack und Stufen, oranger LKW mit Plane rechts, komplett im Footprint. Collider wächst über `FitColliderHeight` auf ca. 1,70.
  - Eingebaut in: `GameBootstrap.BuildDockTemplate()` -> `ModelLibrary.AttachBuilding` + `FitColliderHeight`; Platzhalter bleibt als Fallback, falls das Modell fehlt. Ausrichtung/Skalierung: Tabelle `ModelLibrary.Tunes` (Assets/00_Scripts/Bootstrap/ModelLibrary.cs).
  - Status: integriert (Code kompiliert), in Unity noch nicht geprüft (nach dem Reimport Textur und Ausrichtung prüfen).

## LongPig

- Was: Die Long Pigs (Menschen als Nutztiere), comichaft. Laufen im Pen herum und fahren auf Bändern. Zustände: Normal, Obese, Starved, Sick, Injured, Dead.
- Größe: n/a (keine Zellen); Sprite ca. 0,8 m hoch, Breite skaliert mit Gewicht (`weightToWidth`), zusätzlich Bildschirm-Boost bis 1,8x.
- Aufbau: Kein 3D-Mesh: Billboard-SpriteRenderer "Body" (prozedurale 16 x 24 Pixel-Sprites je Zustand aus `PigSpriteLibrary`), flacher Schatten-Sprite "Shadow", TextMeshPro "Label" mit Namen/ID. Auf dem Band als `BeltItem` (Sprite + Label).
- Code-Stelle: `LongPigView.BuildHierarchy()` und `PigSpriteLibrary` (Assets/00_Scripts/Pen/LongPigView.cs ca. Zeile 190 und 612), erzeugt von `PenVisuals` (Assets/00_Scripts/Pen/PenVisuals.cs), Band-Variante in Assets/00_Scripts/Automation/BeltItem.cs.
- Einschränkungen: Pivot an den Füßen. Kein Collider (Klicks gehen ans Gebäude). Zustände müssen sichtbar unterscheidbar sein (dick, dünn, krank grünlich, verletzt mit Pflaster statt Blut). SelectionOutline ignoriert die Pigs. Bewegung, Wackeln, Ausblenden sind Code-gesteuert; ein 3D-Modell bräuchte Varianten oder Blendshapes für die Zustände.
- Neues Modell: Assets/Resources/Models/LongPig.fbx (Blend: Art/Blender/LongPig.blend)
  - Vorschau: Art/Previews/LongPig.png
  - Größe: 0,79 x 1,00 x 0,57 m (B x H x T, wird zur Laufzeit auf 1 Einheit Höhe normalisiert), Körper "LongPig" 2.452 Tris (SkinnedMeshRenderer, Blendshapes Basis/Obese/Starved), Kinder Eyes (160), EyesDead (192), SickSpots (480), Bandage (184). Materialien `LP_LongPig` (Kittel, Kinder) und `LP_Skin` (Haut), beide auf `LongPig_Albedo` (Smart-UV-Atlas, aus den 6 Ansichten gemalt). `LongPigModel` findet Blendshapes und Kinder unverändert; Haut-Tönung greift nur auf `LP_Skin` (inkl. der Lider von EyesDead). Hinweis: Sick (#CFC99A) multipliziert jetzt die orange Hauttextur und wirkt eher oliv-gelb als blassgrün.
  - Eingebaut in: `LongPigModel` (Pen/LongPigModel.cs), benutzt von `LongPigView` (Pen) und `BeltItem.BuildUnitView` (Band); Platzhalter bleibt als Fallback, falls das Modell fehlt. Ausrichtung/Skalierung: Tabelle `ModelLibrary.Tunes` (Assets/00_Scripts/Bootstrap/ModelLibrary.cs).
  - Status: integriert (Code kompiliert), in Unity noch nicht geprüft (nach dem Reimport Textur und Ausrichtung prüfen).

## Props

- Was: Kleine Zusatzobjekte: Produktkiste auf dem Band (BeltCrate), Namensschild der Gebäude (Plaque), Boden.
- Größe: Kiste 0,26-0,36 m Würfel (wächst mit Menge); Schild Breite 0,8-3,2 x 0,34 x 0,03 m; Boden = Gridgröße (50 x 50 Zellen).
- Aufbau: Kiste = Holzkörper "Crate" + farbiger Deckel "Lid" (Farbe je Produkt: Meat, Mince, Fillet, Sausage aus `PlaceholderArt.ProductColor`). Schild = dunkle Platte "Plaque" + TextMeshPro, 56 Grad zur Kamera geneigt. Boden = Würfel/FloorTest mit Grid-Textur.
- Code-Stelle: `BeltItem.BuildCrateView()` (BeltItem.cs ca. Zeile 81), `GameBootstrap.AddNameLabel()` (ca. Zeile 676), `GameBootstrap.BuildFloor()` (ca. Zeile 219).
- Einschränkungen: Kistendeckel muss pro Produkt umfärbbar bleiben (eigener Materialslot). Schildbreite wird zur Laufzeit an den Text angepasst (also skalierbar ohne Verzerrung, z. B. 9-Slice oder Endkappen). Boden muss die Grid-Linien lesbar halten.
- Neues Modell: Assets/Resources/Models/Props.fbx (Blend: Art/Blender/Props.blend)
  - Vorschau: Art/Previews/Props.png
  - Größe/Teile: Hierarchie Props -> BeltCrate (Crate 44 + Lid 108 Tris, 0,30 x 0,30 x 0,336 m, Deckel hellgrau, wird pro Produkt per Property Block eingefärbt), NameLabel (PlaqueMid 1,0 x 0,34 m, PlaqueCapL/PlaqueCapR je 0,097 breit, Mittelteil streckt nur die Horizontalmaserung), Barrel/BarrelBody und HayBale/HayBody (neu, noch nicht im Code benutzt), Floor (unverändert 50,72 x 50,72 m, eigene Flachfarben). Material `LP_Props` + Atlas `Textures/Props_Albedo.png`. Alle im Code gesuchten Namen (BeltCrate, Crate, Lid, NameLabel, PlaqueMid, PlaqueCapL, PlaqueCapR, Floor) sind vorhanden.
  - Eingebaut in: Kiste `BeltItem.BuildCrateModel()`, Schild `GameBootstrap.BuildModelPlaque()`, Boden `GameBootstrap.BuildModelFloor()`; Platzhalter bleibt als Fallback, falls das Modell fehlt. Ausrichtung/Skalierung: Tabelle `ModelLibrary.Tunes` (Assets/00_Scripts/Bootstrap/ModelLibrary.cs).
  - Status: integriert (Code kompiliert), in Unity noch nicht geprüft (nach dem Reimport Textur und Ausrichtung prüfen).
