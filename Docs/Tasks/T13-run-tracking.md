# T13 - Run tracking and Game Over

Script: `Assets/00_Scripts/Corporate/RunTracker.cs` (only file owned by this task).

## What it does
- Subscribes to `GameEvents` and counts this run into a `RunSummary`:
  - `Processed` (PigProcessed), `Died` (PigDied), `CoveredUp` (CoveredUp),
    `OrdersMet` (OrderCompleted), `OrdersMissed` (OrderMissed), `ManagerNumber`, `Promoted`.
  - `FirstNames`: one entry per being, in order of first sight. Collected from every pig passed in
    PigSentToButcher / PigProcessed / PigDied **and** by scanning all `IPen` components in the scene every 2 s,
    so names the player saw in Act 1 are kept even if that being later only appears as `#0347`.
    IDs (`#0347`, `Unit #12`, tokens with digits) are never recorded as names.
  - Each `LongPigData` (by reference) is counted as a body at most once (no double count if died + processed).
  - Extra (not in RunSummary): `OrdersReceived`, `SentToButcher`, lifetime stats (see API).
- 3rd `OrderMissed` (tunable) -> `GameEvents.GameOver(summary)`.
- `ActChanged(4)` -> `GameEvents.Promoted(summary)`.
- Both are fired in `LateUpdate` of the same frame, so all other listeners of the triggering event run first.
  Exactly one end event per run; afterwards the tally is frozen (late deaths after Game Over are ignored).
  If the 3rd miss and time-up land in the same frame, Game Over wins.
- PlayerPrefs (persist across runs):
  | Key | Meaning |
  |---|---|
  | `LongPigs.ManagerNumber` | current manager number (starts at 1) |
  | `LongPigs.BodyCount` | cumulative processed + died, all runs (written immediately on each body) |
  | `LongPigs.ReplacementPending` | set on Game Over; next run's Awake increments the manager number |
  | `LongPigs.RunInProgress` | abandoned-run detection (see below) |
  | `LongPigs.RunsStarted` / `Terminations` / `Promotions` | lifetime stats for end screen flavour |
- Manager number increments on the next run (next `RunTracker.Awake`, i.e. scene reload) after a Game Over.
  The restart greeting reads "Welcome, Manager #N! Your predecessor has been... rehomed."

## Public API (for end screen / HUD / Marbles tasks)
- `RunTracker.Instance` (may be null), `BuildSummary()` (snapshot, valid mid-run too).
- Instance: `ManagerNumber, Processed, Died, CoveredUp, OrdersMet, OrdersMissed, OrdersReceived, SentToButcher,
  MaxMissedOrders, StrikesLeft, IsFinalNotice, RunEnded, WasPromoted, IsReplacementManager, FirstNamesSeen`.
- Static (no instance needed, e.g. main menu): `PersistentManagerNumber, LifetimeBodyCount, LifetimeRunsStarted,
  LifetimeTerminations, LifetimePromotions, ResetPersistentData()`.
- Static events: `StrikeReceived(missed, max)` (for a Marbles line / sound on each missed order),
  `TallyChanged()`.
- The end screen should take the `RunSummary` from `GameEvents.GameOver` / `GameEvents.Promoted` and may add
  `RunTracker.LifetimeBodyCount` ("bodies under all managers").

## Unity setup
1. In `Game.unity` create an empty GameObject `RunTracker` (root level, can share a "Corporate" parent with ActManager).
2. Add component `RunTracker`. No references are required.
3. Optional HUD hooks (TMPro, on the existing HUD canvas):
   - `greetingLabel`: TMP_Text centered top, shows "Welcome to Sunny Acres, Manager #N!" for 6 s at run start, then hides itself.
   - `strikesLabel`: small TMP_Text near the order panel, shows `Performance notices  ■ □ □`; pulses on a new strike,
     turns warm red with "FINAL NOTICE" at 2/3. If the TMP font lacks the squares, set `strikeFilledMark`/`strikeEmptyMark`
     to `X` / `o` (or add the glyphs to the font asset).
4. Must exist only once per scene (a second instance destroys itself). Do not mark it DontDestroyOnLoad:
   restart = reload the scene, which creates a fresh run.
5. Execution order is -400 (after ActManager -500), so it is subscribed before ActManager fires `ActChanged(1)` in Start.

## Test in isolation (empty scene works)
1. New scene, empty GameObject + `RunTracker`, optionally a Canvas with two TMP texts wired to the HUD hooks. Play.
2. Debug keys (hold **Ctrl+Shift**, chosen to avoid the F-keys used by ActManager/OrderManager):
   | Key | Effect |
   |---|---|
   | M | fire `OrderMissed` |
   | C | fire `OrderCompleted` |
   | U | fire `CoveredUp` |
   | P | fire `PigProcessed` with a stub pig (named in Act 1, `#9xxx` ID otherwise) |
   | D | fire `PigDied` with a stub pig |
   | T | fire `ActChanged(4)` (time up -> Promoted) |
   | L | log summary + lifetime stats |
   | R | wipe all persistent data (manager #1, body count 0) |
3. Checks:
   - Console shows `Run started. Manager #1`. Press P, P, D, U, C, then L -> processed 2, died 1, covered 1, met 1, names 3.
   - Press M three times -> strike label fills, "FINAL NOTICE" at 2, then `GAME OVER - contract terminated` log on the 3rd.
     Further M/P/D presses change nothing (L to verify).
   - Stop and Play again -> `Manager #2 (replacement)`, lifetime bodies still 3 (press L).
   - Ctrl+Shift+T -> `PROMOTED`; next Play keeps the same manager number.
   - With ActManager in the scene: F9 three times (to time up) also triggers Promoted.
   - With OrderManager in the scene: letting orders expire triggers the strikes / Game Over.
4. Services.Resources is not used, so a null resource service is irrelevant.

## Tunables (inspector)
- `maxMissedOrders` 3, `timeUpAct` 4.
- `replaceManagerAfterPromotion` false (GDD only replaces after termination; set true if the promoted manager should leave the farm too).
- `abandonedRunCountsAsTermination` true: in a build, quitting or reloading the scene mid-run counts as a termination on next start
  (you cannot dodge the counter by quitting). Ignored for Editor Play-mode stops.
- `scanPensForNames`, `penScanIntervalSeconds` 2, `maxFirstNames` 500, `nonNameTokens`.
- HUD: `greetingVisibleSeconds`, strike colours, `strikePulseSeconds`, all copy strings (Marbles/corporate voice).
- `debugKeys`, `logEvents`.

## Game-flow notes
- Clear goals / feedback: the strike counter is the one persistent number during play; each miss pulses and fires
  `StrikeReceived` so Marbles/sound can react; the final notice is explicit, so Game Over is never a surprise.
- No welfare meter: deaths, cover-ups and names are counted silently and only revealed via RunSummary on the end screen.
- Immersion: copy uses corporate euphemisms ("performance notices", "rehomed"); the replacement-manager greeting and the
  persistent body count make the ratchet carry across runs.

## Known limits
- Pen scanning uses `FindObjectsByType<MonoBehaviour>` every 2 s; fine for a few dozen pens. Pens that are not MonoBehaviours are not scanned.
- A being whose `Name` is ID-only from the start never enters `FirstNames` (intended: unnamed beings are the point of Act 2/3).
- Body dedupe is by `LongPigData` reference; a task that creates a new data object for the same being would count it twice.
- A mid-run restart triggered by a pause menu (scene reload without Game Over) counts as abandoned in builds (by design, tunable).
