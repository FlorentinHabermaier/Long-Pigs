# T11 - Orders

Files (owned):
- `Assets/00_Scripts/Orders/Order.cs` - order data, `OrderState`, product display names, `m:ss` formatting.
- `Assets/00_Scripts/Orders/OrderManager.cs` - generation, timers, accept / decline / deliver, events, stub inventory, debug keys.
- `Assets/00_Scripts/UI/OrderUI.cs` - order board, built at runtime (no prefab needed).

## Unity setup

1. In `Game.unity` create an empty GameObject `OrderManager` and add the **OrderManager** component. Defaults are tuned; nothing to assign.
2. Under the existing HUD Canvas (the one holding ResourceUI / BuildingSelectionUI), create an empty child `OrderBoard` and add **OrderUI**.
   - `Manager` may stay empty (found automatically).
   - `Font` optional (TMP default font asset is used otherwise).
   - `Canvas` optional: parent canvas is used; if there is none, OrderUI creates its own Screen Space Overlay canvas (1920x1080 reference, sort order 50).
   - Optional: add an `AudioSource` to the same object, assign it plus clips (arrive, accept, deliver, complete, miss, urgent, denied).
3. An EventSystem must exist for the buttons. If the scene has none, OrderUI creates one with `InputSystemUIInputModule` (new Input System). If the scene already has one with the old `StandaloneInputModule`, replace it with `InputSystemUIInputModule`.
4. The board sits top-right (320 px wide). Keep that area free of other HUD elements, or change `Screen Margin` / `Panel Width`.

No ScriptableObjects or prefabs are required.

## How it works

- Two order slots. A free slot shows "Next order in m:ss", then an offer arrives (`GameEvents.OrderReceived`).
- Run start: first order after 4 s, the second 40 s later, so the player learns one order before juggling two.
  The first order of a run is always Fresh Cuts (Meat), unscaled, with +90 s extra deadline.
- Offer card shows BOTH numbers before the decision: the delivery deadline ("2:30 to deliver") on the status row, and the offer window as the big timer + bar ("offer ends in" / "auto-accepts in").
- The first 2 offers of a run replace the memo with the stakes hint "Paid on completion. Missed deadline = breach."
- Offer -> **Accept** (deadline starts) or **Decline** (slot refills after 15 s). An offer left alone for 25 s lapses (Act 1).
- Decline cost (`declineQuotaPerAct`, default -1 / 2 / 0; negative = unlimited, refilled at each act start):
  Act 1 free; Act 2 the button reads "Decline (2)", each decline toasts "Refusal noted in your performance file. Declines left this quarter: N."
  and the replacement offer pays `rewardPenaltyAfterDecline` (15%) less; at 0 the button is struck out and refuses with "Decline quota for this quarter exhausted."
- Accepted -> **Deliver** spends whatever is in stock via `Services.Resources.TrySpend(product, n)` (partial delivery allowed, button says "Deliver 3 of 5" / "Deliver 5 (complete)" / "Need Mince").
  On completion: `Services.Resources.Add(Money, reward)` and `GameEvents.OrderCompleted`. Next offer 6 s later.
- Accepted order whose deadline runs out: `GameEvents.OrderMissed`, card flashes red "CONTRACT BREACH LOGGED", breach dots in header fill (display only; the actual game over at 3 is the run manager's job). Delivered partial units are lost; the toast says so ("Contract breach: X. 3 units written off. Strike 1/3.").
- Amount = `ceil(baseAmount * GameState.TargetMultiplier * (1 +/- 15%))`. Reward = amount * pricePerUnit * payFactor(act), rounded to 5.
- Ratchet per act (reads `GameState.Act`, reacts to `GameEvents.ActChanged`):
  - Act 1: Meat/Mince, deadline ~150 s, offers can be declined or lapse.
  - Act 2: + Sausages/Fillet, deadline ~120 s, pay x0.9, unanswered offers are **accepted by Corporate on your behalf** (card says "Auto-accepts in").
  - Act 3: Fillet-heavy, deadline ~95 s, pay x0.8, **Decline is struck out** but stays clickable: a click flashes the card red, plays `deniedClip` and toasts "Declining is not available at your tier." Header reads "ORDERS // OVERDUE".
  - ActChanged(4) (time is up): no new orders, open offers withdrawn, accepted ones keep counting.
  - GameOver / Promoted: everything stops.
- Readability: big m:ss timer per card, bar shrinks and turns blue -> amber (<50%) -> red pulsing (<20 s, faster <10 s), stock in its own right-aligned field on the product row ("Stock 12", green enough / amber partial / grey none); the product text auto-sizes (19 -> 14 pt) so "14/14 x Premium Fillet" never pushes the stock out. Toast line under the board for every action.
- Client names and Marbles memos get colder per act (euphemisms only; no welfare score).

## Public API (for other tasks, optional)

`OrderManager.Instance`, `Orders`, `Accept(order)`, `Decline(order)`, `TryDeliver(order)`, `Deliverable(order)`, `Stock(product)`,
`MissedCount`, `CompletedCount`, `DeclinesRemaining`, `DeclineAllowed(order)`, events `Changed`, `OrderArrived/Accepted/Declined/Delivered/Fulfilled/Failed`, `DeclineRefused`, `Notice(msg, isBad)`.
Other tasks should still prefer `GameEvents.*` from GameTypes.cs.

## Testing in isolation

Open any scene with a Canvas (or an empty scene), add OrderManager + OrderUI as above, press Play.
If `Services.Resources` is null, OrderManager uses a local stub inventory (logged once).

Debug keys (OrderManager, `Debug Keys` toggle, keys rebindable in the inspector; only active in the Editor or Development Builds):
- **F5** spawn an offer now (if a slot is free)
- **F6** +3 of every product (into Services.Resources or the stub)
- **F7** cycle act 1 -> 2 -> 3 -> 1 locally (sets GameState.Act and TargetMultiplier 1 / 1.5 / 2.25, applies the act rules and decline quota; does NOT fire GameEvents.ActChanged)
- **F8** fast forward all order timers by 10 s

Checklist:
1. Play: after 4 s a Fresh Cuts offer appears, 40 s later a second one.
2. Accept -> timer starts. Deliver is disabled ("Need Fresh Cuts"). F6 -> button reads "Deliver 3 of 4". Click -> toast "Delivered 3...", progress 3/4. F6, Deliver -> "Order fulfilled. +$X", Money in stub/real resources increases, slot shows "Next order in 0:06".
3. Accept an order, press F8 repeatedly -> red pulse under 20 s, then breach: red flash, breach dot filled, console shows nothing unexpected; subscribe a test listener to `GameEvents.OrderMissed` if needed.
4. First two offers show "Paid on completion. Missed deadline = breach." and "m:ss to deliver" before Accept.
5. Decline an offer (Act 1) -> slot shows "Offer passed on." and refills after 15 s. Leave an offer alone 25 s -> lapses, no breach.
6. F7 to act 2 -> new offers larger (x1.5), "auto-accepts in", Decline reads "Decline (2)". Decline twice -> "Refusal noted..." toasts, the next offer pays ~15% less; third offer: Decline struck out, click -> red flash + quota notice. Let an offer run out -> "Corporate accepted ... on your behalf".
7. F7 to act 3 -> Decline struck out (35% alpha) but clicking flashes the card red and shows "Declining is not available at your tier."
8. Layout check in act 3: F5 until a Premium Fillet order shows, Accept, press F6 four times (stock 12) and deliver partially -> "x/y x Premium Fillet" and "Stock 12" both fully visible, client name does not run under the reward.
9. Accept, deliver partially, then F8 until breach -> toast lists the units written off.

Note: F5-F8 may collide with other tasks' debug keys; rebind in the inspector. They are disabled automatically in non-development player builds.

## Tunables (OrderManager inspector)

slotCount 2, firstOrderDelay 4, initialStagger 40, refillDelayAfterComplete 6 / Decline 15 / Miss 8, offerWindow 25,
deadlinePerAct (150, 120, 95), firstOrderBonusTime 90, variation 0.15, autoAcceptFromAct 2, noDeclineFromAct 3,
payFactorPerAct (1, 0.9, 0.8), declineQuotaPerAct (-1, 2, 0), rewardPenaltyAfterDecline 0.15, stakesHintOffers 2, strikeLimit 3 (display only), products list (baseAmount, pricePerUnit, actWeights per act):
Meat 4/$25 (3,1,1), Mince 3/$35 (2,2,2), Sausage 3/$40 (0,2,2), Fillet 2/$60 (0,1,3).
OrderUI: panelWidth 320, cardHeight 132, urgentSeconds 20, noticeDuration 3.5.

Balance these once the pen/butcher/processing loop exists: one Meat order should take roughly 60-70% of the Act 1 deadline.

## Known limits

- Deadlines use scaled time (`Time.deltaTime`), so a pause via `Time.timeScale = 0` freezes orders; UI animations use unscaled time.
- Clicking the board does not block world clicks by itself; BuildingSystem/BuildingSelection should ignore clicks when `EventSystem.current.IsPointerOverGameObject()`.
- Partial deliveries are forfeited on a miss (intended pressure; the stakes hint warns, the breach toast lists the lost units).
- Product display names: Meat = "Fresh Cuts", Sausage = "Sunny Sausages", Fillet = "Premium Fillet". The processing task should use the same wording.
- Act 1 memos are pure euphemism ("Lovingly raised, gently processed!", "From our pasture to your plate!"); the slogan is left to title/end screen.
- Compile check (rework round 1): `check.sh T11` reports 0 errors.
