# Long Pigs - UI 1.0 implementation plan

Status: plan; P0 FOUNDATION (Kit + sprite importer + contract) BUILT 2026-12-17, see 3.7 for the as-built API and
**[changed]** marks. Cut-over parts of P0 (stubs, deletions, rewiring, bootstrap) are still open. Author: architect pass, 2026-12-17.
Source of truth for look and behaviour: `Docs/UI/design/` ("UI - Base.png", "UI - Interaction.png", "UI - Interaction Pen.png",
"UI - Interaction Butchery.png", PDF = same 4 screens). Red handwriting on the screens = designer notes, all of them are covered below.
Team decisions (playtest) listed in the task are binding; where this plan has to invent something it is marked **[added]** and
listed again in section 6.

Hard rules for every builder:
- Never start Unity or batchmode. Never touch `Library/`, `Temp/`. Never hand-edit `.unity/.prefab/.asset/.meta` YAML.
  Deleting a script = delete the `.cs` and its `.cs.meta` together; moving = `git mv` both (GUID survives, no YAML edit).
- Do not commit. English for all in-game text. Keep `Bootstrap/CameraRig.cs` and `UI/SelectionOutline.cs` behaviour.
- Size every UI element from the 1920x1080 design rects in this file, never from runtime texture size.
- Compile check after every change set: `bash /private/tmp/claude-501/s/116245388227/scratchpad/compilecheck/check.sh <TAG>`
  with a unique TAG (`p0`, `m1a`, `m2b`, ...). "0 Fehler" = clean. It compiles ALL runtime scripts (not Editor folders), so in
  Phase 1 you may see a parallel builder's half-done errors: only errors in your own files count, and write whole files at once
  (never leave your file non-compiling between steps).

Coordinates: all rects are `(x, y, w, h)` in reference pixels of the 1920x1080 canvas, origin TOP-LEFT, y down
(`LPKit.Place(rt, x, y, w, h)` converts). Negative values = partly off screen.

---------------------------------------------------------------------------------------------------------------------------

## 0. Phases and who does what

| Phase | Who | What |
|---|---|---|
| **P0 Foundation + cut-over** | 1 agent, sequential, before everything else | AssetPostprocessor, UIKit (`UI2/Kit`), contract (`LPContracts.cs`), module stub classes, deletion of the old UI, rewiring of every old-UI reference (section 5), new `GameKeys` table, sim API stubs other modules call, new `GameBootstrap` UI wiring, empty starter farm. Ends with a clean compile. |
| **P1 Modules** | 4 agents in parallel | M1 HUD + menus, M2 Orders, M3 Build menu + building panels + building mechanics, M4 Butch + tutorial + run end. Disjoint files (section 4). |
| **P2 Integration** | 1 agent | Remove `[Obsolete]` shims / unused members, final bootstrap order, string audit (no seasons/old names), compile, hand-off checklist for the human playtest (section 5.6). |

Why the cut-over happens in P0 (not at the end): the old UI touches ~60 members of the simulation (Order.Product, plant Auto,
strikes, cold stores ...). If it stayed until the end, every P1 sim change would have to keep 14k lines of dead UI compiling.
After P0 the old UI is gone, all outside references point at the new contract, and P1 builders only have to respect the
cross-module invariants in 3.6.

---------------------------------------------------------------------------------------------------------------------------

## 1. Screen layout at 1920x1080 (measured from the design screens)

### 1.1 Layers (one new canvas, `LPUIRoot`)

New overlay canvas `LPCanvas` (sortingOrder 100, CanvasScaler ScaleWithScreenSize 1920x1080, match 0.5, GraphicRaycaster).
Child layers, bottom to top (enum `LPLayer`):

| Layer | Content |
|---|---|
| `World` | screen-projected world markers (belt port arrows) |
| `HudBack` | order clipboards (they hang BEHIND the products board) |
| `Hud` | Main_Board, Products_Board, hammer + build list |
| `Panels` | Interaction_Arrow, building panel (Interaction_Box), demolish tab |
| `Butch` | Butch portrait, Butch_Box, crisis option buttons |
| `Banner` | big event banner |
| `Menu` | main menu, pause, settings, info, end screen (full screen, block world) |
| `Modal` | LPConfirm (yes / no) - **[changed]** now ABOVE `Menu` (the pause menu asks "Leave this run?") |
| `Top` | tooltips, tutorial pointer, placement cost label |

### 1.2 Top board (M1) - "UI - Base.png"

| Element | Sprite | Rect | Notes |
|---|---|---|---|
| Board | `boxes/Main_Board` (1155x193) | (90, -58, 1155, 193) | native size, top 58 px off screen, visible bottom at y 135 |
| Coin counter frame | `frames/Stretched_honey` 9-slice, on-screen border 18 | (165, 12, 172, 83) | |
| Coin icon | `resources/Coin` | centre (197, 53), fit 48x52 | preserveAspect |
| Money number | text `Counter` | (228, 30, 102, 46) centred | "1200"; >= 10000 shown as "12.3k" |
| Feed counter frame | Stretched_honey | (375, 12, 172, 83) | |
| Feed icon | `resources/Feed` | centre (413, 53), fit 56x56 | |
| Feed number | `Counter` | (440, 30, 95, 46) centred | ResourceType.FeedStandard |
| GrowMax counter frame | Stretched_honey | (595, 12, 172, 83) | |
| GrowMax icon | `resources/GrowMax` | centre (635, 53), fit 44x54 | |
| GrowMax number | `Counter` | (660, 30, 98, 46) centred | ResourceType.FeedGrowMax |
| Pause button | `buttons_frames/Pause` | (846, 17, 73, 73) | toggles player pause |
| Play / speed button | `buttons_frames/Play`, `Play_2x`, `Play_3x` | (932, 17, 73, 73) | sprite = current speed (designer note "button changes to new state when speed changed") |
| Settings button | `buttons_frames/Settings` | (1019, 17, 73, 73) | opens Settings (pauses) |
| Info button | `buttons_frames/Info` | (1106, 17, 73, 73) | opens Info / how to play (pauses) |

Speed behaviour: click Play while running = cycle 1x -> 2x -> 3x -> 1x; click Play while player-paused = resume at the shown speed.
While paused: Pause button pressed look (scale 0.94, tint 0.85), Play button tint 0.6. Pause = `PauseService.Acquire(this, "Player pause", ...)`,
speed = `PauseService.SetSpeed(n)` (logic ported from the old GameSpeedUI). No run clock on the board (design has none, decision 8).
Money shortfall (`ResourceManager.SpendFailed` for Money): coin frame shakes 0.35 s and banner "NOT ENOUGH MONEY" (Bad) -
M1 is the ONLY place that reacts to SpendFailed, nobody else banners shortfalls.

### 1.3 Products board / inventory (M1) - top right

| Element | Sprite | Rect |
|---|---|---|
| Board | `boxes/Products_Board` (548x309) | (1345, -224, 548, 309) native size, visible bottom y 85 |
| Slot i (i = 0..3: Fresh Cut, Mince, Sausage, Steak) icon | `resources/Fresh_Cut`, `Mince`, `Sausage`, `Steak` | centre (1423 + 118 i, 30), fit 56x44 |
| Slot i number | text `Inventory`, left aligned | (1458 + 118 i, 8, 58, 46) |

ResourceType mapping: Fresh Cut = `Meat`, Mince = `Mince`, Sausage = `Sausage`, Steak = `Fillet` (enum names stay, GameTypes untouched).
On change: number punch 1.15 and a small floating "+3" (Good colour) / "-4" (Bad) rising 30 px over 0.8 s.
Order: Fresh Cut, Mince, Sausage, Steak (the Pen and Butchery screens use this order, Base screen swaps two; decision 18).

### 1.4 Order clipboards (M2) - "UI - Base.png" right side

Two slots: slot 0 = left (x0 = 1345), slot 1 = right (x0 = 1640). Clipboard sprite `boxes/Clipboard` (459x642) at scale 0.571:
rect (x0, -22, 262, 367) on layer `HudBack` (its metal clip is hidden behind the Products_Board, visible bottom y 345).
Empty slot = clipboard slid up behind the board (y -367); a new order slides down in 0.35 s (ease-out back). Tutorial: only slot 0.

All positions below are relative to the clipboard's top-left (x0, -22):

| Element | Offered (design right clipboard) | Accepted (design left clipboard) |
|---|---|---|
| Line row k (k = 0,1) text | `Paper` "5x", rect (50, 120 + 52k, 100, 44), left | `PaperGood` / `PaperBad` "2/4", same rect |
| Line row k icon | product icon centre (176, 142 + 52k), fit 62x44 | same |
| **[added]** reward | `PaperSmall` "Pays $240", rect (50, 222, 200, 30) | same |
| Timer text | `Paper` "2:48" = order time left, rect (46, 250, 80, 44) | `Paper` "0:35" = time to complete, rect (50, 268, 90, 44) |
| Decline | `buttons/Decline` (127, 250, 48, 47) | - |
| Accept | `buttons/Accept_Ship` (188, 252, 52, 45) | - |
| Accept window bar | LPBar back #2A1A0A, fill #E88A6A, (43, 307, 180, 17) = OfferTimeLeft / OfferWindow | - |
| Ship button | - | `buttons/Accept_Ship` when `CanShip`, else `buttons/Ship_grey`; rect (155, 267, 54, 47) |

Row text rule (accepted): "ready/needed", ready = stock allocated to this line (3.5 M2), green #0A9A2A when ready >= needed, red #DA1A12 otherwise.
Ship click: `OrderManager.TryShip(order)`. Click on the grey check: clipboard shakes, banner "MISSING: 2 SAUSAGE" (Neutral).
Mandatory first contract: no timer text, no decline button, no bar.
Tooltip on the clipboard paper: client name + memo + reward.

### 1.5 Hammer and build list (M3) - "UI - Interaction.png" left side

| Element | Sprite | Rect | Notes |
|---|---|---|---|
| Hammer button | `buttons_frames/Build_Menu` (257x257) | (x, 180, 160, 160); closed x = -72 (visible 0..88), open x = -27 (visible 0..133) | "moves out when clicked", slide 0.18 s |
| Build entry i (0..5) | `frames/Standard_honey` 9-slice, border 16 | (2, 357 + 106 i, 112, 100) | "appear when hammer is clicked": slide in from x -130, stagger 0.03 s |
| Entry icon | `buildings/Pen`, `Harvestry`, `Butchery`, `Pen`... see list | centre (56, 34) inside entry, fit 64x44 | |
| Entry name | text `BuildName` 18 px | (4, 58, 104, 22) inside entry | |
| Entry price | text `BuildPrice` 14 px | (4, 78, 104, 18) inside entry | live `data.CurrentCost`; belt shows "$5/tile" |

Entries (catalog order = hotkeys 1..6, unchanged): Pen (`buildings/Pen`, $150, doubles per extra pen x act factor), Harvestry
(`buildings/Harvestry`, $250), Butchery (`buildings/Butchery`, $250, x4 per extra), Feed Store (no sprite in `buildings/`: use
`resources/Feed`, $100), Conveyor (`buildings/Conveyer`, $5/tile), Dispatchery (`buildings/Dispatchery`, $50).
Real prices from code = design prices (`GameBootstrap.PenCost 150, ButcherCost 250, PlantCost 250, FeedStoreCost 100`,
`AutomationBalance.BeltCost 5, DockCost 50`); the list always shows `BuildingData.CurrentCost` so the growth rules stay visible.
Can't afford: entry tint 0.55, price text red. Placement running for an entry: entry scale 1.08 + 4 px gold outline.
Click entry = `BuildingSystem.BeginPlacement(data)` and the list closes (the hammer stays out while placing).
"Build menu closes when clicked elsewhere": `LPUIRoot.RegisterOutsideClose` with hammer + list rects; Esc closes too.
Tooltip on entry: one-line description (Pen "Holds 9 long pigs. They eat Feed.", Harvestry "Turns long pigs into Fresh Cuts.",
Butchery "Turns Fresh Cuts into Mince, Sausage and Steak.", Feed Store "Sells Feed and GrowMax.", Conveyor "Carries long pigs
from a Pen to a Harvestry. Drag to lay.", Dispatchery "Ships ready orders by itself and sells surplus.").

### 1.6 Building panels (M3) - Interaction_Box + Interaction_Arrow

One fixed panel position for every building (designer: "auto moves clicked building to appropriate on-screen position"):

| Element | Rect |
|---|---|
| Panel content area (visible wood) | (403, 212, 690, 444) |
| `boxes/Interaction_Box` image (921x614, transparent margins L62 T34 R62 B25) | (349, 185, 798, 491), Simple, sits under the content |
| `boxes/Interaction_Arrow` (289x274), drawn BEFORE (under) the box | (488, 580, 217, 206); tip at (705, 718) |
| Camera focus point for the building's ground centre | (830, 770) via `CameraRig.Instance.JumpToScreen(building.transform.position, new Vector2(830, 770), 0.35f)` (keeps zoom) |
| **[added]** Demolish tab (`frames/Standard_dark` 9-slice, border 14) | (900, 650, 170, 50), text "Demolish" `Cream` 24 px |

Open: building selected (`BuildingSelection.SelectionChanged`) -> camera jump + panel scale 0.92 -> 1 and fade in 0.12 s, arrow fades in
after 0.08 s, `SelectionOutline.Show(roots)` (belt = whole run, like the old inspector), `SelectionOutline.Tick()` every frame.
Close ("closes when clicked elsewhere"): pointer press outside panel + tab (outside-close), Esc / right-tap, selection cleared
(ground click, placement start), building destroyed, or the building's projected ground centre drifting > 160 ref px from (830, 770)
while no camera jump runs (player panned away). Close = `selection.ClearSelection()`, `SelectionOutline.Clear()`.
Clicking another building switches panel (press closes, release selects the new one, camera jumps again).
Text colours inside panels: titles / numbers `PanelTitle` / `PanelNumber` (gold #DC9A42 with dark outline), descriptions `PanelMuted`
(#957565), buttons `ButtonDark` (#503830 on honey).

#### Pen panel ("UI - Interaction Pen.png")

| Element | Rect / centre | Content |
|---|---|---|
| "Inhabitants" | (460, 246, 230, 46) left | `PanelTitle` 38 |
| Count | (700, 246, 90, 46) left | "11/9" = AliveCount / Capacity; red #DA1A12 when AliveCount > Capacity |
| Alert icon | `buttons/Alert` (790, 246, 46, 44) | only when over capacity |
| **[added]** Buy button | `frames/Stretched_honey` border 16, (868, 242, 190, 54) | "Buy $40" `ButtonDark` 28; click 1, Shift 5 (B / Shift+B) -> `PenPanelUI.TryBuyUnits` |
| Starved | count centre (480, 350) `PanelNumber` 40; sprite `longpigs_placeholder/Starved` centre (540, 350) fit 75x70 | |
| Lightweight | count (690, 350); sprite `Lightweight` (770, 348) fit 75x70 | |
| Midweight | count (897, 350); sprite `Midweight` (975, 352) fit 75x70 | |
| Fat | count (568, 452); sprite `Fat` (665, 450) fit 95x80 | |
| Ill / injured | count (815, 452); sprite `Ill_injured` (885, 452) fit 85x75 | |
| **[added]** Harvest button | Stretched_honey (945, 422, 118, 60) | "Harvest 3" `ButtonDark` 24 = ready (>= 90 kg) count; G; disabled when 0 or no Harvestry |
| GrowMax button | `frames/Standard_honey` border 16, (465, 527, 85, 85), icon `resources/GrowMax` centre (507, 570) fit 52x60 | designer note "clicking the button will feed them GrowMax (one each?)" -> yes, one dose each (2.3) ; M key |
| "GrowMax" | (575, 512, 300, 44) left `PanelTitle` 38 | |
| **[added]** dose line | (760, 518, 300, 40) left `PanelMuted` 26 | "11 doses (have 18)" |
| Description | (575, 556, 490, 70) wrap `PanelMuted` 26 | "Using GrowMax will increase growth rate at the expense of the long pig's welfare." (design text, typo "wellfare" fixed) |

Classification (each living inhabitant counted exactly once, priority top to bottom; numbers from PenSimulation / Butcher):

| Class | Rule |
|---|---|
| Ill_injured | condition Sick (Health < 0.4, `sickHealthThreshold`) or Injured (hurt in the last 4 s) |
| Starved | condition Starving (no ration for feedingInterval x 1.2 = 18 s) or Underweight (< 35 kg or malnourished) |
| Lightweight | Weight < 60 kg (`Butcher.MinSlaughterWeightKg`: would be condemned, 0 Fresh Cut) |
| Midweight | 60 <= Weight < 90 kg (harvestable, below market weight) |
| Fat | Weight >= 90 kg (`Pen.AutoShipWeightKg` = market weight: ready, goes on the conveyor by itself) |

#### Feed Store panel ("UI - Interaction.png")

| Element | Rect | Content |
|---|---|---|
| Feed tile | `frames/Standard_dark` border 16, (480, 282, 130, 130); icon `resources/Feed` centre (545, 325) fit 70x60; price (480, 355, 130, 50) `PanelNumber` 40 | "$5" |
| GrowMax tile | (480, 466, 130, 130); icon `resources/GrowMax` centre (545, 507); price (480, 540, 130, 50) | "$15" |
| Feed 1x / 5x / 10x | Standard_honey border 16, (680, 302, 88, 88), (811, 302, 88, 88), (942, 302, 88, 88) | `ButtonDark` 40 |
| GrowMax 1x / 5x / 10x | same x, y 486 | |

Buy = `FeedStore.TryBuy(FeedType.Standard / GrowMax, n)` (units, 2.4). Partial buy when money is short (existing rule).
Tooltip on tiles: "In stock: 125. Your pens eat 16 Feed a minute."

#### Butchery panel ("UI - Interaction Butchery.png")

| Element | Rect / centre | Content |
|---|---|---|
| Mince / Sausage / Steak buttons | Standard_honey border 16: (482, 252, 128, 126), (685, 252, 128, 126), (872, 252, 128, 126); icons fit 96x70 | "clicking a product adds to due production": click +1, Shift +5, right-click -1 (not yet started only) |
| "Cost:" | (483, 384, 150, 40) `PanelMuted` 34 | |
| Cost rows (centre y 445) | "2x" (487, 425, 50, 40), Fresh Cut icon centre (566, 445) fit 56x40; "4x" (692, 425), icon (771, 445); "6x" (885, 425), icon (965, 445) | `PanelNumber` 36 |
| "Due Production:" | (483, 478, 300, 42) `PanelMuted` 34 | |
| Due counts | centres (545, 541), (748, 541), (937, 541) `PanelNumber` 38 | per product |
| Progress bar | LPBar back #2A1A0A, fill #62B262, (480, 590, 530, 26), rounded 13 | "status of product currently in production" |
| **[added]** bar caption | centred on the bar, `PanelMuted` 22 | only when blocked: "Waiting for 4 Fresh Cut" / "Nothing due" |

"Finished products automatically get added to the inventory top right" -> `Services.Resources.Add(product, 1)` on completion.

#### Harvestry panel **[added]** (no design; same box, same styles)

| Element | Rect | Content |
|---|---|---|
| Title | (460, 246, 300, 46) `PanelTitle` | "Harvestry" |
| Queue | (800, 250, 250, 40) right `PanelMuted` 30 | "In line: 3" |
| Current long pig sprite | class sprite centre (540, 350) fit 95x80 | hidden when idle |
| Name + weight | (610, 318, 420, 44) `PanelNumber` 34 | "Edna - 92 kg" (idle: "Waiting for long pigs") |
| Yield | (610, 362, 420, 40) `PanelMuted` 30 | "About 5 Fresh Cut" (`Butcher.EstimateMeat`) |
| Progress | LPBar green (480, 430, 530, 26) | `Butcher.Progress01` |
| Description | (480, 480, 560, 130) wrap `PanelMuted` 26 | "Long pigs arrive from a Pen by conveyor (at 90 kg) or with HARVEST in the Pen panel. Fresh Cuts go straight to your stock." |

#### Dispatchery panel **[added]**

| Element | Rect | Content |
|---|---|---|
| Title | (460, 240, 330, 46) `PanelTitle` | "Dispatchery" |
| Auto-ship label + toggle | label (790, 244, 180, 40) right `PanelMuted` 28 "Auto-ship"; toggle Standard_honey (980, 236, 56, 56) showing `buttons/Accept_Ship` (on) / `buttons/Ship_grey` (off) | on by default: ships every fulfilled accepted order by itself |
| Row r (r = 0..3: Fresh Cut, Mince, Sausage, Steak), row top y = 300 + 72 r, height 64 | icon centre (512, y+32) fit 60x44; stock (556, y+8, 90, 48) `PanelNumber` 36; price (650, y+12, 200, 40) `PanelMuted` 28 "$20 each"; Sell 1x Standard_honey (860, y+4, 88, 56); Sell 5x (958, y+4, 88, 56) | spot sale at `OrderManager.SpotPricePerUnit` |

#### Conveyor panel **[added]**

Title "Conveyor" (460, 246, 300, 46); status (460, 300, 600, 40) `PanelNumber` 30: "Moving 2 long pigs" / "Jammed: Harvestry line is full" /
"Idle"; route (460, 350, 600, 40) `PanelMuted` 28: "From Pen 1 to Harvestry 1, 7 tiles" (`BeltRun`); description (460, 410, 600, 150)
`PanelMuted` 26: "Conveyors carry long pigs from a Pen to a Harvestry. Pens send long pigs that reach 90 kg by themselves. Drag to
lay more (5). R turns a tile while placing." Outline = whole run. Demolish tab = remove the whole run (refund as before).

### 1.7 Butch dialogue (M4) - "UI - Interaction.png" bottom right

| Element | Sprite | Rect |
|---|---|---|
| Portrait (mood) | `Butch/<Mood>` (Regular, Explaining, Approving, Annoyed, Laughing, Thinking, Cool) | height 400, preserveAspect, right edge x 1920, top y 560 -> (1920 - w, 560, w, 400); drawn UNDER the box |
| Box (name tab "BUTCH" is baked into the sprite - do not add text) | `boxes/Butch_Box` (575x318) | (1348, 852, 575, 318) native size, bottom 110 px off screen |
| Text | text `Butch` 30 px, centred, wrap | (1392, 930, 510, 135) |
| Continue marker | generated triangle `LPKit.Triangle`, colour #E2B28A | (1858, 1040, 22, 16), blinks 2 Hz when the line is complete ("▼" of the design; the TMP font has no ▼ glyph) |

Pop in: whole group slides from x +640 to 0 in 0.35 s (ease-out back), typewriter 45 chars/s, click on box or Enter = finish line /
next line. Leaves (slide out 0.3 s) after the last line: click, or reading time `max(4 s, 0.06 s x chars)` after it is fully shown.
Tutorial lines are sticky (stay until their step is done). Text is ASCII only ("..." not the ellipsis glyph).
Crisis mode: box shows title + description (`Butch` 24 px); option buttons `frames/Stretched_honey` border 16, (880, y, 450, 70),
stacked upwards from y 1000 with 78 px spacing, text `ButtonDark` 22 wrap; default-choice timer LPBar salmon (880, top - 24, 450, 14).

### 1.8 Event banner (M1)

`frames/Stretched_honey` 9-slice border 24, centred at (960, 400), size 1000x130; text `Banner` 56 px, colour by kind:
Neutral #503830, Good #0A9A2A, Bad #DA1A12. In: scale 0.6 -> 1.08 -> 1 (0.25 s), hold `seconds` (default 2.2), out: fade 0.3 s.
One at a time, FIFO queue max 4, same text within 1 s merges. Never takes clicks. Uppercase text, short (<= 28 chars).

### 1.9 Menus (M1) - `other_menu_backgrounds`

| Screen | Layout |
|---|---|
| Main menu (shown at boot; holds `PauseService` + `InputGate.MenuOpen`) | `Wood_only` full screen (0, 0, 1920, 1080). Title "LONG PIGS" `MenuTitle` 140 px at (360, 120, 1200, 170). Sub line "Manager #3 reporting for duty" `Cream` 30 at (360, 290, 1200, 44). Butch `Cool` portrait (1260, 360, auto, 620). Buttons `Stretched_honey` border 24, 460x96 at x 380: "NEW GAME" y 430, "TUTORIAL: ON/OFF" y 546 (toggle, default ON when `LongPigs.TutorialSeen` is 0), "SETTINGS" y 662, "QUIT" y 778; text `MenuButton` 44. |
| Pause menu (Esc with nothing open; holds pause + MenuOpen) | Dim #000000 a 0.55 full screen; `Paper_on_Board` (480, 270, 960, 540); "PAUSED" `MenuTitleDark` 72 at (480, 300, 960, 90); run time "12:41 / 20:00" `Paper` 30 at (480, 385, 960, 40); buttons 420x80 at x 750: Resume y 440, Settings y 530, How to play y 620, Main menu y 710 (LPConfirm "Leave this run?"); **[added]** "Skip tutorial" replaces "How to play" while the tutorial runs. |
| Settings (from top bar, pause menu, main menu) | Dim; `Paper_on_Board` (320, 180, 1280, 720); title "SETTINGS" (320, 205, 1280, 90). Left column x 400: "Volume" `Paper` 36 at (400, 330); slider (track LPBar 420x22 at (400, 380), knob Standard_honey 44x44, value "80%") -> `AudioListener.volume`, pref `LP.Volume`; "UI scale" at (400, 450); buttons "-" "+" Standard_honey 60x60 at (400, 500) and (560, 500), value "100%" between (80/90/100/110/120 %, pref `LP.UIScale`); "Close" Stretched_honey 300x80 at (400, 790). Right column x 1000..1540: "Keys" title, read-only list from `GameKeys.All` (`Paper` 22, two columns of key / action). |
| Info / How to play (top bar "i", H key) | Dim; `Paper_on_Board` (320, 180, 1280, 720); title "HOW IT WORKS"; production chain row of icons at y 330: Pen -> Harvestry -> Fresh Cut -> Butchery -> Mince / Sausage / Steak -> Clipboard check (sprites, 64 px, arrows as generated triangles); rule list `Paper` 26 at (400, 430, 1120, 340) = `GameKeys.RuleBookText()`; "Close" button. |
| End screen (FIRED / PROMOTED) | `Wood_only` full screen + `Paper_on_Board` (320, 140, 1280, 720). Title "FIRED" (#DA1A12) or "PROMOTED" (#0A9A2A) `MenuTitle` 120 at (320, 170, 1280, 150). Reason `Paper` 32 at (400, 320, 900, 90): broke -> "The farm went broke at 12:41. Corporate has found a replacement."; promoted -> "You made it to 20:00. Regional Manager awaits." Stats `Paper` 28 at (400, 420, 760, 220): Orders shipped / missed, Long pigs processed / died, Manager #. Names line `PaperSmall` 24 (400, 650, 900, 80): "Every body was somebody: Edna, George, ..." (max 3 lines). Butch portrait Annoyed (fired) / Approving (promoted) at (1180, 300, auto, 480). Buttons 360x84 at y 900 (on wood, below the paper): "TRY AGAIN" x 380, "MAIN MENU" x 780, "QUIT" x 1180. Shown 1.5 s after the run-end banner; holds pause + MenuOpen; `LPUI.EndScreenShowing`. |

### 1.10 Other overlays

- Placement cost label (P0): `LPStyle` text `Cream` 24 with outline, layer `Top`, follows cursor (assigned to `BuildingSystem.CostLabel`).
- Tutorial pointer (M4): pulsing ring (`LPKit.Ring`, 1.25 x target size, alpha 0.4..1 at 1.5 Hz, colour #F2C38B) + small
  `Interaction_Arrow` (100x95) bobbing at the target's upper left. Targets: UI ids (`LPUI.RegisterTarget`) or a world Building
  (projected each frame, ring 140 px).
- Tooltips (P0 Kit): `frames/Standard_dark` 9-slice border 12, max width 420, `Cream` 22 text, 0.4 s hover delay, follow pointer.

---------------------------------------------------------------------------------------------------------------------------

## 2. Mechanics changes (exact places)

Everything not listed stays as it is (pen simulation, crises, act ratchet volume, pig prices, belts for units, undo, camera ...).

### 2.1 Display names (P0: `UI2/Kit/LPNames.cs`, `Core/BuildingInfo.cs`, `Bootstrap/GameBootstrap.cs`)

| Old | New | Where |
|---|---|---|
| Butcher (slaughter) | **Harvestry** | `GameBootstrap.ButcherName` (line 95) -> world name plaque; `InspectorNames.Of`; class `Butcher` keeps its name |
| Processing Plant | **Butchery** | `GameBootstrap.PlantName` (96); class `ProcessingPlant` keeps its name |
| Conveyor Belt | **Conveyor** | `GameBootstrap.BeltName` (98) |
| Shipping Dock | **Dispatchery** | `GameBootstrap.DockName` (99); class `ShippingDock` keeps its name |
| Fresh Cuts (Meat) | **Fresh Cut** | `LPNames.ProductName(ResourceType.Meat)`; `Order.ProductName` delegates to LPNames (M2) |
| Premium Fillet (Fillet) | **Steak** | same |
| Sunny Sausages | **Sausage** | same |
| Harvest Blend (FeedStandard) | **Feed** | `FeedStore` offers (M3), `LPNames.FeedName` |
| GrowMax(TM) | **GrowMax** | same |
| Filler Mix (FeedCheap) | removed (never sold, never fed) | `FeedStore` offers (M3), `ResourceManager` start stock (M3) |
| Marbles | **Butch** | all strings (PenCrises M4, TutorialDirector M4, FeedStore footer removed M3) |

Enum members (`ResourceType.Meat/Fillet/FeedCheap`, `FeedType.Cheap`, `PlantProduct`) stay: GameTypes.cs is the team contract and
is not edited. Player-facing text only goes through `LPNames`.

### 2.2 Pen (M3: `Pen/Pen.cs`, `Pen/PenSimulation.cs`, `Pen/PenPanelUI.cs`)

- `Pen.Feed` is always `FeedType.Standard`; setter ignores other values. Remove the "ran out -> switch feed" logic in
  `PenSimulation` (lines ~315-345, the MarblesUI call there is rewired by P0 first). Feed is eaten from stock automatically every
  feeding cycle as today (1 ration per pig per 15 s); it is never BOUGHT automatically (standing order deleted, see 2.4).
- GrowMax dose: new `PenSimulation.DoseGrowMax()` (returns doses given): for every living pig not already under GrowMax, lightest first,
  `TrySpendSilent(FeedGrowMax, 1)` and set `PigState.GrowMaxUntil = simTime + growMaxDoseSeconds` (new tunable, 60 s game time).
  While dosed the pig uses the existing `growMaxFeed` profile (18 kg/min, health -0.06/min, stress +0.25/min) instead of
  `standardFeed`; it still eats Feed rations (no Feed = starving as before). Stock short: dose as many as possible; 0 stock: banner
  "NO GROWMAX" (Bad). Raises `LPGameEvents.RaiseGrowMaxDosed(pen, n)`. New `public bool IsOnGrowMax(LongPigData)`.
- Classification: new `public enum PigClass { Starved, Lightweight, Midweight, Fat, IllInjured }` and
  `public static PigClass Classify(LongPigData pig)` / `public void CountClasses(int[] five)` in PenSimulation (rules in 1.6).
- Auto-ship: `Pen.AutoShip` becomes "on whenever an output belt exists" (getter `=> HasOutputBelt`, setter no-op, no toggle anywhere),
  weight = `AutoShipWeightKg` (90 kg default). Raise `AutomationEvents.RaiseAutoShipEnabled` the first time a belt appears.
- Over capacity: raise `LPGameEvents.RaisePenOverCapacity(pen)` when AliveCount goes from <= Capacity to > Capacity.
- `PenPanelUI` (moved by P0 to `Pen/PenPanelUI.cs`, class name unchanged, logic only): reword `Act1FullReason` to
  "This pen is full. Build another Pen." (no quarter names); keep `TryBuyUnits`, `SendAllReady`, `ReadyCount`, `UnitPrice` ($40, +6.25 %/act).

### 2.3 Harvestry = `Buildings/Butcher.cs` (M3)

- `CompleteCurrent`: Fresh Cut goes straight into `Services.Resources.Add(ResourceType.Meat, meat)` - no cold storage, no halt, no
  click-to-collect (`HandleClick` collect path removed: world clicks only select), no output-belt crates (`FlushToBelt` removed).
  `Collect()` stays as an `[Obsolete]` no-op returning 0 until P2.
- Input belts (units) and the static router (`GameEvents.PigSentToButcher`) stay. `StatusText` reworded ("Harvesting Edna", "Waiting
  for long pigs"). World popups "+5 Fresh Cut" stay.
- Must keep (used by M4 broke rule): `Load`, `IsProcessing`, `Progress01`, `CurrentPig`, `QueueLength`, `EstimateMeat`,
  `HasAnyStation`, `UnassignedCount`, `MinSlaughterWeightKg`, `ActiveButchers`.

### 2.4 Feed purchase (M3: `Buildings/FeedStore.cs`, `Manager/ResourceManager.cs`)

- Offers: only `Standard` ("Feed", $5 per unit) and `GrowMax` ("GrowMax", $15 per unit), `sackSize = 1` so `TryBuy(type, n)` buys n units
  (buttons 1x / 5x / 10x). `priceMultiplierByAct = {1,1,1}` (design prices fixed, decision 13). Remove the Cheap offer, the Marbles footer,
  the debug digit / Esc input, and every `FeedStoreUI` / `FeedStandingOrder` use (P0 already removed those calls; M3 cleans up).
  `PurchaseAttempted` stays; additionally `LPGameEvents.RaiseFeedBought(type, units, spent)` on success.
- `Buildings/FeedStandingOrder.cs` is deleted in P0 (no automatic feed).
- `ResourceManager.startingAmounts`: Money 1000, FeedStandard 20, FeedGrowMax 4, FeedCheap 0 (empty farm start, 2.9).
- Out of feed: when FeedStandard stock hits 0 while any pen holds living pigs, raise `LPGameEvents.RaiseOutOfFeed()` (M3, in
  PenSimulation feeding tick, once per empty period).

### 2.5 Butchery = `Buildings/ProcessingPlant.cs` (M3) - manual production queue

Replace product choice / Auto / line switch / cold store / input hopper / output belt with a FIFO queue of single items:

| Product | Cost (Fresh Cut from stock) | Time (s at level 1) | Output |
|---|---|---|---|
| Mince | 2 | 4 | 1 Mince |
| Sausage | 4 | 7 | 1 Sausage |
| Steak (`Fillet`) | 6 | 10 | 1 Steak |

Public API: `static int CostOf(ResourceType)`, `float SecondsFor(ResourceType)`, `void Enqueue(ResourceType, int n = 1)`,
`bool DequeueOne(ResourceType)` (removes the newest not-started item of that product), `int Due(ResourceType)` (queued + running),
`int DueTotal`, `ResourceType? CurrentItem`, `float Progress01` (keep), `bool IsBatchRunning` (keep: M4), `bool WaitingForInput`
(head item cannot be paid), `int MissingForHead`, `event Action Changed` (keep), `event Action<ResourceType> ItemFinished`.
Flow: when idle and the queue is not empty, pay the head item's Fresh Cut with `TrySpendSilent`; if stock is short, wait (no
reservation, no skipping). On completion `Services.Resources.Add(product, 1)`, `LPGameEvents.RaiseProductMade(product)`.
Demolish mid-item refunds its Fresh Cut (existing OnDestroy idea). `TryAcceptFromBelt` returns false (Butchery takes no belts).
Remove keyboard input (Q/E/X), `ReservedMeat`, `EvaluateAuto`, `Choice`, `LineOn` (keep `[Obsolete]` shims only where something
outside M3 still compiles against them; P2 deletes). Speed bonus per level stays.

### 2.6 Dispatchery = `Automation/ShippingDock.cs` (M3)

- `bool AutoShip` (default true): every 0.5 s, for each accepted order with `OrderManager.CanShip(order)` -> `TryShip(order)`
  (earliest TimeLeft first). This is the Dispatchery's automation value.
- `int SellFromStock(ResourceType product, int units)`: spends from `Services.Resources`, pays `OrderManager.SpotPricePerUnit(product)`
  per unit (50 % of the act's order price), never sells units that accepted orders need (`units <= stock - allocated`), returns units sold.
- Belt crates no longer exist (Harvestry and Butchery do not push crates): `TryAcceptFromBelt` returns false; "Ship stock" click
  removed; `LineToggle` key removed (P0). Demolish moves nothing (bay is always empty).

### 2.7 Orders (M2: `Orders/Order.cs`, `Orders/OrderManager.cs`)

- Multi-line orders: `public class OrderLine { public ResourceType Product; public int Amount; public int Ready; }` and
  `List<OrderLine> Lines` on `Order`. Max 2 lines, distinct products. Act 1: 1 line (first two offers Fresh Cut only); Act 2: 1-2 lines;
  Act 3: 2 lines. Only products the farm can make in Act 1 (`HasProducer`: Fresh Cut always, others once a Butchery exists; from Act 2
  everything, rule 6 kept). `Order.Product / Amount / Delivered / Remaining` stay as `[Obsolete]` views of line 0 until P2.
- Base amounts per line (x `GameState.TargetMultiplier`, +-15 %): Fresh Cut 4, Mince 2, Sausage 2, Steak 1.
  Prices per unit: Fresh Cut $40, Mince $100, Sausage $200, Steak $330 (per Fresh Cut used: 40 / 50 / 50 / 55, processed always pays
  more). Reward = round to $5 of sum(amount x price) x act pay factor (1 / 0.85 / 0.7 kept). Deadline per act kept (180 / 165 / 115 s),
  +25 % for a 2-line order. Initial balance, tune in playtest.
- Allocation (drives "ready/needed"): every frame (cheap) copy stock of the 4 products; for ACCEPTED orders sorted by TimeLeft ascending,
  `line.Ready = min(line.Amount, remaining copy)` and subtract. Offered orders get no allocation.
- `bool CanShip(Order o)` = accepted and every line Ready >= Amount. `bool TryShip(Order o)`: re-check, `TrySpend` each line, pay reward,
  `CompletedCount++`, close Completed, `OrderFulfilled`, `GameEvents.OrderCompleted`, `LPGameEvents.RaiseOrderShipped(o, reward)`,
  banner "+$240 SHIPPED" (Good). `int ShipAllReady()` (V key, M2 board). Partial deliveries are gone (`TryDeliver`, `DeliverFrom`
  become `[Obsolete]` and unused).
- Offer window (25 s, first timed offer 45 s): when it runs out the offer is WITHDRAWN (closed as Declined, "expired"), not
  auto-accepted; `LPGameEvents.RaiseOrderExpired(o)`. Decline is always allowed for non-mandatory offers (decline quota removed,
  `DeclinesRemaining` -> -1). "Arrives accepted" removed.
- Clock: one clock from arrival kept (rule 3). Accepted order runs out -> Missed: `MissedCount++`, `GameEvents.OrderMissed`, penalty
  20 % of the reward (min $10, rounded to $5) taken with `Add(Money, -penalty)` (clamps at 0), banner "ORDER MISSED -$50" (Bad).
  No strikes.
- Slots: `void SetSlotCount(int n)` (1..2; shrinking never removes an open order, it only stops refills), `bool OffersHeld` (no refills
  while true; the tutorial sets it). Tutorial = 1 slot, afterwards 2.
- Mandatory first contract kept (4 Fresh Cut, $160, no timer, no decline).
- `Notice` strings: drop every quarter / decline / strike text. The act-change notice is removed (M4 announces targets).
- Keep for M3: `SpotPricePerUnit`, `OpenDemand` (now sums lines), `Orders`, `Changed`. Keep for M4: `OrderAccepted`, `OrderArrived`,
  `Orders`, `SetSlotCount`, `OffersHeld`.

### 2.8 Run end: broke = fired, 20:00 = promoted (M4: `Corporate/RunTracker.cs`, new `Corporate/BrokeRule.cs`, `Corporate/ActManager.cs`)

BROKE (checked every 0.5 s of game time, only while the run clock runs, never during the tutorial) when ALL of these hold for 3 s:

1. `Money < 5` (cannot buy a single unit of Feed - the cheapest purchase in the game),
2. Fresh Cut + Mince + Sausage + Steak in stock = 0 (nothing to ship or sell),
3. nothing in production: every Harvestry `Load == 0`, `Butcher.UnassignedCount == 0`, no Butchery `IsBatchRunning`,
   `ConveyorNetwork.UnitsOnBelts == 0`,
4. no living long pig that can still become money: a pig counts when a Harvestry exists AND (weight >= 60 kg OR Feed stock > 0).

Then `LPGameFlow.EndReason = "broke"`, banner "YOU'RE BROKE" (Bad), `RunTracker.EndRun(false)` -> `GameEvents.GameOver`.
Warning: when 1 holds but the farm still has assets, Butch says once per run "We're running on fumes, boss. Sell something."
RunTracker: remove the 3-strike game over (`OrderMissed` only counts), remove HUD hooks / CorporateHud use / strike label / greeting
banner, add `public void EndRun(bool promoted)` (shared by BrokeRule and time-up). Promotion unchanged: `ActChanged(4)` after
`TotalRunSeconds` (420 + 420 + 360 = 1200 s = 20:00) -> `LPGameFlow.EndReason = "promoted"`, `GameEvents.Promoted`.
PlayerPrefs manager number / body count / terminations unchanged.

### 2.9 Seasons hidden, run flow (M4: `Corporate/ActManager.cs`, new `Corporate/RunFlow.cs`)

- ActManager: `autoStart` false (bootstrap JSON in P0 as well), remove the HUD hook / CorporateHud / memo labels; `displayName`,
  `memo`, `announce` are never shown. On act 2 / 3 start: banner "TARGETS RAISED" (Neutral) + Butch line without quarter names
  ("Corporate raised the targets. Bigger orders, less pay per piece."); the 45 s advance notice becomes a Butch line ("Heads up:
  Corporate reviews the numbers in 45 seconds."). Time milestones (RunFlow): banner "5 MINUTES LEFT" at 15:00, "1 MINUTE LEFT" at 19:00.
- RunFlow (`LPGameFlow.RunStartRequested`): tutorial -> `OrderManager.SetSlotCount(1)`, `OffersHeld = true`, start TutorialDirector,
  ActManager starts when the tutorial ends; no tutorial -> slots 2, ActManager.StartRun() at once, one Butch line "Build a Pen, a Feed Store
  and a Harvestry. The first order is on its way."
- Starter long pigs: on the first Pen placed in a run (`BuildingSystem.BuildingPlaced`), RunFlow adds 4 long pigs (75 +- 3 kg,
  health 0.9-1, stress 0.05-0.15, `EconomyBalance.StarterUnits/StarterUnitWeightKg`) and Butch says "Four fresh arrivals, courtesy of Corporate."
- Farm starts empty (P0 removes the starter buildings from `GameBootstrap.PlaceStarterFarm`).

### 2.10 Tutorial (M4: `Corporate/TutorialDirector.cs` rewrite)

Butch walkthrough, one sticky line per step, pointer on the target, each step completes on the real event (skipped if already true):

| # | Butch says (mood) | Pointer | Done when |
|---|---|---|---|
| 0 | "Howdy Human, so you must be the replacement for our manager who had to... relocate? I'm Butch. I handle the knives around here." (Regular) -> "Corporate wants meat. You want to keep your job. Let's build you a farm." (Laughing) | - | lines clicked through |
| 1 | "Click the hammer and build a Pen." (Explaining) | `build.hammer`, then `build.entry.Pen` | a Pen is placed (RunFlow then delivers the 4 starter long pigs) |
| 2 | "They'll get hungry. Build a Feed Store." | `build.entry.FeedStore` | Feed Store placed |
| 3 | "Click the Feed Store and buy some Feed." | world Feed Store, then `panel.feed.feed.5` | `LPGameEvents.FeedBought(Standard)` |
| 4 | "Now the fun part: build a Harvestry." (Cool) | `build.entry.Harvestry` | Harvestry placed |
| 5 | "Click the Pen. Long pigs at 90 kg are ready: press HARVEST." | world Pen, then `panel.pen.harvest` | `GameEvents.PigSentToButcher` (or a Pen output belt exists) |
| 6 | (OffersHeld = false; the mandatory first order arrives in slot 0) "An order! Accept it with the green check." | `order.accept.0` | `OrderManager.OrderAccepted` |
| 7 | "When all numbers turn green, press the check to ship it." | `order.ship.0` | `LPGameEvents.OrderShipped` |
| end | "That's the job. From now on Corporate sends two orders at a time. Don't go broke, and make it to 20:00." (Approving) | - | SetSlotCount(2), run clock starts, pref `LongPigs.TutorialSeen` = 1 |

Nudge: repeat the step line after 40 s without progress. "Skip tutorial" (pause menu) finishes at once (slots 2, offers on, clock starts).
Tutorial never pauses, never blocks input. Public API kept for P0 stub compatibility: `Instance`, `IsRunning`, `SkipTutorial()`,
`ResetSeen()`, `event Finished`, `PrefsSeenKey`.

### 2.11 Crises (M4: `Pen/PenCrises.cs`, `UI2/Butch/LPCrisisPrompt.cs`)

Kept as simulation. Presented by Butch (1.7 crisis mode) through the `LPCrisis` facade (P0 renames `CrisisUI.` -> `LPCrisis.` in
PenCrises / InputGate / CameraRig). The prompt pauses the game (`PauseService.Acquire(this, "Crisis", ...)`) like the old memo,
shows the default-option timer from `LPCrisis.TimeRemainingProvider`, reports outcome lines as Butch text. M4 rewords "Marbles"
strings in PenCrises (lines ~801, 1057-1058 and option texts) to Butch.

### 2.12 Keyboard shortcuts (P0 rewrites `Core/GameKeys.cs`; owners implement)

| Key | Action | Implemented by |
|---|---|---|
| Space | pause / resume | M1 LPSpeedControl |
| F1 / F2 / F3, Tab | speed 1x / 2x / 3x, cycle | M1 |
| Esc / right-click tap | back one step (cancel placement, close list / panel / menu); nothing open -> pause menu | Kit LPUIRoot + BuildingSystem (existing) |
| H | Info / how to play | M1 |
| Q **[new]** | open / close build menu | M3 |
| 1 - 6 | build Pen, Harvestry, Butchery, Feed Store, Conveyor, Dispatchery | BuildingSystem (existing) |
| Shift + click | place several | existing |
| R | conveyor: turn tile while placing | existing (BuildingSystem.Belts) |
| Ctrl/Cmd + Z | undo last placement (10 s, full refund) | existing PlacementUndo |
| Delete / Backspace | demolish selected (LPConfirm) | M3 |
| F | re-focus selected building | M3 |
| V | ship all ready orders | M2 |
| B / Shift+B | Pen: buy 1 / 5 long pigs | M3 |
| G | Pen: harvest ready | M3 |
| M **[new]** | Pen: GrowMax dose | M3 |
| Enter / click | Butch: next line | M4 |
| WASD / arrows, drag, wheel, Home | camera | CameraRig (unchanged) |

Removed: C (collect all), N / Shift+N (restock), J / L (alerts), T (auto), X (line / surplus), Q / E (product cycle), FeedStore digits.
New `GameKeys.Action` set: `Help, BuildMenu, ShipAll, Frame, Buy, Harvest, GrowMax, RotateBelt` (defaults H, Q, V, F, B, G, M, R).
Old enum members and properties that P0 can delete without breaking anything are deleted; old prefs for removed actions are ignored.

---------------------------------------------------------------------------------------------------------------------------

## 3. Architecture

### 3.1 Folders, naming

`Assets/00_Scripts/UI2/` - namespace-free (the codebase has no namespaces), every class prefixed **`LP`** (no clash with the old
`UI*` names, easy to grep). One class per file, file name = class name.

```
UI2/Kit/      P0   LPKit, LPSprites, LPStyle, LPButton, LPUIRoot, LPAnim, LPBar, LPConfirm, LPTooltip, LPNames, LPContracts
UI2/Hud/      M1   LPHud, LPTopBoard, LPSpeedControl, LPInventoryBoard, LPBanner, LPMainMenu, LPPauseMenu, LPSettingsMenu,
                   LPInfoOverlay, LPEndScreen
UI2/Orders/   M2   LPOrderBoard, LPClipboard
UI2/Build/    M3   LPBuildUI, LPHammerMenu, LPBuildEntry, LPPanelHost, LPBuildingPanel (abstract), LPPenPanel, LPFeedStorePanel,
                   LPButcheryPanel, LPHarvestryPanel, LPDispatcheryPanel, LPConveyorPanel
UI2/Butch/    M4   LPButch, LPButchLines, LPCrisisPrompt, LPTutorialPointer
Editor/       P0   LPSpriteImporter (AssetPostprocessor)  -> Assets/00_Scripts/Editor/LPSpriteImporter.cs
Corporate/    M4   RunFlow.cs, BrokeRule.cs (new, logic, not UI)
Core/         P0   BuildingInfo.cs (moved from UI/Inspectors/InspectorModel.cs)
```

### 3.2 Sprite import + loading (P0)

`Editor/LPSpriteImporter.cs : AssetPostprocessor`, `GetVersion() => 1` (bump to force reimport), `OnPreprocessTexture` for paths
starting with `Assets/Resources/UI/`: `textureType = Sprite`, `spriteImportMode = Single`, `mipmapEnabled = false`,
`npotScale = None`, `wrapMode = Clamp`, `filterMode = Bilinear`, `alphaIsTransparency = true`, `sRGBTexture = true`,
`textureCompression = Uncompressed` (UI art is small; avoids blocky gradients), `maxTextureSize = 2048`, `spritePixelsPerUnit = 100`,
`spriteBorder` (L, B, R, T in native px) from this table: `frames/Standard_honey` 64,64,64,64; `frames/Standard_dark` 64,64,64,64;
`frames/Stretched_honey` 80,64,80,64; all others 0 (Simple). Editor-only, not covered by the compile check: write it carefully.
The human reimports `Assets/Resources/UI` once if sprites still come in as Default.

Runtime `LPKit.Sprite(string path)` (path relative to `Resources/UI/`, e.g. `"boxes/Main_Board"`): cache dictionary;
`Resources.Load<Sprite>("UI/" + path)`; if null, `Resources.Load<Texture2D>` and `Sprite.Create(tex, full rect, pivot 0.5, 100, 0,
SpriteMeshType.FullRect, border scaled by tex.width / nativeWidth)` - native sizes and borders come from a static table in `LPSprites`
(native sizes measured from the PNGs, e.g. Main_Board 1155x193, Clipboard 459x642, Interaction_Box 921x614), because a Default import may have rescaled the NPOT texture. Missing file: warn once, return a
1x1 white sprite tinted magenta.

### 3.3 UIKit API (P0) - builders use only this, never edit it in P1

```csharp
public enum LPLayer { World, HudBack, Hud, Panels, Butch, Banner, Menu, Modal, Top }   // [changed] Menu < Modal, see 3.7
public enum LPText { Counter, Inventory, PanelTitle, PanelNumber, PanelMuted, ButtonDark, Paper, PaperSmall, PaperGood, PaperBad,
                     BuildName, BuildPrice, Butch, Banner, Cream, MenuTitle, MenuTitleDark, MenuButton }

public static class LPSprites   // path constants + native size/border table, e.g. MainBoard = "boxes/Main_Board"
public static class LPKit {
  Sprite Sprite(string path); Vector2 NativeSize(string path);
  RectTransform Rect(Transform parent, string name, float x, float y, float w, float h);   // top-left px
  void Place(RectTransform rt, float x, float y, float w, float h); void PlaceCenter(RectTransform rt, float cx, float cy, float w, float h);
  Image Image(Transform parent, string name, string path, float x, float y, float w, float h, bool raycast = false);
  Image Icon(Transform parent, string name, string path, float cx, float cy, float maxW, float maxH);      // preserveAspect fit
  Image Frame(Transform parent, string name, string path, float x, float y, float w, float h, float borderPx); // Sliced, pixelsPerUnitMultiplier = nativeBorder / borderPx
  Image Solid(Transform parent, string name, Color c, float x, float y, float w, float h, int radius = 0);
  Sprite White, Rounded(int radius), Triangle, Ring, ArrowRight;   // generated once
}
public static class LPStyle {
  Color InkDark #503830, Gold #DC9A42, GoldOutline #4A2C1E, Muted #957565, Paper #F2EADA, Good #0A9A2A, Bad #DA1A12,
        Cream #F6E3C0, ButchText #E2B28A, ButchOutline #5A2A10, BarBack #2A1A0A, BarGreen #62B262, BarSalmon #E88A6A,
        Honey #D98A3A, BuildName #4A2A12, BuildPrice #7A4A22, Dim (0,0,0,0.55), DisabledTint (0.55,0.55,0.55,1);
  TMP_FontAsset Font { get; }
  TextMeshProUGUI Text(Transform parent, string name, LPText style, string text, float x, float y, float w, float h,
                       TextAlignmentOptions align = TextAlignmentOptions.Center);
  void Apply(TMP_Text t, LPText style);
}
public class LPButton : MonoBehaviour (IPointerEnter/Exit/Down/Up/ClickHandler) {
  static LPButton Create(Transform parent, string name, string spritePath, float x, float y, float w, float h, Action onClick, float sliceBorderPx = 0);
  Image Image; TextMeshProUGUI Label (null until SetLabel); Action OnClick, OnRightClick, OnDisabledClick;
  bool Interactable { get; set; }  void SetSprite(string path); void SetLabel(string text, LPText style); void Pulse(); string Tooltip;
  static bool ShiftHeld { get; }   // hover 1.06, press 0.94, release punch 1.1 -> 1 in 0.12 s (unscaled)
}
public class LPUIRoot : MonoBehaviour {
  static LPUIRoot Ensure(); static Canvas Canvas; static RectTransform Layer(LPLayer l);
  static float UIScale { get; set; }                       // 0.8..1.2, pref LP.UIScale, referenceResolution = 1920x1080 / scale
  static bool WorldToRef(Vector3 world, out Vector2 refPos);  // top-left reference px, false if behind camera
  static Vector2 ScreenToLayer(LPLayer l, Vector2 screen);
  static bool PointerOverUI { get; }
  // back stack (port of UIBack): one Esc / right-tap = one step
  static bool HandleBackInput; static void PushBack(object owner, Func<bool> close); static void RemoveBack(object owner);
  static bool Back(); static void ConsumeBackThisFrame(); static bool BackConsumedThisFrame { get; }
  // nothing on the stack + Esc -> LPUI.OpenPauseMenu()
  // outside click: on left press outside every rect -> onClose (once)
  static void RegisterOutsideClose(object owner, Func<RectTransform[]> rects, Action onClose); static void UnregisterOutsideClose(object owner);
}
public static class LPAnim { Slide(RectTransform, Vector2 to, float s, LPEase e); Fade(CanvasGroup, float to, float s); Scale(Transform, float to, float s, LPEase e);
                             Punch(Transform, float amount, float s); Shake(RectTransform, float px, float s); Stop(UnityEngine.Object) } // unscaled time, hidden runner
public class LPBar : MonoBehaviour { static LPBar Create(Transform p, string name, float x, float y, float w, float h, Color fill, Color back); float Value { get; set; } }
public static class LPConfirm { static void Show(string text, Action onYes, Action onNo = null); static bool IsOpen { get; } } // Modal layer, Standard_dark 560x240
public static class LPTooltip { static void Attach(GameObject go, Func<string> text); }
public static class LPNames {
  string ProductName(ResourceType); string ProductIcon(ResourceType); string FeedName(FeedType); string FeedIcon(FeedType);
  string BuildingName(BuildingKind); string BuildingIcon(BuildingKind); string PigClassSprite(int pigClass);
  string Money(int); string Time(float seconds); string Compact(int);
  static readonly ResourceType[] Products = { Meat, Mince, Sausage, Fillet };
}
```

Text styles (`LPStyle.Apply`): font = `LPStyle.Font`, Bold, sizes and colours:

| Style | Size | Colour | Outline |
|---|---|---|---|
| Counter | 40 | InkDark | none |
| Inventory | 38 | InkDark | none |
| PanelTitle | 38 | Gold | GoldOutline 0.18 |
| PanelNumber | 40 | Gold | GoldOutline 0.18 |
| PanelMuted | 26 | Muted | GoldOutline 0.12 |
| ButtonDark | 40 | InkDark | none |
| Paper / PaperSmall | 36 / 26 | InkDark | none |
| PaperGood / PaperBad | 36 | Good / Bad | none |
| BuildName / BuildPrice | 18 / 14 | BuildName / BuildPrice | none |
| Butch | 30 | ButchText | ButchOutline 0.15 |
| Banner | 56 | per kind | Cream 0.15 |
| Cream | 24 | Cream | #3A2014 0.2 |
| MenuTitle / MenuTitleDark | 140 / 72 | Cream / InkDark | #3A2014 0.3 / none |
| MenuButton | 44 | InkDark | none |

Font: the design uses a chunky rounded display face; the project only has LiberationSans SDF (static ASCII atlas).
`LPStyle.Font` tries `Resources.Load<TMP_FontAsset>("UI/Fonts/LPDisplay SDF")`, then `Resources.Load<Font>("UI/Fonts/LPDisplay")`
-> `TMP_FontAsset.CreateFontAsset(font)` (dynamic), else `TMP_Settings.defaultFontAsset` with Bold + faceDilate 0.15 + the outlines above.
One material instance per (outline width, outline colour, dilate) cached. Text stays ASCII ("x", "...", no "▼", no "™").

### 3.4 Contract between modules (P0: `UI2/Kit/LPContracts.cs`)

Rule: modules talk only through this file, `GameEvents` (GameTypes.cs), existing manager events, and the sim APIs listed in 3.6.
Providers are set in the implementer's `Awake` and cleared in `OnDestroy`; every call is a safe no-op when nobody provides it.

```csharp
public enum LPMood { Regular, Explaining, Approving, Annoyed, Laughing, Thinking, Cool }
public enum LPBannerKind { Neutral, Good, Bad }

public static class LPUI {
  // providers
  public static Action<string, LPBannerKind, float> BannerProvider;   // M1 LPBanner
  public static Action<string, LPMood, int> SayProvider;              // M4 LPButch (priority 0 chatter .. 3 critical)
  public static Action OpenPauseMenuProvider, OpenSettingsProvider, OpenInfoProvider;   // M1
  public static Func<bool> EndScreenShowingProvider;                  // M1
  // calls
  public static void Banner(string text, LPBannerKind kind = LPBannerKind.Neutral, float seconds = 2.2f);
  public static void Say(string text, LPMood mood = LPMood.Regular, int priority = 1);
  public static void OpenPauseMenu(); public static void OpenSettings(); public static void OpenInfo();
  public static bool EndScreenShowing { get; }
  // shared state (owner writes, everyone reads)
  public static Building OpenPanelBuilding { get; private set; }      // M3 via SetOpenPanel(b) / SetOpenPanel(null)
  public static event Action<Building> PanelOpened, PanelClosed;
  public static bool BuildMenuOpen;                                    // M3
  // tutorial / pointer targets (any module registers, M4 reads)
  public static void RegisterTarget(string id, RectTransform rt); public static void UnregisterTarget(string id);
  public static RectTransform FindTarget(string id);
}

public static class LPTargets {   // ids
  public const string Hammer = "build.hammer", PenHarvest = "panel.pen.harvest", PenBuy = "panel.pen.buy", PenGrowMax = "panel.pen.growmax",
                      Pause = "hud.pause", Play = "hud.play", Inventory = "hud.inventory";
  public static string BuildEntry(BuildingKind k);                  // "build.entry.Pen" ...
  public static string FeedBuy(FeedType f, int n);                  // "panel.feed.feed.5", "panel.feed.growmax.1"
  public static string ButcheryProduct(ResourceType p);             // "panel.butchery.Mince"
  public static string OrderAccept(int slot), OrderDecline(int slot), OrderShip(int slot);
}

public static class LPGameFlow {
  public static bool TutorialEnabled;                 // main menu (M1) sets before StartRun
  public static bool SkipMainMenuOnce;                // end screen "Try again" (M1); static survives the scene reload
  public static bool RunStarted { get; private set; }
  public static string EndReason;                     // "broke" / "promoted" (M4 sets before GameOver / Promoted)
  public static event Action<bool> RunStartRequested; // M4 RunFlow
  public static void StartRun(bool tutorial);
  public static void ReloadScene(bool skipMenu);      // port of the old PauseMenuUI.Restart (editor path included)
  public static void QuitGame();
}

public static class LPGameEvents {                    // Raise* methods, events listened to by M1 / M4
  event Action<Order, int> OrderShipped;   event Action<Order> OrderExpired;          // M2 raises
  event Action<Pen, int> GrowMaxDosed;     event Action<FeedType, int, int> FeedBought; // M3 raises
  event Action<ResourceType> ProductMade;  event Action<Pen> PenOverCapacity;  event Action OutOfFeed;  // M3 raises
}

public interface ILPCrisisPresenter { bool IsOpen { get; } CrisisInfo Current { get; } void EnsureShown(CrisisInfo i);
                                      void Withdraw(CrisisInfo i); void ReportOutcome(CrisisInfo i, string outcome); void NotifyResolved(CrisisInfo i, int index); }
public static class LPCrisis {        // drop-in for the old CrisisUI statics used by PenCrises / InputGate / CameraRig
  public static ILPCrisisPresenter Presenter;                          // M4 LPCrisisPrompt
  public static Func<CrisisInfo, float> TimeRemainingProvider; public static Func<CrisisInfo, int> DefaultOptionProvider; // PenCrises sets
  public static bool Exists, IsOpen; public static CrisisInfo Current;
  public static void EnsureShown(CrisisInfo i), Withdraw(CrisisInfo i), ReportOutcome(CrisisInfo i, string s), NotifyResolved(CrisisInfo i, int idx);
}
```

Banner ownership (who calls `LPUI.Banner`): M1 money shortfall, run-end titles; M2 shipped / missed; M3 "NO GROWMAX", "OUT OF FEED",
"A LONG PIG DIED" (`GameEvents.PigDied`, merged within 3 s -> "3 LONG PIGS DIED"), demolish refused reason; M4 targets raised, time left,
broke. Butch (`LPUI.Say`) is only for "something new" (first time per run) and the tutorial; M4 owns the trigger list in `LPButchLines`.

### 3.5 Module entry points (stubs created by P0, filled by the owner)

`GameBootstrap` creates one GameObject per module installer after the managers: `LPHud` (M1), `LPOrderBoard` (M2), `LPBuildUI` (M3),
`LPButch` (M4), plus `RunFlow` and `BrokeRule` (M4, Corporate). Each is a `MonoBehaviour` that builds its UI in `Awake` into
`LPUIRoot.Layer(...)` and must tolerate missing managers (null checks, no exceptions). P0 writes them as empty classes so the bootstrap
compiles; owners replace the file content.

### 3.6 Cross-module invariants (do not break in P1)

| Provider | Members others rely on |
|---|---|
| M2 OrderManager / Order | `Instance, Orders, Changed, OrderArrived, OrderAccepted, OrderFulfilled, OrderFailed, CanShip, TryShip, ShipAllReady, SetSlotCount, OffersHeld, SpotPricePerUnit, OpenDemand, AcceptingOrders`; `Order.Lines, State, TimeLeft, Mandatory, Reward, Id` |
| M3 Butcher | `ActiveButchers, Load, IsProcessing, UnassignedCount, HasAnyStation, MinSlaughterWeightKg` |
| M3 ProcessingPlant | `All, AnyExists, IsBatchRunning` |
| M3 Pen / PenSimulation / PenPanelUI | `Pen.All, Pigs, AliveCount, Capacity, TryAddPig, CreatePig, OwnerBuilding, HasOutputBelt`; `PenPanelUI.Instance, SendAllReady, ReadyCount` |
| M3 FeedStore | `Primary, PurchaseAttempted` |
| M4 RunTracker / ActManager | `RunTracker.Instance, BuildSummary(), ManagerNumber, PersistentManagerNumber`; `ActManager.Instance, ElapsedSeconds, TotalRunSeconds, IsRunning, StartRun()` |
| M1 | `InputGate.MenuOpen` written only by M1 menus; `LPSpeedControl.IsPlayerPaused` |

Removing a public member is allowed only when `grep` shows no user outside your files; otherwise mark it `[Obsolete]` and leave it for P2.

### 3.7 Foundation as built (P0 Kit, 2026-12-17) - binding for P1

Files: `Editor/LPSpriteImporter.cs`; `UI2/Kit/` `LPKit, LPSprites, LPStyle, LPButton, LPUIRoot, LPAnim, LPAnimRunner, LPBar, LPConfirm,
LPConfirmView, LPTooltip, LPTooltipSource, LPTooltipView, LPNames, LPContracts`. **[changed]** MonoBehaviours got their own files
(`LPAnimRunner`, `LPConfirmView`, `LPTooltipSource`, `LPTooltipView`). Compile check `UI10F`: 0 errors (importer compiled separately: clean).
NOT done by the foundation pass (still P0 cut-over / integrator): module stubs, deletion list 5.1, rewiring 5.2 (incl. `InputGate` +
`LPConfirm.IsOpen`, `CameraRig`, `PenCrises` -> `LPCrisis`), `GameKeys`, bootstrap 5.3 (`LPUIRoot.Ensure()`, `HandleBackInput = true`).

Coordinates **[changed / clarified]**: every rect function takes an optional `LPAnchor anchor = LPAnchor.TopLeft`
(`TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight`). Numbers are ALWAYS the design px of this plan
(origin top-left of the parent, y down); the anchor only chooses which edge the element sticks to when the canvas is not 1920x1080
(wider screens, UI scale != 100 %). For a parent that is an LPUIRoot layer the parent size is the 1920x1080 design frame; for any other
parent it is the parent's rect size (so children of a clipboard / panel use coordinates relative to that rect's top-left).
Use: top board, hammer + build list `TopLeft`; products board + clipboards `TopRight`; Butch portrait / box / crisis buttons
`BottomRight`; panel, banner, menus, confirm `Center`; menu backgrounds `LPKit.Stretched` / `LPKit.Fill`.
`Place` sets pivot top-left; `PlaceCenter`, `Icon` and `LPButton.Create` set pivot centre (scale animations).

```csharp
// LPKit (additions marked +)
Sprite Sprite(string path); Vector2 NativeSize(string path);
+ Vector2 Fit(string path, float maxW, float maxH); + float WidthForHeight(string path, float h);
RectTransform Rect(Transform parent, string name, float x, float y, float w, float h, LPAnchor a = TopLeft);
+ RectTransform Stretched(Transform parent, string name, float inset = 0); + void Stretch(RectTransform rt, float inset = 0);
void Place(rt, x, y, w, h, a = TopLeft); void PlaceCenter(rt, cx, cy, w, h, a = TopLeft);
+ Vector2 AnchoredFor(RectTransform rt, float x, float y);   // anchoredPosition for LPAnim.Slide (pivot point in design px)
+ Vector2 ParentDesignSize(Transform parent); + Vector2 AnchorPoint(LPAnchor a);
Image Image(parent, name, path, x, y, w, h, bool raycast = false, a = TopLeft);
Image Icon(parent, name, path, cx, cy, maxW, maxH, a = TopLeft);           // rect = fitted art size
+ void SetIcon(Image img, string path, float maxW, float maxH);           // swap + refit around the centre
Image Frame(parent, name, path, x, y, w, h, float borderPx, bool raycast = false, a = TopLeft);
+ void ApplyFrame(Image img, string path, float borderPx);
Image Solid(parent, name, Color c, x, y, w, h, int radius = 0, a = TopLeft); + void SetSolid(Image, Color, int radius);
+ Image Fill(Transform parent, string name, Color c, bool raycast);     // full-parent dim / click blocker
+ CanvasGroup Group(GameObject go); + void SetVisible(CanvasGroup g, bool visible); + void Clear(Transform t);
Sprite White, Rounded(int radius), Triangle /*points DOWN*/, Ring, ArrowRight;   const DesignWidth 1920, DesignHeight 1080

// LPSprites: path constants (MainBoard, ProductsBoard, Clipboard, InteractionBox, InteractionArrow, ButchBox, FrameHoney, FrameDark,
// FrameStretchedHoney, BtnPause/Play/Settings/Info/AcceptShip/ShipGrey/Decline/Alert/BuildHammer, FramedPause/Play/Play2x/Play3x/
// Settings/Info/BuildMenu, BuildingPen/Harvestry/Butchery/Conveyor/Dispatchery, Coin, Feed, GrowMax, FreshCut, Mince, Sausage, Steak,
// Tranquilizer, PigStarved/Lightweight/Midweight/Fat/IllInjured, MenuWood/Paper/PaperOnBoard/Bolts), string Butch(LPMood),
// bool TryGet(path, out Info{W,H,Border}), Vector4 Border(path), AllPaths.

// LPStyle (additions +)
TextMeshProUGUI Text(parent, name, LPText style, string text, x, y, w, h, TextAlignmentOptions align = Center,
                     + bool wrap = false, + float size = 0 /*0 = style size*/, + LPAnchor a = TopLeft);
void Apply(TMP_Text t, LPText style, + float size = 0);     // bold, auto-size down to 60 % of the size (never spills)
+ float Size(LPText); + Color ColorOf(LPText); + Color BannerColor(LPBannerKind); + Color Hex(int rgb, float a = 1);
+ Material MaterialFor(TMP_FontAsset f, float outline, Color outlineColor, float dilate);
+ colours CreamOutline #3A2014, PointerRing #F2C38B (others as 3.3)

// LPButton (additions +)
static LPButton Create(parent, name, spritePath, x, y, w, h, Action onClick, float sliceBorderPx = 0, + LPAnchor a = TopLeft);
Image Image; TextMeshProUGUI Label; + RectTransform Rect; Action OnClick, OnRightClick, OnDisabledClick;
bool Interactable; string Tooltip; static bool ShiftHeld; void Pulse();
void SetSprite(string path, + float newSliceBorderPx = -1 /*keep*/);
TextMeshProUGUI SetLabel(string text, LPText style, + float size = 0, + float inset = 8);
+ Color Tint { get; set; }        // base tint (pause "pressed look" 0.85 grey); disabled multiplies DisabledTint
+ float BaseScale { get; set; }   // resting scale (pressed pause 0.94, selected build entry 1.08)
// The button animates its own localScale: never LPAnim.Scale/Punch the button transform itself (animate a parent).

// LPUIRoot (additions +)  - canvas "LPCanvas" sortingOrder 100, layer canvases 100 + 10 x index (World 100 ... Top 180)
static LPUIRoot Ensure(); static Canvas Canvas; static RectTransform Layer(LPLayer l); + static RectTransform RootRect;
+ static int SortOrder(LPLayer l); + static bool LayerRaycasts(LPLayer l) /*World, Top: no raycaster*/; + static bool Exists;
+ static bool IsDesignFrame(Transform t); + static void EnsureEventSystem();
static float UIScale { get; set; }   // 0.8..1.2, pref "LP.UIScale", applied live
+ static float ScaleFactor; + static Vector2 CanvasSize;
static bool WorldToRef(Vector3 world, out Vector2 refPos);   // canvas units, top-left origin -> place TopLeft-anchored on any layer
+ static Vector2 ScreenToRef(Vector2 screen); + static Vector2 RefToScreen(Vector2 refPos);
static Vector2 ScreenToLayer(LPLayer l, Vector2 screen); + static Vector2 PointerScreen;
static bool PointerOverUI; + static bool TryGetLayerAt(Vector2 screen, out LPLayer layer); + static bool Contains(RectTransform, Vector2 screen);
static bool HandleBackInput; static void PushBack(object owner, Func<bool> close); + PushBack(object owner, Action close);
static void RemoveBack(object owner); + static bool BackContains(object owner); + static int BackCount;
static bool Back(); static void ConsumeBackThisFrame(); static bool BackConsumedThisFrame; + static void ClaimRightTap();
+ static void AddBackBlocker(object owner, Func<bool> isBlocking); + static void RemoveBackBlocker(object owner);
static void RegisterOutsideClose(object owner, Func<RectTransform[]> rects, Action onClose); static void UnregisterOutsideClose(object owner);
```

Behaviour notes (as built):
- Back stack: the entry is removed BEFORE its close runs (an owner that stays open must push again). Esc with nothing to close ->
  `LPUI.OpenPauseMenu()`. Esc / right-tap do nothing while `BackConsumedThisFrame`, `LPCrisis.IsOpen`, `LPUI.EndScreenShowing` or a
  back blocker returns true (**[added]** `AddBackBlocker`: the main menu registers one so Esc does not open the pause menu over it).
  Right-tap = press + release within 6 px, not claimed by an `LPButton` with `OnRightClick`.
- Outside close runs every frame (independent of HandleBackInput) on left press (mouse or touch); ignored while a crisis prompt is open,
  for presses on UI of the `Butch` layer or above (Butch box, menus, confirm - so the tutorial's "click Butch" never closes a panel),
  and in the frame of registration. Inactive rects count as outside.
- Tooltips: `LPTooltipView` lives on the LPCanvas object and draws on `Top`.

```csharp
public enum LPEase { Linear, InQuad, OutQuad, InOutQuad, OutCubic, OutBack, InBack }
public static class LPAnim {   // unscaled, works while paused; same-kind tween on the same target replaces the old one
  void Slide(RectTransform rt, Vector2 toAnchored, float s, LPEase e = OutQuad, Action done = null);
  void Fade(CanvasGroup g, float to, float s, Action done = null, LPEase e = Linear);
  void Scale(Transform t, float to, float s, LPEase e = OutQuad, Action done = null);
  void Punch(Transform t, float amount /*1.15 = +15 %*/, float s, Action done = null);
  void Shake(RectTransform rt, float px, float s, Action done = null);
  void Value(Object owner, float from, float to, float s, Action<float> apply, LPEase e = OutQuad, Action done = null);
  void Delay(Object owner /*may be null*/, float s, Action done);
  void Stop(Object target, bool complete = false); bool IsRunning(Object target); void StopAll(); float Evaluate(LPEase e, float p);
}
public class LPBar { static LPBar Create(p, name, x, y, w, h, Color fill, Color back, int radius = -1 /*h/2*/, LPAnchor a = TopLeft);
                     float Value; Image Back, Fill; RectTransform Rect; void SetColors(Color fill, Color back); }
public static class LPConfirm { void Show(string text, Action onYes, Action onNo = null, string yesLabel = "Yes", string noLabel = "No");
                                bool IsOpen; void Cancel(); }   // Modal layer, Esc / right-tap = No, Enter = Yes, does not pause
public static class LPTooltip { LPTooltipSource Attach(GameObject go, Func<string> text); LPTooltipSource Attach(GameObject go, string text);
                                void HideNow(); const Delay 0.4, MaxWidth 420 }
public static class LPNames {   // as 3.3 plus:
  ResourceType[] Products /*FreshCut, Mince, Sausage, Steak*/, ProcessedProducts /*Mince, Sausage, Steak*/; BuildingKind[] BuildOrder;
  string ProductKey(ResourceType) /*"FreshCut"...*/; string BuildingKey(BuildingKind) /*"Harvestry", "FeedStore"...*/;
  ResourceType FeedResource(FeedType); string PigClassName(int); const int PigClassCount = 5; string LongPigs(int n);
  string MoneyDelta(int); // Money "$1,200", Time "2:48" (rounded up), Compact "1200" / "12.3k" / "123k" / "1.2M"
}
```

Contract (`LPContracts.cs`) as built, additions to 3.4:
- `LPUI.SetOpenPanel(Building b)` (M3 only; raises `PanelClosed(old)` then `PanelOpened(new)`); `LPUI.Banner/Say` log to the console when
  no provider exists; all provider calls are exception-isolated.
- `LPUI.FindTarget` returns null for destroyed or inactive targets. `LPTargets.DemolishTab = "panel.demolish"` **[added]**.
  `BuildEntry` ids use `LPNames.BuildingKey` ("build.entry.Harvestry", "build.entry.FeedStore"); `ButcheryProduct` uses
  `LPNames.ProductKey` ("panel.butchery.Steak" for Fillet).
- `LPGameFlow.ReasonBroke = "broke"`, `ReasonPromoted = "promoted"`; `StartRun` works once per scene load; `ReloadScene` also resets
  `RunStarted`, `EndReason`, `InputGate.MenuOpen`, pause, speed 1 and stops all LPAnim tweens.
- `LPCrisis`: `Exists / IsOpen / Current` are properties derived from `Presenter` (a destroyed / disabled presenter counts as none);
  **[added]** `float TimeRemaining(CrisisInfo)` (-1 unknown), `int DefaultOption(CrisisInfo)` (-1 none) for the prompt, and
  `event Action<CrisisInfo, int> Resolved` (raised by `NotifyResolved`).
- **[added]** `LPEvents.Safe(Action)` / `LPEvents.Each(multicast, call)`: exception isolation helpers used by the contract.
- Static events survive scene reloads: every subscriber unsubscribes in `OnDestroy`.

Sprite import: as 3.2 plus menu item "Long Pigs/UI/Reimport UI sprites" (forces a recursive reimport of `Assets/Resources/UI`).
`LPKit.Sprite` also rebuilds a bordered sprite when a frame PNG was imported as a sprite WITHOUT borders.

---------------------------------------------------------------------------------------------------------------------------

## 4. Module split (P1, four parallel builders)

### P0 Foundation (before P1) - files

Create: `Editor/LPSpriteImporter.cs`; `UI2/Kit/{LPKit, LPSprites, LPStyle, LPButton, LPUIRoot, LPAnim, LPBar, LPConfirm, LPTooltip,
LPNames, LPContracts}.cs`; stubs `UI2/Hud/LPHud.cs`, `UI2/Orders/LPOrderBoard.cs`, `UI2/Build/LPBuildUI.cs`, `UI2/Butch/LPButch.cs`,
`Corporate/RunFlow.cs`, `Corporate/BrokeRule.cs`; `Core/BuildingInfo.cs` (git mv of `UI/Inspectors/InspectorModel.cs`: keep
`BuildingKind, BuildingRef, InspectorNames, BeltRun, FeedStats`; delete `BuildingState, BuildingStatus, InspectorNames.Icon/ProductIcon`;
`InspectorNames.Of/Short/Feed` return the new names via LPNames, `ButcherWord` = "Harvestry").
Move: `UI/PenPanelUI.cs` -> `Pen/PenPanelUI.cs` (git mv with meta).
Sim stubs (owners implement later): `Order.Lines` + `OrderLine`; `OrderManager.CanShip/TryShip/ShipAllReady/SetSlotCount/OffersHeld`
(simple working versions on line 0 are fine).
Edit: everything in section 5.2, `Core/GameKeys.cs` (2.12 + rule book 5.4), delete list 5.1, bootstrap 5.3.
Done when: compile "0 Fehler", `grep` for every deleted class name returns nothing, game would boot to an empty main-menu-less HUD
(stubs) without exceptions.

### M1 HUD + menus

- Create: `UI2/Hud/LPHud.cs` (replace stub; installer, registers providers), `LPTopBoard.cs`, `LPSpeedControl.cs` (pause / speed logic +
  Space / F1-F3 / Tab / H keys, `PauseService` owner "Player pause", `static int Speed`, `static bool IsPlayerPaused`, `event Changed`),
  `LPInventoryBoard.cs`, `LPBanner.cs`, `LPMainMenu.cs`, `LPPauseMenu.cs`, `LPSettingsMenu.cs`, `LPInfoOverlay.cs`, `LPEndScreen.cs`.
- Edit existing: none (GameKeys was done in P0; read `GameKeys.All` / `RuleBookText()`).
- Behaviour: 1.2, 1.3, 1.8, 1.9. Main menu shown on boot unless `LPGameFlow.SkipMainMenuOnce` (then reset it and call
  `LPGameFlow.StartRun(false)` at once). "NEW GAME" -> `LPGameFlow.StartRun(LPGameFlow.TutorialEnabled)`. Every menu: `InputGate.MenuOpen`
  counter, `PauseService.Acquire(this, "<name>", () => visible)`, `LPUIRoot.PushBack`. End screen: listens to `GameEvents.GameOver/Promoted`,
  banner "FIRED!" (Bad) / "PROMOTED!" (Good) first, end screen 1.5 s later; "TRY AGAIN" = `ReloadScene(skipMenu: true)`, "MAIN MENU" =
  `ReloadScene(false)`.
- Must NOT touch: anything outside `UI2/Hud/`; Kit files; GameBootstrap.

### M2 Orders

- Create: `UI2/Orders/LPOrderBoard.cs` (replace stub; slot assignment, registers `LPTargets.OrderAccept/Decline/Ship(slot)`, V key),
  `UI2/Orders/LPClipboard.cs` (view, 1.4).
- Edit existing: `Orders/Order.cs`, `Orders/OrderManager.cs` (2.7). Remove decline quota, auto-accept, strike notices, act notice,
  partial delivery, debug keys may stay. Banners for shipped / missed. `Order.ProductName` -> LPNames.
- Must NOT touch: ShippingDock (M3 calls your API), RunTracker (M4 counts `GameEvents.OrderMissed`), Kit, GameBootstrap.

### M3 Build menu, building panels, building mechanics

- Create: `UI2/Build/LPBuildUI.cs` (replace stub; installer), `LPHammerMenu.cs`, `LPBuildEntry.cs`, `LPPanelHost.cs` (selection -> panel,
  camera jump, arrow, outline, close rules, demolish tab + Delete key + LPConfirm, F key, `LPUI.SetOpenPanel`), `LPBuildingPanel.cs`
  (abstract: `Build(RectTransform content)`, `Bind(Building)`, `Tick()`, `Unbind()`, `HandleKeys(Keyboard)`), `LPPenPanel.cs`,
  `LPFeedStorePanel.cs`, `LPButcheryPanel.cs`, `LPHarvestryPanel.cs`, `LPDispatcheryPanel.cs`, `LPConveyorPanel.cs`.
- Edit existing: `Buildings/Butcher.cs` (2.3), `Buildings/ProcessingPlant.cs` (2.5), `Buildings/FeedStore.cs` (2.4), `Pen/Pen.cs`,
  `Pen/PenSimulation.cs`, `Pen/PenPanelUI.cs` (2.2), `Automation/ShippingDock.cs` (2.6), `Automation/ConveyorBelt.cs` (status / block
  texts: no "collect", new names), `Automation/BuildingSystem.Belts.cs` (belt drag hint texts and refusal rules: only Pen OUT -> Harvestry IN;
  Butchery, Feed Store, Dispatchery "take no conveyors"), `Automation/BeltPortMarkers.cs` (canOut = Pen, canIn = Harvestry),
  `Manager/ResourceManager.cs` (start stock 2.4, `EconomyBalance` keeps the starter constants), `Core/BuildingInfo.cs` (names only if needed).
- Must NOT touch: BuildingSystem.cs, BuildingSelection.cs (use `Select / ClearSelection / TryDemolish / GetRefund / GetDemolishBlocker /
  SelectionChanged`), CameraRig, SelectionOutline (call `Show / Clear / Tick` only), PenCrises (M4), Orders/* (M2), Kit, GameBootstrap.

### M4 Butch, tutorial, run end

- Create: `UI2/Butch/LPButch.cs` (replace stub; dialogue 1.7, `SayProvider`, queue, sticky lines for the tutorial:
  `ShowSticky(string, LPMood)`, `ClearSticky()`, `event Action LineAdvanced`), `LPButchLines.cs` (texts + first-time triggers:
  first order offered, first long pig died, first GrowMax dose, first pen over capacity, first out of feed, act changes, review notice,
  money low warning, run end), `LPCrisisPrompt.cs` (`ILPCrisisPresenter`, 2.11), `LPTutorialPointer.cs` (1.10),
  `Corporate/RunFlow.cs` (replace stub; 2.9), `Corporate/BrokeRule.cs` (replace stub; 2.8).
- Edit existing: `Corporate/TutorialDirector.cs` (rewrite, 2.10), `Corporate/RunTracker.cs`, `Corporate/ActManager.cs` (2.8, 2.9),
  `Pen/PenCrises.cs` (Butch wording; facade calls already renamed by P0).
- Must NOT touch: Orders/* (use the API), Buildings/*, Pen.cs / PenSimulation.cs, Kit, GameBootstrap.

### File ownership summary (P1)

| File / folder | Owner |
|---|---|
| `UI2/Kit/*`, `Editor/*`, `Bootstrap/GameBootstrap.cs`, `Core/GameKeys.cs`, `Core/InputGate.cs`, `Bootstrap/CameraRig.cs`, `BuildingSystem.cs`, `BuildingSelection.cs`, `Core/PlacementUndo.cs`, `UI/SelectionOutline.cs`, `GameTypes.cs` | P0 / P2 only (frozen in P1) |
| `UI2/Hud/*` | M1 |
| `UI2/Orders/*`, `Orders/*` | M2 |
| `UI2/Build/*`, `Buildings/*`, `Pen/Pen.cs`, `Pen/PenSimulation.cs`, `Pen/PenPanelUI.cs`, `Automation/*`, `Manager/ResourceManager.cs`, `Core/BuildingInfo.cs` | M3 |
| `UI2/Butch/*`, `Corporate/*`, `Pen/PenCrises.cs` | M4 |
| everything else (`Pen/LongPigView.cs`, `PenVisuals.cs`, `LongPigNames.cs`, `Camera/*`, `Core/PauseWatchdog.cs`, `Bootstrap/PlaceholderArt.cs`, `Building*.cs`) | nobody |

A builder who needs something in a frozen file writes it down in its final report; P2 does it.

---------------------------------------------------------------------------------------------------------------------------

## 5. Integration: old UI removal, bootstrap, every reference (done in P0, verified in P2)

### 5.1 Delete (`.cs` + `.cs.meta`; none of them is referenced by a scene, prefab or asset - checked by GUID)

`UI/AlertFeedUI.cs` (also defines `HudLayout`, `FeedSlot`), `UI/BuildMenuUI.cs`, `UI/CrisisUI.cs`, `UI/EndScreenUI.cs`, `UI/GameSpeedUI.cs`,
`UI/HelpOverlayUI.cs`, `UI/InspectorUI.cs` (`InspectorView`), `UI/MarblesLines.cs`, `UI/MarblesUI.cs`, `UI/OrderUI.cs`, `UI/PauseMenuUI.cs`,
`UI/UITheme.cs` (`UITheme, UIColor, UIIcon, UIStatus, UIButtonStyle, UIPanelStyle, UILayer, UIHeader, UIThemedImage, UIPointerRelay,
UIButton, UIToggle, UISegmented, UIProgressBar, UIChip, UIStepper, UITooltip, UIBack, UIRoot, UITooltips`),
`UI/Inspectors/BeltInspector.cs`, `BuildingBadges.cs`, `ButcherInspector.cs`, `DockInspector.cs`, `FeedStoreInspector.cs`, `PenInspector.cs`,
`PlantInspector.cs`, `Buildings/FeedStoreUI.cs`, `Buildings/FeedStandingOrder.cs`, `Debug/AutoPlayBot.cs` (debug bot built on the old
UI and old mechanics; rebuild later if wanted). `UI/Inspectors/InspectorModel.cs` is MOVED to `Core/BuildingInfo.cs` (5.0 P0).
`Corporate/ActManager.cs` keeps its self-contained `CorporateHud` until M4 removes it (the bootstrap disables it by JSON).

Shrink to inert shells (they are attached to the scene's GameUI object, so the script GUID must stay):
- `UI/ResourceUI.cs`: keep `[SerializeField] TMP_Text moneyText, goodsText`; `Awake` destroys both text objects and `Destroy(this)`.
- `UI/BuildingSelectionUI.cs`: keep the five serialized fields; `Awake` hides `panel` and `Destroy(this)`.

### 5.2 References to rewrite (file:line in the current code)

| File:line | Now | Replace with |
|---|---|---|
| `BuildingSelection.cs:45` | `InspectorUI.Ensure()` | delete |
| `BuildingSelection.cs:100` | `InspectorUI.Instance.Frame()` on double-click | delete (the panel focuses itself) |
| `BuildingSelection.cs:194` | `InspectorNames.Of` | unchanged (moved class) |
| `BuildingSelection.cs:213` | `InspectorUI.Log(message, warning)` | `LPUI.Banner(message.ToUpperInvariant() short form, warning ? Bad : Neutral)`; texts 133 "Send them to the Harvestry first." |
| `BuildingSystem.cs:305, 308` | `UIBack.ConsumeThisFrame()` | `LPUIRoot.ConsumeBackThisFrame()` |
| `BuildingSystem.cs:424` | `InspectorNames.Of` | unchanged |
| `Automation/BuildingSystem.Belts.cs:341-401` | `BuildingRef, BuildingKind, BeltRun, InspectorNames` | unchanged (moved); `UITheme.Info/Brand/Warn/TextDim/Bad` -> `LPStyle` colours |
| `Automation/BeltPortMarkers.cs:59` | `InspectorUI.Instance ... ui.Current` | `LPUI.OpenPanelBuilding` |
| `Automation/BeltPortMarkers.cs:80, 87, 101, 108, 110` | `UITheme.Brand / Info` | `LPStyle.Honey` / `LPStyle.Cream` |
| `Automation/BeltPortMarkers.cs:127` | `UIRoot.Layer(UILayer.WorldMarkers)` | `LPUIRoot.Layer(LPLayer.World)` |
| `Automation/BeltPortMarkers.cs:133` | `UITheme.Icon(layer, UIIcon.ArrowRight, ...)` | `LPKit.Image` with `LPKit.ArrowRight` sprite |
| `Automation/BeltPortMarkers.cs:142` | `UIRoot.ScreenToLayer(UILayer.WorldMarkers, s0)` | `LPUIRoot.ScreenToLayer(LPLayer.World, s0)` |
| `Automation/ConveyorBelt.cs:394-395` | `GameKeys.Name(GameKeys.Action.CollectAll)` in block texts | plain text without the key ("Harvestry line is full") |
| `Automation/ShippingDock.cs:396` | `kb[GameKeys.LineToggle]` | delete the key handling |
| `Buildings/ProcessingPlant.cs:737-739` | `GameKeys.NextProduct / PrevProduct / LineToggle` | delete the key handling |
| `Buildings/FeedStore.cs:135` | `IsOpen => FeedStoreUI.Current == this` | `=> false` |
| `Buildings/FeedStore.cs:165, 177, 263, 265, 294` | `FeedStoreUI.Hide/Show` | delete |
| `Buildings/FeedStore.cs:208` | `FeedStandingOrder.Tick(...)` | delete |
| `Core/InputGate.cs:31` | `ModalOpen => BlockingModalOpen \|\| FeedStoreUI.Current != null` | `=> BlockingModalOpen` |
| `Core/InputGate.cs:54, 58` | `CrisisUI.IsOpen`, `!CrisisUI.Exists` | `LPCrisis.IsOpen`, `!LPCrisis.Exists` |
| `Core/InputGate.cs:59-60` | `EndScreenUI.Instance.IsShowing` | `LPUI.EndScreenShowing`; also `LPConfirm.IsOpen` blocks |
| `Bootstrap/CameraRig.cs:463-465` | `EndScreenUI.Instance`, `CrisisUI.IsOpen` | `LPUI.EndScreenShowing`, `LPCrisis.IsOpen` (same logic) |
| `Core/PlacementUndo.cs:95, 98, 137` | `InspectorUI.Log(..., true)` | `LPUI.Banner(..., Bad)` (short texts) |
| `Core/PlacementUndo.cs:134` | `UITheme.Money` | `LPNames.Money` |
| `Core/PlacementUndo.cs:135` | `AlertFeedUI.Post(text, ...)` | `LPUI.Banner(text, Neutral)` |
| `Pen/PenSimulation.cs:334-343` | `MarblesUI.Instance.Say(..., MarblesPriority.Important)` | `LPUI.Say(text, LPMood.Thinking, 2)` (M3 later removes the feed switch) |
| `Pen/PenCrises.cs:265, 266, 270, 365, 893, 915, 919, 922, 929` (+ text 619) | `CrisisUI.*` | `LPCrisis.*` (same member names) |
| `Pen/PenPanelUI.cs:66` (after move) | `InspectorUI.Ensure()` | delete |
| `Pen/PenPanelUI.cs:81-82` | `IsShowing` via InspectorUI | `LPUI.OpenPanelBuilding != null && it has a Pen` |
| `Pen/PenPanelUI.cs:87` | `RightReservedWidth` (InspectorUI.Width) | delete property |
| `Pen/PenPanelUI.cs:142` | `UITheme.Money`, `InspectorNames.Unit` | `LPNames.Money`, "long pig" |
| `UI/SelectionOutline.cs:83` | `GetComponentInParent<BuildingBadges>()` | delete the line |
| `Corporate/TutorialDirector.cs` 62 80 81 82 83 118 124 127 323 325 329 408 813 995 996 1081 1103 1168 1176 1178 1219 1220 1223 1231 1239 1249 1251 1252 1255 1265 1291 1310 1314 1321 1322 1353 (UITheme, MarblesUI, PenPanelUI, UIRoot, GameKeys old actions) | whole file | P0 replaces it with a compile-safe stub keeping `Instance, IsRunning, CanSkip, SkipTutorial(), ResetSeen(), Finished, StepCompleted, PrefsSeenKey`; M4 writes the real one |
| `Corporate/ActManager.cs:476-478`, `Corporate/RunTracker.cs:219-220` | `CorporateHud` fallback HUD | P0: bootstrap passes `{"autoCreateHud":false}`; M4 deletes the code |
| `Buildings/Butcher.cs:631`, `Core/GameKeys.cs:243` | comments only | update wording |

`Bootstrap/GameBootstrap.cs` references (all rewritten by 5.3): 126 (FeedStandingOrder), 154 (HudLayout), 199 (BuildMenuUI.Hints),
241-242 (BuildingSelectionUI canvas lookup), 321-337 (UIRoot, ResourceUI, UITheme labels), 346 (ResourceUI), 380-394 (UITheme notes),
436 (AlertFeedUI.Post), 470-477 (labels, CrisisUI, EndScreenUI, PenPanelUI), 507-556 (UIRoot, GameSpeedUI, OrderUI, AlertFeedUI,
InspectorUI, cost label via UITheme, MarblesUI), 585-587 (BuildMenuUI.Hints), 990-995 (BuildMenuUI), 1089-1090 (UITheme.Font, SizeMin).

### 5.3 What `GameBootstrap` creates instead (P0 writes, P2 checks)

Awake steps: scene references (keep EventSystem creation; drop the HUD-canvas lookup through BuildingSelectionUI) -> placeholder art ->
floor -> **UI root** (`LPUIRoot.Ensure()`, destroy legacy `MoneyText` / `GoodsText` by name) -> **managers**:
`Ensure<ActManager>("ActManager", "{\"autoStart\":false,\"autoCreateHud\":false}")`, `Ensure<RunTracker>("RunTracker", "{\"autoCreateHud\":false}")`,
`Ensure<OrderManager>`, `Ensure<PenPanelUI>` (logic), `Ensure<RunFlow>`, `Ensure<BrokeRule>` -> **UI modules**: `LPUIRoot.HandleBackInput = true`,
`new GameObject("LP HUD").AddComponent<LPHud>()`, `LPOrderBoard`, `LPBuildUI`, `LPButch`; placement cost label = `LPStyle.Text(LPUIRoot.Layer(LPLayer.Top),
"PlacementCost", LPText.Cream, ...)` assigned to `buildingSystem.CostLabel` (pivot top-left, 320x60, no wrap) -> catalog (names 2.1; delete the
`BuildMenuUI.Hints` lines 585-589 and OnDestroy 199) -> **starter farm**: `LongPigNames.ResetRun()` only, no buildings, `FarmCenter` = grid centre,
`StarterPen/Butcher/FeedStore/Belt` stay null -> camera (`SetHome(grid centre, 16)`) -> tutorial `Ensure` (remove `SetNoteLayout`) -> debug keys.
Remove: `notes`, `LayoutNotes`, `AddNote`, `StripTags`, `LateUpdate`, `TopBar`, `TopBarHeight`, `PanelTop`, `OrderBoardWidth`, `ScreenMargin`,
`actLabel/timeLabel/strikesLabel/memoLabel/greetingLabel`, `NewText`, `NewRect`, `NewStretchRect`, `PlaceTopLeft`, `RemoveLegacyResourceUi`
(only the name-based text removal survives). Update the class doc comment.

### 5.4 New rule book (P0 writes into `GameKeys.RuleBook`, no OrderManager lookups)

1. Accept an order on its clipboard, make the goods, and press the check to ship it. You are paid when it ships.
2. An accepted order that runs out of time is lost and costs a penalty.
3. Long pigs eat Feed from your stock. Buy Feed and GrowMax at the Feed Store; GrowMax makes them grow faster, at a price.
4. Pen -> Harvestry makes Fresh Cut. The Butchery turns Fresh Cut into Mince, Sausage and Steak.
5. A Dispatchery ships ready orders by itself and buys your surplus at half price.
6. Every few minutes Corporate raises the targets: bigger orders, less pay per piece.
7. Run out of money with nothing left to sell, and you are fired. Make it to 20:00, and you are promoted.
`GameKeys.RulesLine` = "Broke = fired  -  survive 20:00 = promoted".

### 5.5 P2 integration checklist

1. `grep -rnE` for every class in 5.1 and for `CorporateHud|SetHudLabels|StrikeLimit|DeclineQuota|DeliverFrom|TryDeliver|PlantProduct\.Auto|FollowOrders|LineOn|Collect\(`
   -> remove leftovers and `[Obsolete]` shims that have no users.
2. Player-facing string audit (exclude comments / Tooltip attributes):
   `grep -rnE '"[^"]*(Q[123]\b|[Qq]uarter|Spring Harvest|Growth Phase|Maximum Yield|Marbles|Processing Plant|Shipping Dock|Fresh Cuts|Fillet|Filler|Harvest Blend|strike|breach|Butcher\b)'`
   must return only comments, enum names and debug logs.
3. Apply builders' notes for frozen files; check bootstrap order (managers before UI modules; `RunFlow` before `LPHud` shows the menu).
4. Compile check `p2` -> 0 errors. Check `Editor/LPSpriteImporter.cs` by reading (not compiled by the check).
5. Hand-off notes for the human playtest (they run Unity, not us): reimport `Assets/Resources/UI` once; boot -> main menu; tutorial 0-7;
   non-tutorial start; 1x/2x/3x/pause sprites; build list prices; each panel + arrow + camera move + close-on-click-elsewhere; Butchery queue;
   GrowMax dose; Feed 1/5/10; clipboard ready colours / grey ship / ship; Dispatchery auto-ship and sell; crisis via Butch; broke -> FIRED;
   20:00 -> PROMOTED; Esc stack; UI scale 80-120 %; 1280x720 and 2560x1440 windows.

---------------------------------------------------------------------------------------------------------------------------

## 6. Open questions / assumptions (defaults chosen, nothing blocks)

1. **Font**: no chunky display font in the project. Default LiberationSans Bold + outline/dilate. Drop an OFL font (e.g. Lilita One) as
   `Assets/Resources/UI/Fonts/LPDisplay.ttf` and the UI picks it up dynamically (3.3). Text stays ASCII.
2. **"Feed is never automatic"** read as: nobody buys feed for you (standing order + top-up deleted); pens still eat Feed from stock on
   their own. If the team meant manual feeding per pen, add a "Feed" button next to GrowMax in the Pen panel.
3. **GrowMax** = one dose per living inhabitant not already dosed, 1 unit each, 60 s game-time effect (GrowMax profile), lightest first if
   stock is short.
4. **[added] Pen panel Buy and Harvest buttons**: the design shows none, but without them no long pigs can be bought and no farm without a
   conveyor can harvest. Placed in free space of the design layout (1.6).
5. **Missed order penalty** 20 % of the reward (min $10). Without it missing orders costs nothing and "broke" is hard to reach. Set to 0
   to remove.
6. **Offers expire** at the end of the accept window instead of being auto-accepted; declines unlimited (decline quota and "arrives
   accepted" removed, they were season-bound rules).
7. The order clock still starts on arrival (offered clipboard shows the running time-to-complete, the bar shows the accept window).
8. **No run clock in the HUD** (not in the design): time is shown in the pause menu, and banners announce 5 min / 1 min left. The 20:00
   clock starts after the tutorial ends (tutorial time does not count).
9. **Empty farm** at every start, $1000 cash, Feed 20, GrowMax 4; 4 free starter long pigs when the first Pen is placed.
10. **Conveyors carry long pigs only** (Pen -> Harvestry). Harvestry and Butchery output goes straight to stock (design note "finished products
    automatically get added to the inventory"); Butchery, Feed Store and Dispatchery take no conveyors.
11. **Dispatchery** = auto-ships fulfilled orders + sells surplus at 50 % (spot price). Shipping by hand never needs one.
12. **Balance** (initial, tune in playtest): Butchery cost 2/4/6 Fresh Cut and 4/7/10 s; prices Fresh Cut 40, Mince 100, Sausage 200,
    Steak 330; base amounts 4/2/2/1; 2-line orders +25 % time.
13. Feed prices fixed at the design's $5 / $15 (no per-act supplier increase). Long pig price keeps its small act increase ($40/42/45).
14. **Crises** stay (simulation), shown by Butch with option buttons; the game pauses while one is open, like before.
15. World status badges above buildings (old "z" idle icon, automation chevrons) are dropped in 1.0.
16. **[added] Demolish**: dark "Demolish" tab under every panel + Delete key, both with LPConfirm and the refund amount.
17. **[added] Reward** shown small on the clipboard ("Pays $240"); the design shows no pay at all.
18. Inventory order Fresh Cut, Mince, Sausage, Steak (two of the four screens use it; Base screen differs).
19. Max 2 lines per order (design shows 2).
20. `Debug/AutoPlayBot.cs` is deleted with the old UI; a new bot can be written against the new APIs later.
21. One scene: the main menu is an overlay in Game.unity; "Try again" reloads straight into a run (no tutorial).
22. Enum names (`Meat`, `Fillet`, `FeedCheap`, `PlantProduct`) and GameTypes.cs stay; only display names change.
23. Settings: key list is read-only (no rebinding UI); existing PlayerPrefs bindings for kept actions still apply.
24. "Fat" = at or above market weight (90 kg) = ready for harvest, not "obese"; obese pigs (>= 120 kg) are still Fat (or Ill when sick).
25. Broke needs 3 s of the four conditions and is disabled during the tutorial; "cash <= 0" is read as "cannot buy one unit of Feed (< $5)",
    since money never goes negative in this game.
26. Panel camera focus point (830, 770) and the 160 px drift-close radius are first guesses from the design screens; tune in playtest.
27. 9-slice borders (64 / 80 px native) are estimates from the art; adjust in `LPSprites` if corners stretch.
