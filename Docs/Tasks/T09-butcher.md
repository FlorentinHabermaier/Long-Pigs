# T09 - Butcher ("Processing Station")

Script: `Assets/00_Scripts/Buildings/Butcher.cs` (class `Butcher`, a component on the butcher building's MODEL prefab).

## What it does
1. A static router listens to `GameEvents.PigSentToButcher` from scene start (`RuntimeInitializeOnLoadMethod`), so no unit is lost.
   - Each unit goes to the butcher with the lowest load (queue + the unit on the line).
   - If no butcher has been built yet, units wait "in holding" (static queue). The first butcher that gets built absorbs them and shows a popup, `+N guests received from holding` (Act 1) or `+N units received from holding` (Act 2+), so the units never just vanish. The queue is cleared when a scene unloads.
   - For the pen panel (T08): `Butcher.HasAnyStation` (bool), `Butcher.UnassignedCount` (units in holding) and the static event `Butcher.UnassignedChanged(int count)`. Suggested use: show "No processing station - N units in holding" next to Harvest, or disable Harvest while `!Butcher.HasAnyStation`.
   - Sending the same `LongPigData` twice is ignored.
2. Each unit is processed on a timer: `(baseSecondsPerPig + Weight * secondsPerKg) / (1 + speedBonusPerLevel * (Building.Level - 1))`.
   Heavy (GrowMax) units yield more but hold up the line longer.
3. Yield: `RoundToInt(Weight * meatPerKg * Lerp(yieldAtZeroHealth, 1, Health))`, with a minimum of `minMeatPerPig`. Meat lost to low health shows up in the popup as "-N trimmed". This is the only health feedback; there is no meter. If the health factor is below `trimVisibleBelowFactor` (0.9), at least 1 Meat is trimmed, so the loss stays visible at small yields.
   Note: a living unit with `Health == 0` counts as "health not set" and is treated as healthy.
4. When a unit finishes, `pig.Alive = false`, Meat is added to the building's cold storage, and `GameEvents.PigProcessed(pig)` fires. `PigDied` is NOT fired, because processing is not shrinkage.
5. The player collects output by left-clicking the building. The Meat goes to `Services.Resources.Add(ResourceType.Meat, n)`. If `Services.Resources == null`, the amount is logged and added to a debug total, and nothing crashes.
6. Cold storage has a limit (`storageCapacity`, about 3 market units). The line will not start a unit that would overflow it (an empty storage always accepts one). The status then turns red ("Cold storage full - line halted (+3 waiting)", so the player sees the queue piling up), the badge pulses faster, and the optional halted clip plays. This makes collecting a readable obligation, not busywork, and the player can always see why the line stopped.
7. Game end: on `GameEvents.GameOver` / `GameEvents.Promoted` the line stops ("Line closed").
8. Demolish: units on the line or in the queue are re-routed to other butchers (or to the unassigned queue), and stored Meat is paid out automatically. The player never loses stock silently.

## Feedback / indicator (built at runtime, no prefab needed)
Everything is placed above the model's top bounds and billboarded to the camera:
- **Ready badge** (yellow, pulsing): `42 MEAT`. In Act 1 it adds a second line, "click to collect" (teaches the mechanic). From Act 2 the hint is gone to reduce noise. It turns red when storage is full.
- **Status line** (only while something is happening): `Processing Bertha (+2 waiting)`. In Act 1 it shows the name. From Act 2 (`GameState.Act >= 2`) it shows the ID, `#0347`. In Act 3 it is just `#0347  +5`, with the waiting count flickering irregularly (frantic tone).
- `StatusText` (for info panels) when idle: Act 1 "Ready for the next guest", Act 2+ "Awaiting units". The word "units" never appears on the line in Act 1.
- **Progress bar** for the current unit (red and full when halted).
- **Popups**: `+4 Meat` / `-1 trimmed` when a unit finishes, `+11 Meat collected` on collect, `+N guests/units received from holding` when a new butcher absorbs the holding queue.
- **Squash "punch"** on the model on completion and collect, plus a small punch when an empty building is clicked. The indicator is parented to the Building root (or unparented and following the model if the Butcher sits on the root itself), so the punch never squashes or shakes the text.
- Optional `readyIndicator` GameObject (e.g. a meat-crate sprite) is toggled on while output is ready.
- Optional audio clips: processed, collect, halted.

Public read API for UI tasks (e.g. the info panel): `StatusText`, `StoredMeat`, `StorageCapacity`, `HasOutput`, `IsStorageFull`, `IsProcessing`, `CurrentPig`, `QueueLength`, `Load`, `Progress01`, `Collect()`. Static: `Butcher.ActiveButchers`, `Butcher.UnassignedCount`, `Butcher.TotalStoredMeat`.

## Unity setup
1. Open the butcher building's model prefab (the `BuildingModel` prefab referenced by the butcher `BuildingData`). Create the prefab and the `BuildingData` asset (Create > Data/Building, e.g. Description "Processing Station", Cost ~150) if they don't exist yet. The model needs `BuildingModel` and `BuildingShapeUnit` children like the other buildings.
2. Add the component `Butcher` to the root of the model prefab (the same GameObject as `BuildingModel`).
3. Make sure the model has a non-trigger **Collider** (e.g. a BoxCollider around the mesh/sprite). Clicks are raycast against default layers. A collider on the Building root also works.
4. Optional: assign `View Camera` (otherwise `Camera.main` is used), `Ready Indicator` (a child sprite object, disabled by default), and the audio clips.
5. Add the butcher `BuildingData` to the BuildingSystem's buildable list the same way the existing buildings are registered.
6. TextMeshPro Essentials must be imported (already in the project: `Assets/TextMesh Pro`). The labels use the TMP default font.

The component detects when it is instantiated as a placement ghost (parent has `BuildingPreview`) and stays inert there.

## Test in isolation
Option A (in the game scene): set up as above, start Play, and place a butcher.
- **Shift+F9** sends a stub unit (random name, 60-140 kg, health 0.3-1) through `GameEvents.PigSentToButcher`.
- **Shift+F10** collects all butchers.
- (Plain F9/F10 belong to ActManager, T12. The butcher keys only exist in the Editor and in Development Builds: `#if UNITY_EDITOR || DEVELOPMENT_BUILD`. A release build has no free units.)
- Press Shift+F9 several times and check that the queue count shows, the bar fills, popups appear (about +3..+6 Meat each), and the badge pulses. Click the building and check that the Meat is collected (console log if `Services.Resources` is missing).
- Press Shift+F9 ~5 times without collecting. After about 3 units storage fills (14), the line halts in red with "(+N waiting)", and a click resumes it.
- Press Shift+F9 before any butcher is built (the debug keys need an existing butcher, so in that case fire `GameEvents.PigSentToButcher` from the pen task or a test script), then build one: the "+N received from holding" popup appears and the units are processed.
- Set `GameState.Act = 1/2/3` and check the wording: names and "guest" in Act 1, `#IDs` and "units" in Act 2, and the flickering `+N` in Act 3.

Option B (empty test scene): add a Camera tagged MainCamera looking down, a Cube with a `Butcher` component (the cube collider is enough), and an EventSystem (optional). Play, then press Shift+F9 / Shift+F10 and click. To test holding here: disable the Cube, send units from a test script, then enable the Cube.

To check Act 2 naming, set `GameState.Act = 2` from any debug script, or wait for the game-flow task. Labels switch to IDs and the click hint disappears.

Debug keys can also be turned off per instance with `Enable Debug Keys`. Only the first active butcher reads them, so one press means one unit.

## Tunables (Inspector)
| Field | Default | Effect |
|---|---|---|
| baseSecondsPerPig | 3 | fixed time per unit |
| secondsPerKg | 0.04 | 100 kg is about 7 s |
| speedBonusPerLevel | 0.25 | faster per Building.Level |
| meatPerKg | 0.04 | 90 kg market unit = 4 Meat, 140 kg GrowMax = 6 Meat |
| yieldAtZeroHealth | 0.6 | sick units get "trimmed" |
| trimVisibleBelowFactor | 0.9 | below this factor at least 1 Meat is trimmed |
| minMeatPerPig | 1 | |
| storageCapacity | 14 | about 3 market units before the line halts |
| indicatorHeight / indicatorScale / progressBarWidth | 0.6 / 1 / 1.4 | sizing to fit the sprite scale |

Reasoning: T11 Meat orders start around `baseAmount 4` and T10 recipes take 1-3 Meat per batch. So **1 healthy market unit is about 1 Act 1 Meat order**. When the ratchet raises targets in Act 2/3, one order needs 2-3 units. That keeps the "raise and send" decision tied to each order and makes GrowMax (heavier, +50% Meat, but longer on the line) a real temptation. A storage of 14 means the player has to collect about every third unit, otherwise the line halts while orders are ticking.

## Known limits
- Debug keys are Shift+F9 / Shift+F10 (Editor and Development Build only) to avoid ActManager's F9/F10.
- Labels use the TMP default font (LiberationSans), not a pixel font. Swap the font later for the pixel look.
- Stored Meat is generic `ResourceType.Meat`. Turning it into mince/fillet/sausage is a separate task (processing plant).
- The squash punch scales the model root transform (the indicator is not affected). A model that animates its own root scale would conflict with it; put that animation on a child.
- Building.Level is read at the start of each unit, so an upgrade takes effect on the next unit.
