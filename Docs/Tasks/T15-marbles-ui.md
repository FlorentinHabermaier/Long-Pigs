# T15 - Marbles UI

Owned files:
- `Assets/00_Scripts/UI/MarblesUI.cs` (MonoBehaviour: portrait, speech bubble, queue, typewriter, glitch)
- `Assets/00_Scripts/UI/MarblesLines.cs` (ScriptableObject line table, plus the `MarblesTrigger` / `MarblesPriority` enums and the built-in default lines)

## What it does
- Shows Marbles in the bottom-left corner: a portrait, a title label and a speech bubble that grows upwards. Text types out with a typewriter effect and short pauses at punctuation.
- Listens to **every** `GameEvents` trigger: `ActChanged` (1..3 = act start, 4 = time up), `OrderReceived`, `OrderCompleted`, `OrderMissed`, `PigSentToButcher`, `PigProcessed`, `PigDied`, `CoveredUp`, `CrisisStarted`, `GameOver`, `Promoted`. It also has an `Idle` trigger (nothing said for a while).
- Picks a line from `MarblesLines` by **trigger and act**. Lookup order: exact act, then the any-act entry (`act = 0`), then the built-in defaults (unless `fillMissingFromDefaults` is off). Lines come from a shuffle bag, so every line plays once before any repeats, and the same line never plays twice in a row.
- **Tone per act** (`actStyles`):
  - Act 1 "Marbles · Your Farm Pal": warm cream bubble, slow friendly typing, uses names, idle tips teach the loop.
  - Act 2 "Marbles · Compliance Liaison": cooler grey bubble, says "units", `{pig}` becomes an ID (`#0347`).
  - Act 3 "MARBLES": grey-blue bubble, fast clipped typing, lines are tired and cracking.
- **Act-3 glitch**: random pulses every 4-10 s, plus a stronger pulse on act start, on crises and on important lines. A pulse jitters the portrait, flickers its colour red/cyan, swaps the placeholder face (`O_O`, `x_x`...) or shows `glitchPortrait`, and corrupts letters in the bubble text and title. Hooks for other systems: the static `MarblesUI.GlitchPulse(float intensity)` event, the `onGlitch` UnityEvent, and `MarblesUI.Instance.Glitch(intensity, duration)` to start one.
- **Euphemistic voice**: Marbles never says kill, dead or suffer. Processing / harvest / shrinkage / rehoming / quality assurance / wellness additive / units / density are used instead. Every placeholder line is in `MarblesLines.BuildDefaultSets()`, so the game works without an asset.
- No welfare meter: Marbles only reacts to events. The one count Marbles states is **missed orders against the contract limit** ("{missed} of 3"), because that is a goal the player has to know. Death bursts are reported once as "{count} units of shrinkage", never as a running total.

## Flow rules (why it does not spam)
- Priorities: Chatter < Normal < Important < Critical (default per trigger in `MarblesLines.DefaultPriority`).
  - Chatter (sent to butcher, processed, idle): plays only when the bubble is free and nothing is queued. Each has a cooldown (10 s / 18 s).
  - Important (act start, time up, order missed, many deaths, crisis): interrupts a Normal or Chatter line that is showing, and drops the rest of that line's group.
  - Critical (Game Over, Promoted): clears the queue. Nothing below Critical plays after the run ends.
- **The first time** any trigger happens in a run, it always plays at least at Normal priority, ignoring cooldowns. This teaches the player what each event means.
- When a new line arrives for a trigger that already has a line waiting, the new one replaces the old one (two order pings become one line).
- Deaths inside 1.5 s are merged into one line (`PigDiedMany` with `{count}`). Death lines have a 6 s cooldown. Deaths during the cooldown are added to the next line's count, so none go unmentioned.
- The queue holds at most 4 lines and drops the lowest priority first. While more lines are waiting, the hold time shrinks (x0.6), and a blinking `>>` shows there is more.
- **Click the bubble** to finish typing, or to skip a line that is fully shown. **Click the portrait** to replay the last line.
- Everything runs on unscaled time, so Marbles still talks while a crisis popup sets `Time.timeScale = 0`.
- The bubble blocks raycasts only while it is visible. The portrait always does. `BuildingSystem` and `BuildingSelection` already ignore clicks over UI.
- `||` inside a line splits it into consecutive bubbles. The Act 1 intro uses this for a three-step tutorial.

## Unity setup steps
1. Open `Assets/Scenes/Game.unity`.
2. **Quick setup (recommended):** on the existing HUD Canvas, create an empty child `RectTransform` named `Marbles` and add the component **MarblesUI**. Leave all references empty. On Awake it builds the portrait, title, bubble, tail and text in the canvas's bottom-left corner.
   - If it is placed on a GameObject that is not under a Canvas, it creates its own `MarblesCanvas` (Screen Space Overlay, sort order 50, scaled to 1920x1080).
   - Optional: drag any existing TMP text into `Font Template` so it uses the game font.
3. **Optional line asset:** Project window > *Create > Long Pigs > Marbles Lines*. The new asset is pre-filled with the default table (`Reset()`). Edit the lines and assign it to `MarblesUI.lines`. Entries with `act = 0` are fallbacks for any act. Missing entries fall back to the built-in defaults while `Fill Missing From Defaults` is on.
4. **Optional art:** assign `Portrait By Act` (3 sprites, Act 1..3; an empty slot uses the previous act's sprite), `Glitch Portrait`, and a 9-sliced `Bubble Sprite`. When a portrait sprite is set, the placeholder chef hat and ASCII face are hidden.
5. **Optional hand-built UI:** assign `Portrait` (Image), `Bubble` (Image), `Bubble Text` (TMP), `Name Label` (TMP) and `Continue Mark` (TMP). If both `Portrait` and `Bubble Text` are set, nothing is auto-built. A CanvasGroup is added to the bubble if it has none.
6. An `EventSystem` must exist (the scene already has one for the building UI), so other systems ignore clicks over Marbles.
7. Use only one MarblesUI per scene. A second one disables itself and logs a warning.
8. For builds, turn off `Debug Keys`.

## How to test in isolation
You need an empty scene with an EventSystem and a GameObject with MarblesUI. No other task is required: `Services.Resources` is not used, and the act comes from `GameState.Act` (default 1).
- After 1.5 s the Act 1 intro plays as three bubbles. This fallback only runs when no ActManager has fired `ActChanged(1)`.
- Debug keys: hold **Left Shift** and press:

| Key | Fires |
|---|---|
| 1 | OrderReceived |
| 2 | OrderCompleted |
| 3 | OrderMissed (counts toward `{missed}`) |
| 4 | PigSentToButcher (stub pig with a random name and ID) |
| 5 | PigProcessed |
| 6 | PigDied (one) |
| Backspace | 4 PigDied at once (tests merging into "{count} units") |
| 7 | CoveredUp |
| 8 | CrisisStarted (stub title) |
| 9 | next act (1 -> 2 -> 3 -> 1). Act 1 resets the run. |
| 0 | glitch pulse now |
| - | GameOver (stub summary, Manager #4) |
| = | Promoted |

- By default (`Debug Fire Global Events` off) the keys drive **only Marbles**, and Shift+9 does not touch the shared `GameState`. That makes them safe in the full game. Turn the option on to fire the real `GameEvents`, which also tests the subscription path, but other systems then react too.
- Things to check:
  - Act 1 uses names. After Shift+9, Act 2 shows `#0347`-style IDs.
  - In Act 3 the portrait and text glitch every few seconds.
  - Spam Shift+4: only the first press always speaks, then the 10 s cooldown applies.
  - Shift+3 during a chatter line interrupts it.
  - Clicking the bubble skips. Clicking the portrait replays.
- Turn on `Log Lines` to see every chosen line with its trigger, act and priority in the Console.

## Tunables (Inspector)
| Field | Default | Notes |
|---|---|---|
| `actStyles[i]` | see code | title, bubble/text/portrait colours, chars per second (42/50/64), base hold (2.6/2.2/1.7 s), idle seconds (40/60/75, 0 = off), placeholder face |
| `holdPerChar`, `minHold`, `maxHold` | 0.03 / 2 / 7 s | hold = base + chars × perChar, clamped |
| `queuedHoldFactor` | 0.6 | shorter hold while lines are waiting |
| `gapSeconds`, `fadeSeconds` | 0.35 / 0.18 | |
| `sentencePause`, `commaPause` | 0.18 / 0.07 | typewriter rhythm |
| `maxQueue` | 4 | |
| `endLineHold` | 14 s | last bubble of Game Over / Promoted |
| `pigSentCooldown`, `pigProcessedCooldown`, `coveredUpCooldown`, `orderReceivedCooldown` | 10 / 18 / 6 / 3 s | |
| `deathCoalesceWindow`, `deathLineCooldown` | 1.5 / 6 s | |
| `firstTimeAlwaysSpeaks` | on | |
| `maxMissedOrders` | 3 | only for `{maxMissed}` / `{missedLeft}` text |
| `introFallbackDelay` | 1.5 s | 0 = never play the intro without an ActManager |
| `glitchFromAct` | 3 | 0 = never |
| `glitchIntervalMin/Max`, `glitchDuration`, `glitchJitter`, `glitchCorruptChance` | 4 / 10 s, 0.35 s, 7 px, 0.12 | |
| `glitchColorA/B`, `glitchFaces` | red / cyan, ASCII faces | |
| `debugKeys`, `debugFireGlobalEvents`, `logLines` | on / off / off | |

Line tokens: `{pig}` (name in Act 1, `#0347` from Act 2), `{name}`, `{id}`, `{count}`, `{crisis}` (CrisisInfo.Title), `{missed}`, `{maxMissed}`, `{missedLeft}`, `{manager}`, `{processed}`, `{died}` (the last three come from RunSummary on Game Over / Promoted).

Public API for other tasks (optional):
- `MarblesUI.Instance.Say(text, priority)`: for custom hints, such as a tutorial step.
- `SayTrigger(trigger)`
- `Glitch(intensity, duration)`
- `Clear()`
- `IsSpeaking`, `CurrentAct`
- the static `MarblesUI.GlitchPulse` event

## Known limits
- `{missed}` is counted by Marbles itself from `OrderMissed`. It resets when Act 1 starts after a Game Over or Promoted. If the order task ever forgives misses, the number could differ from the real one.
- The "Manager #N" greeting at the start of a run is not shown, because the contract has no access point for the manager number before Game Over. `{manager}` is only filled from `RunSummary`.
- If an ActManager starts the run more than 1.5 s after load (for example with `Auto Start` off and a menu), the fallback intro has already played and the later `ActChanged(1)` is skipped. Set `introFallbackDelay = 0` in that setup.
- The placeholder portrait is a pink block with a white chef hat and an ASCII grin. Real pixel-art sprites should be assigned.
- Without a `bubbleSprite` the bubble is a plain rectangle.
- In Unity 6, TMP's `enableWordWrapping` may be flagged obsolete. That is a warning, not an error, and the same call is used in `ResourceUI`.
- There is no audio hook yet besides `GlitchPulse` and `onGlitch`. A "blip" per typed character could be added later.
