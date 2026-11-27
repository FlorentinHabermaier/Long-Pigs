# Long Pigs - Target UI Spec

Buildable spec for the in-game UI at **1920 x 1080 reference** (one `CanvasScaler`, ScaleWithScreenSize,
reference 1920x1080, match 0.5). All sizes are reference pixels. "y" is measured from the top edge unless
the anchor says bottom. Companion: `ui-audit.md` (IDs like A8-1 point there).

Scope: HUD, inspector, orders, alerts, Marbles, modals, world indicators, keyboard/mouse, and the new
automation UI (conveyor belts, Shipping Dock, pen auto-ship, plant production choice incl. Auto).
It fits the code that exists now: `PauseService` (`Core/PauseWatchdog.cs`), `InputGate`, the automation package
(`Automation/ConveyorBelt.cs`, `ConveyorNetwork`, `AutomationEvents`, `IBeltConsumer`, `GameTypes.PlantProduct`).

---

## 0. Principles (the rules every screen follows)

1. **One place per kind of thing.** Status at the top, building tools left, orders right, *one* inspector
   bottom-right for whatever is selected, alerts left, Marbles bottom-left, modals centre. Nothing else floats.
2. **Clicking looks, buttons act.** Left-click on the world only selects. Collecting, retooling, sending, buying
   are buttons (with hotkeys) in the inspector, or badges in the world.
3. **Glance first, detail on demand.** Every key number is readable in under a second in the status bar or as a
   world badge. Exact numbers and explanations live in tooltips and the inspector.
4. **Icon + colour + word.** Never colour alone. Every state has a shape.
5. **Esc and right-click always go back one step.** Exactly one step per press. Nothing that is not a crisis
   memo or the end screen can trap the player.
6. **Time is the player's.** Pause, 1x, 2x, 3x at any time; planning (building, belts, selecting) works while paused.
7. **Cozy surface, rotten core.** Rounded shapes, warm brand accent and friendly words on top; the numbers
   underneath are blunt and exact. No welfare meter anywhere; condition is shown by sprites and plain words only.
   Act 1 names, Act 2+ IDs (existing rule, all views follow it).

---

## 1. Canvas and layers

One root `UIRoot` (Screen Space Overlay, `CanvasScaler` as above) with child canvases (override sorting) in fixed order:

| Layer | Sort | Contents | Blocks world raycasts |
|---|---|---|---|
| WorldMarkers | 5 | building badges, port arrows, belt cost label, edge arrows | badges only |
| HUD | 10 | status bar, build bar, orders, alert feed, next-step note, Marbles | panels only |
| Inspector | 20 | the inspector | panel only |
| Tooltip | 80 | tooltip, inline error | never |
| Modal | 100 | crisis memo, confirm popover, help overlay | full screen |
| End | 200 | end screen | full screen |
| Debug | 900 | debug overlays (Ctrl+Alt only) | no |

Safe margin 16 on all edges. All panels register their rect in `UIRoot.Reserved` so the camera framing, the
floating world labels and Marbles can avoid them.

Remove all the private canvases (`PenPanelCanvas`, `FeedStoreCanvas`, `OrderCanvas`, `MarblesCanvas`, own
`BuildMenuCanvas`, tutorial canvas) - they build into the layer above.

---

## 2. Screen layout (1920 x 1080)

```
 0                                                                                                  1920
 +--------------------------------------------------------------------------------------------------+ 0
 | $ 1,240   | Cuts 12  Mince 4  Fillet 0  Saus 2 | Filler 40 Harv 18 Grow 6 | Q2 x1.5 [bar] 3:12 |xx.| || 1 2 3 ?|
 +--------------------------------------------------------------------------------------------------+ 64
 |[1 Pen ]                      +--- next step / memo ---+                       +---- ORDERS ------+ 80
 |[2 Btch]                      | Next: connect the pen  |                       | card 1           |
 |[3 Plnt]                      +------------------------+                       | card 2           |
 |[4 Feed]                                                                       | card 3           |
 |[5 Belt]                                                                       +------------------+ 556
 |[6 Dock]                                                                     +--- INSPECTOR -------+ 584
 |[C all ] 682                          (world)                                | header              |
 |+ ALERTS ---------+ 698                                                      | body (scroll)       |
 || ! Pen 2 no feed |                                                          |                     |
 || ...             | 880                                                      |                     |
 |[Marbles]+-bubble------------+                                               | footer actions      |
 |  112px  | 400 x <=168       |                                               |                     |
 +--------------------------------------------------------------------------------------------------+ 1064/1080
```

Free world area while the inspector is open: x 128-1428. The camera's "frame selection" (F) centres the
selected building at screen x = 778, y = 540.

### Rect table

| Element | Anchor (min=max) | Pivot | anchoredPosition | Size | Notes |
|---|---|---|---|---|---|
| Status bar | top stretch (0,1)-(1,1) | (0.5,1) | (0,0) | (0, 64) | full width, bg `panel` 0.96 |
| Paused chip | (0.5,1) | (0.5,1) | (0,-72) | 200 x 36 | only while paused |
| Build bar | (0,1) | (0,1) | (16,-80) | 96 x 534 | 6 tiles 96x84, gap 6 |
| Collect-all button | (0,1) | (0,1) | (16,-626) | 96 x 56 | batch action, key C |
| Alert feed | (0,1) | (0,1) | (16,-698) | 360 x 182 | header 26 + 4 rows of 36, gap 4 |
| Next-step note / memo | (0.5,1) | (0.5,1) | (0,-80) | 560 x content (max 120) | max 2 stacked, gap 8 |
| Orders column | (1,1) | (1,1) | (-16,-80) | 340 x 476 | header 44, 3 cards 340x136, gap 8 |
| Inspector | (1,0) | (1,0) | (-16,16) | 460 x content (min 220, max 480) | top never above y 584 |
| Marbles portrait | (0,0) | (0,0) | (16,16) | 112 x 112 | |
| Marbles bubble | (0,0) | (0,0) | (136,16) | 400 x content (max 168) | grows upward, never above y 896 |
| Tooltip | follows cursor | auto | cursor + (16,-20) | max width 360 | clamped to screen |
| Crisis memo | (0.5,0.5) | (0.5,0.5) | (240,0) | 640 x content (max 760) | pen framed at screen x 560 |
| Confirm popover | next to its button | auto | - | 280 x content | Modal layer, small |
| Help overlay | stretch | - | inset 120 | 1680 x 840 | Modal layer |
| End screen | centre | (0.5,0.5) | (0,0) | as now (`EndScreenUI`) | End layer |

Overlap check (must hold for every state): build bar (x 16-112, y 80-682) / alerts (16-376, 698-880) /
Marbles (16-552, 896-1064) / note (680-1240, 80-<=328) / orders (1564-1904, 80-556) / inspector (1444-1904, 584-1064)
do not intersect. Crisis and help are modal and may cover others.

At other aspect ratios the anchors keep each element on its edge; at 16:10 (1920x1200 ref-equivalent) the extra
height goes to the world. Below 1600 px reference width the next-step note narrows to 440.

---

## 3. Typography

One rounded sans TMP font asset for everything (suggest a Nunito/Fredoka-style face for the cozy surface; until then TMP
default), two weights (Regular, Bold). Numbers that tick (money, timers, counters) use `<mspace=0.58em>` so they do not
wobble.

| Token | Size | Weight | Use |
|---|---|---|---|
| `display` | 36 | Bold | end screen headline, act title card |
| `h1` | 24 | Bold | inspector title, crisis title (28) |
| `h2` | 20 | Bold | section headings, order product line, group values in status bar |
| `value-xl` | 26 | Bold | money in status bar |
| `value` | 22 | Bold | order timer, counters |
| `body` | 18 | Regular | default text, buttons |
| `small` | 16 | Regular | secondary/meta text; **floor - nothing smaller** |
| `badge` | 16 | Bold | world badge counters, hotkey badges |

Rules: no `<size=NN%>` that results in < 16 px; TMP auto-size min = 16; line spacing 1.15; max ~60 characters per line in
bodies; ellipsis + tooltip for overflow; no animated `fontSize` (use RectTransform scale for pulses - also avoids mesh
rebuilds every frame, audit "Performance hygiene").

---

## 4. Palette (greyish-blue base, warm brand)

Tokens live in one `UITheme` static class. Values are sRGB hex.

| Token | Hex | Use |
|---|---|---|
| `bg-panel` | #1F2630 (alpha 0.96) | status bar, inspector, build bar, alerts |
| `bg-raised` | #2A3340 | section blocks, cards on dark panels |
| `bg-row` | #313B49 | list rows |
| `bg-row-hover` | #3A4656 | hover |
| `line` | #4A5666 | dividers, outlines |
| `text` | #E3E8EE | primary text on dark |
| `text-dim` | #9AA6B4 | secondary text on dark (6:1 on bg-panel) |
| `text-off` | #6B7684 | disabled |
| `btn` | #4A5A6E | default button |
| `btn-hover` | #5B6C82 | |
| `btn-press` | #3B495A | |
| `focus` | #9CC3E6 | selection outline (world + UI), keyboard focus |
| `paper` | #DCDFDA | order cards, crisis memo (corporate paper) |
| `ink` | #242A33 | text on paper |
| `ink-dim` | #5A6370 | secondary on paper |
| **`brand`** | **#F2C38B** | Marbles name, "Sunny Acres" labels, primary CTA, active segment |
| `brand-deep` | #DDA15E | brand hover, brand on paper |
| `brand-ink` | #2A2420 | text on brand fills |
| `ok` | #8FC79A | ready / done |
| `info` | #8DB6D9 | working / in progress / belts |
| `warn` | #E6C06A | blocked / attention / paused |
| `bad` | #E07A6E | danger / missed / starving |
| `bad-ink` | #A8382C | bad on paper |

Act tone: Act 1 as above. Act 2 `brand` desaturates to #D9BE9C, panels lose 2 px corner radius (square corners).
Act 3 `brand` becomes #C98F7A, rare 1-frame glitch on brand labels (reuse Marbles `GlitchPulse`). Status colours never
change between acts (they must stay learnable).

---

## 5. Status language (icon + colour + word)

Every state appears the same way everywhere: world badge, inspector chip, alert row, tooltip.

| State | Icon (shape) | Colour | Word (Act 1 / Act 2+) |
|---|---|---|---|
| Ready / output waiting | check in circle | `ok` | "Ready" / "Ready" |
| Working | gear + progress ring | `info` | "Working" / "Processing" |
| Idle, no input | "zz" / empty tray | `text-dim` | "Waiting" / "Input low" |
| Blocked / full | hand in octagon | `warn` | "Full" / "Blocked" |
| Starving (no feed) | empty bowl | `bad` | "Out of feed" / "Feed outage" |
| Over capacity | arrows pushing out of square | `warn` | "Snug!" / "Density optimized" |
| Sick / incident | exclamation in triangle | `bad` | "Unwell" / "Wellness irregularity" |
| Automated | conveyor chevrons | `info` | "Hands-free" / "Automated" |
| Off | power symbol | `text-off` | "Stopped" / "Line off" |
| Paused | two bars | `warn` | "Paused" |
| Missed order | cracked seal | `bad` | "Breach" |

Icons are 24 px (inline) / 32 px (badge) single-colour sprites on a rounded plate; the plate shape is the same for
all states, the glyph differs. Placeholder: TMP sprite asset with simple glyphs until art exists.

---

## 6. Components

| Component | Size | Notes |
|---|---|---|
| Primary button | h 48, min w 120 | `brand` fill, `brand-ink` text 18 bold; one per panel max |
| Secondary button | h 40, min w 88 | `btn` fill, `text` |
| Icon button | 40 x 40 | close, pin, demolish, help; glyph 24 |
| Minimum hit target | 32 x 32 | nothing interactive smaller (order buttons today are 24 high, audit A7-1) |
| Segmented control | h 44, segments equal width | active segment `brand`; each segment icon + word |
| Toggle | 44 x 24 switch + label | label left, state word right ("On" / "Off") |
| Stepper | [-] value [+] | 32 x 32 buttons, value 18 bold |
| Chip | h 28, padding 10 | icon 20 + word 16; status colours |
| Progress bar | h 8 (inline) / 12 (inspector) | fill `info`, blocked `warn`, track #00000033 |
| List row | h 52 | icon/portrait 32, two lines (18 + 16), right-aligned action |
| Hotkey badge | 20 x 20 | top-left of tiles/buttons, `badge` 16, `text-dim` on `bg-raised` |
| Close | icon button "x" top-right of every closable panel | same everywhere |

All buttons: hover = `btn-hover` + tooltip after 350 ms; press = `btn-press` + 0.95 scale for 80 ms; disabled = `text-off`
+ tooltip saying *why* (never just grey). Every button that has a hotkey shows its hotkey badge.

---

## 7. Regions

### 7.1 Status bar (top, 64 high)

Left to right, each group in a `bg-raised` rounded box (Gestalt grouping), 12 px gaps:

1. **Budget** (x 16, w 200): coin icon 28 + `$1,240` `value-xl` + below it `+$35/min` `small` (`ok`/`bad` by sign,
   rolling 60 s). Change flash and floating delta as `ResourceUI` does today.
2. **Products** (x 228, w 420): 4 chips 96 wide: icon + count `h2`. Order: Fresh Cuts, Mince, Premium Fillet, Sunny
   Sausages. Tooltip: "Mince - 4 in stock, 6 on belts, 3 at the dock. Open orders need 10."
3. **Feed** (x 660, w 390): 3 chips 124 wide: sack icon + count `h2` + time left `small` ("4:10"). Time left =
   stock / current burn per minute over all pens. Chip turns `warn` + bowl icon under 2 min, `bad` at 0.
4. **Goal** (x 1062, w 436): line 1 `h2` "Q2 · target x1.5" (Act names from `ActManager`), line 2: act progress
   bar 180 x 8 + `small` "Review 3:12 · year ends 13:12". Under 30 s: bar `warn`, next target shown ("next x2.0").
   Tooltip: what the ratchet will change next act.
5. **Breaches** (x 1510, w 156): label "Breaches" `small` + 3 seal icons 24 (empty/cracked). Tooltip "3 missed orders and
   Corporate replaces you. Manager #N". Shake + `bad` on change. This is the only place that shows strikes (remove the
   order-header copy and the top-bar text label, audit B8-2).
6. **Time controls** (x 1680, w 224): icon buttons 40 x 40, gap 6: `Pause` (Space), `1x` (F1), `2x` (F2), `3x` (F3),
   `?` help (H). Active speed `brand` fill; Pause `warn` fill while paused.

Height budget: 64 = 8 + 48 + 8. Values never move horizontally (fixed widths, `mspace`).

### 7.2 Paused state

While `PauseService.IsPaused` (any owner) or the player pause is on:
- Pause button `warn`, chip "PAUSED" (`warn` fill, `brand-ink` 18 bold) at top centre under the bar, with the owner
  word: "Paused" (player), "Paused - incident memo" (crisis), "Paused - review" (end screen). The chip is clickable to
  resume when the owner is the player.
- 4 px `warn` frame around the world area at 40 % alpha.
- Order timers and the act clock show a pause glyph instead of ticking.
This makes a pause distinguishable from a freeze (audit A8-2). If the watchdog has to force-release a pause, an alert
row "Pause released (no visible owner)" is logged.

Player pause semantics: `GameSpeed` acquires `PauseService.Acquire(this, "Player pause", () => true)`. While only the
player holds the pause, **building, belts, selection, inspector actions that do not advance time (feed choice, toggles,
production choice, demolish) stay allowed**; buying units/feed and accepting orders are allowed too (they cost money, not time).
`BuildingSystem.InputBlocked` and `BuildMenuUI` must test "a *modal* owns input" (`InputGate.BlockingModalOpen`), not
`Time.timeScale <= 0` (audit A8-3).

Speed: `GameSpeed.Set(1|2|3)` sets the resume scale (`PauseService.ResumeScale`) and `Time.timeScale` when not paused.
Default 1x on every run start. Crisis memo and end screen keep working on unscaled time (they already do).

### 7.3 Build bar (left)

6 tiles, 96 x 84 each: hotkey badge (top-left), building icon 40, name `small` 16, cost `small` bold. Order and hotkeys:
1 Pen, 2 Butcher, 3 Processing Plant, 4 Feed Store, 5 Conveyor (belt), 6 Shipping Dock.
- Unaffordable: cost in `bad`, icon dimmed, coin-with-slash glyph; still clickable (the ghost explains the shortfall,
  as today).
- Active tool: `brand` outline 3 px + tile fill `bg-row-hover`.
- Hover tooltip (right of the bar): name, role in one line, cost, footprint, ports ("in: units / out: Fresh Cuts"),
  upkeep if any, "Click or press N. Shift = place several. Esc / right-click = cancel."
- Under the tiles: **Collect all** button 96 x 56 (key C): collects every Butcher and Plant cold store into stock; shows
  the total waiting as a badge ("12"). Disabled when nothing waits (tooltip says so).
- Remove the text footer of `BuildMenuUI` (moves into tooltips).

### 7.4 Orders column (right)

Header 44: "ORDERS" `h2` + `small` "Sunny Acres Provisions" (Act 1) / "volume x1.5" (Act 2+); right side
**Deliver all** secondary button 120 x 32 (key V): delivers stock to accepted orders, earliest deadline first.

Card 340 x 136 on `paper`, padding 12, ink text:

| Row | y | Content |
|---|---|---|
| 1 | 12, h 26 | product icon 24 + "6 x Mince" `h2`; right: reward "$180" `h2` `brand-deep` |
| 2 | 42, h 22 | client `small` `ink-dim`; right: stock chip "4/6" with check (enough) / half (some) / empty (none) icon |
| 3 | 68, h 22 | deadline bar 240 x 8 + timer `value` right (m:ss); offered: bar shows *offer* window, `small` text "6:00 to deliver" |
| 4 | 92, h 36 | buttons (see below) |

Buttons, h 36:
- Offered: `Accept` primary (196 w) + `Decline (2)` secondary (108 w). Decline asks for confirmation inline
  (button turns into "Decline? Yes / No" for 3 s) when declines are limited. When auto-accept applies, row 4 shows a
  `warn` chip "Auto-accepts in 0:12" instead of hiding it in the status line.
- Accepted: one full-width button: `Deliver 4 of 6` / `Deliver 6 (complete)` / disabled `Need Mince` with tooltip
  explaining the producer chain. If a Shipping Dock with auto-ship covers this order: truck chip "Auto-ship from Dock"
  `info` next to a smaller Deliver button (manual still possible).
- Urgent (< 20 s): card outline `bad` 3 px, timer `bad`, hourglass icon; pulse by outline alpha (not font size).
Blocking hint replaces row 2 when the order cannot be produced: `warn` chip "No plant makes Mince - set a plant to
Mince or Auto" - **click = select the nearest plant** (or start placing one if none). Memo flavour text moves to the card
tooltip (progressive disclosure, audit D2-2). Empty slot: "Next order in 0:42" `small`.

### 7.5 Alert feed (left, under the build bar)

- Header 26: "Alerts" `small` bold + unread count + "Log (L)" link.
- Up to 4 rows of 36: status icon 24 + one line `small` 16 ("Pen 2 - out of Harvest Blend") + age ("12s"). Overflow
  shows "+3 more" in the header.
- **Click = jump**: camera pans (0.35 s ease) to the source, selects it, inspector opens. Right-click = dismiss.
  `J` jumps to the newest unread, again to the next older one.
- Two kinds:
  - *State alerts* (persist while true, update text, disappear when fixed): pen out of feed, feed < 2 min, pen over
    capacity, pen has ready units and no route (no belt and none sent for 60 s), Butcher cold store full, Plant
    waiting for input > 20 s, Plant full, Dock blocked, belt run blocked, accepted order cannot be produced, order
    < 30 s with stock short.
  - *Event alerts* (fade after 20 s, kept in the log): order offered, order missed (`bad`, stays 60 s), crisis resolved
    by QA, act memo (pinned until clicked), purchase failed ("Not enough budget: need $40 more"), demolish result,
    pause force-released.
- Ordering: `bad` > `warn` > `info`, then newest first. Same source + same kind merges ("Pen 2 - 3 units ready").
- **Log** (L): Modal-lite panel 520 x 640 over the alert area listing the last 100 alerts with time stamps; Esc closes.
- All toasts that exist today (pen panel toast, feed store message, selection message, order notice, centre notes) are
  routed here, plus an *inline error* (see 8.2) at the button that failed.

### 7.6 Next-step note and Corporate memo (top centre)

- Tutorial "Next step" note (`TutorialDirector`) keeps its live status line; 560 wide; `bg-panel`, `brand` 6 px left
  accent; collapse chevron (only the chevron receives clicks, the body is raycast-transparent - audit A4-4).
- Act memo (`ActManager`): same slot, below the note; stays 12 s, then collapses into a pinned alert "Q2 targets".
- Greeting note: shown once for 6 s, then logged.
- Maximum two items; a third replaces the oldest.
- New tutorial steps for automation (after step 9): "Draw a belt from a pen to the Butcher (5)", "Turn on Auto-ship",
  "Set a plant to Auto", "Build a Shipping Dock (6)". They never block and are skipped when already done.

### 7.7 Marbles (bottom-left)

- Portrait 112 x 112 at (16,16), name label above the bubble (`small`, `brand`).
- Bubble 400 wide, max 168 high (body 18, max 5 lines; longer lines split into `||` parts). It never grows above
  y 896, never overlaps the alert feed or any control, and never moves.
- Bubble receives clicks only while visible (skip/finish typing); the portrait (replay last line) always. Enter = advance.
- During a crisis Marbles speaks only in the memo footer (as now) - the corner bubble waits.
- Options (settings later): text speed (slow / normal / instant), "Marbles chatter: all / important only".

### 7.8 Inspector (bottom-right, one panel for everything)

Shell (460 wide):
- **Header** 56: building icon 32, title `h1` ("Pen 2", "Butcher 1", "Processing Plant 1", "Feed Store", "Conveyor ·
  14 tiles", "Shipping Dock"), Act subtitle `small` ("Happy Meadow Pen" / "Holding Unit"), state chip (section 5),
  icon buttons: demolish (trash, see 8.4), close "x". Header colour band: `brand` 4 px top line in Act 1.
- **Body**: vertical sections separated by 12 px, each with a `h2` heading. Scrolls inside when > max height.
- **Footer** 64: the 1-3 primary actions of this building (fixed positions per type, so muscle memory works).
- Opens on selection, replaces content on a new selection (no second panel ever), closes with Esc / right-click on
  empty ground / x. The selected building gets a `focus` outline (world) so the link panel <-> building is visible.
- Never shows the budget (status bar has it, audit B8-1).
- Refresh: dirty on `IResources.Changed`, selection change, building events; plus 4 Hz for timers. No per-frame strings.

#### Pen view
1. **Occupancy**: "7 / 8 residents" `h2` + density word chip ("cozy" ... "density optimized 112%") + idle levy line
   if any (`warn`, from `UtilisationLevy`). Tooltip: capacity rule, levy rate.
2. **Feed**: segmented control with the three feeds (icon + name + stock `small` + time left). Tooltip per feed:
   gain kg/min at current density, side effect in plain words, price per sack. Under it: `+1 sack $10` / `+5 sacks
   $50` secondary buttons for the active feed (bought through `FeedStore.TryBuy`), and "Use for all pens" link (batch).
   Marbles' feed line goes to tooltip, not permanent text.
3. **Automation**: toggle **Auto-ship at market weight** (T) + stepper "at >= 90 kg" (60-130, step 5) + route chip:
   "Belt -> Butcher 1" `info` / not connected: toggle disabled, tooltip "Draw a conveyor from this pen's edge to a
   Butcher (5)". Act wording: "Hands-free harvesting" (1) / "Auto-dispatch" (2) / "OUTFLOW" (3).
4. **Roster** (list, stable order by Id - keep current rule): row 52: name/ID `body` bold (Act rules), weight `body`
   + trend `small`, condition words `small` (worst first, as today), right: `Process` button 96 x 40. Under-weight:
   button disabled, label "60 kg+", tooltip "Under 60 kg is condemned: 0 Fresh Cuts" (audit B5-1). Dead: `Salvage`.
   Hover row = highlight that pig in the world (outline) and vice versa.
   Rows are recycled; max visible ~5, scroll for more.
5. **Footer**: `Welcome a resident $40` / `Acquire unit $40` (B) + `x5` button (Shift+B), `Process all ready (3)`
   primary (G).

#### Butcher view
1. **Line**: current unit name/ID, progress bar 12, "8 s left". Queue: next 4 units (ID, weight, expected yield
   "~5 cuts"), "+N more".
2. **Throughput**: "4.2 units/min" `small`, tooltip with last 5 minutes.
3. **Cold store**: bar 12 "18 / 24 Fresh Cuts" + state chip (Full = `warn` hand).
4. **Output**: chip "Belt -> Processing Plant 1" / "-> Dock" / "Stock (no belt)".
5. **Footer**: `Collect 18` primary (C collects all buildings; this button only this one) - disabled with reason when
   a belt carries the output.

#### Processing Plant view
1. **Production** segmented control: `Auto` | `Mince` | `Fillet` | `Sausage` (Q / E cycle, T = Auto). Each segment:
   product icon + word; tooltip: recipe "5 cuts -> 4 Mince, 12 s", current order demand.
   - Auto explanation line under the control (`small`): "Auto -> Fillet: Order 2 needs 6 more, due 1:20" /
     "Auto: no open demand - holding Mince". Retool happens after the running batch; show "Retooling after this batch"
     chip `info`. Minimum 20 s between automatic switches (no flicker); the line says so in its tooltip.
   - Manual choice shows the same line in the negative when it does not match demand: `warn` "No open order wants
     Sausage".
2. **Line**: toggle "Line running" (X). Off = takes no Fresh Cuts at all (existing `lineOn`); tooltip "Keep cuts for
   Fresh Cuts orders".
3. **Batch**: progress bar 12 + "6 s"; input "Fresh Cuts 3 / 5" (from belt or stock, says which).
4. **Cold store**: "2 / 6 batches" + contents ("8 Mince"); output chip as Butcher.
5. **Footer**: `Collect` (as Butcher).
Remove the permanent world text with all recipes and key help (`ProcessingPlant.cs:560-571`).

#### Feed Store view
Three rows 64 high: sack icon, name `h2`, one-line effect `small`, stock + time left, price per sack (with act supplier
adjustment shown as `warn` "+15% supplier adjustment"), buttons `+1` / `+5` / `+10`. Footer: none. Replaces
`FeedStoreUI` (bottom-centre shop) completely; digits no longer buy here (audit A1-4).

#### Conveyor view (selecting any tile selects its connected run)
- "Conveyor · 14 tiles" + state chip (Moving / Blocked).
- From -> to chips ("Pen 2 -> Butcher 1"), items on the run by type ("3 units, 2 crates Mince"), throughput last 60 s.
- Blocked reason: "Butcher 1 cold store full" / "End of belt has no consumer" with jump link.
- Buttons: `Reverse run`, `Remove run (+$35)` (confirm), upkeep line if the balance adds one.
- While selected: the run is outlined `focus`, its arrows animate.

#### Shipping Dock view
1. **Holding**: one row per product: icon, count, destined order ("-> Order 2, 4 of 6") or "surplus".
2. **Auto-ship to orders** toggle (T): earliest deadline first, partial deliveries allowed; per accepted order row
   `Ship now` button.
3. **Surplus**: toggle "Sell surplus at spot price" + price per unit (`AutomationBalance.SpotPriceFactor` x act price,
   e.g. "$15 / Mince, half the order price"). Off = surplus waits (dock can fill up -> Blocked).
4. **Recent**: last 5 shipments from `AutomationEvents.ItemShipped` ("4 Mince -> Order 2 · partial", "3 Fillet sold ·
   +$45").
5. Footer: `Ship all now` primary.

### 7.9 Crisis memo (modal)

Keep `CrisisUI` content and rules (no cancel by design, numbered options, arm delay, QA timer, stamp, outcome).
Changes:
- Card at (240, 0) from centre, 640 wide. On open, the camera frames the affected pen at screen x 560, y 540 (unscaled
  ease 0.4 s) and the backdrop is built from 4 rects around a hole (pen screen bounds + 48 px) so the pen and its sprites
  stay visible and undimmed; a `bad` ring is drawn around it. The decision is made looking at the bodies (GDD pillar).
- Each option shows its cost and plain consequence on a second line `small`: "($120) · whole pen +health, works less
  each time" / "(free) · the sick stay; spread risk". Values come from `PenCrises` (already in the text; split the
  bracket part into the second line).
- Camera pan/zoom stays usable during the memo (unscaled); everything else is blocked.
- Esc / right-click: no effect except a short card shake and the line "A decision is required." (keeps the pillar,
  but the player is never confused why Esc did nothing).
- PAUSED chip shows "Paused - incident memo". QA timer stays on the card (`small` -> 16 px).
- Fonts: company line 13 -> 16, "more" 14 -> 16, timer 15 -> 16.

### 7.10 Help overlay (H)

Modal-lite (Modal layer, does not stop time by itself; opening it from 1x/2x/3x sets player pause and restores on close).
Two columns: key map (section 9) and icon legend (section 5), plus "How the farm flows" diagram
(pen -> butcher -> plant -> dock -> order) with the belt rule. Esc / H / right-click closes.

### 7.11 End screen

Unchanged (it is already skippable and clear). Text sizes >= 16.

---

## 8. Interaction rules

### 8.1 Input router (one owner of keys and clicks)

New `UIInputRouter` (DefaultExecutionOrder -950) is the only class that reads `Keyboard.current` / `Mouse.current`
for gameplay. Contexts, highest first; the first context that consumes an input ends it for the frame:

1. **End screen** (Enter/R restart, Space skip)
2. **Crisis memo** (1-9, Space/Enter/click after outcome, camera)
3. **Confirm popover / help / log** (Enter = yes, Esc = no/close)
4. **Text field focused** (nothing else)
5. **Placement / belt tool** (LMB place/drag, R, Esc/RMB cancel, Shift keep)
6. **Inspector + selection** (selection hotkeys B, G, T, Q, E, X, Delete)
7. **Global** (Space, F1-F3, Tab, 1-6, C, V, J, L, H, F, Home, WASD, wheel, Ctrl/Cmd+Z)

Buildings (`Butcher`, `ProcessingPlant`, `FeedStore`) stop polling the mouse; one raycast per click in the router,
which calls `BuildingSelection.Select`. Collect/retool become methods called by inspector buttons and hotkeys.

### 8.2 Clicks

- **Left-click** world: select building (or belt run) under the cursor; empty ground = deselect. Never collects or
  changes state (audit A1-1). World badge click = select (same thing, bigger target).
- **Right-click** (press and release within 6 px): back - same as Esc. **Right-drag** (> 6 px): pan camera
  (trackpad-friendly alternative to middle-drag). Right-click never retools anything (audit A1-2).
- **Middle-drag**: pan (as now). **Wheel**: zoom toward cursor (as now), ignored over UI.
- **Double-click** a building: select + frame it (F).
- Failed action: the button shakes 0.2 s, an *inline error* (tooltip-style, `bad` icon, 16 px) appears under it for
  3 s with the reason and the fix ("Need $40 more"), and the alert log gets the line. No other toast.

### 8.3 Esc stack (one step per press)

Esc and right-click pop exactly one layer, in this order: (1) active drag (belt drag) -> (2) placement / belt tool ->
(3) confirm popover / help / log -> (4) tooltip pin -> (5) inspector + selection (closing the inspector deselects;
deselecting closes the inspector - they are one thing) -> (6) nothing (no pause menu yet; when one exists, it opens here).
Crisis memo and end screen are not in the stack (8.1). This fixes the triple-close (audit A1-3).

### 8.4 Confirmation and undo

- **Demolish** (trash button or Delete): opens a confirm popover next to the button: "Demolish Butcher 1? +$125
  refund" [Demolish] [Cancel]; Delete again or Enter confirms. Pens with units: button disabled with reason (existing
  blocker text).
- **Decline order** with limited declines: inline "Decline? Yes / No".
- **Undo** (Ctrl+Z / Cmd+Z): undoes the last placement, belt drag or demolish within 10 s, full refund; disabled
  after time passes or anything was delivered through it. Shows "Undone: belt run (14 tiles)" in alerts.
- No confirmation for frequent, cheap, reversible actions (feed choice, toggles, production choice, buying one sack).

### 8.5 Batch actions

| Action | Where | Key |
|---|---|---|
| Collect all cold stores | build bar button | C |
| Deliver all possible | orders header | V |
| Process all ready (selected pen) | pen footer | G |
| Buy 1 / 5 units | pen footer | B / Shift+B |
| +1 / +5 sacks of the active feed | pen feed section | - |
| Use this feed for all pens | pen feed section | - |
| Ship all now | dock footer | - |
| Place several of a building | while placing | hold Shift |
| Dismiss all alerts | alert header (right-click) | - |

Shift as a modifier still works where it did (bulk), but every bulk action also has a visible button.

### 8.6 Tooltips

- Every interactive element and every status-bar value has one. Show after 350 ms hover, hide on leave/click, follow
  the cursor at (+16, -20), clamped to the screen, never covering the hovered element (flip to the other side).
- Content: title `body` bold; 1-3 lines `small`; exact numbers (price, rate per minute, time left, yield, recipe);
  if disabled: the reason and the fix in `warn`; hotkey at the end in a badge.
- Max width 360, Tooltip layer, raycast-transparent. Hold Alt to pin a tooltip (Esc unpins).
- Number format: money `$1,240`, rates `/min`, time `m:ss`, weights `kg` with 0 decimals; never colour alone.

### 8.7 Selection feedback

Selected building: `focus` outline (or a flat ring decal) + its badge enlarges 1.2x. Hovered building: thin `line`
outline. Selected belt run: outline + animated arrows. Inspector header icon matches the world badge.

---

## 9. Keyboard and mouse map

### 9.1 Gameplay (no modifier unless shown)

| Key | Action | Context |
|---|---|---|
| Space | Pause / resume | global |
| F1 / F2 / F3 | Speed 1x / 2x / 3x | global (Mac: with fn, or use Tab) |
| Tab | Cycle speed 1x -> 2x -> 3x | global |
| 1 2 3 4 5 6 | Build Pen / Butcher / Plant / Feed Store / Conveyor / Shipping Dock (same key again = cancel) | global |
| W A S D / arrows | Pan camera (Shift = fast) | global, also during crisis |
| Home | Reset camera | global |
| F | Frame selected building | selection |
| Mouse wheel | Zoom to cursor | world |
| Middle-drag / right-drag | Pan | world |
| Left-click | Select / place / press | - |
| Right-click / Esc | Back one step (8.3) | - |
| R | Flip belt elbow / rotate building ghost | placing |
| Shift (hold) | Keep placing after a build | placing |
| Ctrl (hold) while dragging belt | Remove belts along the path | belt tool |
| C | Collect all cold stores | global |
| V | Deliver all possible | global |
| J | Jump to newest alert (repeat: next) | global |
| L | Alert log | global |
| H | Help overlay | global |
| B / Shift+B | Buy 1 / 5 units | pen selected |
| G | Process all ready | pen selected |
| T | Toggle the selected building's Auto (pen auto-ship, plant Auto, dock auto-ship) | selection |
| Q / E | Previous / next product (Auto, Mince, Fillet, Sausage) | plant selected |
| X | Plant line on / off | plant selected |
| Delete / Backspace | Demolish selected (confirm) | selection |
| Ctrl+Z / Cmd+Z | Undo last build / belt / demolish (10 s) | global |
| Enter | Advance Marbles / confirm popover | global / popover |
| Alt (hold) | Pin tooltip | hover |

Crisis memo: 1-9 pick option, Space / Enter / click continue after the outcome. End screen: Enter / R restart,
Space skip. Digits do **not** buy feed any more (audit A1-4).

### 9.2 Conflict check

- Letters used unmodified: W A S D (pan), B, G, T, Q, E, X (selection-scoped), R (placing only), C, V, J, L, H, F.
  No letter has two meanings in the same context. Q/E were free (no camera rotation exists).
- Digits: 1-6 build (global), 1-9 crisis (modal only - global context is blocked while the memo is up). Feed store
  digits removed.
- F-keys unmodified: F1-F3 speed only. **All debug keys move to Ctrl+Alt+<key>** (one rule, no exceptions):
  `BuildingSystem` F2/F3 -> Ctrl+Alt+F2/F3; `FeedStore` F3/F4 -> Ctrl+Alt+F3/F4 (rename F4 money to Ctrl+Alt+M);
  `ProcessingPlant` F3/F4 -> Ctrl+Alt+F5/F6; `Butcher` Shift+F9/F10 -> Ctrl+Alt+F7/F8; `PenPanelUI` Alt+F8-F10 ->
  retired with the panel; `Pen` Ctrl+F5-F10, `PenVisuals` Ctrl+P/O/K/L/J/U, `RunTracker` Ctrl+Shift+letters,
  `MarblesUI` LShift+RCtrl+digits, `EndScreenUI` Ctrl+Shift+G/H -> all Ctrl+Alt (ActManager, CrisisUI, PenCrises already are).
  Debug keys stay compiled only in editor/development builds and off unless `-longpigs-debug`.
- Space: pause in global context; in crisis/end-screen contexts it is consumed by the modal first (8.1), so it never
  both continues a memo and toggles pause.
- Esc: one consumer per press (8.3). Enter: popover > Marbles advance.
- Mac: Cmd is treated like Ctrl for Z; Cmd+Q / Cmd+H are system keys and are not used.
- All keys live in one `GameKeys` static table (`Key` values + display names for badges/help) so a remap screen later
  only edits that table (audit A2-1).

---

## 10. World-space indicators

- **Badges**: drawn on the WorldMarkers canvas, positioned each LateUpdate from the building's UI anchor
  (`Building.GetUIAnchorPosition()` + 1.2 m). Constant screen size: plate 40 x 40, icon 32, counter `badge` 16 to the
  right (e.g. "3"), optional progress ring 44 px. One badge per building = the highest-priority state:
  - Pen: incident > out of feed > unwell units > over capacity > ready units (count) > auto-ship on (small chevrons
    corner) > nothing.
  - Butcher: full (blocked) > output waiting (count) > working (ring) > waiting for input.
  - Plant: full > waiting for input > retooling > working (ring + product icon) > off.
  - Dock: blocked > shipping (truck) > holding surplus.
  - Feed Store: no badge (it is a shop).
- Badge click = select. Hover = tooltip with exact numbers ("Butcher 1 - cold store 24/24, line halted").
- Badges hide when under a HUD panel rect (`UIRoot.Reserved`) and fade to 50 % beyond zoom distance 30; `bad`/`warn`
  states never fade. Off-screen `bad` states get an edge arrow (24 px) on the screen border pointing to them; click =
  jump.
- **Name plaques** (`GameBootstrap.AddNameLabel`): keep, but use the same numbering as everything else ("PEN 2",
  "BUTCHER 1"; same numbers as `PenCrises.PenLabel`), hide beyond zoom distance 25.
- **Remove**: Butcher status text line and plant multi-line label (`Butcher.cs:548-551`, `ProcessingPlant.cs:440-575`)
  -> replaced by badge + inspector. Keep the floating "+5 Fresh Cuts" popups (feedback), at `badge` size.
- **Pig labels** (`LongPigView`): keep (name/ID on hover, silhouettes per condition - already good).
- **Belts**: blocked tiles flash `warn` with a hand glyph (existing `ConveyorBelt.IsBlocked` flash) - add the glyph so it
  is not colour-only.

---

## 11. Automation UI

Thematic intent: automation removes the last human touch. Units ride the belt standing, as cargo; the UI gets
calmer and more abstract the more you automate (fewer names, more counters), and Marbles praises it.

### 11.1 Conveyor tool (5)

- Entering the tool: cursor shows a 1-tile ghost with an arrow and the label "$5 / tile" (`AutomationBalance.BeltCost`)
  at cursor + (18, -18). All buildings show **port arrows** (11.2).
- **Drag placement**: press LMB on the start cell, drag to the end cell. The path is an L (Manhattan): first along the
  longer axis, then the other; **R flips the elbow**. The ghost updates every frame:
  - valid new tile: `info` translucent tile + white chevron arrow in the travel direction;
  - re-routes an existing belt: `warn` outline + rotate glyph;
  - invalid (building, out of grid): `bad` tile + X glyph; the drag still shows the rest, release places nothing and
    the cursor label says why ("Blocked by Feed Store").
  - Cursor label: "14 tiles · $70 · re-route 3" (`bad` + "need $X more" if short).
- **Port snapping**: if the first tile is next to a building footprint and points away from it, a chip at the start
  says "OUT: Pen 2 (units)"; if the last tile points into a footprint, a chip at the end says "IN: Butcher 1". A target
  that does not accept belts (no `IBeltConsumer`, e.g. Feed Store) shows `bad` "Feed Store does not take belts"; a
  target that refuses this cargo (e.g. units into a Plant) shows `warn` "Processing Plant takes Fresh Cuts, not units".
- Release = place all tiles as one transaction (`AutomationEvents.BeltPlaced`), money spent once; the tool stays
  active for the next run. Esc / right-click during a drag cancels the drag; again leaves the tool. Ctrl+drag removes
  belts along the path (`bad` preview, refund shown).
- Shift is not needed (tool stays on). Undo (Ctrl/Cmd+Z) removes the last run with full refund within 10 s.

### 11.2 Port arrows

Shown while the conveyor tool is active, and for the selected building:
- On each footprint edge, at every cell where a belt could connect, a small arrow (16 px, world-projected):
  outward `brand` arrow = possible output, inward `info` arrow = possible input. Hollow = possible, solid = connected.
- What each building offers: Pen out (units). Butcher in (units), out (Fresh Cuts crates, `AutomationBalance.MeatPerCrate`).
  Plant in (Fresh Cuts), out (product crates). Dock in (Fresh Cuts and products). Feed Store none (no arrows; tooltip
  "Feed is bought, not belted").
- Connected belts show a chip on the tile next to the building: "OUT" / "IN" with the building icon.

### 11.3 Pen auto-ship

Pen inspector section "Automation" (7.8): toggle (T) + weight stepper + route chip. When on, ready units leave on the
belt (`AutomationEvents.UnitAutoShipped`); the roster row shows them leaving (row fades, "on belt" chip) and the pen
badge gets the chevron corner. Marbles line on `AutoShipEnabled` (Act 1 "Hands-free processing! You've earned a little
me-time.", Act 2 "Throughput no longer depends on you.", Act 3 terse). The toggle is disabled with a tooltip when no
belt leaves the pen.

### 11.4 Plant production selector (incl. Auto)

As in the Plant view (7.8): segmented `Auto | Mince | Fillet | Sausage` mapped to `PlantProduct`, reason line for
Auto, retool-after-batch chip, `AutomationEvents.ProductionChoiceChanged` logged in the alert log ("Plant 1 retooled
to Fillet (Auto)"). The orders column hint "No plant makes X" is satisfied by any plant in Auto.

### 11.5 Shipping Dock (6)

Placement as a normal building (2x2, `AutomationBalance.DockCost`), ports shown. Inspector as in 7.8. Order cards show
the truck chip when the dock will cover them. Surplus sales and order deliveries go to the alert log with the money
amount (`AutomationEvents.ItemShipped`).

### 11.6 Status and ratchet visibility

- Product chip tooltips split stock / on belts / at dock.
- If the balance adds belt upkeep or Corporate throughput targets per act, they appear in the Goal tooltip and as a
  `warn` alert at act start ("Q2: belt upkeep +50%"). Automation is never shown as "solved": the order column and
  breach seals stay the dominant elements.

---

## 12. Naming table (single source)

New `GameNames` static class; every UI reads from it (audit B2-1, B2-2).

| Thing | Name (all acts) | Short | Notes |
|---|---|---|---|
| Money | Budget | $ | |
| FeedType.Cheap | Filler Mix | Filler | tooltip "(cheap, slow, sickly)" |
| FeedType.Standard | Harvest Blend | Harvest | "(standard)" |
| FeedType.GrowMax | GrowMax™ | GrowMax | "(fast, heavy)" |
| ResourceType.Meat | Fresh Cuts | Cuts | replaces "Raw Product" and "Meat" in UI text |
| Mince / Fillet / Sausage | Mince / Premium Fillet / Sunny Sausages | Mince / Fillet / Sausage | from `Order.ProductName` |
| Missed order | Breach | | status bar only |
| Pig | resident (Act 1) / unit (Act 2+) | | existing rule |
| Butcher | Butcher (Act 1) / Processing Station (Act 2+) | | |
| Belt | Conveyor | | |
| Dock | Shipping Dock | | |

Feed display names come from `FeedStore.offers[].displayName` today; move them to `GameNames` and have `FeedStore`
read from there.

---

## 13. What to remove or replace

| Remove | File | Replaced by |
|---|---|---|
| Floating selection panel + its demolish button | `UI/BuildingSelectionUI.cs` (and the scene panel) | inspector header + world `focus` outline |
| Right-dock pen panel | `UI/PenPanelUI.cs` UI build (keep its logic: buy, send, trend, wording) | Pen view |
| Bottom-centre feed shop | `Buildings/FeedStoreUI.cs` (keep `FeedStore.TryBuy` API) | Feed Store view |
| Feed store digit keys and Esc | `FeedStore.cs:323-337` | inspector buttons, router Esc |
| Click-to-collect on Butcher / Plant | `Butcher.cs:445-463`, `ProcessingPlant.cs:394-395` | Collect buttons, C |
| Right-click retool, own Q/E/X polling | `ProcessingPlant.cs:396-405` | router + Plant view |
| Plant multi-line world label with key help | `ProcessingPlant.cs:540-575` | badge + Plant view |
| Butcher status text line | `Butcher.cs:551` | badge + Butcher view |
| Budget in pen panel and feed store | `PenPanelUI.cs:629`, `FeedStoreUI.cs:381` | status bar only |
| Breach pips in the order header | `OrderUI.cs:164-171` | status bar |
| Text-only resource bar | `ResourceUI` auto-build | status bar groups with icons (keep the flash/shake/floater logic) |
| Act/time/strikes text labels | `GameBootstrap.cs:341-372` | status bar Goal + Breaches groups |
| Centre greeting/memo notes | `GameBootstrap.cs:375-453` | next-step slot + alert log |
| Toasts (pen, store, selection, order notice) | `PenPanelUI` toast, `FeedStoreUI` message, `BuildingSelection.Message`, `OrderUI` notice | inline error + alert feed |
| Build menu footer help | `BuildMenuUI.cs:194-208`, `273-275` | tooltips + help overlay |
| Pen panel hint/restock help lines | `PenPanelUI.cs:1189`, `1258` | tooltips + visible x5 buttons |
| Timer font-size pulse | `OrderUI.cs:237` | outline/scale pulse |
| Per-frame string rebuilds | `OrderUI.Update`, `BuildingSelectionUI.LateUpdate` | dirty flags + 4 Hz |
| Private canvases and per-file palettes / NewText helpers | all UI files | `UIRoot`, `UITheme`, `UIFactory` |

---

## 14. Build plan (classes and order)

New files (namespace-free like the rest of the project):

| File | Role |
|---|---|
| `UI/Core/UITheme.cs` | colours, type sizes, spacing, icon sprite names (sections 3-6) |
| `UI/Core/UIFactory.cs` | one set of `NewRect/NewText/NewButton/Segmented/Toggle/Chip/Bar` helpers |
| `UI/Core/UIRoot.cs` | the canvas, layers, `Reserved` rect registry, screen <-> world helpers |
| `UI/Core/UIInputRouter.cs` | contexts, Esc stack, hotkeys from `GameKeys`, the one world raycast |
| `Core/GameKeys.cs` | binding table + display names |
| `Core/GameNames.cs` | naming table |
| `Core/GameSpeed.cs` | pause owner + speeds via `PauseService` |
| `Core/Alerts.cs` + `UI/AlertFeedUI.cs` | alert model (state providers polled at 2 Hz + events) and the feed/log |
| `UI/TooltipService.cs` | tooltip + inline error |
| `UI/StatusBarUI.cs` | top bar (reuses `ResourceUI` feedback code) |
| `UI/InspectorUI.cs` + `UI/Inspector/*View.cs` | shell + Pen, Butcher, Plant, FeedStore, Conveyor, Dock views |
| `UI/WorldBadges.cs` | badges, edge arrows, port arrows, belt cost label |
| `UI/HelpOverlayUI.cs` | help |

Phases (each playable on its own):
1. **Quick wins** (1-2 days): `GameSpeed` + PAUSED chip; `GameNames` everywhere; debug keys to Ctrl+Alt; click no longer
   collects (add Collect buttons to existing panels as a stop-gap); Esc one-step; 16 px floor; order buttons 36 high.
2. **Frame**: `UIRoot`/`UITheme`/`UIFactory`, status bar, inspector with Pen/Butcher/Plant/FeedStore views, remove
   floating panel, pen panel and shop.
3. **Awareness**: world badges, alert feed + log, tooltips, crisis framing with the hole backdrop.
4. **Automation UI**: conveyor tool and port arrows, auto-ship, plant selector, dock view, belt view, tutorial steps.
5. **Polish**: help overlay, undo, Marbles options, act tone shifts.

`GameBootstrap` keeps creating the systems but builds the HUD through `UIRoot`; `TutorialDirector` points its pins at
badges and its note into the next-step slot.

---

## 15. Acceptance checklist

- [ ] Space pauses at any time outside modals; F1/F2/F3 and Tab set speed; PAUSED chip names the owner; building and
      belts work while player-paused.
- [ ] Clicking any building only selects it; one inspector bottom-right shows it; Esc closes it and deselects.
- [ ] One Esc press changes exactly one thing.
- [ ] No two panels overlap in any state except modals (check with a pen, butcher, plant, feed store, belt and dock
      selected in turn, tutorial note + memo visible, Marbles talking, 3 orders).
- [ ] Every building's state is visible as a badge without selecting it; every badge has an icon.
- [ ] Every failure shows its reason at the button and in the alert log; clicking an alert jumps to its source.
- [ ] One name per feed and product in every panel, tooltip, order and popup.
- [ ] No text below 16 px at 1920x1080; no interactive target below 32 px.
- [ ] Every interactive element has a tooltip; disabled ones say why.
- [ ] A pen -> butcher -> plant (Auto) -> dock line can be built with the belt tool and runs with zero clicks; the
      order column and breaches remain the dominant HUD elements.
- [ ] No gameplay key has two meanings in one context; all debug keys are Ctrl+Alt.
- [ ] No UI script rebuilds strings or changes font size every frame.
