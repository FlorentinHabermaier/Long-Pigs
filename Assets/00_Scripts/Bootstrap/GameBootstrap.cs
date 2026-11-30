using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Global switch for every component's debug keys. Off by default: the bootstrap turns all debug hotkeys off at
/// runtime unless this is on (set it from code, or start the player with the command line argument -longpigs-debug).
/// </summary>
public static class LongPigsDebug
{
    public static bool Enabled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Init()
    {
        Enabled = false;
        try
        {
            foreach (string arg in Environment.GetCommandLineArgs())
                if (string.Equals(arg, "-longpigs-debug", StringComparison.OrdinalIgnoreCase)) Enabled = true;
        }
        catch (Exception) { /* platform without command line access */ }
    }
}

/// <summary>
/// Code-only bootstrap for the Game scene. Hooks SceneManager.sceneLoaded, so it runs on every load of the Game scene
/// (including the end-screen restart) and builds everything synchronously before any Start():
///  - reuses the scene's BuildingSystem / BuildingGrid / BuildingSelection / GameUI canvas / camera / ResourceManager,
///  - adds the game-loop managers and UIs (ActManager, RunTracker, OrderManager, CrisisUI, EndScreenUI, PenPanelUI,
///    TutorialDirector, CameraRig and BuildMenuUI),
///  - builds runtime building templates from primitives (Pen, Butcher, Processing Plant, Feed Store) under an
///    inactive [Catalog] root and hands them to BuildingSystem as runtime BuildingData (assets are never touched),
///  - pre-places a free starter farm (1 Pen with 4 pigs, 1 Butcher, 1 Feed Store) in the initial camera view,
///  - builds the HUD into the one UIRoot canvas (ui-spec): status bar (ResourceUI), time controls (GameSpeedUI),
///    build bar (BuildMenuUI), orders column (OrderUI), alert feed (AlertFeedUI), Marbles and the next-step / memo
///    notes; the legacy scene MoneyText / GoodsText are removed at runtime,
///  - draws a grid-line floor,
///  - turns every component's debug keys off unless <see cref="LongPigsDebug.Enabled"/>.
/// </summary>
[DefaultExecutionOrder(-900)]
public class GameBootstrap : MonoBehaviour
{
    // ------------------------------------------------------------------ public API (cross-package contract)

    public static GameBootstrap Instance { get; private set; }

    /// <summary>Raised once the bootstrap finished building the scene.</summary>
    public static event Action<GameBootstrap> Built;

    public Canvas HudCanvas { get; private set; }
    public BuildingData PenData { get; private set; }
    public BuildingData ButcherData { get; private set; }
    public BuildingData PlantData { get; private set; }
    public BuildingData FeedStoreData { get; private set; }
    public BuildingData BeltData { get; private set; }
    public BuildingData DockData { get; private set; }

    /// <summary>
    /// The building catalog in hotkey order (1 Pen, 2 Butcher, 3 Processing Plant, 4 Feed Store, 5 Conveyor Belt,
    /// 6 Shipping Dock).
    /// </summary>
    public IReadOnlyList<BuildingData> Catalog => catalog;

    public Building StarterPen { get; private set; }
    public Building StarterButcher { get; private set; }
    public Building StarterFeedStore { get; private set; }
    /// <summary>The one pre-laid conveyor tile between the starter pen and the butcher (teaches the idea).</summary>
    public ConveyorBelt StarterBelt { get; private set; }

    /// <summary>Ground point in the middle of the starter farm (where the camera starts).</summary>
    public Vector3 FarmCenter { get; private set; }

    /// <summary>Top HUD status bar (ResourceUI). Other panels start below <see cref="TopBarHeight"/>.</summary>
    public RectTransform TopBar { get; private set; }

    /// <summary>Reference-resolution pixels (1920x1080) taken by the status bar (ui-spec 7.1).</summary>
    public const float TopBarHeight = 64f;
    /// <summary>Common screen margin of HUD panels in reference pixels.</summary>
    public const float ScreenMargin = 16f;
    /// <summary>Top edge of panels that sit below the status bar (build bar, notes, orders column).</summary>
    public const float PanelTop = TopBarHeight + 16f;
    /// <summary>Width of the orders column docked top right (ui-spec 7.4).</summary>
    public const float OrderBoardWidth = 340f;

    // ------------------------------------------------------------------ costs and names

    public const string PenName = "Pen";
    public const string ButcherName = "Butcher";
    public const string PlantName = "Processing Plant";
    public const string FeedStoreName = "Feed Store";
    public const string BeltName = "Conveyor Belt";
    public const string DockName = "Shipping Dock";
    public const int PenCost = 150, ButcherCost = 250, PlantCost = 250, FeedStoreCost = 100;
    public const int BeltCost = AutomationBalance.BeltCost, DockCost = AutomationBalance.DockCost;

    // ------------------------------------------------------------------ scene hook

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Instance = null;
        Built = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Hook()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // Only the Game scene has a BuildingSystem; never build twice.
        if (Instance != null) return;
        if (FindAnyObjectByType<BuildingSystem>() == null) return;
        if (FindAnyObjectByType<GameBootstrap>() != null) return;
        FeedStandingOrder.ResetForNewRun(); // run-scoped statics: a restarted run starts without a standing order
        new GameObject("[GameBootstrap]").AddComponent<GameBootstrap>(); // builds everything in Awake
    }

    // ------------------------------------------------------------------ scene references

    private BuildingSystem buildingSystem;
    private BuildingGrid grid;
    private BuildingSelection selection;
    private Camera cam;
    private Transform catalogRoot;
    private readonly List<BuildingData> catalog = new List<BuildingData>();
    private readonly Dictionary<BuildingData, Vector2Int> footprints = new Dictionary<BuildingData, Vector2Int>();

    // HUD notes (memo / greeting) share the next-step slot with the tutorial note (ui-spec 7.6): top centre, 560 wide,
    // stacked under it, at most two items on screen. Each gets a panel that follows the label's visibility.
    private class Note
    {
        public TMP_Text text;
        public RectTransform bg;
        public string lastText;
        public float height;
        public float shownAt;
        public bool logToAlerts;
    }
    private readonly List<Note> notes = new List<Note>();
    private const float NoteWidthWide = 560f;
    /// <summary>560, or 440 on a canvas under 1600 reference px wide (ui-spec 2).</summary>
    private static float NoteWidth => HudLayout.NoteWidth(NoteWidthWide);
    private float notesWidth = -1f;
    private const float NoteCenterX = 0f;
    private const float NoteMaxHeight = 120f;

    private TMP_Text actLabel, timeLabel, strikesLabel, memoLabel, greetingLabel;

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        Step("scene references", FindSceneReferences);
        Step("placeholder art", () => PlaceholderArt.Begin(FindSourceMaterial()));
        Step("floor", BuildFloor);
        Step("HUD", BuildHud);
        Step("managers", AddManagers);
        Step("HUD widgets", AddHudWidgets);
        Step("catalog", BuildCatalog);
        Step("starter farm", PlaceStarterFarm);
        Step("camera", AddCameraRig);
        Step("optional systems", AddOptionalSystems);
        Step("debug keys", DisableDebugKeys);

        if (buildingSystem != null) buildingSystem.BuildingPlaced += OnBuildingPlaced;

        try { Built?.Invoke(this); }
        catch (Exception e) { Debug.LogException(e, this); }
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        BuildingData.CostOverride = null;
        if (buildingSystem != null) buildingSystem.BuildingPlaced -= OnBuildingPlaced;
        foreach (BuildingData d in catalog)
        {
            if (d == null) continue;
            BuildMenuUI.Hints.Remove(d);
            Destroy(d);
        }
        catalog.Clear();
        PlaceholderArt.ReleaseAll();
    }

    private void LateUpdate()
    {
        LayoutNotes();
    }

    private void Step(string what, Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            Debug.LogError($"GameBootstrap: step '{what}' failed: {e.Message}", this);
            Debug.LogException(e, this);
        }
    }

    // ------------------------------------------------------------------ 1. scene references

    private void FindSceneReferences()
    {
        buildingSystem = FindAnyObjectByType<BuildingSystem>();
        grid = FindAnyObjectByType<BuildingGrid>();
        selection = FindAnyObjectByType<BuildingSelection>();
        cam = Camera.main;
        if (cam == null) cam = FindAnyObjectByType<Camera>();

        if (grid == null && buildingSystem != null) grid = buildingSystem.Grid;

        // Economy first: everything else reads Services.Resources.
        if (FindAnyObjectByType<ResourceManager>() == null && Services.Resources == null)
            new GameObject("ResourceManager").AddComponent<ResourceManager>();

        // UI input.
        if (EventSystem.current == null && FindAnyObjectByType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

        // HUD canvas: the scene's GameUI (holder of BuildingSelectionUI), else any overlay canvas, else a new one.
        var selUi = FindAnyObjectByType<BuildingSelectionUI>();
        Canvas hud = selUi != null ? selUi.GetComponentInParent<Canvas>() : null;
        if (hud == null)
        {
            var go = GameObject.Find("GameUI");
            if (go != null) hud = go.GetComponent<Canvas>();
        }
        if (hud == null)
        {
            foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                if (c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay) { hud = c; break; }
        }
        if (hud == null)
        {
            var go = new GameObject("GameUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            hud = go.GetComponent<Canvas>();
            hud.renderMode = RenderMode.ScreenSpaceOverlay;
        }
        var scaler = hud.GetComponent<CanvasScaler>();
        if (scaler == null) scaler = hud.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        if (hud.GetComponent<GraphicRaycaster>() == null) hud.gameObject.AddComponent<GraphicRaycaster>();
        HudCanvas = hud;
    }

    private Material FindSourceMaterial()
    {
        // FloorTest uses URP's Lit.mat - referenced by the scene, so the shader is guaranteed in builds.
        GameObject floor = GameObject.Find("FloorTest");
        Renderer r = floor != null ? floor.GetComponent<Renderer>() : null;
        if (r != null && r.sharedMaterial != null) return r.sharedMaterial;

        // Else the renderer of an existing building model (through the old serialized slots).
        if (buildingSystem != null)
        {
            // Before SetCatalog the catalog holds the scene's serialized building assets.
            foreach (BuildingData data in buildingSystem.Catalog)
            {
                if (data == null || data.Model == null) continue;
                var mr = data.Model.GetComponentInChildren<Renderer>(true);
                if (mr != null && mr.sharedMaterial != null) return mr.sharedMaterial;
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ 2. floor

    private void BuildFloor()
    {
        int w = grid != null && grid.Width > 0 ? grid.Width : 50;
        int h = grid != null && grid.Height > 0 ? grid.Height : 50;
        Vector3 origin = grid != null ? grid.transform.position : new Vector3(-25f, -3f, -25f);

        Texture2D tex = PlaceholderArt.GridTexture(PlaceholderArt.Ground, PlaceholderArt.GroundLine);
        GameObject floor = GameObject.Find("FloorTest");
        Renderer r = floor != null ? floor.GetComponent<Renderer>() : null;
        if (r == null)
        {
            // No floor in the scene: lay one exactly under the grid (top face at grid height).
            floor = PlaceholderArt.Box(null, "Floor (runtime)",
                origin + new Vector3(w * 0.5f, -0.05f, h * 0.5f), new Vector3(w, 0.1f, h), null);
            floor.AddComponent<BoxCollider>();
            r = floor.GetComponent<Renderer>();
        }

        // The cube's top face spans the floor once: tile once per grid cell. A new material instance, never the asset.
        Vector3 size = r.bounds.size;
        Vector2 tiling = new Vector2(Mathf.Max(1f, Mathf.Round(size.x / BuildingSystem.CellSize)),
                                     Mathf.Max(1f, Mathf.Round(size.z / BuildingSystem.CellSize)));
        r.sharedMaterial = PlaceholderArt.Lit(Color.white, tex, tiling, 0.04f);
    }

    // ------------------------------------------------------------------ 3. HUD

    private void BuildHud()
    {
        UIRoot.Ensure();
        if (HudCanvas != null) RemoveLegacyResourceUi(HudCanvas);

        // ---- status bar (money, products, feed, goal, breaches); the time controls are added with the HUD widgets
        var barGo = new GameObject("StatusBar");
        barGo.SetActive(false);
        var res = barGo.AddComponent<ResourceUI>();
        barGo.SetActive(true);   // Awake builds into UIRoot's HUD layer
        TopBar = res != null ? res.Bar : null;

        // ---- labels the managers write into. The status bar reads ActManager / OrderManager directly, so the act,
        //      clock and strikes labels stay hidden; they only stop the managers from building their fallback HUD.
        var hidden = UITheme.Rect(UIRoot.Layer(UILayer.HUD), "ManagerLabels (hidden)");
        hidden.gameObject.SetActive(false);
        actLabel = NewText("ActLabel", hidden, UITheme.SizeH2, UITheme.Text, TextAlignmentOptions.Left);
        timeLabel = NewText("TimeLabel", hidden, UITheme.SizeSmall, UITheme.Text, TextAlignmentOptions.Left);
        strikesLabel = NewText("StrikesLabel", hidden, UITheme.SizeSmall, UITheme.Text, TextAlignmentOptions.Right);

        // ---- next-step slot: greeting (logged to the alert feed) and the act memo, under the tutorial note
        greetingLabel = AddNote("GreetingNote", true);
        memoLabel = AddNote("MemoNote", false);
    }

    private void RemoveLegacyResourceUi(Canvas hud)
    {
        foreach (ResourceUI legacy in hud.GetComponentsInChildren<ResourceUI>(true))
        {
            legacy.Retire();
            TMP_Text money = legacy.MoneyText;
            TMP_Text goods = legacy.GoodsText;
            if (money != null) Destroy(money.gameObject);
            if (goods != null) Destroy(goods.gameObject);

            Transform t = legacy.transform;
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                Transform c = t.GetChild(i);
                if (c.name == "AutoBar" || c.name.StartsWith("Res_", StringComparison.Ordinal) || c.name.StartsWith("Float", StringComparison.Ordinal))
                    Destroy(c.gameObject);
            }
            // Without legacy texts the old bar put its layout group on its own object (here: the canvas root).
            if (t == hud.transform)
            {
                var layout = t.GetComponent<HorizontalLayoutGroup>();
                if (layout != null) Destroy(layout);
            }
            Destroy(legacy);
        }
        // Any other MoneyText / GoodsText left in the scene's GameUI (unbound legacy labels).
        foreach (TMP_Text t in hud.GetComponentsInChildren<TMP_Text>(true))
        {
            if (t == null) continue;
            string n = t.gameObject.name;
            if (n == "MoneyText" || n == "GoodsText") Destroy(t.gameObject);
        }
    }

    private TMP_Text AddNote(string name, bool logToAlerts)
    {
        RectTransform hud = UIRoot.Layer(UILayer.HUD);
        var img = UITheme.Box(hud, name + "Bg", UITheme.BgPanel, UITheme.RadiusMedium, false);
        var bg = img.rectTransform;
        bg.anchorMin = bg.anchorMax = bg.pivot = new Vector2(0.5f, 1f);
        bg.sizeDelta = new Vector2(NoteWidth, 40f);
        bg.anchoredPosition = new Vector2(NoteCenterX, -PanelTop);
        var accent = UITheme.Box(bg, "Accent", UITheme.Brand, 2, false, false);
        var ar = accent.rectTransform;
        ar.anchorMin = new Vector2(0f, 0f); ar.anchorMax = new Vector2(0f, 1f); ar.pivot = new Vector2(0f, 0.5f);
        ar.sizeDelta = new Vector2(6f, 0f);
        UIThemedImage.Attach(accent, -1, 0, UIColor.Brand);
        bg.gameObject.SetActive(false);

        // The managers toggle the text object itself, so it is a sibling of the panel, not a child.
        var text = NewText(name, hud, UITheme.SizeBody, UITheme.Text, TextAlignmentOptions.Left);
        text.textWrappingMode = TextWrappingModes.Normal;
        var rt = text.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
        rt.sizeDelta = new Vector2(NoteWidth - 40f, 30f);
        rt.anchoredPosition = new Vector2(NoteCenterX + 4f, -PanelTop - 10f);
        text.gameObject.SetActive(false);

        notes.Add(new Note { text = text, bg = bg, logToAlerts = logToAlerts });
        return text;
    }

    /// <summary>
    /// Stacks the visible notes under the tutorial note (max two items in the slot; the newest wins), sized to their
    /// text and capped at 120 px. A new greeting is also written to the alert log so it can be read again.
    /// </summary>
    private void LayoutNotes()
    {
        float y = PanelTop;
        int items = 0;
        bool widthChanged = Mathf.Abs(notesWidth - NoteWidth) > 0.5f;
        notesWidth = NoteWidth;
        if (tutorial != null && tutorial.NoteVisibleHeight > 0f) { y += tutorial.NoteVisibleHeight + 8f; items++; }

        // newest first
        Note[] order = notes.ToArray();
        Array.Sort(order, (a, b) => b.shownAt.CompareTo(a.shownAt));
        foreach (Note n in order)
        {
            if (n.text == null || n.bg == null) continue;
            bool live = n.text.gameObject.activeInHierarchy && !string.IsNullOrEmpty(n.text.text);
            if (live && widthChanged && n.lastText != null)
            {
                Vector2 re = n.text.GetPreferredValues(n.text.text, NoteWidth - 40f, 0f);
                n.height = Mathf.Clamp(re.y, 24f, NoteMaxHeight - 20f);
            }
            if (live && !string.Equals(n.lastText, n.text.text, StringComparison.Ordinal))
            {
                n.lastText = n.text.text;
                n.shownAt = Time.unscaledTime;
                Vector2 pref = n.text.GetPreferredValues(n.text.text, NoteWidth - 40f, 0f);
                n.height = Mathf.Clamp(pref.y, 24f, NoteMaxHeight - 20f);
                if (n.logToAlerts) AlertFeedUI.Post(StripTags(n.text.text), UIStatus.Working, (Building)null, 20f, "note:" + n.text.name);
            }
            bool on = live && items < 2;
            if (n.bg.gameObject.activeSelf != on) n.bg.gameObject.SetActive(on);
            if (n.text.alpha != (on ? 1f : 0f)) n.text.alpha = on ? 1f : 0f;
            if (!on) continue;
            items++;
            float total = n.height + 20f;
            n.bg.sizeDelta = new Vector2(NoteWidth, total);
            n.bg.anchoredPosition = new Vector2(NoteCenterX, -y);
            n.text.rectTransform.sizeDelta = new Vector2(NoteWidth - 40f, n.height);
            n.text.rectTransform.anchoredPosition = new Vector2(NoteCenterX + 4f, -y - 10f);
            y += total + 8f;
        }
    }

    private static string StripTags(string s)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOf('<') < 0) return (s ?? "").Replace('\n', ' ');
        var sb = new System.Text.StringBuilder(s.Length);
        bool inTag = false;
        foreach (char c in s)
        {
            if (c == '<') { inTag = true; continue; }
            if (c == '>' && inTag) { inTag = false; continue; }
            if (!inTag) sb.Append(c == '\n' ? ' ' : c);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ 4. managers

    private void AddManagers()
    {
        // All labels are assigned, so neither manager builds its own fallback HUD (CorporateHud).
        Ensure<ActManager>("ActManager", null, am => am.SetHudLabels(actLabel, timeLabel, memoLabel));
        Ensure<RunTracker>("RunTracker", null, rt => rt.SetHudLabels(greetingLabel, strikesLabel));
        Ensure<OrderManager>("OrderManager", null, null);
        Ensure<CrisisUI>("CrisisUI", null, null);
        Ensure<EndScreenUI>("EndScreenUI", null, null);
        // Pen logic only (its panel is retired; the pen view lives in the one inspector).
        Ensure<PenPanelUI>("PenPanelUI", null, null);
    }

    /// <summary>
    /// Finds T in the scene or creates it on a new root object. New components are added while the object is inactive
    /// so the JSON config and the reflected references are in place before their Awake runs.
    /// </summary>
    private T Ensure<T>(string objectName, string json, Action<T> configure) where T : MonoBehaviour
    {
        T existing = FindAnyObjectByType<T>(FindObjectsInactive.Include);
        if (existing != null)
        {
            if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, existing);
            configure?.Invoke(existing);
            return existing;
        }

        var go = new GameObject(objectName);
        go.SetActive(false);
        T comp = go.AddComponent<T>();
        if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, comp);
        configure?.Invoke(comp);
        go.SetActive(true);
        return comp;
    }

    // ------------------------------------------------------------------ 5. HUD widgets (order board, Marbles)

    private void AddHudWidgets()
    {
        // Everything builds into UIRoot (one canvas, fixed layers); the hosts are plain objects.
        UIRoot.Ensure();
        // One Esc / right-tap = one step back: UIRoot pops exactly the top UIBack layer (log, popover, inspector, help).
        // World tools (placement, belt drag) consume the press first through UIBack.ConsumeThisFrame.
        UIRoot.HandleBackInput = true;

        if (FindAnyObjectByType<GameSpeedUI>(FindObjectsInactive.Include) == null)
            new GameObject("GameSpeedUI").AddComponent<GameSpeedUI>();

        if (FindAnyObjectByType<OrderUI>(FindObjectsInactive.Include) == null)
        {
            var go = new GameObject("OrdersColumn");
            go.SetActive(false);
            var ui = go.AddComponent<OrderUI>();
            JsonUtility.FromJsonOverwrite(
                "{\"panelWidth\":" + OrderBoardWidth.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                ",\"screenMargin\":{\"x\":" + ScreenMargin.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                ",\"y\":" + PanelTop.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}}", ui);
            go.SetActive(true);
        }

        if (FindAnyObjectByType<AlertFeedUI>(FindObjectsInactive.Include) == null)
            new GameObject("AlertFeedUI").AddComponent<AlertFeedUI>();

        // One inspector bottom-right for the selected building (+ world status badges).
        InspectorUI.Ensure();

        // Placement cost label that follows the cursor (themed TMP; replaces BuildingSystem's IMGUI fallback).
        if (buildingSystem != null && buildingSystem.CostLabel == null)
        {
            var cost = UITheme.Label(UIRoot.Layer(UILayer.Tooltip), "", UITheme.SizeBody, UITheme.Text, true,
                TextAlignmentOptions.TopLeft, "PlacementCost");
            cost.raycastTarget = false;
            cost.outlineWidth = 0.2f;
            cost.outlineColor = new Color32(14, 18, 26, 255);
            var crt = cost.rectTransform;
            crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.pivot = new Vector2(0f, 1f);
            crt.sizeDelta = new Vector2(320f, 60f);
            cost.textWrappingMode = TextWrappingModes.NoWrap;
            cost.overflowMode = TextOverflowModes.Overflow;
            buildingSystem.CostLabel = cost;
        }

        if (FindAnyObjectByType<MarblesUI>(FindObjectsInactive.Include) == null)
        {
            // Bottom left: portrait 112 + bubble 400 (max 168 high, never above the alert feed).
            var go = new GameObject("MarblesHost");
            go.SetActive(false);
            var ui = go.AddComponent<MarblesUI>();
            JsonUtility.FromJsonOverwrite("{\"bubbleWidth\":400,\"fontSize\":18}", ui);
            go.SetActive(true);
        }
    }

    // ------------------------------------------------------------------ 6. building catalog

    private void BuildCatalog()
    {
        var rootGo = new GameObject("[Catalog]");
        rootGo.SetActive(false); // templates never run Awake / OnEnable; only their clones do
        catalogRoot = rootGo.transform;

        PenData = MakeData(PenName, PenCost, BuildPenTemplate(), 3, 3);
        ButcherData = MakeData(ButcherName, ButcherCost, BuildButcherTemplate(), 2, 2);
        PlantData = MakeData(PlantName, PlantCost, BuildPlantTemplate(), 3, 2);
        FeedStoreData = MakeData(FeedStoreName, FeedStoreCost, BuildFeedStoreTemplate(), 2, 2);
        BeltData = MakeData(BeltName, BeltCost, BuildBeltTemplate(), 1, 1);
        DockData = MakeData(DockName, DockCost, BuildDockTemplate(), 2, 2);

        catalog.Clear();
        catalog.Add(PenData);
        catalog.Add(ButcherData);
        catalog.Add(PlantData);
        catalog.Add(FeedStoreData);
        catalog.Add(BeltData);
        catalog.Add(DockData);

        BuildMenuUI.Hints[BeltData] = $"Conveyor Belt: ${BeltCost} a tile. Drag to lay a run; it runs the way you drag. " +
                                      "Points away from a building = output, into one = input. Hands-free processing!";
        BuildMenuUI.Hints[DockData] = "Shipping Dock: belt goods in, they ship to accepted orders by themselves. " +
                                      "Fresh Cuts in stock ship to Meat orders too. Surplus is held for the next order " +
                                      "(X sells it at half price). Its panel can also ship farm stock.";

        BuildingData.CostOverride = ExpansionCost;
        HandCatalogToBuildingSystem();
    }

    /// <summary>Pen price doubling per extra pen (from the second one on).</summary>
    public const float PenCostGrowthPerPen = 1f;
    private static readonly float[] PenCostActFactor = { 1f, 1.15f, 1.3f };

    /// <summary>
    /// Expansion follows the ratchet: every pen beyond the first costs twice the one before, times the act's
    /// supplier adjustment. Spreading residents thin across many pens is not free; density is the cheap option.
    /// </summary>
    private int ExpansionCost(BuildingData data)
    {
        if (data != null && data == PlantData) return PlantExpansionCost();
        if (data == null || data != PenData) return -1;
        int pens = 0;
        foreach (Pen p in Pen.All) if (p != null && !p.IsPreview) pens++;
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        float price = PenCost * Mathf.Pow(1f + PenCostGrowthPerPen, Mathf.Max(0, pens - 1)) * PenCostActFactor[act - 1];
        return Mathf.RoundToInt(price / 5f) * 5;
    }

    /// <summary>Each further plant costs (1 + this) times the one before (2.2: 250, 800, 2560 ... before the act factor).
    /// Balance round 2: a $750 second plant at 6:30 was the core of the dominant under-stocking line.</summary>
    public const float PlantCostGrowthPerPlant = 3.0f; // FIX3: 2.2 -> 3.0 (2nd plant $1000 / $1150 / $1300) together with the Act 3 deadline 110 -> 115 s: the extra Q3 slack lifted the second-plant savers to 79-80 %, the dearer plant brings every line back under 72 % (sim_v5). Older: ECO1: 3 -> 1 (2nd plant $575-650; Act 3 x3.9 Fillet orders need two); BAL2: 1 -> 1.4 (2nd plant $600 / $690 / $780: a two-plant farm was a near-sure win, it must be earned); SIMPB: 1.4 -> 1.6 (2nd plant $650 / $745 / $845): without the levy and the sign cut, saving for the second plant reached 71 % (sim_v5.py, target 1 is 55-70 %); SIMP2: kept; SIMPB2: 1.6 -> 2.2 (2nd plant $800 / $920 / $1040) together with Fillet 10 -> 9 s: saving for the second plant at density 11-12 reached 72-76 % (sim_v5 save_hard11/12, cap 75 %); the dearer second plant takes 5-8 points off the savers, the faster Fillet line gives them back to everyone else (first-timers build no second plant)

    /// <summary>
    /// Processing scales with the ratchet too: a second line is a big investment, times the act's supplier adjustment.
    /// (Balance round 1: two cheap plants made Act 3 trivial at low density.)
    /// </summary>
    private static int PlantExpansionCost()
    {
        int plants = 0;
        foreach (ProcessingPlant p in ProcessingPlant.All) if (p != null) plants++;
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        float price = PlantCost * Mathf.Pow(1f + PlantCostGrowthPerPlant, plants) * PenCostActFactor[act - 1];
        return Mathf.RoundToInt(price / 5f) * 5;
    }

    private BuildingData MakeData(string name, int cost, BuildingModel model, int w, int h)
    {
        BuildingData data = BuildingData.CreateRuntime(name, cost, model);
        footprints[data] = new Vector2Int(w, h);
        return data;
    }

    /// <summary>Footprint (cells) of a catalog entry, or (0,0) if unknown.</summary>
    public Vector2Int GetFootprint(BuildingData data) =>
        data != null && footprints.TryGetValue(data, out Vector2Int f) ? f : Vector2Int.zero;

    private void HandCatalogToBuildingSystem()
    {
        if (buildingSystem != null) buildingSystem.SetCatalog(catalog);
    }

    /// <summary>
    /// Creates an (active-self) template under the inactive catalog root with one BuildingShapeUnit per cell, centred
    /// on the model origin, plus a clickable BoxCollider. The BuildingModel is added last, after its cells exist.
    /// </summary>
    private GameObject NewTemplate(string name, int w, int h, float colliderHeight)
    {
        var go = new GameObject("Model_" + name);
        go.transform.SetParent(catalogRoot, false);
        for (int j = 0; j < h; j++)
        {
            for (int i = 0; i < w; i++)
            {
                var cell = new GameObject($"Cell_{i}_{j}");
                cell.transform.SetParent(go.transform, false);
                cell.transform.localPosition = new Vector3(i - (w - 1) * 0.5f, 0f, j - (h - 1) * 0.5f);
                cell.AddComponent<BuildingShapeUnit>();
            }
        }
        var col = go.AddComponent<BoxCollider>();
        col.center = new Vector3(0f, colliderHeight * 0.5f, 0f);
        col.size = new Vector3(w - 0.08f, colliderHeight, h - 0.08f);
        return go;
    }

    private BuildingModel BuildPenTemplate()
    {
        const int w = 3, h = 3;
        const float fenceH = 0.62f;
        GameObject go = NewTemplate(PenName, w, h, fenceH);
        Transform t = go.transform;

        Material straw = PlaceholderArt.Lit(PlaceholderArt.Straw, PlaceholderArt.StrawTexture(), new Vector2(3f, 3f), 0.02f);
        Material rail = PlaceholderArt.Lit(PlaceholderArt.FenceWood);
        Material post = PlaceholderArt.Lit(PlaceholderArt.PostWood);
        Material trough = PlaceholderArt.Lit(PlaceholderArt.Trough, null, null, 0.3f);
        Material mash = PlaceholderArt.Lit(PlaceholderArt.FeedMash);

        // Straw bedding: top at 0.04, pigs walk at groundOffset 0.06.
        PlaceholderArt.Box(t, "Straw", new Vector3(0f, 0.02f, 0f), new Vector3(w - 0.06f, 0.04f, h - 0.06f), straw);

        float hx = w * 0.5f - 0.05f, hz = h * 0.5f - 0.05f;
        // Posts every cell along the perimeter.
        for (int i = 0; i <= w; i++)
        {
            float x = Mathf.Lerp(-hx, hx, i / (float)w);
            PlaceholderArt.Box(t, "Post", new Vector3(x, fenceH * 0.5f, -hz), new Vector3(0.09f, fenceH, 0.09f), post);
            PlaceholderArt.Box(t, "Post", new Vector3(x, fenceH * 0.5f, hz), new Vector3(0.09f, fenceH, 0.09f), post);
        }
        for (int j = 1; j < h; j++)
        {
            float z = Mathf.Lerp(-hz, hz, j / (float)h);
            PlaceholderArt.Box(t, "Post", new Vector3(-hx, fenceH * 0.5f, z), new Vector3(0.09f, fenceH, 0.09f), post);
            PlaceholderArt.Box(t, "Post", new Vector3(hx, fenceH * 0.5f, z), new Vector3(0.09f, fenceH, 0.09f), post);
        }
        // Two rails per side.
        foreach (float y in new[] { 0.26f, 0.52f })
        {
            PlaceholderArt.Box(t, "Rail", new Vector3(0f, y, -hz), new Vector3(2f * hx, 0.06f, 0.04f), rail);
            PlaceholderArt.Box(t, "Rail", new Vector3(0f, y, hz), new Vector3(2f * hx, 0.06f, 0.04f), rail);
            PlaceholderArt.Box(t, "Rail", new Vector3(-hx, y, 0f), new Vector3(0.04f, 0.06f, 2f * hz), rail);
            PlaceholderArt.Box(t, "Rail", new Vector3(hx, y, 0f), new Vector3(0.04f, 0.06f, 2f * hz), rail);
        }
        // Feed trough along the back fence.
        PlaceholderArt.Box(t, "Trough", new Vector3(0f, 0.1f, hz - 0.25f), new Vector3(1.4f, 0.14f, 0.28f), trough);
        PlaceholderArt.Box(t, "Mash", new Vector3(0f, 0.175f, hz - 0.25f), new Vector3(1.3f, 0.02f, 0.2f), mash);

        go.AddComponent<Pen>();
        go.AddComponent<PenSimulation>();
        go.AddComponent<PenCrises>();
        var visuals = go.AddComponent<PenVisuals>();
        JsonUtility.FromJsonOverwrite("{\"groundOffset\":0.06,\"edgePadding\":0.3}", visuals);
        return go.AddComponent<BuildingModel>();
    }

    private BuildingModel BuildButcherTemplate()
    {
        const int w = 2, h = 2;
        GameObject go = NewTemplate(ButcherName, w, h, 1.45f);
        Transform t = go.transform;

        Material slab = PlaceholderArt.Lit(PlaceholderArt.Concrete);
        Material body = PlaceholderArt.Lit(PlaceholderArt.BarnRed);
        Material roof = PlaceholderArt.Lit(PlaceholderArt.Slate);
        Material dark = PlaceholderArt.Lit(PlaceholderArt.DarkOpening);
        Material trim = PlaceholderArt.Lit(new Color(0.88f, 0.88f, 0.86f));
        Material awning = PlaceholderArt.Lit(Color.white,
            PlaceholderArt.StripeTexture(PlaceholderArt.AwningPink, new Color(0.95f, 0.94f, 0.92f)), Vector2.one);

        PlaceholderArt.Box(t, "Slab", new Vector3(0f, 0.03f, 0f), new Vector3(w - 0.04f, 0.06f, h - 0.04f), slab);
        PlaceholderArt.Box(t, "Body", new Vector3(0f, 0.53f, 0.1f), new Vector3(1.6f, 0.94f, 1.45f), body);
        PlaceholderArt.Box(t, "Trim", new Vector3(0f, 0.12f, 0.1f), new Vector3(1.62f, 0.08f, 1.47f), trim);
        PlaceholderArt.GableRoof(t, new Vector3(0f, 1.32f, 0.1f), 1.8f, 1.6f, 28f, roof);
        PlaceholderArt.Box(t, "Door", new Vector3(0f, 0.38f, -0.64f), new Vector3(0.5f, 0.62f, 0.04f), dark);
        PlaceholderArt.Box(t, "Awning", new Vector3(0f, 0.8f, -0.78f), new Vector3(0.84f, 0.04f, 0.34f), awning,
            new Vector3(-18f, 0f, 0f));
        PlaceholderArt.Box(t, "Window", new Vector3(0.55f, 0.6f, -0.64f), new Vector3(0.28f, 0.22f, 0.04f), dark);

        go.AddComponent<Butcher>();
        return go.AddComponent<BuildingModel>();
    }

    private BuildingModel BuildPlantTemplate()
    {
        const int w = 3, h = 2;
        GameObject go = NewTemplate(PlantName, w, h, 1.5f);
        Transform t = go.transform;

        Material slab = PlaceholderArt.Lit(PlaceholderArt.Concrete);
        Material hall = PlaceholderArt.Lit(PlaceholderArt.SteelBlue, null, null, 0.25f);
        Material roof = PlaceholderArt.Lit(PlaceholderArt.Slate);
        Material silo = PlaceholderArt.Lit(PlaceholderArt.SiloGrey, null, null, 0.35f);
        Material dark = PlaceholderArt.Lit(PlaceholderArt.DarkOpening);
        Material hazard = PlaceholderArt.Lit(Color.white,
            PlaceholderArt.StripeTexture(PlaceholderArt.Hazard, PlaceholderArt.DarkOpening, 5), Vector2.one);
        Material shutter = PlaceholderArt.Lit(Color.white,
            PlaceholderArt.StripeTexture(new Color(0.62f, 0.66f, 0.70f), new Color(0.50f, 0.54f, 0.58f), 6), Vector2.one);

        PlaceholderArt.Box(t, "Slab", new Vector3(0f, 0.03f, 0f), new Vector3(w - 0.04f, 0.06f, h - 0.04f), slab);
        PlaceholderArt.Box(t, "Hall", new Vector3(-0.4f, 0.56f, 0.05f), new Vector3(2.0f, 1.0f, 1.6f), hall);
        PlaceholderArt.Box(t, "Roof", new Vector3(-0.4f, 1.1f, 0.05f), new Vector3(2.1f, 0.08f, 1.7f), roof);
        PlaceholderArt.Box(t, "Shutter", new Vector3(-0.6f, 0.4f, -0.77f), new Vector3(0.8f, 0.66f, 0.04f), shutter,
            new Vector3(0f, 0f, 90f));
        PlaceholderArt.Cylinder(t, "Silo", new Vector3(1.0f, 0.76f, 0.35f), new Vector3(0.62f, 1.4f, 0.62f), silo);
        PlaceholderArt.Cylinder(t, "SiloCap", new Vector3(1.0f, 1.5f, 0.35f), new Vector3(0.66f, 0.06f, 0.66f), roof);
        PlaceholderArt.Cylinder(t, "Chimney", new Vector3(-1.15f, 1.45f, 0.5f), new Vector3(0.2f, 0.7f, 0.2f), dark);
        PlaceholderArt.Box(t, "Conveyor", new Vector3(0.95f, 0.22f, -0.55f), new Vector3(0.9f, 0.08f, 0.3f), hazard);

        go.AddComponent<ProcessingPlant>();
        return go.AddComponent<BuildingModel>();
    }

    private BuildingModel BuildFeedStoreTemplate()
    {
        const int w = 2, h = 2;
        GameObject go = NewTemplate(FeedStoreName, w, h, 1.3f);
        Transform t = go.transform;

        Material slab = PlaceholderArt.Lit(PlaceholderArt.Concrete);
        Material body = PlaceholderArt.Lit(PlaceholderArt.Mustard);
        Material roof = PlaceholderArt.Lit(PlaceholderArt.RoofBrown);
        Material dark = PlaceholderArt.Lit(PlaceholderArt.DarkOpening);
        Material sack = PlaceholderArt.Lit(PlaceholderArt.Sack);
        Material growMax = PlaceholderArt.Lit(PlaceholderArt.GrowMaxSack, null, null, 0.5f);

        PlaceholderArt.Box(t, "Slab", new Vector3(0f, 0.03f, 0f), new Vector3(w - 0.04f, 0.06f, h - 0.04f), slab);
        PlaceholderArt.Box(t, "Body", new Vector3(0f, 0.46f, 0.25f), new Vector3(1.6f, 0.8f, 1.3f), body);
        PlaceholderArt.GableRoof(t, new Vector3(0f, 1.16f, 0.25f), 1.8f, 1.45f, 26f, roof);
        PlaceholderArt.Box(t, "Door", new Vector3(0.35f, 0.33f, -0.41f), new Vector3(0.45f, 0.54f, 0.04f), dark);
        // Sacks out front (one suspiciously bright GrowMax sack).
        PlaceholderArt.Box(t, "Sack", new Vector3(-0.55f, 0.16f, -0.62f), new Vector3(0.32f, 0.2f, 0.24f), sack, new Vector3(0f, 8f, 0f));
        PlaceholderArt.Box(t, "Sack", new Vector3(-0.2f, 0.16f, -0.64f), new Vector3(0.32f, 0.2f, 0.24f), sack, new Vector3(0f, -6f, 0f));
        PlaceholderArt.Box(t, "Sack", new Vector3(-0.38f, 0.36f, -0.63f), new Vector3(0.32f, 0.2f, 0.24f), growMax, new Vector3(0f, 3f, 0f));

        go.AddComponent<FeedStore>();
        return go.AddComponent<BuildingModel>();
    }

    private BuildingModel BuildBeltTemplate()
    {
        GameObject go = NewTemplate(BeltName, 1, 1, 0.16f);
        ConveyorBelt.BuildVisuals(go.transform);
        go.AddComponent<ConveyorBelt>();
        return go.AddComponent<BuildingModel>();
    }

    private BuildingModel BuildDockTemplate()
    {
        const int w = 2, h = 2;
        GameObject go = NewTemplate(DockName, w, h, 1.2f);
        Transform t = go.transform;

        Material slab = PlaceholderArt.Lit(PlaceholderArt.Concrete);
        Material deck = PlaceholderArt.Lit(PlaceholderArt.DockDeck);
        Material office = PlaceholderArt.Lit(PlaceholderArt.DockBlue);
        Material roof = PlaceholderArt.Lit(PlaceholderArt.Slate);
        Material dark = PlaceholderArt.Lit(PlaceholderArt.DarkOpening);
        Material truck = PlaceholderArt.Lit(PlaceholderArt.TruckWhite, null, null, 0.3f);
        Material hazard = PlaceholderArt.Lit(Color.white,
            PlaceholderArt.StripeTexture(PlaceholderArt.Hazard, PlaceholderArt.DarkOpening, 5), Vector2.one);
        Material crate = PlaceholderArt.Lit(PlaceholderArt.CrateWood);
        Material pink = PlaceholderArt.Lit(PlaceholderArt.AwningPink);

        PlaceholderArt.Box(t, "Slab", new Vector3(0f, 0.03f, 0f), new Vector3(w - 0.04f, 0.06f, h - 0.04f), slab);
        PlaceholderArt.Box(t, "Deck", new Vector3(0f, 0.17f, 0.15f), new Vector3(1.9f, 0.22f, 1.5f), deck);
        PlaceholderArt.Box(t, "DeckEdge", new Vector3(0f, 0.2f, -0.6f), new Vector3(1.9f, 0.06f, 0.08f), hazard);
        PlaceholderArt.Box(t, "Office", new Vector3(-0.45f, 0.68f, 0.45f), new Vector3(0.9f, 0.8f, 0.9f), office);
        PlaceholderArt.Box(t, "OfficeRoof", new Vector3(-0.45f, 1.11f, 0.45f), new Vector3(1.0f, 0.06f, 1.0f), roof);
        PlaceholderArt.Box(t, "BayDoor", new Vector3(-0.45f, 0.58f, -0.01f), new Vector3(0.6f, 0.56f, 0.03f), dark);
        PlaceholderArt.Box(t, "Stripe", new Vector3(-0.45f, 0.98f, -0.01f), new Vector3(0.9f, 0.08f, 0.03f), pink);
        // Delivery truck backed up to the deck (the cheerful logo is a placeholder pink stripe).
        PlaceholderArt.Box(t, "TruckBox", new Vector3(0.5f, 0.62f, 0.35f), new Vector3(0.62f, 0.7f, 1.0f), truck);
        PlaceholderArt.Box(t, "TruckLogo", new Vector3(0.18f, 0.66f, 0.35f), new Vector3(0.02f, 0.14f, 0.7f), pink);
        PlaceholderArt.Box(t, "TruckCab", new Vector3(0.5f, 0.42f, 0.98f), new Vector3(0.56f, 0.46f, 0.3f), office);
        PlaceholderArt.Box(t, "Crate", new Vector3(0.1f, 0.38f, -0.3f), new Vector3(0.24f, 0.2f, 0.24f), crate, new Vector3(0f, 10f, 0f));
        PlaceholderArt.Box(t, "Crate", new Vector3(-0.2f, 0.38f, -0.34f), new Vector3(0.24f, 0.2f, 0.24f), crate, new Vector3(0f, -6f, 0f));

        go.AddComponent<ShippingDock>();
        return go.AddComponent<BuildingModel>();
    }

    // ------------------------------------------------------------------ 7. starter farm

    private void PlaceStarterFarm()
    {
        // Bootstrap runs once per scene load: a restart starts a fresh name bag before the starter residents are named
        // (Pen.OnActChanged skips its reset because the pen already holds residents by then).
        LongPigNames.ResetRun();
        if (grid == null || PenData == null) return;

        // Grid cell (c) spans world [origin + c, origin + c + 1]. With the default 50x50 grid at (-25, -3, -25):
        // Pen cells x20-22 z24-26, Butcher x24-25 z24-25 (free spot x27-29 for a Processing Plant), Feed Store x20-21 z21-22.
        int gw = grid.Width > 0 ? grid.Width : 50, gh = grid.Height > 0 ? grid.Height : 50;
        int cx = gw / 2, cz = gh / 2; // 25, 25

        StarterPen = Place(PenData, cx - 5, cz - 1, 3, 3);
        StarterButcher = Place(ButcherData, cx - 1, cz - 1, 2, 2);
        StarterFeedStore = Place(FeedStoreData, cx - 5, cz - 4, 2, 2);

        // One conveyor tile in the gap between the pen (x20-22) and the butcher (x24-25), pointing at the butcher:
        // the pen's output and the butcher's input at once. Auto-ship stays off; switching it on is the lesson.
        if (buildingSystem != null && BeltData != null && StarterPen != null && StarterButcher != null)
            StarterBelt = buildingSystem.TryPlaceBelt(new Vector2Int(cx - 2, cz - 1), Vector2Int.right, true);

        Vector3 o = grid.transform.position;
        FarmCenter = o + new Vector3(cx * BuildingSystem.CellSize, 0f, (cz - 1) * BuildingSystem.CellSize);

        // Four residents around 75 kg (72-78): first harvest at ~1:30 instead of ~3 min of idling (flow review F06;
        // balance round 2 had lowered this to 60-66 kg, which made the opening a long wait).
        Pen pen = StarterPen != null ? StarterPen.GetComponentInChildren<Pen>() : null;
        if (pen != null)
        {
            for (int i = 0; i < EconomyBalance.StarterUnits; i++)
            {
                LongPigData pig = Pen.CreatePig(UnityEngine.Random.Range(
                    EconomyBalance.StarterUnitWeightKg - 3f, EconomyBalance.StarterUnitWeightKg + 3f));
                pig.Health = UnityEngine.Random.Range(0.9f, 1f);
                pig.Stress = UnityEngine.Random.Range(0.05f, 0.15f);
                pen.TryAddPig(pig);
            }
        }
    }

    /// <summary>Places a building for free with its footprint's lower-left cell at (minX, minZ). Null if blocked.</summary>
    public Building Place(BuildingData data, int minX, int minZ, int w, int h)
    {
        if (data == null || data.Model == null || grid == null) return null;

        var go = new GameObject("Building");
        Building b = go.AddComponent<Building>();
        go.transform.position = grid.transform.position +
                                new Vector3((minX + w * 0.5f) * BuildingSystem.CellSize, 0f, (minZ + h * 0.5f) * BuildingSystem.CellSize);
        b.Setup(data); // instantiates the model; its Awake caches the footprint cells

        BuildingModel model = go.GetComponentInChildren<BuildingModel>();
        List<Vector3> cells = model != null ? model.GetAllBuildingPositions() : null;
        if (cells == null || cells.Count == 0)
        {
            Destroy(go);
            return null;
        }
        // Same snapping as BuildingSystem: first footprint cell onto its cell centre.
        Vector3 off = grid.GetCellCenter(cells[0]) - cells[0];
        off.y = 0f;
        go.transform.position += off;
        cells = model.GetAllBuildingPositions();

        if (!grid.TrySetBuilding(b, cells))
        {
            Debug.LogWarning($"GameBootstrap: could not place starter {data.Description} at cell ({minX}, {minZ}).", this);
            go.SetActive(false);
            Destroy(go);
            return null;
        }
        AddNameLabel(b);
        return b;
    }

    // ------------------------------------------------------------------ world name labels

    private void OnBuildingPlaced(Building building, int cost) => AddNameLabel(building);

    /// <summary>
    /// A small dark plaque with the building's name at the front edge of its top, tilted towards the fixed camera.
    /// Added after placement (not part of the template) so the placement ghost never shows it.
    /// </summary>
    public void AddNameLabel(Building building)
    {
        if (building == null || string.IsNullOrEmpty(building.Description)) return;
        if (building.transform.Find("NameLabel") != null) return;

        Renderer[] renderers = building.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return;
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);

        var root = new GameObject("NameLabel").transform;
        root.SetParent(building.transform, false);
        root.position = new Vector3(bounds.center.x, bounds.max.y + 0.06f, bounds.min.z + 0.28f);
        root.rotation = Quaternion.Euler(56f, 0f, 0f); // faces the top-down camera (fixed yaw, ~56 deg pitch)

        var textGo = new GameObject("Text", typeof(RectTransform));
        textGo.transform.SetParent(root, false);
        var tmp = textGo.AddComponent<TextMeshPro>();
        tmp.text = building.Description.ToUpperInvariant();
        tmp.fontSize = 2.1f;
        tmp.characterSpacing = 4f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = PlaceholderArt.PlaqueText;
        tmp.rectTransform.sizeDelta = new Vector2(4f, 0.4f);
        tmp.rectTransform.localPosition = new Vector3(0f, 0f, -0.025f);

        Vector2 pref = tmp.GetPreferredValues(tmp.text, 10f, 1f);
        float width = Mathf.Clamp(pref.x + 0.3f, 0.8f, 3.2f);
        tmp.rectTransform.sizeDelta = new Vector2(width, 0.4f);
        PlaceholderArt.Box(root, "Plaque", Vector3.zero, new Vector3(width, 0.34f, 0.03f), PlaceholderArt.Lit(PlaceholderArt.Plaque));
    }

    // ------------------------------------------------------------------ 8. wiring

    // ------------------------------------------------------------------ 9. camera

    private void AddCameraRig()
    {
        if (cam == null) return;
        CameraRig rig = cam.GetComponent<CameraRig>();
        if (rig == null) rig = cam.gameObject.AddComponent<CameraRig>();
        rig.RefreshBounds();

        // Frame the farm slightly left of centre: the pen panel and the order board dock on the right.
        Vector3 focus = FarmCenter + new Vector3(3f, 0f, 0f);
        if (StarterPen == null && grid != null) focus = grid.transform.position + new Vector3(grid.Width * 0.5f, 0f, grid.Height * 0.5f);
        rig.SetHome(focus, 16f);
        rig.ResetView(true);
    }

    // ------------------------------------------------------------------ 10. build menu, tutorial

    private TutorialDirector tutorial;

    private void AddOptionalSystems()
    {
        // Build bar (left, under the status bar) - builds into UIRoot's HUD layer.
        if (FindAnyObjectByType<BuildMenuUI>(FindObjectsInactive.Include) == null)
        {
            var go = new GameObject("BuildBar");
            go.SetActive(false);
            var menu = go.AddComponent<BuildMenuUI>();
            JsonUtility.FromJsonOverwrite(
                "{\"topLeftOffset\":{\"x\":" + ScreenMargin.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                ",\"y\":" + PanelTop.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}}", menu);
            menu.Init(buildingSystem, null);
            go.SetActive(true);
        }

        // Tutorial (it also self-creates on scene load; whichever comes first wins, the other removes itself).
        tutorial = TutorialDirector.Instance != null ? TutorialDirector.Instance : FindAnyObjectByType<TutorialDirector>(FindObjectsInactive.Include);
        if (tutorial == null)
        {
            var go = new GameObject("TutorialDirector");
            tutorial = go.AddComponent<TutorialDirector>();
        }
        // Next-step slot: top centre, directly below the status bar (the memo / greeting notes stack under it).
        if (tutorial != null) tutorial.SetNoteLayout(PanelTop, NoteCenterX);
    }

    // ------------------------------------------------------------------ 11. debug keys

    private static readonly string[] DebugBoolFields =
    {
        "debugKeys", "debugKeysEnabled", "enableDebugKeys", "enableDebug", "debugFireGlobalEvents", "debugFiresGlobalEvent",
        "showDebugLabel", "showDebugOverlay",
    };
    private static readonly string[] DebugKeyFields = { "debugInstallStubKey", "debugAddMoneyKey" };

    /// <summary>Turns off every component's debug keys (scene objects, managers, templates, starter buildings).</summary>
    public void DisableDebugKeys()
    {
        if (LongPigsDebug.Enabled) return;
        Assembly gameAssembly = typeof(GameBootstrap).Assembly;
        foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (mb == null || mb.GetType().Assembly != gameAssembly) continue;
            DisableDebugKeys(mb);
        }
    }

    /// <summary>Turns off the debug keys of one component (used for objects other systems create later).</summary>
    public static void DisableDebugKeys(MonoBehaviour mb)
    {
        if (mb == null || LongPigsDebug.Enabled) return;
        var sb = new System.Text.StringBuilder();
        foreach (string f in DebugBoolFields)
        {
            FieldInfo fi = FindField(mb.GetType(), f);
            if (fi == null || fi.FieldType != typeof(bool)) continue;
            sb.Append(sb.Length == 0 ? "{" : ",").Append('"').Append(f).Append("\":false");
        }
        foreach (string f in DebugKeyFields)
        {
            FieldInfo fi = FindField(mb.GetType(), f);
            if (fi == null || !fi.FieldType.IsEnum) continue;
            sb.Append(sb.Length == 0 ? "{" : ",").Append('"').Append(f).Append("\":0"); // Key.None
        }
        if (sb.Length == 0) return;
        sb.Append('}');
        try { JsonUtility.FromJsonOverwrite(sb.ToString(), mb); }
        catch (Exception e) { Debug.LogWarning($"GameBootstrap: could not disable debug keys on {mb.GetType().Name}: {e.Message}", mb); }
    }

    // ------------------------------------------------------------------ UI helpers

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 5; // UI
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    private static RectTransform NewStretchRect(string name, Transform parent)
    {
        RectTransform rt = NewRect(name, parent);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        return rt;
    }

    private static TMP_Text NewText(string name, Transform parent, float size, Color color, TextAlignmentOptions align)
    {
        RectTransform rt = NewRect(name, parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.richText = true;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Truncate; // the font has no ellipsis glyph
        if (UITheme.Font != null) t.font = UITheme.Font;
        t.fontSize = Mathf.Max(UITheme.SizeMin, size);
        return t;
    }

    /// <summary>Places a rect by its top-left corner inside its parent (offsets in pixels, y downwards).</summary>
    private static void PlaceTopLeft(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
    }

    // ------------------------------------------------------------------ reflection helper (debug-key pass only)

    private static FieldInfo FindField(Type type, string name)
    {
        for (Type t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
        {
            FieldInfo fi = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (fi != null) return fi;
        }
        return null;
    }
}
