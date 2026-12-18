# Long Pigs - UI canvas architecture

Status: 2026-12-17. The UI lives in the Unity hierarchy: the "LP UI" canvas in `Assets/Scenes/Game.unity` and one prefab
per module in `Assets/03_Prefabs/UI`. **Prefabs and scene are the single source of truth.** There is no layout code and
no baker any more: edit the UI in the Unity editor. Code only binds behaviour (clicks, numbers, texts, animations,
show / hide) to the serialized references of the prefabs and clones inactive templates for dynamic list items.

History: the prefabs were generated once from the old code layouts (`BuildLayout` + `Editor/LPUIBaker.cs`); that code
was removed after the bake.

## 1. Overview

```
LP UI                      Canvas (Overlay) + CanvasScaler (1920x1080, Expand) + GraphicRaycaster + LPUIRoot
  Layer World              child canvases, override sorting 100, 110, ... (index = LPLayer)
  Layer HudBack            OrderBoard
  Layer Hud                HUD, BuildUI
  Layer Panels             BuildingPanel
  Layer Butch              Butch, CrisisPrompt
  Layer Banner             Banner
  Layer Menu               SettingsMenu, InfoOverlay, PauseMenu, EndScreen, MainMenu
  Layer Modal              Confirm
  Layer Top                CursorLabel, TutorialPointer, Tooltip
EventSystem                InputSystemUIInputModule
```

### Editor menus

| Menu | File | What it does |
|---|---|---|
| Long Pigs / Setup Project (reimport assets) | `Editor/LPProjectSetup.cs` | Force-reimports `Assets/Resources/Models` and `Assets/Resources/UI` (models + UI sprites). Does not touch the UI hierarchy. |
| Long Pigs / UI / Reimport UI sprites | `Editor/LPSpriteImporter.cs` | Reimports `Assets/Resources/UI` as sprites with 9-slice borders (`LPSprites.Border`, `LPGeneratedSprites.Border`). |

### Runtime

There is no bootstrap: everything lives in `Game.unity`. `LPUIRoot` takes over the scene's `LP UI` in its `Awake` (its
canvas settings are kept; only the player's UI scale is applied on top of the scene's reference resolution) and walks
the Esc / right-tap back stack (`handleBackInput`). The cost label is assigned on the BuildingSystem in the scene.
Modules find each other through their `Instance` / registry types, never through `GameObject.Find` on names (names may
be renamed in the editor).

## 2. Module registry (`UI2/Kit/LPUIModules.cs`, `LPUIModules.All`)

Entries are `LPUIModuleInfo.Of<T>(layer, name)`: the component type, the layer it sits under and the prefab / object
name. Order = sibling order inside a layer (later draws on top). Child modules (top board, inventory, clipboards, hammer
menu, building panels) are children inside their parent's prefab and are not listed.

| # | Module | Prefab | Layer | File | Prefab contents |
|---|---|---|---|---|---|
| 1 | `LPHud` | HUD | Hud | `UI2/Hud/LPHud.cs` | Root: `LPHud` + `LPSpeedControl` (non-visual). Child modules `TopBoard` (`LPTopBoard`: board, 3 counters, Pause / Play / Settings / Info) and `InventoryBoard` (`LPInventoryBoard`: products board, 4 slots with floating deltas). |
| 2 | `LPBanner` | Banner | Banner | `UI2/Hud/LPBanner.cs` | `Box` (inactive, alpha 0) with frame and text. |
| 3 | `LPOrderBoard` | OrderBoard | HudBack | `UI2/Orders/LPOrderBoard.cs` | Child modules `Clipboard 0` / `Clipboard 1` (`LPClipboard`): `Slide` (shown pose, inactive) > `Body` > paper, 2 rows, reward, offer / accepted widgets. `hiddenLift` per clipboard is editable. |
| 4 | `LPBuildUI` | BuildUI | Hud | `UI2/Build/LPBuildUI.cs` | Root: death banner logic. Child module `HammerMenu` (`LPHammerMenu`): `Menu` > `HammerHolder` > `Hammer`, inactive `EntryTemplate` (`LPBuildEntry`), `entrySpacing`. |
| 5 | `LPPanelHost` | BuildingPanel | Panels | `UI2/Build/LPPanelHost.cs` (+ `LPBuildingPanel.cs`, `LP*Panel.cs`) | `Frame` (inactive): `Arrow`, `DemolishTab`, `Box`, `Wood`, `CameraFocus` marker (where the selected building is put on screen; move it with the arrow tip), and one inactive child per kind: `Pen`, `Harvestry`, `Butchery`, `FeedStore`, `Conveyor`, `Dispatchery` (`LPBuildingPanel` subclasses, wired by the host through `LPBuildingPanel.Init`). |
| 6 | `LPButch` | Butch | Butch | `UI2/Butch/LPButch.cs` | Root: `LPButch` + `LPButchLines` (non-visual). `Content` (shown pose) with one `Portrait <Mood>` per mood, `Box`, `Line`, `CrisisTitle` / `CrisisBody`, `ContinueMarker`; `hiddenOffset` editable. |
| 7 | `LPCrisisPrompt` | CrisisPrompt | Butch | `UI2/Butch/LPCrisisPrompt.cs` | `Options` (inactive) with `OptionTemplate` (lowest slot), `QaTimer`, `QaLabel`; `buttonStep` editable. |
| 8 | `LPSettingsMenu` | SettingsMenu | Menu | `UI2/Hud/LPSettingsMenu.cs` | Menu content; key rows are clones of the inactive `KeyRow` template (`LPSettingsKeyRow`), `keyRowStep` editable. |
| 9 | `LPInfoOverlay` | InfoOverlay | Menu | `UI2/Hud/LPInfoOverlay.cs` | Menu content with the production chain (`Chain`, static art); the rules text is refreshed on every open. |
| 10 | `LPPauseMenu` | PauseMenu | Menu | `UI2/Hud/LPPauseMenu.cs` | Menu content. |
| 11 | `LPEndScreen` | EndScreen | Menu | `UI2/Hud/LPEndScreen.cs` | Menu content; the Butch portrait rect is fixed, the mood sprite is swapped. |
| 12 | `LPMainMenu` | MainMenu | Menu | `UI2/Hud/LPMainMenu.cs` | Menu content (wood, bolts, title, Butch, 4 buttons). |
| 13 | `LPConfirmView` | Confirm | Modal | `UI2/Kit/LPConfirmView.cs` | `Content` (dim, inactive) > `Box` > text, Yes, No. |
| 14 | `LPCursorLabel` | CursorLabel | Top | `UI2/Kit/LPCursorLabel.cs` | `Label` (moved / coloured by `BuildingSystem`). |
| 15 | `LPTutorialPointer` | TutorialPointer | Top | `UI2/Butch/LPTutorialPointer.cs` | `Ring`, `Arrow` (inactive). `LPTutorialPointer.Ensure()` returns the scene instance. |
| 16 | `LPTooltipView` | Tooltip | Top | `UI2/Kit/LPTooltipView.cs` | `Box` > `Text` (box follows the pointer, sized to the text). |

Shared, not modules: `LPUIRoot` (the root), `LPMenu` (`UI2/Hud/LPMenu.cs`: menu gate and menu runtime helpers),
`LPSpeedControl` / `LPButchLines` (non-visual components on a module root), `BeltPortMarkers` (runtime world markers on
Layer World, a pool created by code, see 3.3).

## 3. Conventions (every module)

### 3.1 Skeleton

```csharp
[DisallowMultipleComponent]
public class LPBanner : MonoBehaviour
{
    public static LPBanner Instance { get; private set; }

    [SerializeField] private RectTransform box;     // every visual reference, assigned in the prefab
    [SerializeField] private CanvasGroup group;
    [SerializeField] private TextMeshProUGUI label;

    private LPRestPose boxRest;                     // editor pose, captured in Wire

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()                             // bind only: no visual objects, no layout values
    {
        boxRest = LPRestPose.Of(box);
        LPUI.BannerProvider = Show;                 // providers, events, callbacks, live tooltips, targets, first Refresh
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;                            // unsubscribe / unregister; never destroy the prefab's children
    }
}
```

Child modules without a singleton (`LPTopBoard`, `LPInventoryBoard`, `LPClipboard`) use the same Awake minus the guard.
Building panels are wired by the host: `LPBuildingPanel.Init(host)` runs `Wire` once, because their objects are
inactive until shown.

### 3.2 Prefab rules

- Every object the code needs is a `[SerializeField] private` reference on the module component, assigned in the
  prefab. Do not rename / retype serialized fields in code (that drops the references); renaming GameObjects is fine.
- Content that starts hidden is saved inactive in the prefab; the module root itself stays active.
- Static tooltips are `LPTooltipSource` components (serialized text) in the prefab; live tooltips are attached in Wire.
- Dynamic lists: ONE inactive template child, serialized (+ a serialized step); at runtime `LPKit.CloneTemplate(template)`
  and offset each copy from the template's own `anchoredPosition`. Templates: `KeyRow` (settings), `EntryTemplate`
  (hammer menu), `OptionTemplate` (crisis prompt).

### 3.3 Runtime rules (Awake / Wire / Update)

- No visual objects are created at runtime. Exceptions: template clones (see 3.2) and the `BeltPortMarkers` arrow pool
  (`Automation/BeltPortMarkers.cs`, one arrow per visible belt port on Layer World; no template in a prefab).
  `LPUIRoot.EnsureEventSystem` adds an EventSystem only if the scene has none.
- Editor values are never overwritten: no `sizeDelta` / anchor / pivot changes, no layout sprites, no hard-coded
  "normal" colours. A state colour (warning red, banner kind) may be set, but the normal look returns to the colour
  captured from the prefab object in Wire.
- Allowed (state, not layout): text; state sprite swaps (`LPButton.SetSprite`, `LPKit.SwapSprite` into the prefab's
  box); `SetActive`; `CanvasGroup.alpha`; `LPButton.Interactable / Tint / BaseScale / Pulse`; `LPBar.Value`;
  `SetAsLastSibling` to raise a shown menu; positions that follow the game (tutorial pointer, tooltip, cursor label).
- Animations are relative to the editor pose: capture `LPRestPose.Of(rt)` and use `LPAnim.SlideIn / SlideOut / PopIn`,
  `Slide(rt, rest.Position + offset)`, `Scale(t, rest.Scale * k)`. Fit-to-screen shrinks (top board, hammer menu,
  menus via `LPMenu.FitFrame`) scale the editor scale.
- Key hints in tooltips name the current binding (`GameKeys.Name(...)`, live tooltip in Wire), so they follow rebinding.
- Awake order between scene objects is undefined: register yourself in Awake, use other modules from Start or lazily.
- Every static has a `ResetStatics` (`[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]`).

## 4. Kit API

```csharp
// UI2/Kit/LPUIModules.cs
public readonly struct LPUIModuleInfo { Type Type; LPLayer Layer; string Name; static LPUIModuleInfo Of<T>(LPLayer, string) where T : Component; }
public static class LPUIModules {
    const string MissingModuleMessage;
    static IReadOnlyList<LPUIModuleInfo> All;
    static T Ensure<T>() where T : Component;   // scene instance of a module, or null (error logged once)
}

// UI2/Kit/LPAnim.cs
[Serializable] public struct LPRestPose { Vector2 Position; Vector3 Scale; static LPRestPose Of(RectTransform); void Apply(RectTransform); }
LPAnim.Slide / SlideIn / SlideOut / Scale(Transform, Vector3) / PopIn / Fade / Punch / Shake / Delay / Stop / IsRunning / StopAll / Evaluate

// UI2/Kit/LPKit.cs (runtime only)
DesignWidth / DesignHeight (1920 x 1080)
Sprite(path)                          // Resources/UI/<path>, cached; rebuilds 9-slice borders from LPSprites if needed
SwapSprite(Image, path), ApplyFrame(Image, path, borderPx)
CloneTemplate<T>(template, name = null)
ArrowRight                            // Resources/UI/Generated/ArrowRight (belt port markers)

// UI2/Kit/LPGeneratedSprites.cs: Get(name) (Resources/UI/Generated/<name>), Border(name) (importer)
// UI2/Kit/LPSprites.cs: art path constants + native size / 9-slice border table (importer, LPKit.Sprite)
// UI2/Kit/LPStyle.cs: state colours (Good, Bad, DisabledTint, BannerColor(kind), ...)

// UI2/Kit/LPButton.cs  ([SerializeField] image, label, sliceBorderPx)
Image, Label, Rect, Tooltip (static, serialized), OnClick / OnRightClick / OnDisabledClick (delegates, set in Wire),
Interactable, Tint, BaseScale, Pulse(), SetSprite(path)

// UI2/Kit/LPBar.cs ([SerializeField] back, fill): Value, Back, Fill, Rect
// UI2/Kit/LPTooltip.cs: Attach(go, string) (serialized) / Attach(go, Func<string>) (runtime) / HideNow()
// UI2/Kit/LPConfirm.cs: Show(text, onYes, onNo = null, yesLabel = null, noLabel = null)  // null labels keep the prefab's

// UI2/Kit/LPUIRoot.cs
const string RootName = "LP UI";
static LPUIRoot Ensure(); static RectTransform Layer(LPLayer);   // runtime only; null + error when the scene has no root
RectTransform GetLayer(LPLayer);
static List<GameObject> FindLegacyCanvases(); static EventSystem EnsureEventSystem();
// + back stack, outside-click close, coordinates, UIScale (applied on top of the scene's reference resolution)

// UI2/Hud/LPMenu.cs (menus)
Hold / Release / CloseAll                      // InputGate.MenuOpen + PauseService per open menu
FitFrame / PopIn / Clock                       // runtime
```

Generated assets (made once by the old baker, now plain assets): `Assets/Resources/UI/Generated/<White|Triangle|Ring|
ArrowRight|Missing|Rounded_N>.png` (imported by `Editor/LPSpriteImporter.cs`, referenced by the prefabs) and
`.../Generated/Materials/*.mat` (text outline materials, referenced by the prefabs' TMP texts). Nothing regenerates
them: if one is deleted, the prefabs lose that reference. Fonts, text sizes, colours and outlines are set on the TMP
components in the prefabs.

## 5. Changing the UI

- **Look (position, size, sprite, text, font, colour):** edit the prefab in `Assets/03_Prefabs/UI` (or the instance
  under `LP UI` and apply). Nothing at runtime overwrites it. Keep the referenced child objects (deleting one breaks the
  module: its serialized field turns null).
- **Editable tuning fields** on the components: `entrySpacing` (hammer menu), `keyRowStep` (settings), `buttonStep`
  (crisis prompt), `hiddenOffset` (Butch), `hiddenLift` (clipboards), the `CameraFocus` marker (building panel).
- **New element that code must drive:** add the object in the prefab, add a `[SerializeField]` field to the module,
  assign it in the Inspector, use it in Wire / Update.
- **New module:** create the prefab (GameObject stretched over its layer with the module component), put an instance
  under the right layer of `LP UI` in Game.unity, add one `LPUIModuleInfo.Of<X>(layer, "Name")` entry to
  `LPUIModules.All` and a row in section 2.

## 6. Known risks (check in Unity)

- A module missing from the scene, or a serialized reference that turned null, now fails with an error / NullReference
  instead of being rebuilt from code.
- 9-slice borders after a reimport: if a frame looks stretched, run "Reimport UI sprites".
- `BuildingSystem` sets the cost label colour at runtime (it owns that label's state).
- End screen: the Approving portrait is fitted into the Annoyed portrait rect (`preserveAspect`).
