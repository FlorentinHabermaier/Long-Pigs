# T03 - Feed Store

## Files (owned by T03)
- `Assets/00_Scripts/Buildings/FeedStore.cs`: the shop logic. It goes on the Feed Store **model prefab**.
- `Assets/00_Scripts/Buildings/FeedStoreUI.cs`: the shop panel. It builds its own uGUI and TMP hierarchy at runtime.
- `Assets/00_Scripts/Buildings/FeedStoreStubResources.cs`: a local fallback budget, used only while `Services.Resources == null`.

Contract use: `Services.Resources` (`Get`, `TrySpend(Money)`, `Add(FeedCheap|FeedStandard|FeedGrowMax)`), `GameState.Act`,
`GameEvents.GameOver` and `GameEvents.Promoted`, which close the store. Nothing is written to `Services.Resources` itself.
`FeedStore.ToResource(FeedType)` maps each feed type to its resource.

## Unity setup
1. **Model prefab**: create (or open) the Feed Store model prefab, a prefab with a `BuildingModel` component as used by
   `BuildingData.Model`. Add a **`FeedStore`** component to its root. The model needs a **Collider** (e.g. a BoxCollider)
   so `BuildingSelection` can raycast it.
2. **BuildingData asset**: Create > Data > Building, named `FeedStore`. Description "Feed Store", Cost as the T02 economy decides
   (suggested 150), Model = the prefab from step 1. Add the asset to whatever list `BuildingSystem` uses for placeable buildings.
3. **Nothing else is required.** The panel, canvas and EventSystem are created on demand:
   - `FeedStoreUI` creates a Screen Space Overlay canvas with sorting order 60 and docks the panel at the bottom centre.
   - If the scene has no EventSystem, one is created with `InputSystemUIInputModule`. Keep the scene's EventSystem on
     `InputSystemUIInputModule`, because the project uses the new Input System.
4. *Optional styling*: add an empty GameObject `FeedStoreUI` with a **`FeedStoreUI`** component to the scene to set the font
   (pixel TMP font), colours, panel size and bottom margin. If it is present, it is used instead of the runtime one.
5. *Optional audio*: assign `purchaseClip` (a coin or sack-thud sound) and `deniedClip` (a dull buzz) on `FeedStore`.
   An AudioSource is added at runtime.

## Player flow
- Click the Feed Store and the shop panel opens. The normal `BuildingSelectionUI` info panel still shows above the building.
- There are three cards:
  - **[1] Filler Mix** (cheap)
  - **[2] Harvest Blend** (standard)
  - **[3] GrowMax(TM)**

  Each card shows a Marbles-voice description, the feed **in storage** and the **price per sack** (sack = 10 units).
- **Buying**: click a card or press 1, 2 or 3 to buy one sack. Hold **Shift** to buy up to 5 sacks. If the budget covers
  fewer than 5, the store buys as many as it can and says so.
- **Feedback on success**:
  - the card flashes green
  - the stock number pulses
  - a line such as "+10 units Harvest Blend (-$50)" appears
  - the building model does a small scale punch
  - the optional purchase sound plays
- **Feedback when money is short**:
  - the card is dimmed before you click and shows its price in red with "short $X"
  - on click, the panel shakes and the card flashes red
  - a message appears: "Insufficient budget - short $X. Marbles recommends Filler Mix!" (it names the cheapest feed you
    can still afford). If you can't afford anything, it says "Deliver an order to restore cash flow." This points the
    player to the next goal and steers them toward cheaper, crueller feed, which is the design intent.
- **Ratchet**: the supplier price adjustment is +0% in Act 1, +15% in Act 2 and +30% in Act 3. When it is above zero it
  is shown in the panel header, so prices never change without the player seeing why.
- **Tone**: `{them}` in the descriptions becomes "them" in Act 1, "units" in Act 2 and "UNITS" in Act 3. The Marbles footer
  changes per act and gets frantic in Act 3. No welfare values are shown.
- **Closing**: Esc or the X button hides the panel until the building is selected again. Deselecting the building or
  starting a placement also closes it.

## How to test in isolation
- **Without the real resources task**: if `Services.Resources` is null, a stub budget of $300 is used and logged once,
  and the panel shows "(stub)" next to the budget. Feed bought this way is not visible to other systems.
- **Without placing a building**: put a `FeedStore` component on any GameObject in the scene, such as a cube with a
  collider, and press Play.
  - **F3** toggles the panel open or closed. Only the first FeedStore in the scene answers the debug keys.
  - **F4** adds $200 to `Services.Resources`, or to the stub if there is none.
  - If no `BuildingSelection` is in the scene, clicking the cube's collider opens the panel and clicking elsewhere closes it.
- **Test checklist**:
  1. Press F3. The panel shows a $300 budget, three cards and 0 in storage on each.
  2. Press 3 three times. The first two presses succeed (-$110 each, $80 left). The third gets short-money feedback
     (short $30) with "Marbles recommends Filler Mix!"
  3. Shift+1 buys 5 sacks of Filler Mix (-$100, +50 units).
  4. Spend all the money, then click any card. You get "Deliver an order to restore cash flow."
  5. Press F4. The cards brighten again.
  6. Set `GameState.Act = 2` in a debug script or the T12 ActManager. Prices go up 15%, the header shows the adjustment,
     and the text says "units".
  7. Invoke `GameEvents.GameOver`. The panel closes and the store stays closed.
  8. In the real scene, place the Feed Store through `BuildingSystem` and click it. The panel opens. Clicking a card does
     not deselect the building, because `BuildingSelection` ignores clicks over UI. Clicking empty ground closes the panel.

## Tunables (FeedStore inspector)
| Field | Default | Notes |
|---|---|---|
| `offers[0]` Cheap | Filler Mix, $20 per sack, 10 units | $2 per unit |
| `offers[1]` Standard | Harvest Blend, $50 per sack, 10 units | $5 per unit |
| `offers[2]` GrowMax | GrowMax(TM), $110 per sack, 10 units | $11 per unit |
| `priceMultiplierByAct` | 1, 1.15, 1.3 | Supplier ratchet; shown in the header |
| `bulkSacks` | 5 | Shift purchase |
| `marblesLineByAct` | 3 lines | Footer |
| `purchaseClip`, `deniedClip`, `sfxVolume` | none, none, 0.8 | |
| `punchStrength` | 0.12 | Scale punch on the model |
| `useStubWhenNoResources`, `enableDebugKeys`, `debugToggleKey` (F3), `debugMoneyKey` (F4), `debugMoneyAmount` | true, true, F3, F4, 200 | Isolation and debug |

The prices are an assumption. Balance them against T05 feed consumption and T09/T10/order payouts: cheap feed should
always be affordable from one order, while standard feed should be sustainable only early in Act 1.

## Known limits
- The order of `offers` defines the hotkeys 1 to 3. The UI shows at most 3 cards.
- Only one shop panel is open at a time, for the selected store. Several Feed Stores share the same resources.
- There is no storage cap. If T01 adds one, `TryBuy` would need to respect it.
- The default TMP font asset is used unless a `FeedStoreUI` with a font is placed in the scene. The `(TM)` glyph needs
  a font that contains it.
- The F3 and F4 debug keys may collide with other tasks' debug keys. They can be changed per store in the inspector.
