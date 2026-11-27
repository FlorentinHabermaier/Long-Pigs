# Long Pigs - Game UI Audit

Status: audit of the code as of 2026-11-26 (after the first playtest). Read-only on code.
Line numbers are a snapshot: `CrisisUI`, `EndScreenUI` (PauseService) and `Automation/` were being edited in parallel
while this was written, so a reference may be off by a few lines - the function names next to them are stable.
Companion: `ui-spec.md` (target UI, buildable).

Playtest verdict to answer: *"the UI is garbage and unusable if you want to play well."*
Short version of why: nothing can be paused or sped up, the state of the farm is only readable by clicking
every building one by one, every unit of product needs 3-4 manual clicks on 3 different screen regions, and
five independent panels (each built by a different task, each with its own canvas, palette, key handling and
wording) fight for the same screen and the same keys.

All coordinates are in reference pixels at 1920x1080 (every canvas uses `CanvasScaler` ScaleWithScreenSize,
match 0.5). "y" is measured from the top of the screen unless noted.

---

## 1. Scope

Audited files:

| Area | File |
|---|---|
| HUD top bar, notes, world name plaques | `Bootstrap/GameBootstrap.cs` (BuildHud 299-375, AddNote 406-453, AddNameLabel 821-853) |
| Resource bar | `UI/ResourceUI.cs` |
| Order board | `UI/OrderUI.cs` |
| Pen panel | `UI/PenPanelUI.cs` |
| Floating selection panel + demolish | `UI/BuildingSelectionUI.cs`, `BuildingSelection.cs` |
| Build toolbar | `UI/BuildMenuUI.cs`, `BuildingSystem.cs` (input 249-347) |
| Feed store shop | `Buildings/FeedStoreUI.cs`, `Buildings/FeedStore.cs` (input 202-337) |
| Crisis memo | `UI/CrisisUI.cs`, `Pen/PenCrises.cs` (option texts) |
| Marbles | `UI/MarblesUI.cs` |
| End screen | `UI/EndScreenUI.cs` |
| Tutorial | `Corporate/TutorialDirector.cs` |
| World labels | `Buildings/Butcher.cs` (indicator 540-560, click 445-470), `Buildings/ProcessingPlant.cs` (input 386-428, label 440-575), `Pen/PenVisuals.cs`, `Pen/LongPigView.cs` (labels 560-606) |
| Camera / input | `Bootstrap/CameraRig.cs` (143-210), `Core/InputGate.cs`, `Core/PauseWatchdog.cs` (new, PauseService) |

Severity scale (Nielsen): 4 = blocks good play, 3 = major, 2 = minor, 1 = cosmetic.

---

## 2. Scores

Rating 1 (absent / harmful) to 5 (exemplary).

### A) Pinelle, Wong & Stach 2008 - game usability heuristics

| # | Heuristic | Score | One-line reason |
|---|---|---|---|
| A1 | Consistent responses to actions | 2 | Left-click on Butcher/Plant selects *and* collects; right-click cancels in one place and retools in another; Esc closes 1-3 things at once |
| A2 | Customizable / remappable controls | 1 | No rebinding, no settings menu; keys are serialized fields only |
| A3 | Predictable behaviour of automated units | 3 | Butcher queue routing and plant batches are deterministic but invisible (least-busy butcher, global Meat pull) |
| A4 | Unobstructed view | 2 | Pen panel + order board cover the right 39 % of the screen; floating panel sits on top of the selected building; crisis card covers the centre of the farm |
| A5 | Skippable non-playable content | 4 | Marbles bubble click-to-skip, end screen skip, tutorial collapse; crisis outcome skip after 0.6 s |
| A6 | Intuitive input mappings | 2 | Right-click = retool, digits = build or buy feed depending on hidden mode, X = line on/off |
| A7 | Controls easy to manage, sensible sensitivity | 2 | 24 px order buttons, 34 px close boxes; keyboard pan only, no edge pan; middle-drag only mouse pan |
| A8 | Game status always visible | 1 | No pause/speed state, no per-building status at a glance, feed burn not shown, act memo disappears |
| A9 | Instructions / training / help | 3 | Good tutorial note with live status; no help overlay, no hotkey list, hidden Shift/Q/E/X actions |
| A10 | Easy-to-interpret visuals, minimise micromanagement | 1 | Text-only resource bar, no icons; every product needs send -> click Butcher -> click Plant -> Deliver by hand |
| | **Group A** | **2 / 5** | |

### B) Nielsen's 10

| # | Heuristic | Score | One-line reason |
|---|---|---|---|
| B1 | Visibility of system status | 2 | Good per-order timers; but status of pens/feed/plants hidden until selected, toasts expire |
| B2 | Match with the real world | 2 | Three names for each feed, three names for meat; "Breaches" vs "missed orders" |
| B3 | User control and freedom | 1 | No pause, no undo, Demolish without confirmation, Esc does not deselect |
| B4 | Consistency and standards | 1 | Five panel builders with five palettes, three close-button styles, own canvases and sort orders |
| B5 | Error prevention | 2 | Build ghost shows shortfall (good); demolish/decline/sell-underweight have no confirm |
| B6 | Recognition rather than recall | 2 | Shift-bulk, Q/E, X, digits-in-shop are only in 12-14 px footers |
| B7 | Flexibility and efficiency | 1 | Only "send all ready"; no collect-all, no deliver-all, no buy x5 button, no hotkeys for orders |
| B8 | Aesthetic and minimalist design | 2 | Duplicate budget (top bar, pen panel, feed store), duplicate breaches, help text everywhere |
| B9 | Help users recover from errors | 2 | Error toasts explain cause (good) but last 2.5-4 s and live in different panels |
| B10 | Help and documentation | 2 | Tutorial only; nothing to look up later |
| | **Group B** | **2 / 5** | |

### C) Desurvire & Wiberg PLAY 2009 - usability / mechanics

| # | Question | Score | One-line reason |
|---|---|---|---|
| C1 | Does the player always know the goal? | 3 | Tutorial "Next step" note and order board are clear; after the tutorial the act target is a 12 px label |
| C2 | Does the player know what went wrong and why? | 3 | Crisis outcome lines, "CONTRACT BREACH LOGGED", Butcher "Condemned: under 60 kg" (`Butcher.cs:396`) are good but transient and scattered |
| C3 | Does the player know what to do next? | 2 | Order "Retool a plant" hint is good; otherwise no alert queue, no "blocked" indicators on buildings |
| | **Group C** | **3 / 5** | |

### D) Management-sim practice

| # | Practice | Score | One-line reason |
|---|---|---|---|
| D1 | Information hierarchy / glanceability (<1 s) | 1 | Money is one of 8 equal 18 px text labels; no icons, no grouping box |
| D2 | Progressive disclosure | 2 | Pen panel shows everything at once; order cards show memo, stakes, stock, client at the same weight |
| D3 | Fitts's law | 2 | Most frequent action (deliver) is a 24 px button at the far right; build bar is far left |
| D4 | Gestalt grouping | 2 | Top bar groups by spacing only; pen panel sections have no frames |
| D5 | One consistent inspector panel | 1 | Pen = right dock, Feed store = bottom centre, others = floating panel only, Plant/Butcher = world text |
| D6 | Alert queue with click-to-jump | 1 | None; events go to Marbles bubble, OrderUI notice, centre notes and toasts |
| D7 | Hover tooltips with exact numbers | 1 | Only build-menu hover footer; no tooltips anywhere else |
| D8 | Batch actions | 2 | "Harvest all ready" and Shift x5 exist; no collect-all / deliver-all / buy x5 button |
| D9 | Pause and game-speed controls | 1 | None for the player |
| D10 | World-space indicators (ready / blocked / starving) | 2 | Butcher and Plant have text indicators; Pens have none; text is small and long |
| D11 | Colour + icon, never colour alone | 2 | Pig sprites use silhouette (good); UI states are colour-only (green/amber/red text) |
| D12 | No overlapping panels | 2 | Floating panel can overlap feed store, notes and build bar; clamp only avoids the right side |
| D13 | No modal without a visible way out | 3 | Crisis memo has options + QA timer (by design no cancel); but the game can sit at timeScale 0 with no visible "PAUSED" |
| D14 | Every panel closable with Esc / right-click | 2 | Pen panel and feed store yes; floating panel no; Esc closes all of them in one press |
| D15 | Minimum readable text ~16 px at 1080p | 1 | 10-15 px in at least 14 places (list in 3.D15) |
| | **Group D** | **1 / 5** | |

**Overall: 2 / 5.** The building blocks are there (good crisis memo, good order hints, a tutorial with live
status, central `InputGate` and now `PauseService`). What is missing is a frame: one layout, one inspector,
one input router, one status language, pause/speed, alerts and automation.

---

## 3. Violations

Format: **ID** (severity) - what. *Where.* Why it hurts play.

### A1 / B4 - Consistency of responses and standards

- **A1-1** (4) Left-click on a Butcher both selects it and collects all its Meat; on a Plant it selects and collects
  all batches. *`Butcher.cs:445-463`, `ProcessingPlant.cs:394-395`, `BuildingSelection.cs:65-81`.*
  You cannot inspect a building without changing the game state. Players who click to "look" lose control over
  when stock enters the pool (and the Plant starts pulling it, see A3-1).
- **A1-2** (3) Right-click means "cancel placement" in `BuildingSystem.cs:272-273` but "retool to next product" on
  a Plant in `ProcessingPlant.cs:396`. A player cancelling a placement over a Plant (placement is checked first,
  but the habit transfers) or right-clicking to "get out" retools the line and loses the running batch.
- **A1-3** (3) One Esc press is consumed by up to three systems in the same frame: placement cancel
  (`BuildingSystem.cs:272`), pen panel dismiss (`PenPanelUI.cs:199-204`), feed store dismiss (`FeedStore.cs:329`).
  Esc does *not* clear `BuildingSelection`, so the floating panel stays (`BuildingSelectionUI.cs:134-150`).
  Esc's result depends on hidden state.
- **A1-4** (3) Digits 1-4 start building placement (`BuildingSystem.cs:289-299`), but while the feed store is open
  digits 1-3 buy feed sacks (`FeedStore.cs:335-337`) and while a crisis is open 1-9 pick options (`CrisisUI.cs:501` HandleNumberKeys).
  Same key, three meanings, decided by which panel happens to be open; a player pressing "1" to place a pen while the
  shop is open spends money on feed.
- **B4-1** (3) Five UI builders, five palettes: `PenPanelUI.cs:84-101`, `OrderUI.cs:37-48`, `FeedStoreUI.cs:22-30`,
  `BuildMenuUI.cs:31-38`, `CrisisUI.cs:124-133`, plus hard-coded colours in `GameBootstrap.cs:315-353`. Buttons have
  four different hover models (multiplier 1.1, 1.2, 1.25, lerp). Close buttons: "x" 36 px (`PenPanelUI.cs:1153`),
  "X" 34 px (`FeedStoreUI.cs:389-398`), none on the floating panel. The player cannot learn one visual grammar.
- **B4-2** (2) Six separate overlay canvases with ad-hoc sort orders (HUD, PenPanel 20, BuildMenu 10 if own,
  OrderCanvas 50, Marbles 50, FeedStore 60, Crisis 500, EndScreen, Tutorial). *`PenPanelUI.cs:1108`, `FeedStoreUI.cs:358`,
  `CrisisUI.cs` canvas setup (sort 500, `CrisisUI.cs:121`), `TutorialDirector.cs:877`.* Draw order and raycast blocking depend on creation order.
- **B4-3** (2) Pen panel lives in its own canvas (sort 20) while the floating selection panel lives in the HUD canvas,
  so the selection panel can render under or over the pen panel depending on order; the clamp in
  `BuildingSelectionUI.cs:170-190` only knows about the right edge.

### B2 - Match with the real world (naming)

- **B2-1** (4) Three name sets for the same three feeds:
  - Feed store: "Filler Mix / Harvest Blend / GrowMax(TM)" (`FeedStore.cs:42-52`)
  - Pen panel: "Thrifty Mash / Standard / GrowMax(TM)" (`PenPanelUI.cs:1169`, `PenPanelUI.cs:880-889`)
  - Top bar and floating panel: "Value Feed / Standard Feed / GrowMax(TM)" (`ResourceUI.cs:150-152`, `BuildingSelectionUI.cs:292-298`)
  The player buys "Filler Mix" and then cannot find it in the pen. This is the single fastest way to make a
  player feel the UI is broken.
- **B2-2** (4) Three names for raw meat: "Raw Product" (`ResourceUI.cs:153`, `BuildingSelectionUI.cs:255`),
  "Meat" (`Butcher.cs:397-398` popups, `ProcessingPlant` labels), "Fresh Cuts" (`Order.cs:58`). An order for
  "Fresh Cuts" with "Stock 0" while the top bar shows "Raw Product 12" reads as a bug.
- **B2-3** (2) Strikes are called "Breaches" (`OrderUI.cs:167`) and shown twice with two styles (OrderUI header
  and top bar `RunTracker.cs:528-541`). The GDD speaks of missed orders. Pick one word, one place.
- **B2-4** (1) Pen subtitle "Happy Meadow Pen / Holding Unit / Holding" (`PenPanelUI.cs:581`) and the action word
  ("Harvest" / "Process") change by act. That is intended tone, but the *button position and icon* must stay
  identical across acts so muscle memory survives the euphemism shift. Today only the label changes (fine) but
  the colour logic changes with readiness (`PenPanelUI.cs:763-764`), so the button looks different every refresh.

### A2 - Remappable controls

- **A2-1** (2) All bindings are hard-coded `Key` fields or literal `kb.xKey` calls spread over 20 files; no
  central binding table, no settings screen. *e.g. `CameraRig.cs:152-164`, `ProcessingPlant.cs:402-404`,
  `FeedStore.cs:335-337`.* Cheap fix: one `GameKeys` static table (see spec 9) so remapping later is one file.
- **A2-2** (2) Debug keys share the plain key space: `BuildingSystem` F2/F3 (`BuildingSystem.cs:43-45`),
  `FeedStore` F3/F4 (`FeedStore.cs:85-87`), `ProcessingPlant` F3/F4 (`ProcessingPlant.cs:410-422`). They are off
  in release, but in dev builds F2/F3 collide with any future speed keys. `GameBootstrap.DisableDebugKeys`
  (`GameBootstrap.cs:913-950`) clears only two named key fields and some bools by reflection, which is fragile.

### A3 - Predictable automated units

- **A3-1** (3) Every Plant pulls Meat from the *global* stock (`ProcessingPlant.cs` summary 11-14). A Meat ("Fresh Cuts")
  order and a running Plant silently compete for the same stock; the only control is the hidden X key
  (`ProcessingPlant.cs:404`). Players see their Meat vanish and do not know why.
- **A3-2** (2) Units sent from a pen go to "the least busy butcher" or into invisible "holding" if none exists
  (`Butcher.cs:12`, `Butcher.cs:113-125`). No UI shows where a unit went.
- **A3-3** (2) Orders auto-accept from a given act (`OrderManager.cs:490`, `OrderUI.cs:220`) - communicated only by a
  14 px status line in the card.

### A4 - Unobstructed view

- **A4-1** (4) With a pen selected the pen panel (x 1168-1568, y 68-990; `PenPanelUI.cs:1118-1123`,
  `GameBootstrap.cs:469-472`) plus the order board (x 1584-1904; `OrderUI.cs:377-379`) cover 752 px = 39 % of the
  width over almost the full height. The camera frames the farm "slightly left of centre" to compensate
  (`GameBootstrap.cs:866-867`), which leaves the pens you expand to the right permanently hidden.
- **A4-2** (3) The floating selection panel is anchored 3 m above the selected building (`BuildingSelectionUI.cs:18`,
  `141-167`) and therefore always covers the building and its neighbours - exactly what the player wants to look at.
- **A4-3** (3) Crisis card is centred (`CrisisUI.cs:797-799`, width 620 `CrisisUI.cs:122`) with a 62 % black backdrop (`CrisisUI.cs:125`, `780`).
  Crisis options are about one specific pen whose condition is *only* visible on sprites (GDD pillar), but the pen is
  dimmed and usually under the card. The decision is made blind.
- **A4-4** (2) Centre notes (greeting, act memo, tutorial) stack from y 68 downwards at x 440-1080
  (`GameBootstrap.cs:137`, `431-453`; `TutorialDirector.cs:887-890`) and the tutorial note blocks world clicks
  (`TutorialDirector.cs:891`). Several stacked notes cover the farm centre.
- **A4-5** (2) Marbles portrait always blocks raycasts (`MarblesUI.cs:1109`), bubble while visible (`MarblesUI.cs:1144`);
  the 504 x 170 block bottom-left (`MarblesUI.cs:1098-1100`) swallows world clicks there.

### A5 - Skippable content (mostly fine)

- **A5-1** (1) Marbles typewriter cannot be turned off or sped up; skip requires hitting the bubble exactly
  (`MarblesUI.cs:853-866`). Add a global "advance" key (spec: Enter) and a text-speed option.
- **A5-2** (1) Crisis outcome hold 3.2 s (`CrisisUI.cs:104`); skippable after 0.6 s - fine. Keep.

### A6 / A7 - Input mappings and control management

- **A6-1** (3) Retool a plant = right-click or Q/E while selected; line on/off = X (`ProcessingPlant.cs:386-405`).
  No button exists. The only documentation is a world-space TMP line (`ProcessingPlant.cs:570`) and an order hint
  (`OrderUI.cs:268`).
- **A6-2** (2) Bulk actions are modifier-only: Shift+Buy = 5 units (`PenPanelUI.cs:322-326`), Shift+feed = bulk
  sacks (`PenPanelUI.cs:532-535`, `FeedStore.cs:417-421`), Shift = keep placing (`BuildingSystem.cs:333`), Shift = fast
  pan (`CameraRig.cs:159`). Hidden and overloaded.
- **A7-1** (3) Order card buttons are 24 px high (`OrderUI.cs:459`), Decline 40 % width. Deliver is the most
  frequent click in the game and the smallest target.
- **A7-2** (2) Close buttons 34-36 px (`FeedStoreUI.cs:390`, `PenPanelUI.cs:1155`). Pig "Process" buttons 96 x 40
  (`PenPanelUI.cs:1288`) are fine.
- **A7-3** (2) Camera: keyboard pan, middle-drag, scroll zoom (`CameraRig.cs:149-209`). No edge pan, no
  right-drag pan, no "jump to building". Trackpad users (Mac) have no comfortable pan at all except WASD.

### A8 / B1 / D9 - Game status visibility, pause and speed

- **A8-1** (4) There is no player pause and no game speed. Only the modals pause, now through `PauseService` (`CrisisUI.cs:520-526`, `EndScreenUI.cs:271`);
  nothing lets the *player* pause or change speed. A 20-minute run with real-time deadlines and no pause makes
  planning (where to put belts, which plant to retool) impossible under pressure.
- **A8-2** (4) Pause state is invisible. When a modal pauses the game (or a pause owner leaks - which is exactly
  what `Core/PauseWatchdog.cs` was just added to catch) nothing on screen says PAUSED; everything simply stops.
  A stuck `timeScale = 0` is indistinguishable from a crash/freeze for the player. *This is relevant to the
  "froze after ~10 minutes" report: whatever the root cause, the UI currently gives the player no way to tell a
  pause from a freeze, and no way to unpause.*
- **A8-3** (3) While `timeScale <= 0` the build menu greys out and placement is blocked (`BuildMenuUI.cs:150-156`,
  `BuildingSystem.cs:196`). A future player pause must still allow planning (placing, belts, selecting); only
  *modal* pauses should block.
- **A8-4** (3) Pens have no world indicator for "ready units", "out of feed", "over capacity", "sick". The only
  pen-level information outside the panel is the pig sprites. The player must click every pen in turn.
- **A8-5** (3) Feed stock is a raw number; burn rate (how many minutes it lasts) is not shown anywhere, only an
  amber/red colour (`ResourceUI.cs` summary, "lowFeedFeedings").
- **A8-6** (2) The act memo (new targets) disappears after `memoVisibleSeconds` (`ActManager.cs:336-349`); the
  target multiplier then lives in an 80 % size suffix of a 19 px label (`ActManager.cs:369-372`) and the year-end
  clock in an 80 % suffix of a 15 px label (= 12 px, `ActManager.cs:384`, `GameBootstrap.cs:361`).

### A9 / B6 / B10 - Help, recognition vs recall

- **A9-1** (2) Hotkeys are documented only in footers: build bar footer 14 px (`BuildMenuUI.cs:199`, `273`), pen panel
  hint 13 px (`PenPanelUI.cs:1258`), restock line 12.75 px (`PenPanelUI.cs:1189`), plant world line (`ProcessingPlant.cs:570`).
  No hotkey overlay, no tooltip on any button.
- **A9-2** (2) The tutorial is the only help and wraps up when Act 2 starts (`TutorialDirector.cs` summary). Belts,
  Shipping Dock and production choice (new) will need contextual help that survives the tutorial.

### A10 / B7 / D8 - Micromanagement, efficiency, batch actions

- **A10-1** (4) One order unit of processed product needs: open pen -> "Harvest" -> click Butcher (collect) ->
  wait -> click Plant (collect) -> click order "Deliver". With 3-4 pens, 1-2 butchers and 2 plants this is
  10+ clicks on 4 screen regions per minute, plus feed restocking. That is the hard ceiling the playtester hit.
- **A10-2** (3) No "Collect all" (Butchers + Plants), no "Deliver all possible", no "Buy x5" button (Shift only),
  no "Restock all pens" (`PenPanelUI.cs`, `OrderUI.cs`, `Butcher.cs:474-498`).
- **A10-3** (3) Resource bar is text only: 8 entries of "Label value" at 18 px (`GameBootstrap.cs:336`,
  `ResourceUI.cs:536-560`). Reading money means scanning past labels; no icons.
- **A10-4** (2) Production choice exists only as cycle-by-key/right-click; there is no "follow orders" mode, so the
  player must re-tool plants by hand for every order mix.

### B3 / B5 / B9 - Control, error prevention and recovery

- **B3-1** (3) Demolish fires on the first click with no confirmation or undo (`BuildingSelection.cs:120-157`,
  wired in `BuildingSelectionUI.cs:79-80`); the button sits right under the info text of a panel that follows the
  camera.
- **B3-2** (2) Decline order has no confirm and a limited count (`OrderUI.cs:247-250`).
- **B5-1** (2) "Process" on an under-weight unit condemns it for 0 Meat (`Butcher.cs:392-398`); the row button only
  shows "60 kg+" in 80 % text when too light (`PenPanelUI.cs:763`) but is still clickable. Needs a disabled state with
  a tooltip, or a confirm.
- **B9-1** (2) Error feedback is fragmented and short-lived: pen toast 4 s (`PenPanelUI.cs:56`), feed store
  message 2.5 s (`FeedStoreUI.cs:36`), selection message 3 s (`BuildingSelection.cs:16`), order notice 3.5 s
  (`OrderUI.cs:30`), Marbles bubble 2-7 s. If you were looking elsewhere you never learn why it failed.

### B8 - Minimalism / duplication

- **B8-1** (2) Budget is shown three times: top bar, pen panel (`PenPanelUI.cs:629`), feed store (`FeedStoreUI.cs:381`).
- **B8-2** (2) Missed orders shown twice (top bar strikes `RunTracker.cs:528-541`, order header `OrderUI.cs:164-171`).
- **B8-3** (2) The pen panel carries feed buying *and* the feed store sells feed - two shops for one thing.
- **B8-4** (1) Plant world label shows all three recipes plus key help permanently (`ProcessingPlant.cs:560-571`).

### C - PLAY: goal, what went wrong, what next

- **C1-1** (2) After the tutorial the run goal (survive to year end, current target multiplier, missed x/3) is split
  across three small labels in two places. It should be one block in the status bar.
- **C2-1** (3) Causes are explained (good: crisis `CauseLine`, Butcher "Condemned", order "CONTRACT BREACH LOGGED")
  but nowhere persistent. No log, no alert history.
- **C3-1** (3) Nothing tells the player that a building is *blocked* (Butcher cold store full, Plant waiting for
  input, Plant cold store full, pen out of feed) unless that building is in view and its small world text is read.
  *`Butcher.cs:17` (halts when full), `ProcessingPlant.cs:14`.*

### D - Management-sim practice

- **D1-1** (3) No visual hierarchy in the top bar: money, feeds, meat, products, act, clock, strikes are all 15-19 px
  text (`GameBootstrap.cs:356-372`, `ResourceUI` 18 px).
- **D2-1** (2) Pen panel shows feed selector, restock row, Marbles feed text, roster, buy, send, hint and toast at once
  (`PenPanelUI.cs:1160-1268`). The roster (the thing that changes) gets what is left.
- **D2-2** (2) Order card shows client, reward, product, stock, memo/hint, status, timer, bar and buttons in 132 px
  (`OrderUI.cs:404-472`) - memo text at 11-13 px.
- **D3-1** (2) Build bar is top-left (`BuildMenuUI.cs:26`, `242-243`), orders top-right, pen panel right, feed store
  bottom-centre, crisis centre. The mouse crosses the whole screen for the core loop.
- **D5-1** (4) No single inspector: Pen -> right dock panel; Feed Store -> bottom-centre shop (`FeedStoreUI.cs:367-370`);
  Butcher/Plant -> only the floating panel + world text; every building also gets the floating panel. Different place,
  different layout, different close rules per building type.
- **D6-1** (4) No alert queue. Events surface in: Marbles bubble (bottom-left), OrderUI notice (below the board,
  `OrderUI.cs:392-399`), centre notes, per-panel toasts. Nothing is clickable to jump to the source.
- **D7-1** (3) No hover tooltips with exact numbers anywhere except the build menu footer (`BuildMenuUI.cs:200-201`).
  E.g. feed buttons do not say gain/min or sickness risk; order reward does not say per-unit value.
- **D10-1** (2) Butcher world labels: badge 6 pt, status 2.6 pt TMP in world units (`Butcher.cs:548-551`), plant
  3 pt (`ProcessingPlant.cs:93`), building plaques 2.1 pt (`GameBootstrap.cs:840`). They scale with zoom; at the
  default camera distance the status line is small, at max zoom-out unreadable. Long text instead of icons.
- **D11-1** (2) State colour without icon: order stock colour (`OrderUI.cs:198`), feed stock red/amber (`PenPanelUI.cs:642-645`),
  build entry poor colour (`BuildMenuUI.cs:183`), row ready colour (`PenPanelUI.cs:759`). Colour-blind players lose them.
  (Positive: pig sprites differ in silhouette - `LongPigView.cs` ~606.)
- **D12-1** (2) Floating panel clamp only reserves the right side (`BuildingSelectionUI.cs:176-179`) - it overlaps the
  feed store (bottom centre), build bar (left) and notes (top).
- **D13-1** (2) Crisis is modal by design (no cancel - pillar). Acceptable, but needs: a visible PAUSED marker,
  the QA countdown (exists, `CrisisUI.cs:419` UpdateTimer) and a view of the affected pen.
- **D14-1** (2) Floating panel has no close; Esc does not deselect (`BuildingSelection.cs` has no key handling).
- **D15-1** (3) Text under 16 px at 1080p (minimum per spec):
  `OrderUI.cs:437-438` memo 11-13, `OrderUI.cs:443-444` status 10-14, `OrderUI.cs:431` stock 15,
  `GameBootstrap.cs:361` clock 15 (12 with size tag), `GameBootstrap.cs:366` strikes min 11,
  `BuildMenuUI.cs:273` footer 14, `BuildMenuUI.cs:323` detail 14, `PenPanelUI.cs:1177` feed stock 14,
  `PenPanelUI.cs:1189` restock 12.75, `PenPanelUI.cs:1203` buy-feed 15, `PenPanelUI.cs:1258` hint 13,
  `FeedStoreUI.cs:379` hint 14, `FeedStoreUI.cs:434` description 14.5, `CrisisUI.cs:845` company 13,
  `CrisisUI.cs:878` more 14, `CrisisUI.cs:871` timer 15. Many rows use `<size=75%>`/`<size=80%>` on 16-18 px
  bases (= 12-14 px).

### Performance hygiene in UI code (not claimed as the freeze cause)

Not a heuristic, but it affects "consistent responses" at 2x/3x speed:
- `OrderUI.Update` rebuilds every card's strings every frame and changes `Timer.fontSize` every frame while urgent
  (`OrderUI.cs:144-256`, `237`) - TMP mesh rebuild + GC each frame.
- `BuildingSelectionUI.LateUpdate` rebuilds the info string and calls `GetPreferredValues` every frame
  (`BuildingSelectionUI.cs:153-158`).
- `PenPanelUI.Refresh` 4 Hz builds a new `StringBuilder` per row (`PenPanelUI.cs:732-765`).
- Every building polls the mouse and raycasts on its own each frame (`Butcher.cs:445-463`, `ProcessingPlant.cs:386-435`,
  `FeedStore.cs:266-283`, `BuildingSelection.cs:65-81`) - four raycasts per click, each deciding independently.
The spec replaces these with one input router and dirty-flag refresh.

---

## 4. Top 12 fixes, in order of impact

1. Pause (Space) + speed 1x/2x/3x, visible PAUSED state, planning allowed while player-paused (A8-1, A8-2, A8-3).
2. One inspector panel bottom-right for every building; remove floating panel, right-dock pen panel and bottom shop (D5-1, A4-1, A4-2).
3. One naming table for feeds/products used by every UI (B2-1, B2-2).
4. One input router: click = select only; collect/retool are buttons; Esc pops one layer; right-click = cancel/back everywhere (A1-1..4, A6-1).
5. World status badges with icon + colour over every building, constant screen size (A8-4, C3-1, D10-1).
6. Alert feed with click-to-jump and a log (D6-1, B9-1, C2-1).
7. Automation: belts pen -> butcher -> plant -> dock, auto-send threshold, auto-ship (A10-1).
8. Plant production selector with Auto (follow orders) and meat reservation (A3-1, A10-4).
9. Batch actions as visible buttons: Collect all, Deliver all, Buy x5, Restock (A10-2, A6-2).
10. Status bar with icons, grouped, money 24 px bold, goal block (act, target, clock, missed x/3) (A10-3, D1-1, C1-1).
11. Tooltips with exact numbers on every interactive element; help overlay (H) with the key map (D7-1, A9-1).
12. Type scale with 16 px floor; big order buttons; demolish/decline confirm (D15-1, A7-1, B3-1).
