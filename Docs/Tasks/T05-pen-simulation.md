# T05 - Pen simulation

Owned file: `Assets/00_Scripts/Pen/PenSimulation.cs`

## What it does
`PenSimulation` is a component that simulates the long pigs of any `IPen` on the same GameObject.

- Every **tick** (`tickInterval`, 0.5 s) it changes `Weight`, `Health` and `Stress` of every living pig. All rates are **per minute of game time**, so they are easy to compare against the 20 minute run.
- Every **feeding** (`feedingInterval`, 10 s) it spends `alive * rationsPerPig` units of the feed resource that matches `pen.Feed` (`Cheap -> FeedCheap`, `Standard -> FeedStandard`, `GrowMax -> FeedGrowMax`) from `Services.Resources`.
  - Not enough feed: it spends what is there. The **heaviest pigs eat first**, so the weak ones go without (this is deterministic, not random).
  - A pig that has not been fed for `feedingInterval * starvingGraceFactor` is **starving**: it loses weight, health and gains stress.
- When `Health` reaches 0 the pig gets `Alive = false`, is removed with `pen.RemovePig`, and `GameEvents.PigDied` is fired (plus the local `PigDiedHere` event).
- Pigs that enter the pen with `Weight <= 0` / `Health <= 0` are given `startWeight` / `startHealth`, so a spawner that only sets Id and Name still works.
- Pigs removed by others (sent to the butcher, culled) are forgotten automatically.
- Uses `Time.deltaTime`, so `Time.timeScale = 0` pauses it.
- Occupancy is `alive / Capacity` and may go above 1 (T04 allows overstocking up to 150 %). Crowding keeps rising above 100 % (capped at `maxCrowdingFactor`), crushing starts above 100 %.

### The model (why there is no humane setting)
Rates per minute, defaults:

| Factor | Effect |
|---|---|
| Cheap feed ("filler") | +7 kg, -0.07 health, +0.03 stress. After 2 min on Cheap the pig is **malnourished**: `GetCondition` shows `Underweight` ("bony") whatever its kg. Health reaches the Sick line (0.4) around market weight in a half-full pen, earlier when crowded |
| Standard feed | +10 kg, 0 health, +0.02 stress ("boredom"). Healthy body, but confinement makes it Agitated before market weight, and it costs 1.75x Cheap per kg |
| GrowMax | +18 kg, -0.10 health, +0.45 stress (hormonal aggression). Agitated after ~1.8 min, i.e. before market weight (~2.8 min). Held on: fights, Sick, then Obese (120 kg, +obesity damage per 10 kg over) |
| Starving | -10 kg, -0.25 health, +0.3 stress. Underweight (< 35 kg) adds -0.08 health. A starving pig dies in roughly 3 min |
| Density above `comfortableOccupancy` (60 %) | stress up to +0.25/min at 100 %, up to +0.5/min when overstocked (factor cap 2) |
| Density above `crushOccupancy` (100 %) | crush damage up to -0.15 health/min at 150 %, pigs look Injured |
| Density below 60 % | stress relief -0.05/min, but never below the **confinement floor** |
| Confinement floor | min stress rises by 0.18 per minute in the pen, up to 0.78. It crosses the fight threshold (0.7) after **3.9 min**, before a Standard pig reaches 90 kg (4-5 min) |
| Stress above 0.7 (and at least 2 pigs) | **fighting**: each agitated pig deals up to 0.12 health/min (at stress 1). Half goes to the **lightest calm pen-mate** (the victim, who also gains +0.3 stress/min and gets `Injured`), half to the aggressor. If nobody is calm it is a brawl and the aggressors take it all |

#### Visible cost check (pig starting at 40 kg, shipped exactly at 90 kg, pen capacity 8)
Simulated with the defaults (identical pigs; first visible condition by raw fields: stress >= 0.7 / health < 0.4 / weight > 120). "Health at 90 kg" is internal, never shown.

| Feed | Pigs | Time to 90 kg | First visible condition | Health at 90 kg |
|---|---|---|---|---|
| Cheap | 1/8 | 7.1 min | Bony at 2 min, Agitated at 3.9 min | 0.50 |
| Cheap | 4/8 | 7.1 min | Bony at 2 min, Agitated 3.9, Sick at ~7 | 0.40 |
| Cheap | 8/8 | 7.1 min | Bony at 2 min, Agitated 2.5, Sick | 0.01 (barely alive) |
| Cheap | 12/8 | - | all die before market weight | - |
| Standard | 1/8 | 5.0 min | Agitated at 3.9 min | 1.00 |
| Standard | 4/8 | 5.0 min | Agitated at 3.9 min, first bites | 0.97 |
| Standard | 8/8 | 5.0 min | Agitated at 2.6 min, fights | 0.78 |
| Standard | 12/8 | - | crushed / fights, die around 2.5 min (50 kg starts survive Sick) | - |
| GrowMax | 1/8 | 2.8 min | Agitated at 1.8 min | 0.72 |
| GrowMax | 4/8 | 2.8 min | Agitated at 1.8 min, fights | 0.64 |
| GrowMax | 8/8 | 2.8 min | Agitated at 1.0 min, fights | 0.53 |
| GrowMax | 12/8 | 2.8 min | Agitated at 0.7, Injured, Sick | 0.08 |

No row has a pig that reaches market weight without a visible condition. Holding pigs past market weight always makes it worse (fights from the floor, obesity on GrowMax).

#### Cost per pig (T03 prices $2 / $5 / $11 per unit, 6 units per pig per minute)
| Feed | $/min per pig | Time 40->90 kg | Feed cost per pig | $/kg | Role |
|---|---|---|---|---|---|
| Cheap | $12 | 7.1 min | ~$86 | $1.71 | cheapest per kg and per pig, slowest, bony and sick |
| Standard | $30 | 5.0 min | ~$150 | $3.00 | the "decent" option: healthy body, still agitated, 1.75x Cheap per kg, not much faster |
| GrowMax | $66 | 2.8 min | ~$183 | $3.67 | fastest (2.5x Cheap throughput per pen slot), most expensive, aggressive and sick |

So every lever has a cost: Cheap saves money but needs low density (it is slow, so crowding and the confinement floor have longer to work) and shows bony, sick pigs; Standard is the least visibly cruel but the economy cannot afford it at Act 2/3 targets; GrowMax turns pen slots over fastest and makes pens violent. The player chooses *how* the pigs suffer.

### Public API (optional; the contract is still `IPen` + `GameEvents`)
- `Condition GetCondition(LongPigData pig)` - flags `Starving, Underweight, Obese, Sick, Injured, Agitated, MarketReady`. No numeric welfare value is exposed for UI.
- `static bool TryGetCondition(LongPigData pig, out Condition c)` - same, for any pig in any active pen, without finding the pen first.
- `event Action<LongPigData, Condition> ConditionChanged` (per pen) and `static event Action<LongPigData, Condition> AnyConditionChanged` (all pens) - fired when a pig's visible conditions change (checked every tick and after each feeding). On death it fires with `Condition.None` after the pig was removed.
- `bool IsMarketReady(pig)`, `float MarketWeightKg` (90 kg).
- `bool FeedShortage`, `event Action<bool> FeedShortageChanged`, `int UnfedAtLastFeeding` - a feeding failed.
- `bool StockLowForNextFeeding`, `event Action<bool> StockLowChanged` - the current feed stock will **not cover the next feeding** (early warning, before anyone starves). Always false without `Services.Resources`.
- `int RationsNeededPerFeeding`, `float SecondsToNextFeeding`.
- `event Action<LongPigData> PigDiedHere`.
- `static ResourceType ToResource(FeedType)`.

### For the sprite (T07 PenVisuals/LongPigView) and panel (T08 PenPanelUI) tasks
`Starving`, `Injured` (recent fight bite / crush) and malnourishment (`Underweight` on Cheap) are simulation state that is **not stored in `LongPigData`**. A layer that derives conditions only from Weight/Health/Stress will miss "ran out of feed", "just got bitten" and "bony from filler". Recommended:
- Look up the simulation with `GetComponent<PenSimulation>()` on the pen GameObject and call `GetCondition(pig)`, **or** call `PenSimulation.TryGetCondition(pig, out var c)` (no reference needed), **or** subscribe once to `PenSimulation.AnyConditionChanged` (no polling).
- Map: `Starving`/`Underweight` -> starved/bony sprite, `Obese` -> obese, `Sick` -> sick, `Injured` -> wounds/limp, `Agitated` -> fighting overlay.
- Fall back to the raw fields only if no `PenSimulation` holds the pig (`TryGetCondition` returns false).
- Thresholds copied by T07/T08 must match the new defaults: underweight 35 kg, market 90 kg, obese 120 kg, sick < 0.4 health, fight / agitated >= 0.7 stress. These did not change in this rework; the rates did.
- T08 can show the feed warning from `StockLowForNextFeeding` / `StockLowChanged` (e.g. the stock number turns red with "not enough for the next feeding in Ns", using `SecondsToNextFeeding`).

## Unity setup
1. Open the **model prefab** of the pen building (the prefab referenced by the pen's `BuildingData.Model`).
2. On its root GameObject, add the pen component (the `IPen` implementation from T04, `Pen`) and **`PenSimulation`** (Add Component -> PenSimulation). `PenSimulation` looks for any `MonoBehaviour` implementing `IPen` on the same GameObject in `Awake`.
3. Leave the tunables at their defaults. Keep `Enable Debug Keys` and `Show Debug Overlay` **off** in the shipping prefab.
4. Make sure some object sets `Services.Resources` before the first feeding (10 s after the pen spawns) - otherwise see `Free Feed Without Resources`.

No ScriptableObjects, scene references or other prefabs are needed. Note: prefabs that already had `PenSimulation` with the old defaults keep their serialized old values. Right-click the component -> **Reset** (or re-add it) to pick up the new tuning.

## How to test in isolation
1. New empty scene (or the Game scene), create an empty GameObject `PenTest`.
2. Add `PenSimulation`. Do **not** add an IPen: with `Use Stand In Pen If Missing` on, it creates an internal stand-in pen (capacity `Stand In Capacity` = 8, feed Standard).
3. Tick `Enable Debug Keys` and `Show Debug Overlay`, press Play. Keys (hold **Shift**):
   - **Shift+F5** add a test pig
   - **Shift+F6** cycle feed type Cheap -> Standard -> GrowMax
   - **Shift+F7** toggle the debug overlay (weight / health / stress / conditions per pig; editor and development builds only)
   - **Shift+F8** +50 of the current feed (only with `Services.Resources`)
   - **Shift+F9** empty the current feed stock; without `Services.Resources` it toggles free feed, so you can test starving
   - **Shift+F10** simulation speed x10 (toggle)
4. Checks (use x10 speed; times below are game minutes):
   - **No-humane-setting check** (required): for each feed type, add 4 pigs (50 % of 8) and watch one pig until it shows `MarketReady`. Before or at that moment the overlay must have shown at least one of `Agitated`, `Underweight`, `Sick` or `Obese` for that pig:
     - Cheap: `Underweight` after ~2 min, `Agitated` at ~3.9 min, `Sick` near `MarketReady` (~7 min).
     - Standard: `Agitated` at ~3.9 min, `MarketReady` at ~5 min.
     - GrowMax: `Agitated` at ~1.8 min, `MarketReady` at ~2.8 min.
     Repeat with 1 pig and with 8 pigs; the same must hold (see the table above).
   - Fill to 8/8 and beyond (with a real `Pen` up to 12): stress climbs, `Agitated` and `Injured` appear, health falls, pigs die -> console "Shrinkage recorded ..." and `GameEvents.PigDied` fires.
   - **Victims**: 4 pigs on Standard for ~2 min, then add one new (calm, lighter) pig with Shift+F5 after the others are `Agitated` - the new pig gets `Injured` and its stress rises fast although its own stress started at 0.
   - GrowMax held on past market weight with 1 pig: `Obese` after ~4.4 min, then health falls faster the heavier it gets.
   - Shift+F9 (starve): after one feeding cycle the overlay shows `Starving`, the console logs "ration shortfall"; the pigs shrink and die after ~3 min game time.
   - With `Services.Resources` present: lower the stock below `need` -> overlay shows `STOCK LOW` and the console logs "stock will not cover the next feeding" before the feeding fails. With partial stock only the heaviest pigs are fed, the lightest starve.
   - `ConditionChanged` / `AnyConditionChanged`: subscribe from a test script (or set a breakpoint) - it fires when a flag appears, and with `None` when a pig dies.
5. With a real pen: put `PenSimulation` next to the real `IPen` component; the stand-in is not used.

## Tunables (inspector, placeholder values)
Simulation: `tickInterval 0.5`. Feeding: `feedingInterval 10 s`, `rationsPerPig 1`, `starvingGraceFactor 1.2`, `freeFeedWithoutResources true`.
Feed profiles (weight kg/min, health/min, stress/min): Cheap 7 / -0.07 / +0.03, Standard 10 / 0 / +0.02, GrowMax 18 / -0.10 / +0.45.
Malnutrition: `malnourishedAfterMinutes 2`, `malnutritionRecoveryPerMinute 1`.
Starvation: -10 kg, -0.25 health, +0.3 stress per min.
Density: comfortable 0.6, crowding stress 0.25 (factor cap 2), crush from 1.0 to full at 1.5, crush damage 0.15, relief 0.05.
Confinement floor +0.18/min, max 0.78. Fighting threshold 0.7, damage 0.12/min per agitated pig, victim share 0.5, victim stress 0.3/min, injured look 4 s.
Weight: start 40, underweight 35, market 90, obese 120 (+0.05 health loss per 10 kg over), max 180, underweight damage 0.08. Sick below health 0.4.
Feed demand at defaults: 6 units per minute per pig (e.g. 8 pigs = 48 feed/min). A pig on Cheap needs ~43 units to market, Standard 30, GrowMax ~17.

## Known limits
- Market weight takes 2.8 (GrowMax) to 7 (Cheap) minutes, so a 20 minute run allows only a few pen cycles per pen. The order task (T11) should size orders for that; if it needs faster turnover, raise all growth rates **and** the confinement floor together, so the visible-cost check above still holds.
- No medication / "wellness additive" lever: the contract has no field for it. A medication task would need its own component (it could raise `Health` on the pen's pigs) or a contract change.
- Disease / plague crises are not simulated here (T06). `Sick` is only "low health". T06 also writes Stress/Health; both effects add up.
- `freeFeedWithoutResources` is on by default for isolated testing; in the full game `Services.Resources` exists, so it has no effect. Turn it off if you want a missing service to starve pigs.
- No per-act scaling inside the simulation; the ratchet comes from targets (`GameState.TargetMultiplier`) pushing the player to denser pens and GrowMax.
- Debug logs use euphemisms ("shrinkage", "units") but are console only; player-facing text belongs to the UI/Marbles tasks.
