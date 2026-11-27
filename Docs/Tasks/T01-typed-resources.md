# T01 - Typed resources

Owned files:
- `Assets/00_Scripts/Manager/ResourceManager.cs`
- `Assets/00_Scripts/UI/ResourceUI.cs`

## What it does

`ResourceManager` stores every `ResourceType` (Money, FeedCheap, FeedStandard, FeedGrowMax, Meat, Mince, Fillet, Sausage),
implements `IResources` and sets `Services.Resources = this` in `Awake`. It runs with `[DefaultExecutionOrder(-1000)]`,
so `Services.Resources` is already set when other scripts run `Awake`/`Start`. It clears the service again in `OnDestroy`.

`ResourceUI` is the top resource bar. It reads only `Services.Resources` and redraws on `Changed`.

### API for other tasks (use the contract)
```csharp
var r = Services.Resources;            // may be null in isolated tests, so check it
r.Get(ResourceType.FeedCheap);
r.Add(ResourceType.Mince, 3);          // a negative amount removes stock, clamped at 0 with a warning
if (r.TrySpend(ResourceType.Money, 200)) { ... }   // all or nothing; amount 0 returns true, a negative amount returns false
r.Changed += OnResChanged;
```
Extra members on `ResourceManager` (optional, reach them by casting `Services.Resources as ResourceManager`):
- `event Action<ResourceType,int> AmountChanged`: the type and its signed change, for feedback.
- `event Action<ResourceType,int> SpendFailed`: **player-visible shortfall** (type, missing amount). The bar shakes the
  entry and shows `need N`. Raised by a failed `TrySpend` only; identical repeats (same type, same amount, unchanged stock
  within `repeatFailureWindow`, default 2 s, measured from the previous attempt) are treated as polling and stay silent.
- `TrySpendSilent(type, amount)`: same as `TrySpend` but never raises `SpendFailed`. Use it for automated retries.
- `ReportShortfall(type, missing)`: shows a shortfall explicitly for a player action that did not use TrySpend.
- `Has(type, amount)`, `ResetToStartingAmounts()` (for a run restart), `GetStartingAmount(type)`.
- Static helpers: `FeedResource(FeedType)`, which maps a pen's feed type to its resource, plus `IsFeed(type)`, `IsProduct(type)` and `Types`.

Legacy members that still compile: `Instance`, `Money`, `Goods` (now raw meat), `CanAfford`, `TrySpendMoney`, `AddMoney`,
`AddGoods` (adds Meat) and `event ResourceChanged` (an alias of `Changed`).

### Rules for automated callers (please follow)
`TrySpend` is for **player actions** (build, buy feed, buy pigs, deliver an order, pay for a crisis option).
Anything that retries every frame or every tick must not use it blindly:
- **T10 ProcessingPlant** (`ProcessingPlant.TryStartBatch`, polled from `Tick` every frame while `AwaitingInput`):
  check `res.Get(ResourceType.Meat) >= recipe.MeatPerBatch` before `TrySpend`, or call
  `(res as ResourceManager)?.TrySpendSilent(...)`. The manager already filters the identical per-frame repeats, so
  the bar stays calm today, but the explicit check is the intended path.
- **T05 PenSimulation** (`Feed`): the full-ration `TrySpend` followed by a partial spend is fine. That shortfall is
  real and relevant to the player, and the UI cooldown limits it to one shake per feeding. Optionally report the burn rate
  with `ResourceUI.SetFeedBurnRate(feedResource, totalRationsPerFeeding)` (sum of `RationsNeededPerFeeding` per feed type)
  so the low-feed warning uses exact numbers. Without the hook, ResourceUI estimates it from the scene's `IPen`s.

## Unity setup

1. **ResourceManager**: the scene already has a GameObject with `ResourceManager`. Keep it. If it is missing, create an
   empty GameObject `ResourceManager` and add the component.
   Inspector, **Starting Amounts**: Money 500, Value Feed 40, Standard Feed 20, GrowMax 0 (the defaults). Types that are
   not listed start at 0. Note: the old `startingMoney` field is gone, so re-check Money after the script reloads. If
   the list shows as empty in an existing scene, add the four entries above by hand.
   Debug keys only run in the Editor and in Development builds (`Application.isEditor || Debug.isDebugBuild`), so release
   builds never get free resources, even if `Enable Debug Keys` is left on.
2. **ResourceUI**: on the Canvas, use the existing ResourceUI object or create `Canvas/ResourceBar`. Give it a
   RectTransform anchored top-stretch (height about 44) and optionally an Image background (greyish blue, about 80% alpha).
   - Simplest option: add `ResourceUI` and leave **Entries** empty. With `Auto Build Missing` on, it adds a
     HorizontalLayoutGroup and creates eight TMP texts at runtime, ordered Budget | Value Feed, Standard Feed, GrowMax™ |
     Raw Product | Mince, Fillet, Sausage.
   - The existing scene works unchanged: the old `Money Text` and `Goods Text` slots become the Money and Meat entries,
     and the six missing entries are auto-created next to them. If the old texts are direct children placed by hand (no
     layout group), ResourceUI no longer adds a layout group to itself. It logs a warning naming those texts and puts the
     auto-created entries into a stretched child `AutoBar` with its own HorizontalLayoutGroup, so nothing moves.
     **Recommended for Game.unity:** delete the old Money/Goods texts, clear `Money Text`/`Goods Text`, and let
     auto-build create all eight. Otherwise, assign one TMP text per type in **Entries**.
   - Optional: set `Text Template` to a TMP text that uses the project's pixel font, so auto-created texts copy its font
     and material.

## How to test in isolation

1. Use an empty scene with a Canvas (and an EventSystem), a `ResourceManager` GameObject and a `ResourceBar` with `ResourceUI`. Press Play.
2. The bar shows all eight values. Value Feed is 40, so it shows normal. GrowMax is 0, so it shows red and pulses slowly.
3. Debug keys (new Input System, active while `Enable Debug Keys` is on):
   - `Ctrl + 1..8` adds 10 of the resource in enum order (Money adds 100). The value flashes green, pops slightly and shows a floating `+10`.
     Pressing it several times within 0.25 s merges into a single floater (`+20`, `+30`) instead of stacking.
   - `Ctrl + Shift + 1..8` spends the same amount. If there is enough, the value flashes red and shows `−10`. If there
     is not, the value shakes and shows `need …` once. Mashing the key repeats nothing for 1.5 s (`shortfallCooldown`),
     and the manager also drops identical repeats within 2 s of the previous attempt. Wait 2 s, press again, and it shakes again.
   - Polling test: with Meat at 0, place a ProcessingPlant (T10) if it exists. Raw Product must NOT shake continuously.
   - `Ctrl + 0` resets to the starting stock. `Ctrl + 9` logs every amount to the Console.
4. Null-safety: disable the ResourceManager GameObject. The bar shows `Budget —` and so on and throws no errors.
   Re-enable the object and the bar rebinds within one frame.
5. Turn on `Log Changes` on the manager to trace each change in the Console.
6. Low feed: with no pens in the scene, Value Feed turns amber at 10 or less. With pens (T04) holding, for example, 8 pigs on Value
   Feed, it turns amber at 24 or less (3 feedings x 8 pigs x 1 ration). Calling `ResourceUI.SetFeedBurnRate(ResourceType.FeedCheap, 20)`
   moves the threshold to 60.

## Tunables
- ResourceManager: `startingAmounts`, `debugStep`, `enableDebugKeys`, `logChanges`, `repeatFailureWindow` (2 s).
- ResourceUI: palette colours, `flashDuration`, `punchScale`, `shakeDuration` and `shakeAmplitude`,
  `lowFeedThreshold` (fallback, default 10), `lowFeedFeedings` (default 3), `assumedRationsPerPig` (default 1),
  `burnScanInterval` (1 s). Feed shows amber at or below max(threshold, feedings x burn rate) and red with a pulse at 0.
  `shortfallCooldown` (1.5 s), `mergeWindow` (0.25 s),
  `showFloatingDeltas`, `floatDuration` and `floatDistance`, `autoFontSize` and `autoSpacing`, plus per-entry `labelOverride`.

## Game-flow notes
- Feedback: every change flashes and shows its amount, so the player can see what an action cost or earned. A failed
  purchase points at the resource that is short.
- Clear goals and concentration: one compact bar with three visual groups (money | feeds | meat and products). The only
  attention-grabbing states are the ones that need action (low or empty feed).
- Immersion: the labels use cheerful corporate wording ("Budget", "Value Feed", "GrowMax™", "Raw Product"). Nothing in
  the bar is a welfare measure. It shows only stock, and suffering stays on the sprites.

## Rework round 1 (review fixes)
- [major] Shortfall spam: the UI applies a cooldown per entry and reuses one `need` floater. The manager filters
  repeated identical failures (polling) and adds `TrySpendSilent`. Automated callers are documented above.
- Stacked floaters: deltas are merged per entry within 0.25 s, and the `need` floater uses its own vertical slot.
- Debug keys run in the Editor and in Development builds only.
- Low-feed warning: based on consumption (3 feedings' worth, from an IPen scan or `SetFeedBurnRate`), with 10 as the fallback.
- Legacy layout: no hidden HorizontalLayoutGroup on hand-placed texts. A child `AutoBar` and a warning are used instead.
- Units: Raw Product no longer shows "kg". Raw Product and products are plain counts, like the plant's "units" and the order texts.

## Known limits
- Resources are clamped at 0 and there is no debt. Money is an `int`.
- The burn-rate scan assumes 1 ration per pig and calls FindObjectsByType once a second. Use `SetFeedBurnRate` for exact values.
- Floating deltas are positioned in the bar's local space. If the bar sits inside a scaled or nested layout, check where they appear.
- Labels do not change per act. Act-based wording for pigs is handled by other tasks.
- Debug keys use Ctrl + digits to avoid clashing with other tasks' F-keys.
- No compile errors in other tasks' files were seen during the check.
