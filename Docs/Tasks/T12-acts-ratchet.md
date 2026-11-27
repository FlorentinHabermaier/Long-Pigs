# T12 - Acts and ratchet

Owned file: `Assets/00_Scripts/Corporate/ActManager.cs`

## What it does
- Runs the 20-minute run clock, split into three acts ("fiscal quarters"):
  - Q1 · Spring Harvest: 0-7 min, multiplier x1.0
  - Q2 · Growth Phase: 7-14 min, multiplier x1.4
  - Q3 · Maximum Yield: 14-20 min, multiplier x1.9
- When an act starts it sets `GameState.Act` (1..3) and raises `GameState.TargetMultiplier`, then fires `GameEvents.ActChanged(act)`.
- At 20:00 it fires `GameEvents.ActChanged(4)` ("time is up") and stops the clock. `GameState.Act` stays at 3.
  T12 does **not** fire `Promoted`. The end-of-run task listens for `ActChanged(4)` and decides that.
- The ratchet does not look at performance at all. Multipliers can only go up: a config value lower than the previous act is clamped, and `GameState.TargetMultiplier` is never lowered while a run is going.
- It stops the clock on `GameEvents.GameOver` / `GameEvents.Promoted`.
- `Awake` resets `GameState.Act = 1` and `TargetMultiplier = act1` so a scene reload (restart after Game Over) starts clean, even with domain reload turned off.
- `ActChanged(1)` is fired in `Start()`, after every `Awake`/`OnEnable`, so listeners that subscribe in `OnEnable` or `Awake` get it. `[DefaultExecutionOrder(-500)]` makes `GameState` valid before other scripts' `Awake` runs.
- Each listener is called on its own inside try/catch, so one broken subscriber can't stop the act flow.
- A big time step (a debug skip or a hitch) still fires every act in order. No act is ever skipped.

## Optional HUD hook (no welfare meter)
These three TMP fields are all optional. The game works without any of them.
- `actLabel`: e.g. `Q2 · Growth Phase  target x1.4`
- `timeLeftLabel`: `Quarterly review in 4:12`. In the last `reviewWarningSeconds` (30 s) of an act it turns a warning colour and previews the next target: `(next target x1.9)`. In Act 3 it reads `Year-end review in ...`. After time is up it reads `Review in progress`.
- `memoLabel`: a short memo from Sunny Acres Provisions in Marbles-style euphemisms. It appears for `memoVisibleSeconds` (8 s) at each act start and announces the raise in percent (e.g. "+40%"). This makes the ratchet readable and announced instead of opaque.
- The label text is rebuilt at most once per second.

Read API for other tasks (optional, they can also use `GameState` only): `ActManager.Instance` exposes `CurrentAct`, `ElapsedSeconds`, `ActTimeLeft`, `RunTimeLeft`, `RunProgress01`, `ActProgress01`, `NextTargetMultiplier`, `CurrentActName`, `TimeIsUp`, `StartRun()`, `StopRun()`, `SetPaused(bool)`, `SkipToNextAct()`, and the static event `ActManager.ActStartedLocal(act, multiplier)`.
Other tasks should still prefer `GameEvents.ActChanged` and `GameState`, because that is the contract.

## Unity setup steps
1. Open `Assets/Scenes/Game.unity`.
2. Create an empty GameObject named `ActManager` at the scene root. Add the component `ActManager`.
3. Leave `Auto Start` on. If an intro or main menu should start the run, turn it off and call `ActManager.Instance.StartRun()`.
4. Optional HUD: on the existing HUD Canvas, create three `TextMeshPro - Text (UI)` objects:
   - `ActLabel`: top centre, font size about 22
   - `TimeLeftLabel`: under it, font size about 18
   - `MemoLabel`: a top-right panel, word wrap on, width about 380, font size about 16, Rich Text on
   Then drag them into the matching ActManager fields. `MemoLabel` is hidden automatically on Awake.
5. Use only one ActManager per scene. A second one destroys itself and logs a warning.

## Tunables (Inspector)
| Field | Default | Notes |
|---|---|---|
| `acts[i].durationSeconds` | 420 / 420 / 360 | 7 + 7 + 6 min = 20 min |
| `acts[i].targetMultiplier` | 1.0 / 1.4 / 1.9 | clamped so it never goes down |
| `acts[i].displayName` | Q1/Q2/Q3 names | HUD only |
| `acts[i].memo` | corporate memos | `{0}` = raise in %, `{1}` = act number |
| `reviewWarningSeconds` | 30 | warning colour and next-target preview |
| `useScaledTime` | true | `Time.timeScale = 0` (pause or crisis popup) pauses the run clock |
| `memoVisibleSeconds` | 8 | |
| `debugKeys` | true | **turn off for builds** |
| `logActChanges` | true | Console log on every act change |

For a quick playtest you can set the durations to 60/60/60.

## How to test in isolation
You only need an empty scene with the ActManager GameObject. Adding the three TMP labels is optional.
Debug keys (new Input System):
- **F9**: jump to the next act. After time is up, or before start, it restarts the run.
- **F10**: +60 seconds
- **F11**: toggle a 10x clock (a whole run in 2 min)
- **F12**: log the state (act, GameState.Act, multiplier, elapsed, time left)

What to check:
1. Press Play. The Console shows `Act 1 ... TargetMultiplier = 1.00`, and the memo appears.
2. Press F9. You see `Act 2 ... 1.40`, and the memo says "+40%".
3. Press F9. You see `Act 3 ... 1.90`, and the memo says "+36%".
4. Press F9. You see `Time is up -> ActChanged(4)`, the clock stops, and the label reads "Review in progress".
5. F11, then wait: act changes happen at 0:42 / 1:24 / 2:00 real time. In the last 3 real seconds of an act the time label turns red and previews the next target.
6. To check the event itself, put any script with `GameEvents.ActChanged += a => Debug.Log(a);` in OnEnable, or use the T-tasks that listen to it. It must log 1, 2, 3, 4 in order with no duplicates.
7. Restart check: reload the scene. You should see Act 1 with multiplier 1.00 again.
8. Invoking `GameEvents.GameOver(new RunSummary())` (from another task or a test script) stops the clock.

## Known limits
- F9 to F12 may collide with debug keys of other tasks. Turn them off with `debugKeys`.
- The ratchet is a step per act. There is no creep inside an act, on purpose, so the player can read and expect it.
- T12 does not scale orders itself. The order task (T-orders) must read `GameState.TargetMultiplier` when it creates orders (quantity and/or deadline).
- T12 does not decide Promoted vs Game Over. That is the end-screen/run task's job, based on `ActChanged(4)`.
- `SetPaused` only pauses this clock. A crisis popup that sets `Time.timeScale = 0` already pauses it when `useScaledTime` is on.
