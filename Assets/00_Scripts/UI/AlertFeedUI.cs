using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Alert feed (ui-spec 7.5): the one place where "something needs you" shows up, left under the build bar.
///
///  * State alerts are polled at 2 Hz from the farm and live while they are true (pen out of feed, feed under 2 min,
///    pen over capacity, units ready with no route, Butcher cold store full, Plant starved for input, Plant full,
///    Dock full, belt blocked, accepted order nobody can produce, order under 30 s with stock short).
///  * Event alerts come from the game (order offered / missed / fulfilled, corporate notices, act memos (pinned until
///    clicked), failed purchases, inline errors, demolish results, plant retooling, dock shipments, pause released) and
///    fade after 20 s (missed orders 60 s). Everything is kept in the log (L, last 100 lines).
///  * Ordering: bad &gt; warn &gt; info, then newest first. Up to 4 rows; "+N more" in the header.
///  * Left-click a row = jump the camera to the source and select it. Right-click = dismiss (that click does nothing
///    else: it never also closes a panel). Rows with a one-click fix show a small button (e.g. "Sell" on a blocked
///    dock). "Clear" in the header dismisses everything. J jumps to the newest unread alert (again: the next older
///    one). L opens the log; Esc / L / x closes it.
///  * Layout comes from <see cref="HudLayout"/>: under the build bar while there is room above Marbles, fewer rows on
///    a short canvas (wide aspect, UI scale 125 %), and right of the build bar when not even two rows fit.
///
/// Other systems post through <see cref="Post(string, UIStatus, Building, float, string)"/>.
/// Builds into <see cref="UIRoot"/> (HUD layer); every colour, size and icon comes from <see cref="UITheme"/>.
/// </summary>
[DefaultExecutionOrder(60)]
public class AlertFeedUI : MonoBehaviour
{
    public static AlertFeedUI Instance { get; private set; }

    // ------------------------------------------------------------------ layout (ui-spec rect table)

    private const float FeedW = 360f;
    private const float HeaderH = 26f, RowH = 36f, RowGap = 4f;
    private const int MaxRows = 4;
    private const float EventTtl = 20f, MissedTtl = 60f;
    private const int LogCapacity = 100;
    private const float PollInterval = 0.5f;

    // ------------------------------------------------------------------ model

    public class Alert
    {
        public string Key;
        public string Text;
        public UIStatus Status;
        public Building Source;
        public Vector3? WorldPos;
        public Order Order;
        public float Created;    // unscaled
        public float Ttl;        // <= 0 = while the state holds / pinned
        public bool IsState;
        public bool Pinned;
        public bool Read;
        public int Count = 1;
        public bool Seen;        // state refresh bookkeeping
        public string FixLabel;  // one-click fix (row button), null = none
        public string FixTip;
        public Action Fix;
    }

    private struct LogLine { public float GameTime; public string Text; public UIStatus Status; }

    private readonly List<Alert> alerts = new List<Alert>();
    private readonly Dictionary<string, Alert> stateAlerts = new Dictionary<string, Alert>();
    private readonly List<LogLine> log = new List<LogLine>();
    private readonly List<Alert> sorted = new List<Alert>();
    private static readonly List<Alert> pendingPosts = new List<Alert>();

    // ------------------------------------------------------------------ UI

    private RectTransform root;
    private TextMeshProUGUI headerLabel;
    private UIButton logButton, clearButton;
    private RectTransform headerHit;
    private int visibleRows = MaxRows;
    private Vector2 laidOutFor;
    private readonly List<Row> rows = new List<Row>();
    private RectTransform logPanel;
    private TextMeshProUGUI logText;
    private ScrollRect logScroll;
    private bool dirty = true;
    private float pollT, ageT;
    private Alert jumpCursor;

    private class Row
    {
        public RectTransform Rt;
        public Image Bg;
        public Image Icon;
        public TextMeshProUGUI Text;
        public TextMeshProUGUI Age;
        public UIButton FixButton;
        public UITooltip Tip;
        public Alert Alert;
        public string ShownText;
        public int ShownAge = -1;
    }

    // ------------------------------------------------------------------ hooks

    private OrderManager orders;
    private BuildingSelection selection;
    private ResourceManager resources;
    private readonly Dictionary<ProcessingPlant, float> plantIdleSince = new Dictionary<ProcessingPlant, float>();
    private readonly Dictionary<Pen, float> penReadySince = new Dictionary<Pen, float>();
    private readonly Dictionary<Pen, float> penEmptySince = new Dictionary<Pen, float>();
    private static FieldInfo feedIntervalField;
    private static bool feedIntervalLooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        pendingPosts.Clear();
        feedIntervalField = null;
        feedIntervalLooked = false;
    }

    // ------------------------------------------------------------------ public API

    /// <summary>
    /// Posts an event alert. <paramref name="key"/> merges repeats from the same source ("Pen 2 - 3 units ready").
    /// <paramref name="ttl"/> &lt;= 0 pins the alert until it is clicked or dismissed.
    /// </summary>
    public static void Post(string text, UIStatus status, Building source = null, float ttl = EventTtl, string key = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var a = new Alert
        {
            Key = key, Text = text, Status = status, Source = source, Created = Time.unscaledTime,
            Ttl = ttl, Pinned = ttl <= 0f,
            WorldPos = source != null ? source.transform.position : (Vector3?)null
        };
        if (Instance != null) Instance.AddEvent(a);
        else if (pendingPosts.Count < 20) pendingPosts.Add(a);
    }

    /// <summary>Posts an event alert that jumps to a world point when clicked.</summary>
    public static void Post(string text, UIStatus status, Vector3 worldPos, float ttl = EventTtl, string key = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var a = new Alert { Key = key, Text = text, Status = status, WorldPos = worldPos, Created = Time.unscaledTime, Ttl = ttl, Pinned = ttl <= 0f };
        if (Instance != null) Instance.AddEvent(a);
        else if (pendingPosts.Count < 20) pendingPosts.Add(a);
    }

    /// <summary>Number of alerts not yet clicked / jumped to.</summary>
    public int UnreadCount { get { int n = 0; foreach (var a in alerts) if (!a.Read) n++; return n; } }

    /// <summary>All live alerts (state and event), highest priority first.</summary>
    public IReadOnlyList<Alert> Alerts => sorted;

    public bool LogOpen => logPanel != null && logPanel.gameObject.activeSelf;

    /// <summary>Screen rect of the feed (for overlap checks / reserved areas).</summary>
    public RectTransform Root => root;

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        Build();
        foreach (var a in pendingPosts) AddEvent(a);
        pendingPosts.Clear();
    }

    private void OnEnable()
    {
        UITheme.InlineErrorRaised += OnInlineError;
        GameEvents.ActChanged += OnActChanged;
        AutomationEvents.ProductionChoiceChanged += OnProductionChoice;
        AutomationEvents.ItemShipped += OnItemShipped;
        AutomationEvents.AutoShipEnabled += OnAutoShipEnabled;
        ActManager.ReviewAnnounced += OnReviewAnnounced;
    }

    private void OnDisable()
    {
        UITheme.InlineErrorRaised -= OnInlineError;
        GameEvents.ActChanged -= OnActChanged;
        AutomationEvents.ProductionChoiceChanged -= OnProductionChoice;
        AutomationEvents.ItemShipped -= OnItemShipped;
        AutomationEvents.AutoShipEnabled -= OnAutoShipEnabled;
        ActManager.ReviewAnnounced -= OnReviewAnnounced;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        UnhookOrders();
        if (selection != null) { selection.BuildingDemolished -= OnDemolished; selection.DemolishRefused -= OnDemolishRefused; }
        if (resources != null) resources.SpendFailed -= OnSpendFailed;
        if (inspectorEvent != null && inspectorHandler != null)
        {
            try { inspectorEvent.RemoveEventHandler(null, inspectorHandler); } catch (Exception) { }
        }
        UIBack.Remove(this);
        if (root != null) Destroy(root.gameObject);
        if (logPanel != null) Destroy(logPanel.gameObject);
    }

    private void Update()
    {
        HookSources();
        float dt = Time.unscaledDeltaTime;

        pollT -= dt;
        if (pollT <= 0f)
        {
            pollT = PollInterval;
            try { PollStates(); }
            catch (Exception e) { Debug.LogException(e, this); }
            Expire();
            dirty = true;
        }

        ageT -= dt;
        if (ageT <= 0f) { ageT = 1f; RefreshAges(); }

        HandleKeys();
        Vector2 canvas = HudLayout.CanvasSize;
        if ((canvas - laidOutFor).sqrMagnitude > 0.5f) { laidOutFor = canvas; dirty = true; LayoutLog(); }
        if (dirty) { dirty = false; Render(); }
    }

    // ------------------------------------------------------------------ sources

    private void HookSources()
    {
        if (orders == null && OrderManager.Instance != null)
        {
            orders = OrderManager.Instance;
            orders.Notice += OnNotice;
            orders.OrderArrived += OnOrderArrived;
        }
        if (selection == null)
        {
            selection = FindAnyObjectByType<BuildingSelection>();
            if (selection != null) { selection.BuildingDemolished += OnDemolished; selection.DemolishRefused += OnDemolishRefused; }
        }
        if (resources == null && Services.Resources is ResourceManager rm)
        {
            resources = rm;
            resources.SpendFailed += OnSpendFailed;
        }
        if (!inspectorHooked) HookInspector();
    }

    // The inspector (another package) reports action results through a static event; bound by reflection so this
    // file never depends on its exact shape.
    private bool inspectorHooked;
    private EventInfo inspectorEvent;
    private Delegate inspectorHandler;

    private void HookInspector()
    {
        inspectorHooked = true;
        try
        {
            Type t = typeof(AlertFeedUI).Assembly.GetType("InspectorUI");
            EventInfo ev = t != null ? t.GetEvent("ActionLogged", BindingFlags.Public | BindingFlags.Static) : null;
            if (ev == null || ev.EventHandlerType != typeof(Action<string, bool>)) return;
            inspectorHandler = new Action<string, bool>(OnInspectorAction);
            ev.AddEventHandler(null, inspectorHandler);
            inspectorEvent = ev;
        }
        catch (Exception e) { Debug.LogWarning("AlertFeedUI: could not hook the inspector log: " + e.Message, this); }
    }

    private void OnInspectorAction(string msg, bool bad)
    {
        if (string.IsNullOrEmpty(msg)) return;
        AddEvent(new Alert { Text = msg, Status = bad ? UIStatus.Blocked : UIStatus.Working, Created = Time.unscaledTime, Ttl = bad ? EventTtl : 10f, Key = "msg:" + msg });
    }

    private void UnhookOrders()
    {
        if (orders == null) return;
        orders.Notice -= OnNotice;
        orders.OrderArrived -= OnOrderArrived;
        orders = null;
    }

    private void OnNotice(string msg, bool bad)
    {
        if (string.IsNullOrEmpty(msg)) return;
        UIStatus s = !bad ? (msg.StartsWith("Order fulfilled", StringComparison.Ordinal) ? UIStatus.Ready : UIStatus.Automated)
                   : msg.StartsWith("Contract breach", StringComparison.Ordinal) ? UIStatus.Missed : UIStatus.Blocked;
        if (s == UIStatus.Automated) s = UIStatus.Working; // plain info
        AddEvent(new Alert { Text = msg, Status = s, Created = Time.unscaledTime, Ttl = s == UIStatus.Missed ? MissedTtl : EventTtl, Key = "notice:" + msg });
    }

    private void OnOrderArrived(Order o)
    {
        if (o == null) return;
        string text = $"New order: {o.Amount} x {Order.ProductName(o.Product)} for {UITheme.Money(o.Reward)}";
        AddEvent(new Alert { Text = text, Status = UIStatus.Working, Order = o, Created = Time.unscaledTime, Ttl = EventTtl, Key = "offer:" + o.Id });
    }

    private void OnSpendFailed(ResourceType type, int missing)
    {
        string text = type == ResourceType.Money
            ? $"Not enough budget: need {UITheme.Money(missing)} more"
            : $"Not enough {ResourceName(type)}: need {missing} more";
        AddEvent(new Alert { Text = text, Status = UIStatus.Blocked, Created = Time.unscaledTime, Ttl = EventTtl, Key = "spend:" + type });
    }

    private void OnInlineError(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return;
        AddEvent(new Alert { Text = msg, Status = UIStatus.Blocked, Created = Time.unscaledTime, Ttl = EventTtl, Key = "msg:" + msg });
    }

    private void OnDemolished(Building b, int refund)
    {
        string name = b != null ? b.Description : "Building";
        AddEvent(new Alert { Text = $"Demolished {name}: {UITheme.MoneyDelta(refund)} refund", Status = UIStatus.Working, Created = Time.unscaledTime, Ttl = EventTtl });
    }

    private void OnDemolishRefused(Building b, string reason)
    {
        AddEvent(new Alert
        {
            Text = string.IsNullOrEmpty(reason) ? "Cannot demolish that right now." : reason,
            Status = UIStatus.Blocked, Source = b, WorldPos = b != null ? b.transform.position : (Vector3?)null,
            Created = Time.unscaledTime, Ttl = EventTtl, Key = "demolish:" + reason
        });
    }

    private void OnActChanged(int act)
    {
        if (act < 2 || act > 3) return;
        ActManager am = ActManager.Instance;
        string name = am != null && !string.IsNullOrEmpty(am.CurrentActName) ? am.CurrentActName : "Q" + act;
        string text = $"{name} targets: x{GameState.TargetMultiplier.ToString("0.0#", CultureInfo.InvariantCulture)} volume. Corporate is watching.";
        AddEvent(new Alert { Text = text, Status = UIStatus.Blocked, Created = Time.unscaledTime, Ttl = 0f, Pinned = true, Key = "act:" + act });
    }

    private void OnReviewAnnounced(int nextAct, float multiplier, float secondsLeft, string memo)
    {
        ActManager am = ActManager.Instance;
        string name = am != null && !string.IsNullOrEmpty(am.NextActName) ? am.NextActName : "Q" + nextAct;
        string cur = GameState.TargetMultiplier.ToString("0.0#", CultureInfo.InvariantCulture);
        string next = multiplier.ToString("0.0#", CultureInfo.InvariantCulture);
        string text = $"Review in {UITheme.Duration(secondsLeft)}: {name} order volume x{cur} -> x{next}" + (nextAct == 2 ? ", Mince / Sausage / Fillet orders start" : "");
        AddEvent(new Alert { Text = text, Status = UIStatus.Blocked, Created = Time.unscaledTime, Ttl = secondsLeft + 5f, Key = "announce:" + nextAct });
    }

    private void OnProductionChoice(ProcessingPlant plant, PlantProduct choice)
    {
        if (plant == null) return;
        string what = choice == PlantProduct.Auto ? "Auto (follow open orders)" : Order.ProductName(ProcessingPlant.ProductFor(choice));
        Building b = plant.GetComponentInParent<Building>();
        AddEvent(new Alert
        {
            Text = $"{PlantLabel(plant)} set to {what}", Status = UIStatus.Working, Source = b,
            WorldPos = b != null ? b.transform.position : (Vector3?)null, Created = Time.unscaledTime, Ttl = EventTtl,
            Key = "retool:" + plant.GetInstanceID()
        });
    }

    private void OnItemShipped(ResourceType product, int units, int money, bool toOrder)
    {
        if (units <= 0) return;
        string text = toOrder
            ? (money > 0 ? $"Dock shipped {units} {Order.ProductName(product)}: order complete {UITheme.MoneyDelta(money)}"
                         : $"Dock shipped {units} {Order.ProductName(product)} to an order")
            : $"Dock sold {units} surplus {Order.ProductName(product)} {UITheme.MoneyDelta(money)}";
        ShippingDock dock = ShippingDock.All.Count > 0 ? ShippingDock.All[0] : null;
        Building b = dock != null ? dock.GetComponentInParent<Building>() : null;
        // Merge the stream of small shipments into one row per kind.
        AddEvent(new Alert
        {
            Text = text, Status = toOrder ? UIStatus.Automated : UIStatus.Working, Source = b,
            WorldPos = b != null ? b.transform.position : (Vector3?)null, Created = Time.unscaledTime, Ttl = EventTtl,
            Key = "ship:" + product + ":" + toOrder
        });
    }

    private void OnAutoShipEnabled(Pen pen)
    {
        if (pen == null) return;
        Building b = pen.OwnerBuilding;
        AddEvent(new Alert
        {
            Text = $"{PenLabel(pen)}: auto-ship on. {(GameState.Act <= 1 ? "Hands-free processing!" : "Units dispatch automatically.")}",
            Status = UIStatus.Automated, Source = b, WorldPos = b != null ? b.transform.position : (Vector3?)null,
            Created = Time.unscaledTime, Ttl = EventTtl, Key = "autoship:" + pen.GetInstanceID()
        });
    }

    private void AddEvent(Alert a)
    {
        if (a == null || string.IsNullOrEmpty(a.Text)) return;
        if (!string.IsNullOrEmpty(a.Key))
        {
            for (int i = 0; i < alerts.Count; i++)
            {
                Alert old = alerts[i];
                if (old.IsState || old.Key != a.Key) continue;
                // the same line from two channels in the same moment (inline error + inspector log) counts once
                bool repeat = a.Created - old.Created >= 1f;
                if (repeat) old.Count++;
                old.Text = a.Text;
                old.Status = a.Status;
                old.Created = a.Created;
                old.Read = false;
                if (a.Source != null) { old.Source = a.Source; old.WorldPos = a.WorldPos; }
                if (repeat) AppendLog(a.Text, a.Status);
                dirty = true;
                return;
            }
        }
        alerts.Add(a);
        AppendLog(a.Text, a.Status);
        dirty = true;
    }

    // ------------------------------------------------------------------ state polling (2 Hz)

    private void PollStates()
    {
        foreach (var kv in stateAlerts) kv.Value.Seen = false;
        IResources res = Services.Resources;
        float now = Time.unscaledTime;

        // ---- feed: stock and minutes left over all pens
        var burnPerMin = new Dictionary<FeedType, float>();
        foreach (Pen p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            float perMin = PenBurnPerMinute(p);
            burnPerMin.TryGetValue(p.Feed, out float cur);
            burnPerMin[p.Feed] = cur + perMin;
        }
        if (res != null)
        {
            foreach (var kv in burnPerMin)
            {
                if (kv.Value <= 0f) continue;
                int stock = res.Get(ResourceManager.FeedResource(kv.Key));
                float minutes = stock / kv.Value;
                if (stock > 0 && minutes < 2f)
                {
                    Building store = FeedStore.Primary != null ? FeedStore.Primary.GetComponentInParent<Building>() : null;
                    SetState("feedlow:" + kv.Key, $"{FeedName(kv.Key)} runs out in {UITheme.Duration(minutes * 60f)}", UIStatus.Blocked, store);
                }
            }
        }

        // ---- end of Act 1 without a plant: processed orders arrive next act (newbie trap, balance round 1)
        ActManager actMgr = ActManager.Instance;
        if (GameState.Act == 1 && actMgr != null && actMgr.ActTimeLeft > 0f && actMgr.ActTimeLeft <= 90f && !ProcessingPlant.AnyExists)
        {
            GameBootstrap gb = FindAnyObjectByType<GameBootstrap>();
            int cost = gb != null && gb.PlantData != null ? gb.PlantData.CurrentCost : 250;
            int cash = res != null ? res.Get(ResourceType.Money) : 0;
            SetState("needplant", $"Next quarter brings Mince, Sausage and Fillet orders: build a Processing Plant (3) - {UITheme.Money(cost)}, you have {UITheme.Money(cash)}",
                cash >= cost ? UIStatus.Blocked : UIStatus.Starving, null);
        }

        // ---- pens
        foreach (Pen p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            Building b = p.OwnerBuilding;
            string label = PenLabel(p);
            int alive = p.AliveCount;
            if (alive > 0 && res != null && res.Get(ResourceManager.FeedResource(p.Feed)) <= 0)
                SetState("starve:" + p.GetInstanceID(), $"{label} - out of {FeedName(p.Feed)}", UIStatus.Starving, b);
            if (p.IsOvercrowded)
                SetState("crowd:" + p.GetInstanceID(), $"{label} - over capacity ({alive}/{p.Capacity})", UIStatus.OverCapacity, b);

            // Empty pen (often emptied by auto-ship): restock is the player's job.
            if (alive == 0 && p.PendingDisposal == 0)
            {
                if (!penEmptySince.ContainsKey(p)) penEmptySince[p] = now;
                if (now - penEmptySince[p] >= 4f)
                {
                    SetState("empty:" + p.GetInstanceID(), $"{label} - empty - N restocks all pens", UIStatus.Idle, b);
                }
            }
            else penEmptySince.Remove(p);

            int ready = p.ReadyCount;
            if (ready > 0 && !p.AutoShip)
            {
                if (!penReadySince.ContainsKey(p)) penReadySince[p] = now;
                if (now - penReadySince[p] >= 20f)
                    SetState("ready:" + p.GetInstanceID(), $"{label} - {ready} {(ready == 1 ? Word(1) : Word(2))} ready", UIStatus.Ready, b);
            }
            else penReadySince.Remove(p);
        }

        // ---- butchers
        var butchers = Butcher.ActiveButchers;
        for (int i = 0; i < butchers.Count; i++)
        {
            Butcher bu = butchers[i];
            if (bu == null) continue;
            if (bu.IsStorageFull)
                SetState("bfull:" + bu.GetInstanceID(), $"{ButcherLabel(i)} - cold store full, line halted", UIStatus.Blocked, bu.GetComponentInParent<Building>());
        }

        // ---- plants
        var plants = ProcessingPlant.All;
        for (int i = 0; i < plants.Count; i++)
        {
            ProcessingPlant pl = plants[i];
            if (pl == null) continue;
            Building b = pl.GetComponentInParent<Building>();
            if (pl.IsFull)
                SetState("pfull:" + pl.GetInstanceID(), $"{PlantLabel(i)} - cold store full", UIStatus.Blocked, b);
            bool starved = pl.LineOn && pl.State == ProcessingPlant.PlantState.AwaitingInput && !pl.AutoIdleNoDemand;
            if (starved)
            {
                if (!plantIdleSince.ContainsKey(pl)) plantIdleSince[pl] = now;
                if (now - plantIdleSince[pl] >= 20f)
                    SetState("pidle:" + pl.GetInstanceID(), $"{PlantLabel(i)} - waiting for Fresh Cuts", UIStatus.Idle, b);
            }
            else plantIdleSince.Remove(pl);
        }

        // ---- docks
        // Only a dock that actually refuses crates (bay full of held surplus, Sell surplus off) is a problem; a full bay
        // still takes everything an open order needs. One-click fix: sell the surplus and keep selling it.
        var docks = ShippingDock.All;
        for (int i = 0; i < docks.Count; i++)
        {
            ShippingDock d = docks[i];
            if (d == null || !d.IsBlocking) continue;
            var a = SetState("dfull:" + d.GetInstanceID(), $"{DockLabel(i)} - bay full of held surplus, belts backing up", UIStatus.Blocked, d.GetComponentInParent<Building>());
            ShippingDock captured = d;
            a.FixLabel = "Sell";
            a.FixTip = "Turns Sell surplus on and sells every unit no open order wants at the spot price now.";
            a.Fix = () =>
            {
                if (captured == null) return;
                captured.SellSurplus = true;
                captured.SellSurplusNow();
            };
        }

        // ---- belts: back-pressure (a busy Butcher / Plant, a queue) is normal operation and never alerts. Only a
        //      tile jammed for a while for a reason that does not clear by itself does; one alert for the first one.
        //      Jams a building alert already explains (cold store full, Plant full, dock bay full) stay quiet here.
        int jammed = 0;
        ConveyorBelt firstJam = null;
        foreach (ConveyorBelt belt in ConveyorNetwork.Belts)
        {
            if (belt == null || !belt.IsJammed || JamCoveredElsewhere(belt)) continue;
            jammed++;
            if (firstJam == null) firstJam = belt;
        }
        if (firstJam != null)
            SetState("belt", "Conveyor jammed: " + firstJam.JamReason + (jammed > 1 ? $" (+{jammed - 1} more)" : ""),
                UIStatus.Blocked, firstJam.Building, firstJam.transform.position);

        // ---- orders
        if (orders != null)
        {
            foreach (Order o in orders.Orders)
            {
                if (o == null || o.State != OrderState.Accepted || o.Remaining <= 0) continue;
                if (o.Product != ResourceType.Meat && !CanBeProduced(o.Product))
                {
                    ProcessingPlant pl = plants.Count > 0 ? plants[0] : null;
                    string text = pl == null
                        ? $"No plant: {Order.ProductName(o.Product)} order cannot be made. Build a Processing Plant (3)"
                        : $"No plant makes {Order.ProductName(o.Product)} - set a plant to it or to Auto";
                    var a = SetState("noprod:" + o.Id, text, UIStatus.Blocked, pl != null ? pl.GetComponentInParent<Building>() : null);
                    a.Order = o;
                    ProcessingPlant fixPlant = pl != null && pl.LineOn ? pl : null;
                    a.FixLabel = fixPlant != null ? "Auto" : null;
                    a.FixTip = "Sets " + PlantLabel(fixPlant) + " to Auto: it follows the open orders.";
                    a.Fix = fixPlant == null ? (Action)null : () => { if (fixPlant != null) fixPlant.Choice = PlantProduct.Auto; };
                }
                int stock = orders.Stock(o.Product);
                if (o.TimeLeft < 30f && stock < o.Remaining)
                {
                    var a = SetState("urgent:" + o.Id, $"Order due in {UITheme.Duration(o.TimeLeft)}: {Order.ProductName(o.Product)} {stock}/{o.Remaining}", UIStatus.Missed, null);
                    a.Order = o;
                }
            }
        }

        // drop states that no longer hold
        var gone = new List<string>();
        foreach (var kv in stateAlerts) if (!kv.Value.Seen) gone.Add(kv.Key);
        foreach (string k in gone) { alerts.Remove(stateAlerts[k]); stateAlerts.Remove(k); }
    }

    private static bool JamCoveredElsewhere(ConveyorBelt belt)
    {
        if (belt.BlockCause != BeltBlock.Refused) return false;
        Building t = belt.BlockTarget;
        if (t == null) return false;
        Butcher bu = t.GetComponentInChildren<Butcher>();
        if (bu != null && bu.IsStorageFull) return true;
        ProcessingPlant pl = t.GetComponentInChildren<ProcessingPlant>();
        if (pl != null && pl.IsFull) return true;
        ShippingDock d = t.GetComponentInChildren<ShippingDock>();
        return d != null && d.IsBlocking;
    }

    private Alert SetState(string key, string text, UIStatus status, Building source, Vector3? pos = null)
    {
        if (!stateAlerts.TryGetValue(key, out Alert a))
        {
            a = new Alert { Key = key, IsState = true, Created = Time.unscaledTime, Status = status, Text = text };
            stateAlerts[key] = a;
            alerts.Add(a);
            AppendLog(text, status);
        }
        a.Seen = true;
        a.Text = text;
        a.Status = status;
        a.Source = source;
        a.WorldPos = pos ?? (source != null ? source.transform.position : (Vector3?)null);
        return a;
    }

    private static bool CanBeProduced(ResourceType product)
    {
        foreach (ProcessingPlant p in ProcessingPlant.All)
        {
            if (p == null || !p.LineOn) continue;
            if (p.Choice == PlantProduct.Auto || p.Product == product) return true;
        }
        return false;
    }

    /// <summary>Feed units one pen eats per game minute (alive x rations per feeding / feeding interval).</summary>
    public static float PenBurnPerMinute(Pen p)
    {
        if (p == null) return 0f;
        var sim = p.GetComponent<PenSimulation>();
        if (sim == null) return p.AliveCount * 60f / 15f;
        return sim.RationsNeededPerFeeding * 60f / FeedingInterval(sim);
    }

    private static float FeedingInterval(PenSimulation sim)
    {
        if (!feedIntervalLooked)
        {
            feedIntervalLooked = true;
            feedIntervalField = typeof(PenSimulation).GetField("feedingInterval", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        }
        if (feedIntervalField != null && sim != null)
        {
            try { return Mathf.Max(1f, (float)feedIntervalField.GetValue(sim)); } catch (Exception) { }
        }
        return 15f;
    }

    private void Expire()
    {
        float now = Time.unscaledTime;
        for (int i = alerts.Count - 1; i >= 0; i--)
        {
            Alert a = alerts[i];
            if (a.IsState || a.Pinned || a.Ttl <= 0f) continue;
            if (now - a.Created >= a.Ttl) alerts.RemoveAt(i);
        }
    }

    // ------------------------------------------------------------------ naming (same numbers everywhere)

    public static string PenLabel(Pen p)
    {
        if (p == null) return "Pen";
        var c = p.GetComponent<PenCrises>();
        return c != null ? c.PenLabel : "Pen";
    }

    private static string ButcherLabel(int index) => (GameState.Act <= 1 ? "Butcher " : "Processing Station ") + (index + 1);
    private static string PlantLabel(int index) => "Plant " + (index + 1);
    private static string DockLabel(int index) => "Dock " + (index + 1);

    public static string PlantLabel(ProcessingPlant plant)
    {
        var all = ProcessingPlant.All;
        for (int i = 0; i < all.Count; i++) if (all[i] == plant) return PlantLabel(i);
        return "Plant";
    }

    private static string Word(int n) => GameState.Act <= 1 ? (n == 1 ? "resident" : "residents") : (n == 1 ? "unit" : "units");

    public static string FeedName(FeedType f) =>
        f == FeedType.Cheap ? "Filler Mix" : f == FeedType.GrowMax ? "GrowMax™" : "Harvest Blend";

    private static string ResourceName(ResourceType t)
    {
        switch (t)
        {
            case ResourceType.FeedCheap: return FeedName(FeedType.Cheap);
            case ResourceType.FeedStandard: return FeedName(FeedType.Standard);
            case ResourceType.FeedGrowMax: return FeedName(FeedType.GrowMax);
            case ResourceType.Money: return "budget";
            default: return Order.ProductName(t);
        }
    }

    private static int Severity(UIStatus s)
    {
        Color c = UITheme.StatusColor(s);
        if (c == UITheme.Bad) return 2;
        if (c == UITheme.Warn) return 1;
        return 0;
    }

    // ------------------------------------------------------------------ log

    private void AppendLog(string text, UIStatus status)
    {
        float t = ActManager.Instance != null ? ActManager.Instance.ElapsedSeconds : Time.time;
        log.Add(new LogLine { GameTime = t, Text = text, Status = status });
        if (log.Count > LogCapacity) log.RemoveAt(0);
        if (LogOpen) RefreshLog();
    }

    private void RefreshLog()
    {
        if (logText == null) return;
        var sb = new StringBuilder();
        for (int i = log.Count - 1; i >= 0; i--)
        {
            LogLine l = log[i];
            string hex = ColorUtility.ToHtmlStringRGB(UITheme.StatusColor(l.Status));
            sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(UITheme.TextDim)).Append('>')
              .Append(UITheme.Duration(l.GameTime)).Append("</color>  ")
              .Append("<color=#").Append(hex).Append('>').Append(UITheme.Glyph(UITheme.StatusIcon(l.Status))).Append("</color>  ")
              .Append(l.Text).Append('\n');
        }
        if (log.Count == 0) sb.Append("Nothing logged yet.");
        logText.text = sb.ToString();
    }

    public void ToggleLog()
    {
        if (logPanel == null) return;
        bool open = !logPanel.gameObject.activeSelf;
        logPanel.gameObject.SetActive(open);
        if (open)
        {
            RefreshLog();
            if (logScroll != null) logScroll.verticalNormalizedPosition = 1f;
            UIBack.Push(this, () => { if (!LogOpen) return false; CloseLog(); return true; });
        }
        else UIBack.Remove(this);
        if (logButton != null) logButton.SetSelected(open);
    }

    public void CloseLog()
    {
        if (logPanel == null) return;
        logPanel.gameObject.SetActive(false);
        UIBack.Remove(this);
        if (logButton != null) logButton.SetSelected(false);
    }

    // ------------------------------------------------------------------ interaction

    private void HandleKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (InputGate.HotkeysBlocked || TextFieldFocused()) return;
        if (kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed) return;

        if (kb[GameKeys.AlertLog].wasPressedThisFrame) ToggleLog();
        if (kb[GameKeys.JumpAlert].wasPressedThisFrame) JumpNext();
        // Esc / right-tap close the log through the central UIBack stack (UIRoot.HandleBackInput): one press = one layer.
        // Fallback only for scenes without the router.
        if (LogOpen && !UIRoot.HandleBackInput && !UIBack.ConsumedThisFrame && kb.escapeKey.wasPressedThisFrame) CloseLog();
    }

    /// <summary>J: newest unread alert first, then older ones on repeat.</summary>
    public void JumpNext()
    {
        if (sorted.Count == 0) return;
        Alert target = null;
        // newest unread with a target
        float best = float.MinValue;
        foreach (Alert a in alerts)
        {
            if (a.Read || !HasTarget(a)) continue;
            if (a.Created > best) { best = a.Created; target = a; }
        }
        if (target == null)
        {
            // everything read: walk from the cursor to the next older one
            var byAge = new List<Alert>(alerts);
            byAge.RemoveAll(a => !HasTarget(a));
            if (byAge.Count == 0) return;
            byAge.Sort((x, y) => y.Created.CompareTo(x.Created));
            int i = jumpCursor != null ? byAge.IndexOf(jumpCursor) : -1;
            target = byAge[(i + 1) % byAge.Count];
        }
        jumpCursor = target;
        Activate(target);
    }

    private static bool HasTarget(Alert a) => a != null && (a.Source != null || a.WorldPos.HasValue || a.Order != null);

    private void Activate(Alert a)
    {
        if (a == null) return;
        a.Read = true;
        if (a.Pinned) alerts.Remove(a);
        dirty = true;

        if (a.Order != null && a.Source == null && !a.WorldPos.HasValue)
        {
            OrderUI.Highlight(a.Order);
            return;
        }
        Vector3? pos = a.Source != null ? a.Source.transform.position : a.WorldPos;
        if (pos.HasValue && CameraRig.Instance != null)
            CameraRig.Instance.JumpToScreen(pos.Value, new Vector2(778f, 540f), 0.35f);
        if (a.Source != null && selection != null && !InputGate.BlockingModalOpen) selection.Select(a.Source);
        if (a.Order != null) OrderUI.Highlight(a.Order);
    }

    private void Dismiss(Alert a)
    {
        if (a == null) return;
        // A dismissed state alert stays quiet until its state clears and comes back.
        if (a.IsState) mutedStates.Add(a.Key);
        else alerts.Remove(a);
        dirty = true;
    }

    private readonly HashSet<string> mutedStates = new HashSet<string>();

    private void ApplyFix(Alert a)
    {
        if (a == null || a.Fix == null) return;
        try { a.Fix(); }
        catch (Exception e) { Debug.LogException(e, this); }
        a.Read = true;
        AppendLog("Fixed: " + a.Text, UIStatus.Working);
        pollT = 0f; // re-check the state at once
        dirty = true;
    }

    private void DismissAll()
    {
        for (int i = alerts.Count - 1; i >= 0; i--)
        {
            if (alerts[i].IsState) mutedStates.Add(alerts[i].Key);
            else alerts.RemoveAt(i);
        }
        dirty = true;
    }

    private static bool TextFieldFocused()
    {
        var es = EventSystem.current;
        var go = es != null ? es.currentSelectedGameObject : null;
        if (go == null) return false;
        var f = go.GetComponent<TMP_InputField>();
        return f != null && f.isFocused;
    }

    // ------------------------------------------------------------------ rendering

    private void Render()
    {
        // muted states: show again only after they cleared once
        var muteDone = new List<string>();
        foreach (string k in mutedStates) if (!stateAlerts.ContainsKey(k)) muteDone.Add(k);
        foreach (string k in muteDone) mutedStates.Remove(k);

        sorted.Clear();
        foreach (Alert a in alerts)
        {
            if (a.IsState && mutedStates.Contains(a.Key)) continue;
            sorted.Add(a);
        }
        sorted.Sort((x, y) =>
        {
            int s = Severity(y.Status).CompareTo(Severity(x.Status));
            if (s != 0) return s;
            if (x.Pinned != y.Pinned) return x.Pinned ? -1 : 1;
            return y.Created.CompareTo(x.Created);
        });

        ApplyLayout();

        int unread = 0;
        foreach (Alert a in sorted) if (!a.Read) unread++;
        int more = Mathf.Max(0, sorted.Count - visibleRows);
        string head = unread > 0 ? $"Alerts  <color=#{ColorUtility.ToHtmlStringRGB(UITheme.Brand)}>{unread}</color>" : "Alerts";
        if (more > 0) head += $"  <color=#{ColorUtility.ToHtmlStringRGB(UITheme.TextDim)}><size=90%>+{more} more</size></color>";
        if (headerLabel.text != head) headerLabel.text = head;
        clearButton.SetInteractable(sorted.Count > 0, "No alerts to clear.");

        for (int i = 0; i < rows.Count; i++)
        {
            Row r = rows[i];
            Alert a = i < sorted.Count && i < visibleRows ? sorted[i] : null;
            r.Alert = a;
            bool on = a != null;
            if (r.Rt.gameObject.activeSelf != on) r.Rt.gameObject.SetActive(on);
            if (!on) continue;
            Color c = UITheme.StatusColor(a.Status);
            r.Icon.sprite = UITheme.IconSprite(UITheme.StatusIcon(a.Status));
            r.Icon.color = c;
            string text = a.Count > 1 && !a.IsState ? a.Text + "  x" + a.Count : a.Text;
            if (!a.Read) text = "<b>" + text + "</b>";
            if (r.ShownText != text) { r.ShownText = text; r.Text.text = text; }
            r.Text.color = a.Read ? UITheme.TextDim : UITheme.Text;
            r.Bg.color = Color.Lerp(UITheme.BgRow, c, a.Read ? 0.06f : 0.16f);
            bool fix = a.Fix != null && !string.IsNullOrEmpty(a.FixLabel);
            if (r.FixButton.gameObject.activeSelf != fix) r.FixButton.gameObject.SetActive(fix);
            if (r.Age.gameObject.activeSelf == fix) r.Age.gameObject.SetActive(!fix);
            r.Text.rectTransform.offsetMax = new Vector2(fix ? -80f : -46f, 0f);
            if (fix)
            {
                r.FixButton.SetText(a.FixLabel);
                r.FixButton.Tip.Title = a.FixLabel;
                r.FixButton.Tip.Body = a.FixTip ?? "";
            }
            r.Tip.Title = a.Text;
            r.Tip.Body = (HasTarget(a) ? "Click: jump there and select it. " : "") + (fix ? "Button: " + a.FixLabel + ". " : "") + "Right-click: dismiss.";
            r.ShownAge = -1;
        }
        RefreshAges();

        // the feed's own background only covers the rows in use (no empty box over the farm)
        int shown = Mathf.Min(visibleRows, sorted.Count);
        float h = HeaderH + shown * (RowH + RowGap) + (shown > 0 ? 4f : 0f);
        root.sizeDelta = new Vector2(root.sizeDelta.x, h);
    }

    /// <summary>Places the feed in its <see cref="HudLayout"/> slot and sizes the rows to it.</summary>
    private void ApplyLayout()
    {
        HudLayout.FeedSlot slot = HudLayout.Feed(FeedW, MaxRows, HeaderH + 4f, RowH + RowGap);
        visibleRows = Mathf.Clamp(slot.Rows, 1, MaxRows);
        UITheme.TopLeft(root, slot.X, slot.Y, slot.W, root.sizeDelta.y > 0f ? root.sizeDelta.y : HeaderH);
        if (headerLabel != null)
            UITheme.TopLeft(headerLabel.rectTransform, 10f, 0f, Mathf.Max(60f, slot.W - 10f - 168f), HeaderH);
        if (headerHit != null)
            UITheme.TopLeft(headerHit, 0f, 0f, Mathf.Max(60f, slot.W - 168f), HeaderH);
        foreach (Row r in rows) r.Rt.sizeDelta = new Vector2(slot.W - 8f, RowH);
    }

    /// <summary>The log sits right of the build bar; on a short canvas it shrinks / moves up so it stays on screen.</summary>
    private void LayoutLog()
    {
        if (logPanel == null) return;
        float hCanvas = HudLayout.CanvasSize.y;
        float y = 240f, h = Mathf.Min(640f, hCanvas - y - HudLayout.Margin);
        if (h < 360f)
        {
            y = Mathf.Max(HudLayout.PanelTop, hCanvas - HudLayout.Margin - 360f);
            h = Mathf.Max(200f, hCanvas - y - HudLayout.Margin);
        }
        UITheme.TopLeft(logPanel, 232f, y, 432f, h);
    }

    private void RefreshAges()
    {
        float now = Time.unscaledTime;
        foreach (Row r in rows)
        {
            if (r.Alert == null || !r.Rt.gameObject.activeSelf) continue;
            int age = Mathf.FloorToInt(now - r.Alert.Created);
            if (age == r.ShownAge) continue;
            r.ShownAge = age;
            r.Age.text = r.Alert.Pinned ? "memo" : age < 60 ? age + "s" : (age / 60) + "m";
        }
    }

    // ------------------------------------------------------------------ build

    private void Build()
    {
        RectTransform layer = UIRoot.Layer(UILayer.HUD);
        var bg = UITheme.Panel(layer, "AlertFeed", UIPanelStyle.Dark);
        bg.raycastTarget = false; // only the rows and the header button take clicks: the farm stays clickable around them
        root = bg.rectTransform;
        UITheme.TopLeft(root, HudLayout.Margin, HudLayout.FeedTopUnderBar, FeedW, HeaderH);
        UIRoot.Reserve(root);

        // Header hover area (tooltip only): a right-click here does nothing, so a mis-aimed row dismiss never clears
        // everything. "Clear" is an explicit left-click button.
        headerHit = UITheme.Rect(root, "HeaderHit");
        UITheme.TopLeft(headerHit, 0f, 0f, FeedW - 168f, HeaderH);
        var hit = headerHit.gameObject.AddComponent<Image>();
        hit.color = Color.clear;
        hit.raycastTarget = true;
        UITheme.Tooltip(headerHit.gameObject, "Alerts", "Things that need you, worst first. Click a row to jump there, right-click a row to dismiss it. Clear dismisses all.", GameKeys.Name(GameKeys.Action.JumpAlert));

        headerLabel = UITheme.Label(root, "Alerts", UITheme.SizeSmall, UITheme.Text, true, TextAlignmentOptions.MidlineLeft, "Header");
        UITheme.TopLeft(headerLabel.rectTransform, 10f, 0f, FeedW - 10f - 168f, HeaderH);
        headerLabel.richText = true;
        headerLabel.raycastTarget = false;
        headerLabel.textWrappingMode = TextWrappingModes.NoWrap;
        headerLabel.overflowMode = TextOverflowModes.Truncate;

        clearButton = UITheme.Button(root, "Clear", DismissAll, UIIcon.None, null, UIButtonStyle.Ghost, new Vector2(64f, HeaderH),
            "Dismisses every alert. Problems that are still there come back once they clear and return.");
        UITheme.Place(clearButton.Rect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-104f, 0f), new Vector2(64f, HeaderH));

        logButton = UITheme.Button(root, "Log", ToggleLog, UIIcon.None, GameKeys.Name(GameKeys.Action.AlertLog), UIButtonStyle.Ghost, new Vector2(96f, HeaderH),
            "Alert log: the last 100 alerts with time stamps.");
        UITheme.Place(logButton.Rect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-4f, 0f), new Vector2(96f, HeaderH));

        for (int i = 0; i < MaxRows; i++) rows.Add(BuildRow(i));
        BuildLog();
        Render();
    }

    private Row BuildRow(int index)
    {
        var r = new Row();
        r.Bg = UITheme.Box(root, "Alert" + (index + 1), UITheme.BgRow, UITheme.RadiusSmall, true);
        r.Rt = r.Bg.rectTransform;
        UITheme.TopLeft(r.Rt, 4f, HeaderH + index * (RowH + RowGap), FeedW - 8f, RowH);

        r.Icon = UITheme.Icon(r.Rt, UIIcon.Info, UITheme.IconInline);
        UITheme.Place(r.Icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(24f, 24f));

        r.Text = UITheme.Label(r.Rt, "", UITheme.SizeSmall, UITheme.Text, false, TextAlignmentOptions.MidlineLeft, "Text");
        var tr = r.Text.rectTransform;
        tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
        tr.offsetMin = new Vector2(40f, 0f); tr.offsetMax = new Vector2(-46f, 0f);
        r.Text.richText = true;

        r.Age = UITheme.Label(r.Rt, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.MidlineRight, "Age");
        UITheme.Place(r.Age.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(40f, RowH));

        Row captured = r;
        // One-click fix (e.g. "Sell" on a blocked dock): its own button, so the row click still means "jump there".
        r.FixButton = UITheme.Button(r.Rt, "Fix", () => ApplyFix(captured.Alert), UIIcon.None, null, UIButtonStyle.Secondary, new Vector2(68f, 32f), "");
        UITheme.Place(r.FixButton.Rect, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(68f, 32f));
        r.FixButton.Label.fontSize = UITheme.SizeSmall;
        r.FixButton.gameObject.SetActive(false);

        var click = r.Rt.gameObject.AddComponent<RowClick>();
        click.Left = () => Activate(captured.Alert);
        click.Right = () => Dismiss(captured.Alert);
        click.Enter = () => { if (captured.Alert != null) captured.Bg.color = Color.Lerp(UITheme.BgRowHover, UITheme.StatusColor(captured.Alert.Status), 0.2f); };
        click.Exit = () => dirty = true;
        r.Tip = UITheme.Tooltip(r.Rt.gameObject, "", "");
        r.Rt.gameObject.SetActive(false);
        return r;
    }

    private void BuildLog()
    {
        RectTransform layer = UIRoot.Layer(UILayer.Panels);
        var bg = UITheme.Panel(layer, "AlertLog", UIPanelStyle.Dark);
        logPanel = bg.rectTransform;
        // Right of the build bar and its Collect / Restock row, so the log never covers build tiles or batch buttons.
        UITheme.TopLeft(logPanel, 232f, 240f, 432f, 640f); // ends at x 664: never under the next-step / memo note (x 680+)
        LayoutLog();
        var header = UITheme.Header(logPanel, "Alert log", "Last " + LogCapacity + " alerts, newest first", UIIcon.Info, CloseLog);
        var scroll = UITheme.ScrollArea(logPanel, out RectTransform content);
        logScroll = scroll;
        UITheme.Stretch((RectTransform)scroll.transform, 12f, UITheme.HeaderHeight + 4f, 12f, 12f);
        logText = UITheme.Label(content, "", UITheme.SizeSmall, UITheme.Text, false, TextAlignmentOptions.TopLeft, "Lines", true);
        logText.richText = true;
        logText.overflowMode = TextOverflowModes.Overflow;
        var fit = logText.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        UIRoot.Reserve(logPanel);
        logPanel.gameObject.SetActive(false);
    }

    /// <summary>
    /// Left = act, right = dismiss. The right press is claimed on pointer-down so the central back router does not
    /// also close a panel on release, and the dismiss runs once, on release, only on the row it was pressed on.
    /// </summary>
    private class RowClick : MonoBehaviour, IPointerClickHandler, IPointerDownHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public Action Left, Right, Enter, Exit;
        private int handledFrame = -1;
        public void OnPointerDown(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Right && Right != null) UIBack.ClaimRightTap();
        }
        public void OnPointerClick(PointerEventData e)
        {
            if (handledFrame == Time.frameCount) return; // one click = one action
            handledFrame = Time.frameCount;
            if (e.button == PointerEventData.InputButton.Left) Left?.Invoke();
            else if (e.button == PointerEventData.InputButton.Right)
            {
                UIBack.ConsumeThisFrame();
                Right?.Invoke();
            }
        }
        public void OnPointerEnter(PointerEventData e) => Enter?.Invoke();
        public void OnPointerExit(PointerEventData e) => Exit?.Invoke();
    }
}

/// <summary>
/// Safe HUD zones on the real canvas (reference pixels, y down from the top). The CanvasScaler matches 1920x1080 at
/// 0.5, so a 16:9 window is always 1080 high, but a wide window (21:9) or the 110-125 % UI scale gives a shorter canvas
/// (down to ~750). The left column then cannot hold build bar + alert feed + Marbles at fixed positions; this class
/// decides who moves so nothing overlaps from 1280x720 to 2560x1440 and at 16:10 / 4:3:
///  * Marbles stays bottom-left; it moves right of the Collect / Restock row when its top would reach the build bar.
///  * The alert feed sits under the build bar with as many rows as fit above Marbles (max 4); when fewer than two fit,
///    it moves right of the build bar under the status bar (narrowed so it never reaches the top-centre note).
///  * Below 1600 px canvas width the next-step / memo notes narrow to 440 (ui-spec 2).
/// </summary>
public static class HudLayout
{
    public const float Margin = 16f;
    /// <summary>Top of the panels under the status bar (build bar, note, orders).</summary>
    public const float PanelTop = 80f;
    /// <summary>Spec slot of the alert feed under the build bar.</summary>
    public const float FeedTopUnderBar = 698f;
    /// <summary>Bottom of the left column (6 build tiles + Collect all / Restock all).</summary>
    public const float LeftColumnBottom = 690f;
    /// <summary>Right edge of the build bar tiles, and of the Collect / Restock row next to it.</summary>
    public const float BuildBarRight = 112f, LeftColumnRight = 214f;
    /// <summary>Marbles block: portrait 112 + bubble 400, max 168 high.</summary>
    public const float MarblesHeight = 168f, MarblesWidth = 520f;
    public const float Gap = 8f;
    public const float NoteWide = 560f, NoteNarrow = 440f;
    private const float MinFeedWidth = 280f;

    /// <summary>Size of the HUD layer in reference pixels (falls back to 1920x1080 before the canvas exists).</summary>
    public static Vector2 CanvasSize
    {
        get
        {
            RectTransform l = UIRoot.Instance != null ? UIRoot.Layer(UILayer.HUD) : null;
            Vector2 s = l != null ? l.rect.size : Vector2.zero;
            return s.x > 1f && s.y > 1f ? s : UIRoot.ReferenceResolution;
        }
    }

    /// <summary>Top of the Marbles block, measured from the canvas top.</summary>
    public static float MarblesTop => CanvasSize.y - Margin - MarblesHeight;

    /// <summary>Left edge of Marbles: 16, or right of the Collect / Restock row when the canvas is too short.</summary>
    public static float MarblesX => MarblesTop >= LeftColumnBottom + Gap ? Margin : LeftColumnRight + Margin;

    /// <summary>Width of the top-centre notes (tutorial, memo, greeting) for this canvas.</summary>
    public static float NoteWidth(float preferred) => CanvasSize.x < 1600f ? Mathf.Min(preferred, NoteNarrow) : preferred;

    public struct FeedSlot
    {
        public float X, Y, W;
        public int Rows;
        public bool UnderBuildBar;
    }

    /// <summary>The alert feed's slot: position, width and how many rows fit.</summary>
    public static FeedSlot Feed(float width, int maxRows, float headerHeight, float rowPitch)
    {
        Vector2 c = CanvasSize;
        float bottom = MarblesTop - Gap; // Marbles always spans the feed's x range, wherever either sits
        int under = Mathf.FloorToInt((bottom - FeedTopUnderBar - headerHeight) / rowPitch);

        float rx = BuildBarRight + Margin;
        float noteLeft = c.x * 0.5f - NoteWidth(NoteWide) * 0.5f;
        float rw = Mathf.Min(width, noteLeft - Gap - rx);
        int right = Mathf.FloorToInt((bottom - PanelTop - headerHeight) / rowPitch);

        if (under >= Mathf.Min(2, maxRows))
            return new FeedSlot { X = Margin, Y = FeedTopUnderBar, W = width, Rows = Mathf.Min(maxRows, under), UnderBuildBar = true };
        if (rw >= MinFeedWidth || under < 1)
            return new FeedSlot { X = rx, Y = PanelTop, W = Mathf.Max(MinFeedWidth, rw), Rows = Mathf.Clamp(right, 1, maxRows) };
        return new FeedSlot { X = Margin, Y = FeedTopUnderBar, W = width, Rows = 1, UnderBuildBar = true };
    }
}
