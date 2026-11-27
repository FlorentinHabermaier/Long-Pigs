# T14 - Crisis popup

Owned file: `Assets/00_Scripts/UI/CrisisUI.cs`

## What it does
- Subscribes to `GameEvents.CrisisStarted`. Every `CrisisInfo` it receives goes into a FIFO queue, and the memos are shown one at a time as a modal "Incident Memo" from Sunny Acres Provisions. Each memo has a header band with the Marbles portrait, a title, a description, one button per entry in `Options`, a Marbles line, and an "+N more memos" counter when more are waiting.
- **Pause:** when the first memo opens it saves `Time.timeScale` and sets it to 0. While the popup is open it keeps the scale at 0, even if speed buttons change it (`enforcePause`). When the queue is empty it restores the saved value. If the game was already paused (saved value 0), it stays paused. All animation uses unscaled time.
- **Choose:** clicking a button, or pressing `1..9` / `Numpad1..9`, calls `info.Choose(index)` once, inside a try/catch. The click is ignored for `armDelay` seconds after a memo opens, and the buttons fade in during that time, so a click meant for the farm can't pick an option by accident. After a choice the picked button turns red, the other buttons fade, and an "APPROVED" stamp slams on ("PROCESSED" from Act 2 on). The stamp holds for `decisionHold` seconds, then the next memo opens or the game unpauses.
- **Queue:** a crisis that arrives while a memo is open, including one raised from inside `Choose()` as a chain reaction, waits in the queue and is shown after the current one.
- **No way out:** the popup has no close, Escape or cancel. The only way to continue is to pick one of the offered options (design pillar 1). A full-screen backdrop blocks clicks on the HUD and the world.
- **Act tone** (`GameState.Act`):
  - Act 1: warm header "A little hiccup on the farm!", friendly Marbles line.
  - Act 2: "INCIDENT REPORT #0007", and Marbles talks about "units".
  - Act 3: red header "URGENT - INCIDENT #0012". The card shakes when it opens, and the header text and portrait glitch now and then.
- **Fallbacks:** if `Options` is null or empty, the memo shows one "Noted." button and does not call `Choose`. A null `CrisisInfo` is ignored. An empty title becomes "Operational irregularity".
- **End of run:** on `GameOver` / `Promoted` it clears the queue, hides the popup and restores the saved time scale. The end screen should set its own time scale in its own handler, or later. On disable or destroy (scene reload) the saved time scale is always restored, so the game is never left frozen behind a hidden popup.
- It does not need `Services.Resources` at all. No welfare value is shown anywhere.

## Read API for other tasks (optional, not contract)
- `CrisisUI.IsOpen`: true while a memo is on screen. Building placement and selection, and hotkeys such as the 1..9 build keys, can ignore input while it is true. Time is paused anyway.
- `CrisisUI.PendingCount`: number of crises waiting behind the current memo.
- `CrisisUI.Resolved` (static event `(CrisisInfo, int)`): local notification after a choice, e.g. for SFX or analytics.

## For crisis producers (T13 etc.)
- Build a `CrisisInfo` with `Title`, `Description`, `Options` (2-3 short lines in euphemisms, with the cost in the text, e.g. `"Wellness additive  -$60"`) and `Choose`, then call `GameEvents.CrisisStarted?.Invoke(info)`.
- Apply the consequences inside `Choose`. It is called on the click frame while time is still 0. Visible results (sprite changes, money deltas) then appear when time resumes, about 0.55 s later.
- Show the costs in the option text so the player can trace each consequence to a choice (Feedback/Control). The popup does not compute costs itself.

## Unity setup steps
1. Open `Assets/Scenes/Game.unity`.
2. Create an empty GameObject `CrisisUI` at the scene root. It must **not** be under the existing HUD Canvas, because it builds its own Canvas. Add the component `CrisisUI`.
3. That is all you need. At runtime it creates a Screen Space Overlay canvas (`sortingOrder` 500, above the HUD) with the whole popup. If the scene has no EventSystem, it creates one with `InputSystemUIInputModule`.
4. Optional, in the Inspector:
   - `Font`: the project TMP font (empty = TMP default font).
   - `Marbles Portrait`: the Marbles sprite (empty = a text face placeholder).
   - `Open Clip` / `Choose Clip`: e.g. a paper slide and a rubber stamp sound.
5. Use only one CrisisUI per scene. A second one removes itself and logs a warning.
6. For builds, untick `Debug Keys`.

## Tunables (Inspector)
| Field | Default | Notes |
|---|---|---|
| `armDelay` | 0.45 s | input lock after a memo appears |
| `decisionHold` | 0.55 s | stamp hold before the next memo or unpause |
| `appearDuration` | 0.18 s | fade/scale-in |
| `pauseTime` | true | sets Time.timeScale = 0 while open |
| `enforcePause` | true | re-applies 0 if another script changes it |
| `numberKeyShortcuts` | true | 1..9 / numpad pick options |
| `clearOnRunEnd` | true | drop the queue on GameOver/Promoted |
| `canvasSortingOrder` | 500 | must be above the HUD and below the end screen if that should cover it |
| `referenceResolution` | 1920x1080 | CanvasScaler |
| `cardWidth` | 620 | |
| colours | greyish-blue/cream/yellow | header turns `headerColorAct3` (muted red) in Act 3 |
| `debugKeys`, `debugSingleKey` (C), `debugBurstKey` (V) | on | used with Left Shift held |

The header, Marbles and "+N more" texts per act are in the static arrays `HeaderByAct`, `MarblesByAct` and `MoreByAct` at the top of the script.

## How to test in isolation
1. Use an empty scene, or the Game scene, with only the `CrisisUI` GameObject. No other task is needed, and `Services.Resources` may be null.
2. Enter Play mode.
3. **Left Shift + C** fires one sample crisis (it cycles through pen fight / sickness / plague samples).
   - Check that the popup appears, the game pauses (`Time.timeScale` = 0, and any moving objects stop), and the buttons need about 0.45 s before they react.
   - Click an option, or press 1/2/3. Check that the stamp appears, the Console shows `[CrisisUI debug] Sample crisis N resolved with option i: ...`, and the popup closes and time resumes.
4. **Left Shift + V** fires three crises at once. Check the "+2 more memos" counter, then resolve them in order. Time resumes only after the last one.
5. Escape does nothing. There is no way out except picking an option.
6. Act tone: in Play mode set `GameState.Act` to 2 or 3, through a debugger or T12's F9 key if ActManager is in the scene, then fire again. You should see the ID header in Act 2, and the red header with shake and glitch in Act 3.
7. Pause interplay: set `Time.timeScale = 0.5` before firing. After you resolve the crisis, it should be 0.5 again.

## Known limits
- Other scripts that read `Mouse.current` directly (e.g. BuildingSystem) do not see the UI backdrop. Time is frozen, but they should check `CrisisUI.IsOpen` to also skip world clicks and placement while a memo is open.
- The popup does not show option costs or previews by itself. The producer has to write them into the option text.
- If GameOver fires while a memo is open, the memo is dropped without calling `Choose`.
- There is no gamepad navigation (button navigation is off on purpose, so no option is pre-selected).
