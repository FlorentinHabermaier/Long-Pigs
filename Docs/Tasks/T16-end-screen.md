# T16 - End screen

Owned file: `Assets/00_Scripts/UI/EndScreenUI.cs`

## What it does
- Subscribes (OnEnable) to `GameEvents.GameOver` and `GameEvents.Promoted`. The first ending event of a run wins; later ones are ignored.
- Shows a full-screen corporate memo from Sunny Acres Provisions on its own overlay canvas (built at runtime, sorting order 900). It needs no manual UI wiring.
  - Header: `SUNNY ACRES PROVISIONS · INTERNAL MEMO`, `TO: Manager #N` (from `RunSummary.ManagerNumber`, left out if it is 0 or less).
  - Stamp `[ TERMINATED ]` (red) or `[ PROMOTED ]` (green).
  - Headline:
    - Game Over: "Your contract has been terminated." / "A replacement manager has been assigned."
    - Promoted: "Congratulations, Regional Manager." / "Your farm is one of twelve. Next year's targets will follow shortly."
  - Tally ("END-OF-TERM FIGURES"), taken from `RunSummary`. Each euphemism row is followed a beat later by its plain meaning in red. This is the rotten core finally said out loud. It is the only place in the game with a full tally (no welfare meter in game):
    - Units processed -> "N people killed and sold as meat."
    - Shrinkage -> "N people died in your pens before they could be sold."
    - Quality assurance cases -> "N deaths hidden from the inspector."
    - Orders fulfilled
    - Orders missed (Game Over: "Demand did not wait. It never does.")
    - Total bodies (Processed + Died). If the PlayerPrefs key `LongPigs.BodyCount` exists (the key RunTracker writes; same string literal, no code coupling) and is bigger, it reads "Across every manager before you: N."
  - Marbles gives one cheerful euphemistic line.
  - The slogan **"Every body was somebody."**, then the first names from `RunSummary.FirstNames`, comma-separated, inside a fixed-height names region (max 220 reference px, smaller if the rest of the memo leaves less room). As many names as fit are listed (binary search with `TMP_Text.GetPreferredValues`, hard cap 120); everyone else folds into "and N others". If there are more bodies than names, the extra bodies count as "others". With no names it reads "N names were never written down." TMP overflow is set to Ellipsis as a safety net.
  - Restart button ("Report to farm (next manager)" / "Begin next fiscal year") reloads the active scene. It sits in a footer pinned to the bottom of the paper, outside the flowing content, so it can never be pushed off the memo. The paper height is also clamped to the real screen height (ultrawide, small windows).
  - Hints in memo voice, small and muted: "Click to acknowledge receipt" (skip), "Press Enter to sign" (restart).
- Pacing: 0.6 s delay, the memo fades in over 0.8 s, then reveals line by line in unscaled time (about 8 s in total). Tally rows keep their truth line in the layout (transparent until revealed), so nothing jumps.
- Input arming (no accidental skip or restart):
  - Skip input (click, Space, Enter) is ignored until the fade-in has finished plus `skipArmDelay` (1.0 s), so about 2.4 s after the ending fired. A click on a building at the moment of game over does nothing. The skip hint only appears once skip is armed.
  - After the reveal, restart is locked for `restartLockout` (1.5 s) while the button fades in (alpha 0.25 -> 1, not interactable). After that, Enter, Numpad Enter, R or a click on the button restarts.
  - Space never restarts. The button is not auto-selected and has no navigation, so the UI submit action (Space) cannot trigger it either. Ctrl+R is ignored (it belongs to RunTracker's Ctrl+Shift+R debug wipe).
- `Time.timeScale` is set to 0 while the screen is up, so the farm freezes behind the memo. Restart sets it back to 1 before reloading. The backdrop blocks UI clicks into the game.
- If the scene has no `EventSystem`, one is created with an `InputSystemUIInputModule` (new Input System).
- If the scene is not in Build Settings (an isolated test scene), restart loads it by path in the Editor through `EditorSceneManager.LoadSceneInPlayMode`.
- Public API: `EndScreenUI.Instance`, `IsShowing`, `Show(RunSummary)`, `Restart()`.

T16 does **not** decide when the run ends, does not fire `GameOver`/`Promoted`, and does not write PlayerPrefs (the manager counter and body count belong to RunTracker). It only reads `RunSummary` and the body-count key. The `Promoted` flag is forced from the event that fired, so a summary with a wrong flag still shows the right ending.

## Unity setup steps
1. Open `Assets/Scenes/Game.unity`.
2. Create an empty GameObject named `EndScreen` at the scene root and add the component `EndScreenUI`. Keep the object active, because it has to be subscribed for the whole run.
3. Optional: assign a pixel `TMP_FontAsset` to `Font`. If you leave it empty, the TMP default font is used.
4. Use only one per scene. A second one destroys itself.
5. For builds: untick `Debug Keys`.
6. Make sure `Game.unity` is in File > Build Settings, so restart uses the build index.

## How to test in isolation
1. Create a new empty scene with a Camera and the `EndScreen` GameObject (step 2 above). Nothing else is needed: no EventSystem, no resources, no other tasks.
2. Enter Play mode and click into the Game view.
   - **Ctrl+Shift+G**: Game Over with stub data (31 processed, 9 died, 3 covered up, 7 met, 3 missed, Manager #7, 23 stub names).
   - **Ctrl+Shift+H**: Promoted with stub data (64 / 17 / 6 / 19 / 2).
   - **Ctrl+Shift+Alt+G / H**: large run (200 names, 120 processed + 30 died = 150 bodies, Manager #23) to test the layout.
   - F-keys are avoided on purpose: F9-F12 are taken by ActManager, PenPanelUI and Butcher, and macOS grabs F11/F12. G and H are not used by RunTracker's Ctrl+Shift keys (M C U T P D L R), PenVisuals' Ctrl keys (P O K L J U) or ResourceManager's Ctrl+digits. On a Mac, Ctrl is the Control key, not Cmd.
3. Check the following:
   - Click and press Space repeatedly from the moment you trigger the ending. Nothing is skipped for about 2.4 s (delay and fade-in). Then "Click to acknowledge receipt" appears, and a click skips to the full memo.
   - After the reveal, the button fades in. Enter, R and clicks do nothing for 1.5 s. Then "Press Enter to sign" appears and Enter restarts.
   - Pressing Space over and over never restarts.
   - With Ctrl+Shift+Alt+G the memo stays on screen, the names region ends with "and N others", and the button stays pinned to the bottom of the paper. Also try a 2560x1080 and a 1280x720 Game view.
   - After the restart, Ctrl+Shift+H works again.
   - `Time.timeScale` is 0 while the memo is up and 1 after the restart.
4. Integration test: tick `Debug Fires Global Event`. The debug keys then invoke the real `GameEvents.GameOver/Promoted`, so other listeners react too (for example, ActManager stops its clock).
5. Lifetime body count: with RunTracker in the scene, it writes `LongPigs.BodyCount` itself. Without it, run `PlayerPrefs.SetInt("LongPigs.BodyCount", 500)` from any debug script, then trigger an ending. The Total bodies row should read "Across every manager before you: 500."

## Tunables (Inspector)
| Field | Default | Notes |
|---|---|---|
| `pauseGameOnShow` | true | timeScale 0 while showing |
| `showDelay` | 0.6 s | the last frame of the farm stays visible before the memo |
| `fadeInSeconds` | 0.8 s | |
| `skipArmDelay` | 1.0 s | skip is ignored until the fade-in is done plus this |
| `restartLockout` | 1.5 s | restart is ignored after the reveal while the button fades in |
| `lineInterval` | 0.55 s | pause between tally lines |
| `truthDelay` | 0.45 s | pause between a euphemism and its meaning |
| `maxNamesShown` | 120 | hard cap; fewer are shown if they do not fit, the rest becomes "and N others" |
| `namesMaxHeight` | 220 px | height budget of the names region |
| `lifetimeBodiesPrefsKey` | `LongPigs.BodyCount` | same string as `RunTracker.PrefBodyCount`; shown only if the key exists |
| `skipHintText`, `restartHintText` | "Click to acknowledge receipt", "Press Enter to sign" | memo voice |
| texts (headlines, Marbles lines, button labels, slogan, memo header) | see GDD | all editable |
| colours | greyish-blue paper and ink, red truth/stamp | |
| `canvasSortingOrder` | 900 | above HUD and crisis popups |
| `debugKeys`, `debugGameOverKey`, `debugPromotedKey` | on, G, H (with Ctrl+Shift; add Alt for a large run) | **turn off for builds** |
| `debugFiresGlobalEvent` | false | |

## Known limits
- The memo height is capped at 1040 reference px and at the screen height minus 40 px margins. The names region absorbs any shortage (min 60 px). The rest of the memo has a fixed size, so the memo fits any screen. On very short windows the content above the footer is clipped (RectMask2D), but the button always stays visible.
- World clicks into the farm (BuildingSystem raycasts) are not blocked by the UI backdrop itself. They are stopped because the game is paused (timeScale 0) and because the run is over. If a system reads input in unscaled time, it should check `EndScreenUI.Instance?.IsShowing`.
- The PlayerPrefs key for the lifetime body count is not part of the shared contract. It duplicates RunTracker's string literal on purpose (no code coupling). If RunTracker renames it, update `lifetimeBodiesPrefsKey`.
- Restart is a full scene reload. Other tasks must reset their statics in `Awake` (T12 already does this for `GameState`).
