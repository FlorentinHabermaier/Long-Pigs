# T10 - Processing Plant

Script: `Assets/00_Scripts/Buildings/ProcessingPlant.cs` (one file, includes its own floating popup and a test-only stub `IResources`).

## What it does
- Sits on the **model prefab** of the processing plant building.
- When idle it takes `MeatPerBatch` Meat from `Services.Resources` (`TrySpend`), runs a timer, and puts `OutputPerBatch` units of the selected product (Mince / Fillet / Sausage) into a small cold store on the building.
- The cold store holds `maxStoredBatches` batches (default 3). When it is full the line **stops** until the player collects. This keeps the click meaningful without turning it into busywork.
- **Left click** on the building: collect everything (`Services.Resources.Add`). A "+N Mince" popup rises and fades, an optional sound plays, and an optional visual child squashes briefly.
- **Switch product**: right click the building, or press **E / Q** while it is selected. If a batch is running, its Meat is refunded and the line restarts with the new product, so switching costs time but never Meat. A "Line set: ..." popup confirms the switch.
- **Ready indicator**: a world-space label above the building (created at runtime if none is assigned). It shows:
  - line 1: the product name in Marbles' wording, which changes per act (Act 1 "Sunny Mince", Act 2 "Mince (SKU M-01)", Act 3 "MINCE");
  - line 2: a progress bar with seconds left, or "Awaiting fresh cuts from the butcher (have/need)" (Act 2: "Input low: x/y units", Act 3: "INPUT EMPTY"), or a pulsing "Cold store full" warning;
  - line 3: a pulsing "READY 2 Mince (1/3) - click" while output is waiting;
  - while selected: each recipe (input -> output, seconds) and the retool hint.
  - An optional `readyIndicator` GameObject (for example a sprite bubble) is shown and bobs while output is ready.
- Act 3 only: for about 0.15 s the status line sometimes flickers to the plain truth ("every body was somebody", "AWAITING BODIES", ...). This is rare (`glitchChancePerSecond`).
- It stays inert inside the placement ghost (`BuildingPreview` instantiates the same model prefab).
- On demolish mid-batch, the Meat of the running batch is refunded.
- There is no welfare value anywhere. The building only converts resources.

Public API (optional, for a UI task): `Product`, `State`, `Progress01`, `StoredBatches`, `HasOutput`, `IsFull`, `SetProduct(ResourceType)`, `CycleProduct(int dir)`, `Collect()`, events `Collected(ResourceType,int)` and `ProductChanged(ResourceType)`.

## Unity setup
1. **Model prefab**: duplicate an existing building model prefab (one with a `BuildingModel` and `BuildingShapeUnit` children) or create one, and name it `ProcessingPlantModel`.
   - Add the `ProcessingPlant` component to the **root** of the model prefab, next to `BuildingModel`.
   - Make sure the model has at least one **non-trigger Collider**, because clicks are raycast with `QueryTriggerInteraction.Ignore`, the same way `BuildingSelection` does it.
   - Optional: create a child `ReadyBubble` (a SpriteRenderer, for example a small chef-hat or tray icon) about 1.5 units above the roof, and drag it into `Ready Indicator`.
   - Optional: drag the visual child (the sprite or mesh, **not** the model root) into `Punch Target`.
   - Optional: assign `Collect Clip`, `Batch Done Clip` and `Switch Clip`.
   - Leave `Label` empty to get the auto-created world label (it uses the TMP default font from TMP Settings). Or assign your own world-space `TextMeshPro`.
2. **BuildingData asset**: Create > Data > Building, name it `ProcessingPlantData`. Set Description to "Processing Plant", set a Cost (for example 150), and set Model to `ProcessingPlantModel`.
3. Hook `ProcessingPlantData` into the build menu or `BuildingSystem` slot used by the build-menu task. This file does not edit `BuildingSystem`.
4. The scene needs `Camera.main` (tagged MainCamera). `BuildingSelection` and `BuildingSystem` are found automatically with `FindFirstObjectByType`. Without them, selection hints and the placement check are skipped.

## Test in isolation
1. Drop `ProcessingPlantModel` straight into an empty scene with a Main Camera looking at it (no Building or ResourceManager needed).
2. Press Play. The label reads "Awaiting fresh cuts from the butcher (0/1)" and a single warning is logged, because `Services.Resources` is null.
3. Press **F3**. If `Services.Resources` is null, a stub `IResources` is installed. Then 10 Meat is added (`debugMeatAmount`). The line starts at once and the progress bar fills.
4. Press **F4** to finish the running batch instantly. After 3 batches the label shows a pulsing "Cold store full" warning and Meat stops being used.
5. Left click the building: popups show "+N Mince", the stub logs the new totals, and the line restarts.
6. Right click to retool to Fillet. The popup confirms, and the running batch's Meat is refunded (check the stub log).
7. To check the per-act wording, set `GameState.Act` (for example through T-ActManager debug keys or the debugger) and invoke `GameEvents.ActChanged`. The label also updates on its own every frame.
8. With the real `ResourceManager` (an `IResources` adapter), its own debug keys can add Meat instead of F3.

Debug keys are compiled only in the Editor and development builds, and can be turned off with `enableDebugKeys`. **F3/F4** were chosen because F5-F12, the digit keys and Tab or Escape are already used by other tasks (BuildingSystem 1/2, FeedStore 1-3, ResourceManager 0-9, Pen F5-F9, ActManager and Butcher F9-F12).

## Tunables (Inspector)
| Field | Default | Notes |
|---|---|---|
| product | Mince | starting product; only Mince/Fillet/Sausage are valid (clamped) |
| recipes[Mince] | 1 Meat -> 2 Mince, 5 s | fast, low value per unit |
| recipes[Fillet] | 3 Meat -> 1 Fillet, 12 s | Meat-hungry, slow, presumably the premium order item |
| recipes[Sausage] | 2 Meat -> 3 Sausage, 9 s | middle ground |
| recipes[].ActLabels | see code | Marbles' product names for Act 1/2/3 |
| maxStoredBatches | 3 | cold-store size before the line stops |
| speedBonusPerLevel | 0.25 | uses `Building.Level` (currently always 1) |
| refundOnSwitch | true | refunds Meat when retooling mid-batch |
| act3Glitch / glitchChancePerSecond | true / 0.08 | truth-flicker in Act 3 |
| labelOffset / labelFontSize | (0,1.2,0) / 3 | indicator placement and size |
| colors | grey-blue palette | normal, ready (warm yellow), warning, muted |

Balance the recipes against the order sizes of the order task (T-Orders) once it exists.

## Game-flow notes
- Concentration: the line runs by itself. The player makes only two meaningful decisions: which product to run, and when to come back and collect. The recipe details show only when the plant is selected.
- Challenge and fairness: the cold-store cap turns neglect into a visible stall instead of a hidden loss. Meat is never destroyed on retool or demolish.
- Clear goals: the empty state names its cause ("from the butcher") and shows have/need. Act 2 and 3 drop the hint, as the GDD's tone shift asks.
- Feedback: progress bar, seconds left, pulsing ready and full states, popups, optional sound and squash.
- Immersion: product names and status lines follow the act and the euphemism ladder. The truth only shows in rare Act 3 glitches.

## Known limits
- Meat is taken greedily: several plants compete for the same Meat pool, first come first served, in Update order.
- Output is collected all at once (all product types together).
- The anchor position is cached in `Start`, because buildings never move.
- The text progress bar uses ASCII `[####------]` so it works with the default LiberationSans font.
- Compile check: this file compiles clean. At the time of the last check, another task's file had errors: `Pen/LongPigView.cs` (missing `PenVisuals`), most likely still in progress. `Buildings/FeedStore.cs` had errors in an earlier check, but they were gone by the last one.
