# T07 - Long pig visuals (code)

Files: `Assets/00_Scripts/Pen/PenVisuals.cs`, `Assets/00_Scripts/Pen/LongPigView.cs`
(`LongPigView.cs` also contains `PigCondition`, `LongPigVisualSettings` and `PigSpriteLibrary`, the placeholder sprite generator.)

## What it does
- `PenVisuals` sits on a pen's **model prefab**. It finds the `IPen` (assigned field, then same object, parents, children) and keeps one `LongPigView` per pig in `IPen.Pigs`. Pigs that join pop in. Pigs that leave fade out. A dead pig (`Alive == false`, or reported through `GameEvents.PigDied`) stays as a grey body lying on its side for `corpseLingerSeconds` after the pen removes it, so every death can be seen and traced to its pen.
- Each pig is a **billboard sprite** that faces the camera, stands on a flat shadow and wanders inside the pen area (collider bounds of the model, minus `edgePadding`). Pigs idle, walk, bob and keep apart. When the pen is crowded (count / capacity, which can go above 1 with T04's density lever), their walks get shorter and they press into each other. You can see the overcrowding without any meter.
- **Condition → look** (silhouette and colour, so it also reads without colour vision). Priority is Dead > Injured > Sick > Starved > Obese > Normal:
  | Condition | Rule (defaults match T05) | Look | Movement |
  |---|---|---|---|
  | Starved | Weight < 35 kg | thin body, ribs, hollow eyes, grey tint | restless, short idles |
  | Obese | Weight > 120 kg | wide body, belly | slow waddle |
  | Sick | Health < 0.4 | green-grey skin, spots, dark eyes | slow, shivers |
  | Injured | Health < 0.65 and Stress ≥ 0.7 | red wounds | limps (uneven bob) |
  | Dead | `Alive == false` | X eyes, grey, lying down | none |
  | Fighting (overlay) | Stress ≥ 0.7 | shaking, red flash | lunges at the nearest pig |
  The sprite also gets wider as the pig gains weight, so growth on GrowMax and wasting on Cheap feed show up gradually, before any threshold is crossed. The sprite pops briefly each time the condition changes, so the player notices the change.
- **Labels** (world-space TMP, above each pig):
  - Act 1: first name ("Margaret"), almost opaque.
  - Act 2: `#0347` (Id, 4 digits), smaller and dimmer. When the act changes, each visible name is first shown **crossed out**, then the ID appears beside it, then the name goes away.
  - Act 3: IDs flicker now and then. Sometimes a character is scrambled, and sometimes the real name shows for a split second (same idea as `LongPigNames.DisplayName` in T04).
  - Every label within `hoverRadiusPx` of the mouse is fully opaque, so the player can always read a pig they are looking at without making the whole pen noisy.
  - Act comes from `GameState.Act`, read every frame, and from `GameEvents.ActChanged` (1..3; 4 = time up keeps the Act 3 style).
- No numbers, bars or meters. The look is the only feedback.
- Pig views have **no colliders**. Clicks still go to the building (selection / output collection).
- The placement ghost (`BuildingPreview` parent) is detected, and no pigs are shown on it.
- Optional API for other tasks (not required): `LongPigView.SetForcedCondition(pigId, PigCondition?)`, for example to make plague victims look sick before their health drops. Also `LongPigView.Evaluate(pig, settings)`, `LongPigView.FormatId(id)` and `PenVisuals.TryGetView(pig, out view)`.

## Unity setup
1. Open the pen building's model prefab (the prefab that `BuildingData.Model` of the pen points to; the same object that holds `BuildingModel` and T04's `Pen`).
2. Add the **PenVisuals** component to the model root.
3. Inspector:
   - `Pen Source`: leave it empty. It finds `Pen` on the same object automatically. You can drag the `Pen` component in if you prefer.
   - `View Camera`: leave it empty to use `Camera.main` (make sure the game camera is tagged MainCamera).
   - `Area Override`: optional. If the fence collider is larger than the floor, add a child with a **BoxCollider** (it can be a trigger) that covers the walkable floor, and drag it in. Otherwise the combined bounds of the model's colliders/renderers are used.
   - `Edge Padding` 0.25, `Ground Offset` 0.02 (raise it if the floor mesh is above the model pivot).
   - `Sprites`: leave them empty for the placeholders. For real art, import 2D pixel sprites (Pixels Per Unit = sprite height in px, Filter Mode Point, **pivot Bottom Center**) and assign normal/starved/obese/sick/injured/dead. If some are missing, the normal sprite plus a tint is used for those conditions.
   - `Sprite Material`: empty is fine. With URP 2D or lit scenes, you can assign `Sprite-Lit-Default` so pigs pick up scene lighting.
   - `Label Font`: optional TMP font asset (a pixel font fits the art style). Empty = TMP default (LiberationSans SDF; TMP Essentials must be imported, which they already are under `Assets/TextMesh Pro`).
   - `Settings`: see Tunables. The defaults match T05's thresholds.
   - `Stub Pen When Missing` on, `Debug Keys` on for testing. **Turn Debug Keys off for release builds** (they are also compiled out outside the editor and development builds).
4. No ScriptableObjects, scene objects or prefab edits other than the component are needed.

## Test in isolation (no Pen / simulation needed)
1. Any scene with a camera tagged MainCamera, looking down at the origin at an angle similar to the game camera.
2. Create a Cube, scale it to (3, 0.1, 3), and add **PenVisuals**. With no `IPen` present, it creates an internal stub pen (capacity `Stub Capacity` = 8).
3. Press Play, keep the mouse over the Game view and use these keys. Hold **Ctrl**. Shift and Alt + F-keys are taken by T04/T05/PenPanelUI. All keys can be changed in the Inspector. They act on the pen closest to the mouse:
   - **Ctrl+P**: add a pig (random name, 45-60 kg). It pops in and starts to wander. Fill the pen to 8 to see crowding.
   - **Ctrl+O**: cycle a random pig through the conditions: normal → starved → obese → sick → injured (with fighting) → normal.
   - **Ctrl+K**: kill a random pig. It falls over, turns grey and stays in the pen.
   - **Ctrl+L**: remove a pig. A dead one is removed first: the body stays for 2.5 s, then fades. A living one fades at once ("sent to butcher").
   - **Ctrl+J**: preview the label style Act 1 → 2 → 3 (local only, it does **not** fire `GameEvents.ActChanged`). On 1 → 2 you see names crossed out and replaced by IDs.
   - **Ctrl+U**: toggle a fight (stress of all pigs above or below the fight threshold).
4. Check: pigs never leave the cube's footprint. Labels face the camera. Hovering the mouse near a pig makes its label fully opaque. Clicking the cube still selects or raycasts the cube, not the pigs.
5. With T04/T05 present: place a pen and intake pigs with T04's F5. The stub is replaced automatically within about 1 s once a real `Pen` exists. Run T05 at high speed and check that GrowMax pigs widen and become obese, Cheap/starved pigs become thin, crowded pens show fights and injuries, and deaths leave a body for a moment.
6. With T12 (acts) present: at the 7-minute mark, names are crossed out and become IDs. At 14 minutes, the IDs start to glitch.

## Tunables (`PenVisuals > Settings`)
`starvedBelowKg` 35, `obeseAboveKg` 120, `sickBelowHealth` 0.4, `injuredBelowHealth` 0.65, `injuredAboveStress` 0.7, `fightAboveStress` 0.7,
`baseHeight` 0.55 (world units per sprite), `referenceWeightKg` 70, `weightToWidth` 0.45, `walkSpeed` 0.45, `idleSecondsRange` 0.8-3.2,
`separationRadius` 0.32, `separationStrength` 1.4, `labelFontSize` 1.6, `labelHeightOffset` 0.12, `labelAlphaAct1` 0.95, `labelAlphaLater` 0.55,
`hoverRadiusPx` 60, `strikeSeconds` 1.6, `corpseLingerSeconds` 2.5, `fadeSeconds` 0.45.
`baseHeight` and the separation radius should match the grid cell size. At 2 pigs per cell (T04), about 0.3-0.4 units per pig works well for a 1-unit cell.

## Known limits
- Conditions are read only from `LongPigData` (Weight/Health/Stress/Alive). The contract has no "injured" or "diseased" flag, so Injured = low health + high stress (fights/crush) and Sick = low health. Crisis tasks can override this with `LongPigView.SetForcedCondition`.
- T05 has its own `GetCondition()` flags. This task does not depend on it, to avoid coupling. The default thresholds are copied from T05's notes. If T05's values change, update the Settings.
- Pig views live in a separate root object `PenVisuals (<model name>)`, not under the model, so model scale cannot distort sprites. It is destroyed together with the model.
- The placeholder art is a crude pale figure with a yellow ear tag (16x24 px, generated at runtime). It is meant to be replaced with real pixel art.
- Labels for every pig can get busy in very large farms. Lower `labelAlphaLater` (for example to 0.3) to rely more on the hover reveal.
