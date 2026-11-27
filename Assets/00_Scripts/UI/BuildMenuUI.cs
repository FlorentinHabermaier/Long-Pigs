using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Left build bar (ui-spec 7.3), generated at runtime from <see cref="BuildingSystem.Catalog"/>.
///
/// One 96x84 tile per entry: hotkey badge, building icon, short name and cost. Unaffordable entries show the cost in
/// bad colour with a dimmed icon and still work (the ghost explains the shortfall). The active tool gets the brand
/// outline. Hover tooltips carry role, cost, footprint, ports and the placement controls (the old footer text is gone).
/// Below the tiles: <b>Collect all</b> (C) moves every Butcher / Plant cold store into stock and shows how much waits.
/// While the conveyor tool runs, a hint card next to the Belt tile explains drag placement.
///
/// Builds into <see cref="UIRoot"/> (HUD layer) with the <see cref="UITheme"/> kit. Only a blocking modal (crisis memo,
/// end screen) disables it: a player pause keeps planning available (audit A8-3).
/// </summary>
[DefaultExecutionOrder(50)]
public class BuildMenuUI : MonoBehaviour
{
    [SerializeField] private BuildingSystem buildingSystem;
    [SerializeField] private BuildingSelection selection;
    [Tooltip("Kept for old setups; the bar always builds into UIRoot's HUD layer.")]
    [SerializeField] private Canvas targetCanvas;

    [Header("Layout (reference resolution 1920x1080)")]
    [SerializeField] private Vector2 topLeftOffset = new Vector2(16f, 80f);
    [SerializeField] private Vector2 tileSize = new Vector2(96f, 84f);
    [SerializeField, Min(0f)] private float spacing = 6f;

    /// <summary>Optional one-line role description per catalog entry (shown on hover). Falls back to built-ins.</summary>
    public static readonly Dictionary<BuildingData, string> Hints = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Hints.Clear();

    private sealed class Entry
    {
        public BuildingData Data;
        public UIButton Tile;
        public UIIcon Icon;
        public string Footprint;
        public int Hotkey;
        public bool IsBelt;
    }

    private readonly List<Entry> entries = new();
    private RectTransform root;
    private CanvasGroup group;
    private UIButton collectButton;
    private UIButton restockButton;
    private int lastRestockNeed = -1;
    private RectTransform collectBadge;
    private TextMeshProUGUI collectBadgeText;
    private RectTransform beltHint;
    private TextMeshProUGUI beltHintTitle, beltHintBody;
    private int lastMoney = int.MinValue;
    private int lastPriceSignature;
    private int lastWaiting = -1;
    private float slowT;
    private bool built;
    private bool lastModal;

    /// <summary>The bar's rect (other HUD parts lay out around it).</summary>
    public RectTransform Root => root;

    /// <summary>Optional explicit setup (bootstrap). Safe to call before or after Start.</summary>
    public void Init(BuildingSystem system, Canvas canvas = null)
    {
        if (system != null && system != buildingSystem)
        {
            Unsubscribe();
            buildingSystem = system;
            if (isActiveAndEnabled) Subscribe();
        }
        if (canvas != null) targetCanvas = canvas;
        if (built) Rebuild();
    }

    private void Awake()
    {
        if (buildingSystem == null) buildingSystem = FindAnyObjectByType<BuildingSystem>();
        if (selection == null) selection = FindAnyObjectByType<BuildingSelection>();
    }

    private void OnEnable()
    {
        Subscribe();
        if (root != null) root.gameObject.SetActive(true);
    }

    private void OnDisable()
    {
        Unsubscribe();
        if (root != null) root.gameObject.SetActive(false);
        if (beltHint != null) beltHint.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
        if (beltHint != null) Destroy(beltHint.gameObject);
    }

    private void Start()
    {
        BuildChrome();
        built = true;
        Rebuild();
    }

    private void Subscribe()
    {
        if (buildingSystem == null) return;
        buildingSystem.CatalogChanged -= Rebuild;
        buildingSystem.CatalogChanged += Rebuild;
        buildingSystem.PlacementChanged -= OnPlacementChanged;
        buildingSystem.PlacementChanged += OnPlacementChanged;
    }

    private void Unsubscribe()
    {
        if (buildingSystem == null) return;
        buildingSystem.CatalogChanged -= Rebuild;
        buildingSystem.PlacementChanged -= OnPlacementChanged;
    }

    private void OnPlacementChanged(BuildingData data) => RefreshStates();

    // ------------------------------------------------------------------ update

    private void Update()
    {
        if (!built) return;
        if (buildingSystem == null)
        {
            buildingSystem = FindAnyObjectByType<BuildingSystem>();
            if (buildingSystem == null) return;
            Subscribe();
            Rebuild();
        }
        if (selection == null) selection = FindAnyObjectByType<BuildingSelection>();

        // Only a blocking modal (crisis memo / end screen) disables the bar; the player pause keeps planning open.
        bool modal = InputGate.BlockingModalOpen;
        if (group != null && modal != lastModal)
        {
            lastModal = modal;
            group.interactable = !modal;
            group.blocksRaycasts = !modal;
            group.alpha = modal ? 0.4f : 1f;
        }

        int money = Services.Resources != null ? Services.Resources.Get(ResourceType.Money) : int.MaxValue;
        int priceSignature = 17;
        foreach (Entry e in entries) if (e.Data != null) priceSignature = priceSignature * 31 + e.Data.CurrentCost;
        if (money != lastMoney || priceSignature != lastPriceSignature)
        {
            lastMoney = money;
            lastPriceSignature = priceSignature;
            RefreshStates();
        }

        slowT -= Time.unscaledDeltaTime;
        if (slowT <= 0f)
        {
            slowT = 0.25f;
            RefreshCollect();
            RefreshRestock();
            RefreshBeltHint();
        }

        HandleKeys(modal);
    }

    private void HandleKeys(bool modal)
    {
        if (modal || InputGate.MenuOpen) return;
        var kb = Keyboard.current;
        if (kb == null || kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed) return;
        if (TextFieldFocused()) return;
        if (kb[GameKeys.CollectAll].wasPressedThisFrame && collectButton != null) collectButton.Press();
        if (kb[GameKeys.RestockAll].wasPressedThisFrame)
        {
            // Shift + Restock = restock FEED for every pen (the other recurring chore), plain = units.
            if (kb.shiftKey.isPressed) FeedStandingOrder.TopUpNow(restockButton);
            else if (restockButton != null) restockButton.Press();
        }
    }

    private static bool TextFieldFocused()
    {
        var es = EventSystem.current;
        var go = es != null ? es.currentSelectedGameObject : null;
        if (go == null) return false;
        var f = go.GetComponent<TMP_InputField>();
        return f != null && f.isFocused;
    }

    private void RefreshStates()
    {
        if (buildingSystem == null) return;
        BuildingData active = buildingSystem.ActivePlacement;
        int money = Services.Resources != null ? Services.Resources.Get(ResourceType.Money) : int.MaxValue;
        foreach (Entry e in entries)
        {
            if (e.Data == null || e.Tile == null) continue;
            int cost = e.Data.CurrentCost;
            bool affordable = buildingSystem.CanAffordData(e.Data);
            bool isActive = active == e.Data || (e.IsBelt && buildingSystem.IsPlacingBelts);

            e.Tile.SetSelected(isActive);
            string price = cost <= 0 ? "free" : e.IsBelt ? UITheme.Money(cost) + "/tile" : UITheme.Money(cost);
            if (!affordable && Services.Resources != null)
            {
                string bad = ColorUtility.ToHtmlStringRGB(UITheme.Bad);
                e.Tile.SetSubText($"<color=#{bad}>{price}</color>");
                if (e.Tile.IconImage != null) e.Tile.IconImage.color = UITheme.WithAlpha(UITheme.Text, 0.4f);
                e.Tile.Tip.Warning = $"Need {UITheme.Money(cost - money)} more. You can still pick it: the ghost shows the shortfall.";
            }
            else
            {
                e.Tile.SetSubText(price);
                e.Tile.Tip.Warning = null;
                e.Tile.Refresh();
            }
            e.Tile.Tip.Body = TooltipFor(e, cost);
        }
    }

    private void RefreshCollect()
    {
        if (collectButton == null) return;
        int waiting = WaitingInColdStores(out int meat, out int products);
        if (waiting == lastWaiting) return;
        lastWaiting = waiting;
        collectButton.SetInteractable(waiting > 0, "Nothing waits in a cold store right now.");
        bool badge = waiting > 0;
        if (collectBadge.gameObject.activeSelf != badge) collectBadge.gameObject.SetActive(badge);
        if (badge)
        {
            string t = waiting > 99 ? "99+" : waiting.ToString();
            collectBadgeText.text = t;
            float w = Mathf.Max(24f, collectBadgeText.GetPreferredValues(t).x + 12f);
            collectBadge.sizeDelta = new Vector2(w, 24f);
        }
        collectButton.Tip.Body = waiting > 0
            ? $"Moves everything waiting in Butcher and Plant cold stores into farm stock: {meat} Fresh Cuts, {products} processed."
            : "Moves everything waiting in Butcher and Plant cold stores into farm stock.";
    }

    /// <summary>Units waiting in every Butcher / Processing Plant cold store.</summary>
    public static int WaitingInColdStores(out int meat, out int products)
    {
        meat = Butcher.TotalStoredMeat;
        products = 0;
        foreach (ProcessingPlant p in ProcessingPlant.All)
        {
            if (p == null) continue;
            products += p.StoredOf(ResourceType.Mince) + p.StoredOf(ResourceType.Fillet) + p.StoredOf(ResourceType.Sausage);
        }
        return meat + products;
    }

    /// <summary>Collect all (C): every Butcher and Plant cold store into stock. Returns the units collected.</summary>
    public static int CollectAll()
    {
        int total = 0;
        foreach (Butcher b in Butcher.ActiveButchers) if (b != null) total += b.Collect();
        foreach (ProcessingPlant p in ProcessingPlant.All) if (p != null) total += p.Collect();
        return total;
    }

    /// <summary>Units missing to fill every pen to its comfortable capacity (ignores pens still holding bodies to clear).</summary>
    public static int RestockNeed()
    {
        int need = 0;
        foreach (Pen p in Pen.All)
            if (p != null && !p.IsPreview) need += Mathf.Max(0, p.Capacity - p.Pigs.Count);
        return need;
    }

    private static readonly List<Pen> restockOrder = new List<Pen>();

    /// <summary>
    /// Restock all (N): buys units into every pen up to its comfortable capacity, emptiest pen first, at the current
    /// unit price (the ratchet bites through the price). Returns the units bought; <paramref name="fail"/> says why it stopped.
    /// </summary>
    public static int RestockAll(out int spent, out string fail)
    {
        spent = 0; fail = null;
        PenPanelUI logic = PenPanelUI.Instance;
        if (logic == null) { fail = "No pen logic in this scene."; return 0; }
        restockOrder.Clear();
        foreach (Pen p in Pen.All) if (p != null && !p.IsPreview && p.Capacity - p.Pigs.Count > 0) restockOrder.Add(p);
        restockOrder.Sort((a, b) => a.Density.CompareTo(b.Density));
        int total = 0;
        int price = logic.UnitPrice;
        foreach (Pen p in restockOrder)
        {
            int want = p.Capacity - p.Pigs.Count;
            int got = logic.TryBuyUnits(p, want, out string why);
            total += got;
            spent += got * price;
            if (why != null) { fail = why; break; }
        }
        restockOrder.Clear();
        return total;
    }

    private void OnRestockAll()
    {
        int n = RestockAll(out int spent, out string fail);
        lastRestockNeed = -1;
        RefreshRestock();
        string unit = InspectorNames.Unit(n != 1);
        if (n > 0) AlertFeedUI.Post($"Restocked {n} {unit} for {UITheme.Money(spent)}", UIStatus.Working, (Building)null, 6f, "restock");
        if (fail != null && restockButton != null) restockButton.Fail(fail);
    }

    private void RefreshRestock()
    {
        if (restockButton == null) return;
        if (collectButton != null)
        {
            RectTransform c = collectButton.Rect, r = restockButton.Rect;
            r.anchorMin = c.anchorMin; r.anchorMax = c.anchorMax; r.pivot = c.pivot;
            r.sizeDelta = c.sizeDelta;
            r.anchoredPosition = c.anchoredPosition + new Vector2(c.rect.width + spacing, 0f);
        }
        int need = RestockNeed();
        int price = PenPanelUI.Instance != null ? PenPanelUI.Instance.UnitPrice : 0;
        int sig = need * 10000 + price;
        if (sig == lastRestockNeed) return;
        lastRestockNeed = sig;
        restockButton.SetInteractable(need > 0, "Every pen is full.");
        string unit = InspectorNames.Unit(need != 1);
        restockButton.Tip.Body = need > 0
            ? $"Buys {need} {unit} to fill every pen to capacity, emptiest first: {UITheme.Money(need * price)} at {UITheme.Money(price)} each."
            : "Buys units to fill every pen to capacity, emptiest first.";
    }

    private void OnCollectAll()
    {
        int n = CollectAll();
        lastWaiting = -1;
        RefreshCollect();
        if (n > 0) AlertFeedUI.Post($"Collected {n} from cold stores into stock", UIStatus.Ready, (Building)null, 6f, "collect");
    }

    private void RefreshBeltHint()
    {
        if (beltHint == null || buildingSystem == null) return;
        bool on = buildingSystem.IsPlacingBelts && !InputGate.BlockingModalOpen;
        if (beltHint.gameObject.activeSelf != on) beltHint.gameObject.SetActive(on);
        if (!on) return;
        int money = Services.Resources != null ? Services.Resources.Get(ResourceType.Money) : 0;
        int cost = Mathf.Max(1, AutomationBalance.BeltCost);
        string title = $"Conveyor  ·  {UITheme.Money(cost)} / tile  ·  budget for {money / cost}";
        if (beltHintTitle.text != title) beltHintTitle.text = title;
    }

    // ------------------------------------------------------------------ building the UI

    private void BuildChrome()
    {
        RectTransform hud = UIRoot.Layer(UILayer.HUD);
        root = UITheme.Rect(hud, "BuildBar");
        UITheme.TopLeft(root, topLeftOffset.x, topLeftOffset.y, tileSize.x, 600f);
        group = root.gameObject.AddComponent<CanvasGroup>();
        var v = UITheme.VStack(root, spacing);
        v.childForceExpandWidth = false;
        UITheme.FitContent(root, false, true);
        UIRoot.Reserve(root);

        // belt drag hint card (right of the bar, next to the Belt tile; never takes clicks)
        var hintBg = UITheme.Panel(hud, "BeltToolHint", UIPanelStyle.Dark);
        hintBg.raycastTarget = false;
        beltHint = hintBg.rectTransform;
        UITheme.TopLeft(beltHint, topLeftOffset.x + tileSize.x + 12f, topLeftOffset.y + 4f * (tileSize.y + spacing), 380f, tileSize.y);
        var accent = UITheme.Box(beltHint, "Accent", UITheme.Info, 2);
        UITheme.Place(accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(6f, tileSize.y));
        accent.rectTransform.anchorMin = new Vector2(0f, 0f);
        accent.rectTransform.anchorMax = new Vector2(0f, 1f);
        accent.rectTransform.sizeDelta = new Vector2(6f, 0f);
        beltHintTitle = UITheme.Label(beltHint, "Conveyor", UITheme.SizeBody, UITheme.Text, true, TextAlignmentOptions.TopLeft, "Title");
        UITheme.TopLeft(beltHintTitle.rectTransform, 16f, 8f, 356f, 24f);
        beltHintBody = UITheme.Label(beltHint, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.TopLeft, "Body", true);
        UITheme.TopLeft(beltHintBody.rectTransform, 16f, 34f, 356f, 46f);
        beltHintBody.text = "Left-drag to lay a run (it runs the way you drag). R turns the tile.\n" +
                            "Points away from a building = OUT, into one = IN.  Esc / right-click: done.";
        beltHint.gameObject.SetActive(false);
    }

    /// <summary>Rebuilds all tiles from the current catalog.</summary>
    public void Rebuild()
    {
        if (root == null) return;
        foreach (Entry e in entries)
            if (e.Tile != null) Destroy(e.Tile.gameObject);
        entries.Clear();
        if (collectButton != null) { Destroy(collectButton.gameObject); collectButton = null; }
        if (restockButton != null) { Destroy(restockButton.gameObject); restockButton = null; }

        if (buildingSystem == null) return;
        IReadOnlyList<BuildingData> catalog = buildingSystem.Catalog;
        for (int i = 0; i < catalog.Count; i++)
            if (catalog[i] != null) entries.Add(CreateEntry(catalog[i], buildingSystem.GetHotkey(catalog[i])));

        // gap, then the batch action
        var spacer = UITheme.Rect(root, "Gap");
        UITheme.Layout(spacer, tileSize.x, 6f);
        collectButton = UITheme.Button(root, "Collect all", OnCollectAll, UIIcon.Check, null, UIButtonStyle.Secondary,
            new Vector2(tileSize.x, 56f), "Moves everything waiting in Butcher and Plant cold stores into farm stock.");
        collectButton.Hotkey = GameKeys.Name(GameKeys.Action.CollectAll);
        collectButton.Tip.Hotkey = collectButton.Hotkey;
        collectButton.Label.fontSize = UITheme.SizeSmall;
        collectButton.Label.textWrappingMode = TextWrappingModes.Normal;
        var hk = UITheme.HotkeyBadge(collectButton.Rect, collectButton.Hotkey);
        UITheme.Place(hk, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -4f), hk.sizeDelta);
        hk.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        if (collectButton.IconImage != null) collectButton.IconImage.gameObject.SetActive(false);
        var badgeImg = UITheme.Box(collectButton.Rect, "Waiting", UITheme.Ok, 12);
        collectBadge = badgeImg.rectTransform;
        UITheme.Place(collectBadge, new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-6f, -4f), new Vector2(24f, 24f));
        badgeImg.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        collectBadgeText = UITheme.Label(collectBadge, "", UITheme.SizeBadge, UITheme.BrandInk, true, TextAlignmentOptions.Center, "Count");
        UITheme.Stretch(collectBadgeText.rectTransform);
        collectBadge.gameObject.SetActive(false);
        lastWaiting = -1;

        // Restock all (N): the refill chore of an automated farm as one batch action.
        restockButton = UITheme.Button(root, "Restock all", OnRestockAll, UIIcon.Plus, null, UIButtonStyle.Secondary,
            new Vector2(tileSize.x, 56f), "Buys units to fill every pen to capacity, emptiest first.");
        restockButton.Hotkey = GameKeys.Name(GameKeys.Action.RestockAll);
        restockButton.Tip.Hotkey = restockButton.Hotkey + " (Shift+" + restockButton.Hotkey + ": feed)";
        restockButton.Label.fontSize = UITheme.SizeSmall;
        restockButton.Label.textWrappingMode = TextWrappingModes.Normal;
        var rhk = UITheme.HotkeyBadge(restockButton.Rect, restockButton.Hotkey);
        UITheme.Place(rhk, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -4f), rhk.sizeDelta);
        rhk.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        if (restockButton.IconImage != null) restockButton.IconImage.gameObject.SetActive(false);
        // Sits right of Collect all (the bar's column would run into the alert feed at y 698).
        var rle = restockButton.GetComponent<LayoutElement>();
        if (rle == null) rle = restockButton.gameObject.AddComponent<LayoutElement>();
        rle.ignoreLayout = true;
        lastRestockNeed = -1;

        root.gameObject.SetActive(entries.Count > 0 && isActiveAndEnabled);
        lastMoney = int.MinValue;
        RefreshStates();
        RefreshCollect();
        RefreshRestock();
    }

    private Entry CreateEntry(BuildingData data, int hotkey)
    {
        var e = new Entry { Data = data, Footprint = FootprintOf(data), Hotkey = hotkey, Icon = IconFor(data) };
        e.IsBelt = buildingSystem != null && buildingSystem.IsBeltData(data);
        string shortName = ShortName(data);
        e.Tile = UITheme.Tile(root, shortName, e.Icon, hotkey > 0 ? hotkey.ToString() : null, "", () => OnTileClicked(data), tileSize);
        e.Tile.SubLabel.richText = true;
        e.Tile.Tip.Title = string.IsNullOrWhiteSpace(data.Description) ? shortName : data.Description;
        e.Tile.Tip.Hotkey = hotkey > 0 ? hotkey.ToString() : null;
        return e;
    }

    private void OnTileClicked(BuildingData data)
    {
        if (buildingSystem == null || InputGate.BlockingModalOpen) return;
        // The feed store shop (legacy) closes when a build tool is picked instead of swallowing the click.
        if (FeedStoreUI.Current != null)
        {
            FeedStoreUI.Current.Dismiss();
            if (selection != null) selection.ClearSelection();
        }
        BuildingData before = buildingSystem.ActivePlacement;
        buildingSystem.BeginPlacement(data);
        // If the building system refused (it still blocks placement while time is frozen), say why at the tile.
        if (before != data && buildingSystem.ActivePlacement != data && GameSpeedUI.IsGamePaused)
        {
            foreach (Entry e in entries)
                if (e.Data == data && e.Tile != null) e.Tile.Fail("Placement waits while the farm is paused. Press Space to resume.");
        }
        RefreshStates();
    }

    private string TooltipFor(Entry e, int cost)
    {
        var sb = new StringBuilder();
        sb.Append(HintFor(e.Data)).Append('\n');
        sb.Append(e.IsBelt ? $"{UITheme.Money(cost)} per tile" : (cost > 0 ? UITheme.Money(cost) : "free"));
        if (!e.IsBelt) sb.Append("  ·  ").Append(e.Footprint).Append(" cells");
        string ports = PortsFor(e.Data);
        if (!string.IsNullOrEmpty(ports)) sb.Append("\n").Append(ports);
        sb.Append('\n');
        if (e.IsBelt) sb.Append("Click or press ").Append(e.Hotkey).Append(", then left-drag. R turns. Esc / right-click: done.");
        else sb.Append("Click or press ").Append(e.Hotkey).Append(". Shift = place several. Esc / right-click = cancel.");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ data helpers

    private static UIIcon IconFor(BuildingData data)
    {
        if (data == null || data.Model == null) return UIIcon.Info;
        GameObject m = data.Model.gameObject;
        if (m.GetComponentInChildren<Pen>(true) != null) return UIIcon.Pen;
        if (m.GetComponentInChildren<Butcher>(true) != null) return UIIcon.Butcher;
        if (m.GetComponentInChildren<ProcessingPlant>(true) != null) return UIIcon.Plant;
        if (m.GetComponentInChildren<FeedStore>(true) != null) return UIIcon.FeedStore;
        if (m.GetComponentInChildren<ConveyorBelt>(true) != null) return UIIcon.Belt;
        if (m.GetComponentInChildren<ShippingDock>(true) != null) return UIIcon.Dock;
        return UIIcon.Info;
    }

    private static string ShortName(BuildingData data)
    {
        string d = data != null ? data.Description : null;
        switch (IconFor(data))
        {
            case UIIcon.Plant: return "Plant";
            case UIIcon.FeedStore: return "Feed Store";
            case UIIcon.Belt: return "Conveyor";
            case UIIcon.Dock: return "Dock";
            case UIIcon.Butcher: return GameState.Act <= 1 ? "Butcher" : "Station";
            default: return string.IsNullOrWhiteSpace(d) ? "Building" : d;
        }
    }

    private static string PortsFor(BuildingData data)
    {
        switch (IconFor(data))
        {
            case UIIcon.Pen: return "Out: units (belt pointing away from the fence)";
            case UIIcon.Butcher: return "In: units  ·  Out: Fresh Cuts crates";
            case UIIcon.Plant: return "In: Fresh Cuts  ·  Out: product crates";
            case UIIcon.Dock: return "In: Fresh Cuts and products";
            case UIIcon.FeedStore: return "Feed is bought, not belted";
            default: return null;
        }
    }

    /// <summary>Footprint "WxH" in grid cells, read from the model's BuildingShapeUnit children.</summary>
    public static string FootprintOf(BuildingData data)
    {
        if (data == null || data.Model == null) return "?";
        BuildingShapeUnit[] units = data.Model.GetComponentsInChildren<BuildingShapeUnit>(true);
        if (units.Length == 0) return "1x1";
        Vector3 origin = data.Model.transform.position;
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (BuildingShapeUnit u in units)
        {
            Vector3 p = u.transform.position - origin;
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
        }
        int w = Mathf.RoundToInt((maxX - minX) / BuildingSystem.CellSize) + 1;
        int h = Mathf.RoundToInt((maxZ - minZ) / BuildingSystem.CellSize) + 1;
        return $"{w}x{h}";
    }

    private static string HintFor(BuildingData data)
    {
        if (data == null) return string.Empty;
        if (Hints.TryGetValue(data, out string custom) && !string.IsNullOrEmpty(custom)) return custom;
        switch (IconFor(data))
        {
            case UIIcon.Pen: return "Holds residents. Buy units, pick the feed, let them grow to market weight.";
            case UIIcon.Butcher: return "Turns ready units into Fresh Cuts.";
            case UIIcon.Plant: return "Turns Fresh Cuts into Mince, Premium Fillet or Sunny Sausages. Auto follows open orders.";
            case UIIcon.FeedStore: return "Sells feed sacks for your pens.";
            case UIIcon.Belt: return "Carries units and crates between buildings. Hands-free processing!";
            case UIIcon.Dock: return "Ships belted goods to open orders by itself; surplus sells at the spot price.";
            default: return data.Description;
        }
    }
}
