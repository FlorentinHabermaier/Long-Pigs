# T08 - Pen panel

Owned file: `Assets/00_Scripts/UI/PenPanelUI.cs` (one MonoBehaviour plus private nested debug helpers).

## What it does
- When `BuildingSelection.SelectedBuilding` has an `IPen` anywhere in its children (the pen component on the MODEL prefab), a panel docks to the right edge of the screen.
- **Header:** the building's description, how full the pen is in euphemisms (`plenty of room` / `comfortable` / `cozy` / `snug as can be` / `density optimized (130%)`), and the budget.
- **Feed:** three buttons (Thrifty Mash / Standard / GrowMax(TM)). The active one is highlighted and each shows the current stock (`ResourceType.FeedCheap/Standard/GrowMax`, `out` in red when empty). Clicking one sets `IPen.Feed`. Marbles then explains the consequence in plain cause-and-effect terms ("Slow gain - and lean bodies get bony and sick").
- **Roster:** one row per long pig, in a stable arrival order (by Id) so rows never jump under the cursor. Each row shows:
  - Name and ID. Act 1 shows the name with a small `#0347`. Act 2 shows only the ID. In Act 3 the struck-through old name flickers back now and then.
  - Weight, plus a weight trend in kg/min, so the player can see the effect of the feed they chose.
  - Up to three plain, visible condition words, worst first: `collapsing`, `coughing`, `listless`, `bleeding`, `biting`, `restless`, `bony`, `legs buckling`, `can't stand`, `pressed to the fence` (when over capacity), `motionless` (dead). A pig in good shape gets an idle word such as `calm` or `rooting about`. **There is no number, bar or score for welfare.**
  - A `harvest-ready` / `READY` tag and a warm row colour at market weight (90 kg).
  - A per-row button: `Harvest` (Act 1) or `Process` (Act 2+), or `Salvage` for a dead pig. It calls `IPen.RemovePig`, then fires `GameEvents.PigSentToButcher(pig)`.
- **Footer:**
  - `Welcome a resident $60` (Act 1) / `Acquire unit $72` (Act 2+). It spends `ResourceType.Money` via `Services.Resources.TrySpend`, creates a `LongPigData` and calls `IPen.TryAddPig`. If the pen refuses, the money is refunded. Shift+click buys 5.
  - `Harvest/Process all ready (n)` sends every living pig at or above market weight. It lights up only when n > 0.
- **Overcrowding is allowed** above `Capacity`. The pen's own `TryAddPig` decides the hard limit. The panel warns with `over recommended stocking` and Marbles says "Density optimized to 130%". That is the density decision from the GDD.
- **Feedback:** every action gives a Marbles toast in euphemisms, a button punch-scale and an optional AudioClip. New rows flash briefly. Refusals give red text plus the error clip, never silence.
- `Esc` or the `x` button closes the panel. Selecting another building, or the same building again after deselecting it, re-opens it.

## Unity setup
1. In the `Game` scene, create an empty GameObject `PenPanelUI` (anywhere, e.g. under the UI root) and add the **PenPanelUI** component.
2. Optional references:
   - `Selection`: the scene's `BuildingSelection`. It is found automatically if left empty.
   - `Target Canvas`: leave empty. The script then creates its own Screen Space Overlay canvas (sort order 20, CanvasScaler 1920x1080, GraphicRaycaster) as a child. If you assign an existing canvas, the panel is built inside it.
   - Audio clips `Buy`, `Send`, `Feed` and `Error` are all optional. An AudioSource is added automatically.
3. An EventSystem with `InputSystemUIInputModule` is created at runtime if the scene has none. If the scene already has one, make sure it uses `InputSystemUIInputModule` (new Input System).
4. The pen building's MODEL prefab needs a component implementing `IPen` (T-pen's `Pen`) plus a collider, so `BuildingSelection` can raycast it. Nothing else is needed from this task.
5. Because the panel's UI blocks raycasts, `BuildingSelection` ignores clicks on the panel through `EventSystem.IsPointerOverGameObject`, so the selection is not lost.

## Test in isolation (no pen, no resources, no other tasks)
1. Open any scene, add the `PenPanelUI` component to an empty GameObject and press Play.
2. **Alt+F8:** toggles a stub pen (capacity 10, hard limit 15) seeded with one ready pig, one coughing, one biting, one bony and one dead. The stub ticks weight fast (Thrifty 0.15, Standard 0.5, GrowMax 1.2 kg/s) and drains health on Thrifty/GrowMax, so the effects of feed and the kg/min trend are visible within seconds.
3. **Alt+F9:** adds $200 (to `Services.Resources`, or to the local debug ledger when it is null).
4. **Alt+F10:** cycles `GameState.Act` 1 -> 2 -> 3, to check names/IDs, the Act 3 name flicker and the wording changes.
5. To watch the event, subscribe to `GameEvents.PigSentToButcher` from a test script, or use T-butcher if present. Each send also prints the Marbles toast.
6. If `Services.Resources == null` and debug keys are on, a local debug ledger is used ($300; feed 40/20/0, so the GrowMax `out` state shows). The budget line says `(debug ledger)`. With debug keys off, the budget shows `ledger offline` and buying explains why it fails.

Checklist:
- Feed buttons switch the highlight, and the toast explains the effect.
- Buy until the price turns red or the pen refuses. Shift+click buys 5.
- Going over capacity shows the warning, plus `pressed to the fence`.
- Per-row send and "all ready" both remove rows.
- A dead row says `Salvage`.
- Esc closes the panel.

## Tunables (Inspector)
| Field | Default | Note |
|---|---|---|
| pigBasePrice | 60 | Money per long pig |
| priceRisePerAct | 0.25 | +25% per act (ratchet): 60 / 75 / 90 |
| bulkBuyCount | 5 | Shift+click |
| newPigWeightRange | 40-50 kg | Matches PenSimulation's startWeight |
| readyWeightKg | 90 | Same as PenSimulation.marketWeightKg |
| underweightKg / overweightKg | 35 / 120 | Same as PenSimulation, so the words match the sprites |
| refreshInterval | 0.25 s | Live update rate |
| trendSampleSeconds | 4 s | kg/min trend window |
| toastSeconds | 4 s | Marbles message duration |
| panelWidth, margins | 400, 90/90/16 | Docked right. Adjust if the order board (T-orders) sits there |
| closeKey | Escape | None disables it |
| debug keys | Alt+F8/F9/F10 | Alt avoids clashes with other tasks' F-keys (Shift+F5-F10 is used by PenSimulation) |

## Known limits / integration notes
- The thresholds are copied, not read from PenSimulation, because tasks may only talk through GameTypes.cs. Keep them in sync if PenSimulation is retuned.
- Pigs bought here get Ids starting at about 300 and names from a local list. Pigs spawned by `Pen.CreatePig` start at Id 1 and use `LongPigNames`. A clash is only possible after about 300 spawns and only affects cosmetics. If the team wants one naming source, add a creator hook to the contract.
- Dead pigs are sent with the same `PigSentToButcher` event (`Salvage`). The butcher decides what a dead body yields. `PigDied` is not fired here, because the simulation already fires it.
- Condition words are derived only from `Weight`/`Health`/`Stress`/`Alive` plus over-capacity, which are the fields the contract has. Transient states such as "starving (no ration)" or "injured just now" that PenSimulation tracks internally are not visible here.
- The panel does not deselect the building on close (the `BuildingSelection.SelectedBuilding` setter is private). It stays hidden until the selection changes.
