# T04 - Pen (code)

Files: `Assets/00_Scripts/Pen/Pen.cs`, `Assets/00_Scripts/Pen/LongPigNames.cs`

## What it does
- `Pen : MonoBehaviour, IPen`. It sits on the pen building's **model prefab**, next to `BuildingModel`.
- **Capacity** = number of `BuildingShapeUnit` children of the model x `pigsPerCell` (default 2). If the model has no shape units it uses `fallbackCells`.
- **Density** = `AliveCount / Capacity` (living pigs only, same definition as PenCrises). A value above 1 means overcrowded. The player can stock up to `HardLimit = ceil(Capacity * maxDensity)` (default 150%). This is the "density optimization" lever: more pigs per pen means more output now and more stress, fights and disease later. Other tasks read `Density` / `IsOvercrowded` and drive stress and visuals from it. There is no meter.
- **Corpses**: dead pigs do NOT count toward `Density` / `IsOvercrowded`, but they DO occupy slots: `IsFull` / `FreeSlots` / `HardLimit` use `Pigs.Count` until someone calls `RemoveDead()`. `PendingDisposal` gives the corpse count, `OccupiedDensity` the slot usage, and `GetStatusLine()` appends ", 2 pending disposal" so a refused intake can be traced to its cause.
- **Placement ghost**: `BuildingPreview` instantiates the same model prefab, so Pen detects it in `Awake` (`GetComponentInParent<BuildingPreview>(true)`). A preview pen (`pen.IsPreview == true`) never joins `Pen.All`, never fires `PenAdded`/`PenRemoved`, refuses all pigs and draws no debug label. Other tasks that use `GetComponent<Pen>()` directly should also skip `IsPreview` pens.
- **Identity**: `Pen.CreatePig(weight)` and `pen.SpawnPig()` give each pig a unique run-wide `Id` (1, 2, 3...) and a name from `LongPigNames`. Names do not repeat until the list (88 names) runs out. After that they get a suffix ("Margaret II").
- `LongPigNames.DisplayName(pig)` labels a pig for the current act. Act 1 shows "Margaret", Act 2 shows "#0347", and Act 3 shows the ID with the real name flickering through about 2% of the time. `Name` is always kept, so the end screen can list the first names.
- Extra API: `Pen.All`, `Pen.PenAdded/PenRemoved` (static), `Pen.FindPenOf(pig)`, instance events `Changed`, `PigAdded`, `PigRemoved`, `FeedChanged`, `Refused(LongPigData)` (refused at the hard limit; the argument is the refused pig, or null for `SpawnPig`), `IsPreview`, `PendingDisposal`, `AliveDensity`, `OccupiedDensity`, `CellCount`, `HardLimit`, `FreeSlots`, `IsFull`, `AliveCount`, `RemoveDead()`, `RecountCells()`, `GetStatusLine()` (corporate stocking text, e.g. "Units: 9/8 - Density optimized (113%)").
- `TryAddPig` refuses null pigs, duplicates and pigs over the hard limit. A pig that is already in another pen is moved, never duplicated. `RemovePig` does NOT fire `GameEvents.PigDied` or `PigSentToButcher`. The caller (butcher or crisis task) owns those events.
- **Other tasks: please use `LongPigNames.DisplayName(pig)` for every pig label** (Butcher, PenPanelUI, crisis/end UI) instead of a local copy, so names/IDs switch at exactly the same act everywhere.
- **Name bag reset**: Pen subscribes to `GameEvents.ActChanged` (at BeforeSceneLoad). On act 1, if no pen holds pigs, it calls `LongPigNames.ResetRun()`, so run 2 in the same session gets a fresh 88-name bag. Ids keep counting up.
- The pen does not use `Services.Resources` at all.

## Unity setup
1. Open the pen building's model prefab (the `BuildingModel` that the pen's `BuildingData.Model` points to).
2. Make sure each footprint cell has a child with `BuildingShapeUnit` (already true for grid placement).
3. On the model root (same GameObject as `BuildingModel`), add the **Pen** component.
4. Inspector: `Pigs Per Cell` = 2, `Max Density` = 1.5, `Start Feed` = Standard, `Spawn Weight Range` = 45-60. `Enable Debug Keys` / `Show Debug Label` are OFF by default; tick them only for testing. The debug code is compiled only in the Editor and development builds.
5. The model needs a collider so `BuildingSelection` can select it (already needed for selection).

No ScriptableObjects or scene objects are needed.

## Test in isolation
1. In any scene with a camera tagged MainCamera: create a Cube and add 3 child empty GameObjects with `BuildingShapeUnit`. Add `Pen` to the cube. Or place the pen building with the existing BuildingSystem.
2. On the Pen component tick `Enable Debug Keys` and `Show Debug Label`. Press Play. A label above the pen shows "Residents: 0/6 - Awaiting intake (0%) | Standard".
3. Keys (new Input System), all with **Ctrl held** (Ctrl+Shift is ignored, so they never collide with ActManager/Butcher plain F-keys or PenSimulation's Shift+F-keys). They act on the selected building's pen, or on the first pen:
   - **Ctrl+F5**: intake one new long pig. The console shows its name and weight.
   - **Ctrl+F6**: remove the last pig ("rehomed").
   - **Ctrl+F7**: cycle feed (Cheap -> Standard -> GrowMax).
   - **Ctrl+F8**: fill to the hard limit (e.g. 3 cells -> capacity 6 -> hard limit 9). The next Ctrl+F5 is refused.
   - **Ctrl+F9**: log the pig labels for Act 1, 2 and 3 (names, `#0001` IDs, Act 3 IDs with rare name bleed-through). It does NOT change `GameState.Act` (ActManager owns it).
   - **Ctrl+F10**: mark the last living pig dead (no GameEvents) to test corpses.
4. Expected: Density goes past 100% after the 7th pig, the label says "Density optimized", and at 9 it says "Fully optimized". IDs never repeat. After Ctrl+F10 the label shows e.g. "Units: 8/6 ... , 1 pending disposal", Density drops, but intake is still refused until `RemoveDead()`.
5. Preview check: start placing the pen building with BuildingSystem. No label follows the cursor, `Pen.All.Count` does not change and no `PenAdded` fires until the pen is actually placed.

## Tunables
`pigsPerCell`, `maxDensity` (1 = overcrowding off), `fallbackCells`, `startFeed`, `spawnWeightRange`, and the name list in `LongPigNames.Names`.

## Game-flow notes
- Capacity follows the footprint, so a bigger pen visibly holds more. Players learn this from the placement grid without a manual.
- Overcrowding is a clear, readable choice: the stocking number goes above 100% with a euphemistic corporate label. The cost has to show on sprites (the raising and visual tasks). It is never shown as a welfare score.
- Names become IDs by act, which supports the dehumanization arc while the name data stays intact for the end-screen tally.

## Known limits
- Ids are static per play session and keep counting up across restarts, which is intended because the body count persists. The name bag resets automatically on act 1 (see above).
- The debug OnGUI label is for testing only. The real pen UI belongs to the UI/visual tasks.
- A demolished pen drops its pig list (the pen is destroyed). The demolish or butcher flow should handle pigs that are still inside if needed (`Pen.PenRemoved` fires with the pen and its `Pigs` still readable).
