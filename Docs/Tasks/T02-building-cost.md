# T02 - Building cost

> **ACTION REQUIRED (handoffs)**
> 1. **Data (Inspector):** set `Assets/04_Data/Building1.asset` **Cost = 200** (pen) and `Assets/04_Data/Building2.asset`
>    **Cost = 350** (butcher). Both are still 0, so until this is done placement stays free and no price label appears.
> 2. **Economy (T01 / balancing owner):** these prices assume **750 starting money**. `Game.unity` still serializes the
>    old `ResourceManager.startingMoney: 750`, but T01 replaced that field with `Starting Amounts`, whose script default is
>    **Money 500**. The 750 is therefore a stale scene value and is NOT applied any more. Set
>    `ResourceManager > Starting Amounts > Money = 750` in `Game.unity`. If the economy owner prefers to keep 500, use the
>    "start 500" column below instead (pen 150 / butcher 250). Never mix the two.
> 3. **UI/HUD:** `BuildingSystem.GetCost(int slot)`, `GetBuildingData(int slot)` and `CanAffordSlot(int slot)` are public,
>    so a hotbar can show `1: Pen $200 / 2: Butcher $350` (greyed when unaffordable) before the player commits.

Owner file: `Assets/00_Scripts/BuildingSystem.cs` (placement cost only). No other file was changed.

## What it does
- When a building is previewed (keys `1` / `2`), its `BuildingData.Cost` is checked against
  `Services.Resources.Get(ResourceType.Money)` every frame.
- The preview turns **NEGATIVE** (red material) when the footprint is blocked **or** the money is short.
- A cost label follows the cursor: `$200` (light colour) when affordable, `$200 / Need $40 more` (red) when not.
  Free buildings (Cost 0) show no label at all. The label hides while the pointer is over UI.
- Left click while the footprint fits but money is short does **not** place. Instead the label shows
  `Budget insufficient: $40 short` for `deniedFlashDuration` seconds, the optional `deniedClip` plays and
  `PlacementDenied(BuildingData, shortfall)` fires.
- Left click on a blocked cell (occupied / outside the grid) also gives feedback: the label flashes `Site unavailable`
  in red and the `deniedClip` plays. No money is touched and `PlacementDenied` does NOT fire (it stays money-only).
- On a valid click the cost is paid **first** through `Services.Resources.TrySpend(ResourceType.Money, cost)`,
  then the building is instantiated and registered in the grid. If the grid rejects it, the money is refunded
  (`Add(Money, cost)`). `BuildingPlaced(Building, cost)` fires and the optional `placedClip` plays.
- Shift + click keeps the preview active to place several copies; it closes automatically once the next copy
  is no longer affordable (so the player is never left with a red ghost after a spending spree).
- Cost <= 0 is treated as free.
- `Services.Resources == null`: placement stays free (scene remains usable) and one warning is logged.

Public API added (for UI/audio/tutorial tasks): `event Action<Building,int> BuildingPlaced`,
`event Action<BuildingData,int> PlacementDenied`, `int CurrentCost`, `GetCost(int slot)`, `GetBuildingData(int slot)`,
`CanAffordSlot(int slot)`.

## Unity setup steps
1. Select the GameObject with the `BuildingSystem` component in `Game.unity`. Existing references stay as they are.
2. (Recommended) Cost label:
   - Under the existing screen-space Canvas create `UI > Text - TextMeshPro`, name it `BuildingCostLabel`.
   - Font size ~20, alignment top-left, disable *Raycast Target*, pivot (0,1), width ~260, height ~60.
   - Drag it into `BuildingSystem > Placement cost > Cost Label`. (Canvas must be *Screen Space - Overlay*;
     the label is positioned in screen pixels.)
   - If left empty, an IMGUI fallback label is drawn (`Fallback Cost Label`), but only in the Editor and in
     Development builds. Release builds draw nothing, so the TMP label must be assigned before shipping.
3. (Optional) Audio: add an `AudioSource` (Play On Awake off) to the same GameObject, assign it to
   `Audio Source`, assign a soft "cha-ching" to `Placed Clip` and a dull office "bonk" to `Denied Clip`.
4. Set real costs on the BuildingData assets (see ACTION REQUIRED and the table below) via the Inspector (`Cost` field).

## Recommended costs
**Assumed start money: 750.** Source: the scene override `startingMoney: 750` in `Game.unity` (ResourceManager
component), i.e. the designer's intended start budget. The script default after T01 is 500 (`startingAmounts`), so
the scene value must be re-entered in `Starting Amounts` (see ACTION REQUIRED 2). A "start 500" column is given too.

Costs are flat; the ratchet comes from Corporate's rising targets (GameState.TargetMultiplier), not from inflating
build prices, so prices stay learnable and predictable. Starting feed stock (40 cheap / 20 standard) means the player
does not need to buy feed in the first minute.

| Building (asset) | Role | Cost (start 750) | Cost (start 500) | Reasoning |
|---|---|---|---|---|
| Building1 | Basic pen ("Starter Enclosure") | **200** | 150 | Pen + butcher leaves 200 (or 100); a 2nd pen in practice needs the first order payout. |
| Building2 | Butcher / processing ("Harvest Station") | **350** | 250 | Bottleneck building, so a costlier, deliberate purchase. |
| future: Feed store | buys feed | 150 | 100 | Affordable from the opening leftover, so the player picks: store now, or cash for feed later. |
| future: Large pen ("Density-Optimized Enclosure") | more capacity | 400 | 300 | Act 2 temptation: crowding is cheaper per head than two small pens. |
| future: Processing line (mince/fillet/sausage) | product variety | 450 | 350 | Unlocks better-paying orders. |
| future: Medication shed ("Wellness Center") | wellness additive | 250 | 200 | Crisis tool; cheaper than losing a batch. |
| future: Incinerator ("Quality Assurance Annex") | cover-ups | 500 | 400 | Expensive on purpose - covering up has a price, but it is the "efficient" answer in act 3. |

Opening math at 750: pen 200 + butcher 350 = 550, leaving **200**. That is exactly one more pen, but only at the
price of zero cash for feed or a feed store, so in practice the **second pen needs the first order's payout**.
(At the old 150/250 prices with 750 the player could build two pens and a butcher at minute 0 and still keep 200 -
no early bottleneck. That is why the prices went up.) Opening math at 500 with 150/250: 100 left, same pressure.

Rule of thumb: a building should cost 1-2 average order payouts so each purchase is a decision, never busywork.

## Tunables (Inspector)
- `Cost Label Offset` (24,-24), `Affordable Color`, `Unaffordable Color`
- `Denied Flash Duration` (1.2 s), `Shift Keeps Placing` (on), `Fallback Cost Label` (on; only drawn in Editor/Development builds)
- Debug: `Debug Install Stub Key` (F2), `Debug Add Money Key` (F3), `Debug Stub Start Money` (500), `Debug Add Money Amount` (100)

### Debug keys are not in release builds
`HandleDebugKeys` and the `DebugWallet` are compiled only under `#if UNITY_EDITOR || DEVELOPMENT_BUILD`.
F3 adds money **only** when `Services.Resources is DebugWallet` (the local stub F2 installs). With the real
ResourceManager present, F3 does nothing except log a hint, so the player can never print money and the
economic pressure stays intact. (For testing with the real economy, use T01's own Ctrl debug keys.)

## How to test in isolation
Use the Editor (or a Development build); debug keys do not exist in release builds.
1. Remove/disable the ResourceManager in a test scene (or test before T01 exists). Enter Play mode, press `1`, place
   a building: it is free and a single warning appears in the Console ("Services.Resources is null ...").
2. Press `F2` to install a debug wallet with $500 (only if Services.Resources is null; a real one is never replaced).
3. Set Building1 cost 200. Press `1`: label shows `$200`, preview green on free cells. Click 2x -> money 500 -> 300 -> 100.
4. Press `1` again: preview is red, label `Need $100 more`. Click: nothing placed, label flashes `Budget insufficient: $100 short`.
5. Press `F3` (+$100): preview turns green without moving the mouse; click places it, money is 0.
6. Shift + click with enough money for 2 copies: after the 2nd the preview closes itself.
7. Click an occupied cell: red, label flashes `Site unavailable`, denied clip plays, no money spent.
8. Move the pointer over a UI panel while previewing: the label disappears; moving back shows it again.
9. Set a cost to 0: no label is shown, placement is free.
10. With the real ResourceManager in the scene, press `F3`: money does NOT change, a hint is logged.
11. Optional: make a non-development build and confirm F2/F3 do nothing and no IMGUI label is drawn.

## Known limits
- The preview has only POSITIVE/NEGATIVE; "blocked" and "too expensive" share the red material - the label text
  is the differentiator (BuildingPreview.cs is not owned by T02).
- No refund on demolition (there is no demolition yet).
- Costs are read from `BuildingData.Cost` (int). No act-based price scaling by design.
- Label text is English and in-world ("Budget insufficient", "Site unavailable") - a later UI/tone task may restyle it with Marbles.
- `PlacementDenied` is money-only by design; site refusals give local feedback only (a reason parameter can be added later).
