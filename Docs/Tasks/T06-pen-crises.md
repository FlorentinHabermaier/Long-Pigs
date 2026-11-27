# T06 - Pen crises

Owned file: `Assets/00_Scripts/Pen/PenCrises.cs`

## What it does
`PenCrises` sits on a pen's MODEL prefab next to the `IPen` implementation (`Pen`). Every second (scaled time) it adds to two hidden pressures:

| Pressure | Crisis | Driven by |
|---|---|---|
| Unrest | **Behavioral Incident** (fight) | crowding (density above 75 %, full weight at 150 %), average stress, GrowMax feed |
| Infection | **Wellness Irregularity** (disease) / **Herd-Wide Wellness Event** (plague) | crowding, poor average health, Cheap feed (GrowMax a little), contamination from earlier cover-ups, additive resistance |

A crisis fires once the pressure crosses a threshold (1 +/- 15 % jitter). It is built up over time rather than rolled each frame, so a packed, stressed, cheap-fed pen blows up sooner and more predictably. Calm pens (not crowded, low stress / good health, clean) slowly drain pressure. Nothing is shown as a number or meter. Pressure shows up as:
- stress, injuries and sickness written into `LongPigData` (Stress/Health) for the sprite tasks to draw,
- a `warningIndicator` GameObject plus a warning clip at 75 % of the threshold. If none is assigned, a minimal floating, pulsing "!" (TextMesh, faces the camera) is spawned automatically (`autoWarningCue`). The warning has hysteresis: it turns off only below 65 % (`warningHysteresis` 0.1), and the clip plays at most every 20 s per pen,
- a Marbles "cause line" in every crisis text that names the player's own levers (density, feed, earlier cover-ups).

Every crisis text names the pen (`PenLabel`, a stable "Pen N" number per pen, lowest free number): Act 1 "Over in Pen 2: ...", Act 2 "Pen 2: ...", Act 3 "PEN 2. ...". It also ends with the decision deadline: Act 1 "(Quality Assurance will tidy this up in 30 seconds if you're busy!)", Act 2 "QA auto-resolution in 30s.", Act 3 "QA IN 30S.".

Late cover-up deaths (12-25 s after a disease cover-up) light the pen's warning cue for 4 s (`shrinkagePulseSeconds`), force the warning clip and raise `CoverUpShrinkage(pig)`, so the death is visibly tied to the earlier decision.

Plague: the next disease becomes a plague once contamination reaches 2. In Act 3, a disease in a crowded pen also has a 35 % chance to be a plague.

### Options (all bad)
Options you cannot afford are still shown, marked "- INSUFFICIENT FUNDS (Quality Assurance steps in)"; choosing one runs the cover-up instead, and the text adds "Corporate does not offer mercy on credit." The player sees what money would have bought. The last option is always the free cover-up, worded "(free, for now ...)" to hint at the later cost. It is also what runs automatically after `decisionTimeout` (30 s scaled).

**Fight.** When it fires, 2-4 of the most stressed pigs are already injured.
1. *Behavioral correction - dental & posture adjustment* (Act 1: "a little trim for everyone!") (-$6/pig x inflation): every pig loses a little health; fights are suppressed (x0.35) for 150 s.
2. *Rehome the instigators* (15 % of the pen, 1-3): the most stressed are culled (`PigDied`); the rest calm down a bit.
3. *Quality assurance - file it as natural shrinkage (free, for now)*: the weakest brawler dies (`PigDied`), everyone's stress goes up, unrest restarts at 45 % (so the next incident comes sooner). Fires `CoveredUp`.

**Disease.** 25 % of the pen (lowest health) drops to Health <= 0.35.
1. *Rehome the affected*: the sick are culled; contamination -1.
2. *Wellness additive for the whole pen* (-$12/pig x (1 + 0.35 x uses) x inflation): heals, suppresses disease for a while. Each use makes the next one pricier and weaker, and raises the base disease rate (resistance ratchet).
3. *Quality assurance - this never happened (free, for now - these things do travel)*: `CoveredUp`; contamination +1; the sick stay sick and each dies 12-25 s later with a 50 % chance (`PigDied`); +0.25 infection for every other pen.

**Plague.** 60 % of the pen is affected.
1. *Full-site rehoming*: the whole pen is culled; contamination is reset.
2. *Emergency wellness program* (-$25/pig x resistance x inflation): about 25 % of the affected still die; resistance +2; contamination is reset.
3. *Quality assurance - keep it off the books (free, for now - the other pens may hear of it)*: half of the affected die now; `CoveredUp`; contamination +1 here and on every other pen, plus +0.5 infection on every other pen.

Inflation = `GameState.TargetMultiplier ^ 0.5`.

### Pacing (the ratchet, without UI overload)
- No crises at all for the first 90 s of a run (Act 1 easing in).
- Only one crisis is open at a time across the whole farm. Due crises wait at their threshold and fire once the open one is resolved.
- Global minimum gap between crisis starts: 45 s / 30 s / 18 s (Acts 1/2/3), plus a breathing gap after each RESOLUTION: 8 s / 6 s / 4 s (`postResolveGapPerAct`), so a slow decision is never followed by a modal in the same tick. Per-pen cooldown: 50 s.
- Pressure build-up per act: x1 / x1.5 / x2.2.
- Humane pens are not immune: calm decay is multiplied by 1 / 0.25 / 0 per act (`calmDecayPerAct`), and a baseline that ignores the calm/healthy check is added every minute: infection 0 / 0.12 / 0.2 (`baselineInfectionPerAct`), unrest 0 / 0.1 / 0.18 when density is above 60 % (`baselineUnrestPerAct`, `baselineUnrestMinDensity`). A good pen drifts up slowly in Act 2 and typically cracks a few minutes into Act 3.
- Wording per act: Act 1 uses names ("Margaret and Tommy had a disagreement over the trough!"), Act 2 uses IDs and "units" (#0347), Act 3 is terse upper case with a glitched "M#RBLES".
- Crises stop after `GameEvents.GameOver` or `GameEvents.Promoted`. State resets when a scene is loaded again.

## Contract usage
- Reads `IPen` (Pigs, Capacity, Feed, RemovePig), `GameState.Act`, `GameState.TargetMultiplier`, `Services.Resources` (money; if it is null, everything counts as affordable and spending is only logged).
- Fires `GameEvents.CrisisStarted(CrisisInfo)`, `GameEvents.PigDied(pig)` (after setting `Alive = false` and calling `pen.RemovePig`), and `GameEvents.CoveredUp`.
- `CrisisInfo.Choose(i)` is idempotent: a second call, a call after the timeout, or a call after the pen was demolished is ignored.
- Extra API for UI and visuals: `PenCrises.OpenCrisis`, `PenCrises.All`, `IsWarning` + `WarningChanged`, `CrisisOpened`, `CrisisResolved`, `CoverUpShrinkage`, `ForceCrisis(Kind)`.
- **For the crisis UI task (T0x CrisisUI):**
  - `PenCrises.OpenCrisisTimeRemaining` (float seconds, -1 if no open crisis or no timeout) and `PenCrises.DecisionTimeout` (-1 likewise): show a countdown before Quality Assurance acts.
  - `PenCrises.OpenCrisisOwner` (PenCrises or null): its `transform`, `Building` and `PenLabel` let the UI or camera ping or highlight the pen.
  - The Description already contains the pen label and the deadline line, so a UI that ignores the API still tells the player.
- Note for the crisis UI task: if the UI pauses the game with `Time.timeScale = 0`, the decision timeout pauses too (it runs on scaled time). That is intended.

## Unity setup
1. Open the pen building's **model prefab** (the one with `BuildingModel` and `Pen`) and add the **PenCrises** component to the same root GameObject.
2. Optional (otherwise an automatic "!" is spawned): add a child GameObject `CrisisWarning` (for example a "!" sprite or a dust-cloud particle system above the pen), deactivate it, and drag it into **Warning Indicator**.
3. Optional: assign **Warning Clip** (a short uneasy grunt) and **Crisis Clip** (a cheerful jingle that turns sour).
4. **Enable Debug** only takes effect in the Editor or in development builds (`Application.isEditor || Debug.isDebugBuild`), so release builds never get the debug keys, the IMGUI window, the log lines or the stub pen, even if the box stays ticked.
5. The placement ghost (`BuildingPreview`) also instantiates the model prefab; PenCrises detects this and disables itself on the ghost.
6. No scene objects or ScriptableObjects are needed.

## Testing in isolation
- **Without Pen (T0x) or any UI:** put an empty GameObject in a scene and add `PenCrises`. After 1 s a stub pen with 10 named pigs on Cheap feed is created; its stress rises and its health falls over time.
- **Debug keys** (configurable in the inspector, they act on the selected building's pen, otherwise the first one): **F10** forces a fight, **F11** a disease, **F12** a plague. They ignore pacing but never stack on top of an open crisis. F5-F9 are already used by `Pen`.
- **No crisis UI listening** (`GameEvents.CrisisStarted == null` when the crisis fires): an IMGUI window shows the title, description, options and the timeout. Click an option or press **1-4**. Every crisis and resolution is also logged to the Console.
- **Natural triggering:** to skip the grace period, set *Run Grace Seconds* to 0 and fill the pen with Pen's F8 (bulk intake to 150 %). A fight or disease should follow within about a minute. Turn on *Log Pressure* to see the build-up rates in the Console (debug only, never on screen).
- **Ratchet:** press F9 (Pen) to change `GameState.Act`, then force a crisis to see the Act 2 and Act 3 wording and the shorter gaps.
- **Readability checks (rework round 1):** force a crisis and confirm the text names the pen ("Pen 1") and ends with the QA deadline; the IMGUI window shows the live countdown from `OpenCrisisTimeRemaining`. With `Services.Resources` present and money at 0, the paid option is shown as INSUFFICIENT FUNDS and runs the cover-up. Pick a disease cover-up and watch the pen's "!" light up again when a unit dies 12-25 s later. Resolve a crisis late and confirm the next one waits at least the post-resolution gap.
- **Check:** after choosing, culled pigs disappear from the pen and `PigDied` fires once per pig. Cover-ups fire `CoveredUp`. Money drops by the shown amount when `Services.Resources` exists. Repeated additive use shows a higher price in the next disease crisis.

## Tunables
All of them are in the inspector, grouped as Pacing, Density, Fights, Disease, Costs, Consequence windows, Feedback and Debug. Start with these:
- `runGraceSeconds`, `globalGapPerAct`, `riskPerAct` for overall crisis frequency.
- `comfortableDensity` / `saturatedDensity` to match `Pen.maxDensity`.
- `decisionTimeout` (0 = wait forever).
- Cost per pig values and `resistancePerUse`.

## Known limits
- Health and Stress are also changed by the raising tasks. Crises only make one-off changes; they assume no other system resets those values.
- Contamination does not decay on its own. Only culling or the emergency program clears it, which is intended.
- Plague spread goes to all pens, not only the neighbours; there is no grid adjacency.
- The cost check happens when the crisis is built. If money runs out before the player chooses, a paid option falls back to the cover-up.
- An unaffordable option cannot be greyed out (`CrisisInfo` has no "disabled" flag), so it is shown with an INSUFFICIENT FUNDS tag and maps to the cover-up.
- Pen labels are numbers ("Pen N"), not building names; the number is the lowest free one when the pen is built, so a rebuilt pen can reuse a demolished pen's number.
