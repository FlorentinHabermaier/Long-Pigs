using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Headless play-tester. Active only when the player is started with <c>-longpigsAutoplay</c>
/// (or <see cref="ForceEnable"/> is set from code before the scene loads).
///
/// Plays the real game through the public gameplay APIs as a competent "cruel" manager:
/// accepts feasible orders (declines what it cannot make while declines last), keeps the pens over-stocked
/// (~120%) on GrowMax, buys feed before it runs dry, sends market-ready units (and light ones when a Meat
/// order is about to lapse), collects Butcher and Processing Plant output, builds a Processing Plant and later
/// extra pens, retools the plant to what the open orders need, delivers, and answers every crisis memo
/// (cover-up for fights and plague, cull for disease).
///
/// Automation: switches on Auto-ship for every pen with an output belt (the starter belt), lays a belt from the
/// Butcher into the Processing Plant, sets the plant to Auto (follow open orders), builds a Shipping Dock and belts
/// the plant's output into it (surplus sells at spot). Manual collect / send only fills the gaps automation leaves.
///
/// Runs with Time.timeScale = <c>-timescale N</c> (default 10). Every error / exception is logged as one
/// <c>LONGPIGS_ERROR {json}</c> line. At the end screen (or after 25 game minutes) it logs one
/// <c>LONGPIGS_SUMMARY {json}</c> line and quits the application.
/// </summary>
[DefaultExecutionOrder(500)]
public class AutoPlayBot : MonoBehaviour
{
    // ------------------------------------------------------------------ activation

    public const string ArgEnable = "-longpigsAutoplay";
    public const string ArgTimeScale = "-timescale";
    public const float DefaultTimeScale = 10f;
    public const float MaxGameSeconds = 25f * 60f;

    /// <summary>Set before the Game scene loads to run the bot without the command line flag (editor tests).</summary>
    public static bool ForceEnable;

    /// <summary>True when the bot is active in this run.</summary>
    public static bool Enabled { get; private set; }

    public static AutoPlayBot Instance { get; private set; }

    private static float targetTimeScale = DefaultTimeScale;
    private static int exceptionCount, errorCount;
    private static bool logHooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        if (logHooked) Application.logMessageReceived -= OnLog;
        logHooked = false;
        Enabled = false;
        Instance = null;
        exceptionCount = errorCount = 0;
        targetTimeScale = DefaultTimeScale;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void EarlyInit()
    {
        string[] args = SafeArgs();
        bool flag = ForceEnable;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], ArgEnable, StringComparison.OrdinalIgnoreCase)) flag = true;
            if (string.Equals(args[i], ArgTimeScale, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float ts) && ts > 0f)
                targetTimeScale = Mathf.Clamp(ts, 0.1f, 100f);
        }
        if (!flag) return;

        Enabled = true;
        // Hook the log before the bootstrap runs, so errors while building the scene are counted too.
        Application.logMessageReceived += OnLog;
        logHooked = true;
        Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
        Application.runInBackground = true;   // a batch run never has focus
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 120;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!Enabled || Instance != null) return;
        if (FindAnyObjectByType<BuildingSystem>() == null) return;   // not the Game scene
        var go = new GameObject("[AutoPlayBot]");
        DontDestroyOnLoad(go);
        go.AddComponent<AutoPlayBot>();
    }

    private static string[] SafeArgs()
    {
        try { return Environment.GetCommandLineArgs() ?? Array.Empty<string>(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    // ------------------------------------------------------------------ error log

    [Serializable]
    private struct ErrorLine
    {
        public string type;
        public string message;
        public string stack;
        public float gameTime;
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
        if (condition != null && condition.StartsWith("LONGPIGS_", StringComparison.Ordinal)) return;
        if (type == LogType.Exception) exceptionCount++;
        else errorCount++;

        var line = new ErrorLine
        {
            type = type.ToString(),
            message = Truncate(condition, 600),
            stack = Truncate(stackTrace, 900),
            gameTime = Instance != null ? Instance.GameSeconds : Time.timeSinceLevelLoad,
        };
        // A plain Log line: never re-enters this handler as an error.
        Debug.Log("LONGPIGS_ERROR " + JsonUtility.ToJson(line));
    }

    private static string Truncate(string s, int max) =>
        string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s.Substring(0, max) + "...");

    // ------------------------------------------------------------------ summary

    [Serializable]
    private struct MoneySample
    {
        public int t;       // game seconds
        public int money;
        public int act;
        public int units;   // living units on site
    }

    [Serializable]
    private class Summary
    {
        public string ending = "running";   // promoted / terminated / timeout / quit
        public int actReached;
        public float gameSeconds;
        public float realSeconds;
        public float timeScale;
        public int managerNumber;

        public int ordersOffered, ordersAccepted, ordersDeclined, ordersMet, ordersMissed;
        public int deaths, processed, coveredUp;
        public int crises, crisisFights, crisisDiseases, crisisPlagues, crisisOther;
        public int unitsBought, unitsSent, feedSacksBought, buildingsPlaced, plantsBuilt, pensBuilt;
        public int beltTilesPlaced, docksBuilt, autoShipPens, unitsAutoShipped, dockShipments, dockUnitsToOrders, spotUnitsSold, spotMoney;
        public int finalMoney, peakMoney, minMoney;
        public int exceptions, errors;
        public List<MoneySample> money = new List<MoneySample>();
        public List<string> crisisChoices = new List<string>();
    }

    private readonly Summary summary = new Summary();

    // ------------------------------------------------------------------ tunables (cruel, competent)

    private const float ThinkInterval = 0.25f;       // game seconds between decisions
    private const float SampleInterval = 30f;        // game seconds between money samples
    private const float StockingTarget = 1.2f;       // 120% of recommended capacity
    private const int FeedingsToKeep = 8;            // feed stock buffer, in feedings (15 s each)
    private const int PigCashReserve = 40;           // money kept back when buying units
    private const float LightSendSecondsLeft = 45f;  // send 60 kg+ units when a Meat order is this close to lapsing

    // ------------------------------------------------------------------ runtime

    private float realStart;
    private float nextThink;
    private float nextSample;
    private bool ending;
    private float endingAt = -1f;
    private bool summaryWritten;
    private bool subscribed;
    private BuildingSystem buildingSystem;
    private readonly HashSet<Order> seenOrders = new HashSet<Order>();

    private float GameSeconds
    {
        get
        {
            ActManager am = ActManager.Instance;
            return am != null ? am.ElapsedSeconds : Time.timeSinceLevelLoad;
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        realStart = Time.realtimeSinceStartup;
        summary.timeScale = targetTimeScale;
        summary.minMoney = int.MaxValue;
        Debug.Log($"LONGPIGS_BOT started (timeScale {targetTimeScale.ToString(CultureInfo.InvariantCulture)})");
    }

    private void OnEnable() => Subscribe();

    private void OnDisable() => Unsubscribe();

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void OnApplicationQuit()
    {
        if (!summaryWritten) WriteSummary(ending ? summary.ending : "quit");
    }

    private void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        GameEvents.PigDied += OnPigDied;
        GameEvents.PigProcessed += OnPigProcessed;
        GameEvents.CoveredUp += OnCoveredUp;
        GameEvents.CrisisStarted += OnCrisisStarted;
        GameEvents.OrderCompleted += OnOrderCompleted;
        GameEvents.OrderMissed += OnOrderMissed;
        GameEvents.ActChanged += OnActChanged;
        GameEvents.GameOver += OnGameOver;
        GameEvents.Promoted += OnPromoted;
        AutomationEvents.UnitAutoShipped += OnUnitAutoShipped;
        AutomationEvents.ItemShipped += OnItemShipped;
    }

    private void OnUnitAutoShipped(Pen pen, LongPigData pig) => summary.unitsAutoShipped++;

    private void OnItemShipped(ResourceType product, int units, int money, bool toOrder)
    {
        summary.dockShipments++;
        if (toOrder) summary.dockUnitsToOrders += units;
        else { summary.spotUnitsSold += units; summary.spotMoney += money; }
    }

    private void Unsubscribe()
    {
        if (!subscribed) return;
        subscribed = false;
        GameEvents.PigDied -= OnPigDied;
        GameEvents.PigProcessed -= OnPigProcessed;
        GameEvents.CoveredUp -= OnCoveredUp;
        GameEvents.CrisisStarted -= OnCrisisStarted;
        GameEvents.OrderCompleted -= OnOrderCompleted;
        GameEvents.OrderMissed -= OnOrderMissed;
        GameEvents.ActChanged -= OnActChanged;
        GameEvents.GameOver -= OnGameOver;
        GameEvents.Promoted -= OnPromoted;
        AutomationEvents.UnitAutoShipped -= OnUnitAutoShipped;
        AutomationEvents.ItemShipped -= OnItemShipped;
    }

    private void OnPigDied(LongPigData _) => summary.deaths++;
    private void OnPigProcessed(LongPigData _) => summary.processed++;
    private void OnCoveredUp() => summary.coveredUp++;
    private void OnOrderCompleted() => summary.ordersMet++;
    private void OnOrderMissed() => summary.ordersMissed++;

    private void OnActChanged(int act)
    {
        if (act >= 1 && act <= 3) summary.actReached = Mathf.Max(summary.actReached, act);
        SampleMoney();
    }

    private void OnCrisisStarted(CrisisInfo info)
    {
        summary.crises++;
        if (PenCrises.OpenCrisis == info)
        {
            switch (PenCrises.OpenCrisisKind)
            {
                case PenCrises.Kind.Fight: summary.crisisFights++; break;
                case PenCrises.Kind.Disease: summary.crisisDiseases++; break;
                default: summary.crisisPlagues++; break;
            }
        }
        else summary.crisisOther++;
    }

    private void OnGameOver(RunSummary s) => BeginEnding("terminated", s);
    private void OnPromoted(RunSummary s) => BeginEnding("promoted", s);

    private void BeginEnding(string how, RunSummary s)
    {
        if (ending) return;
        ending = true;
        endingAt = Time.realtimeSinceStartup;
        summary.ending = how;
        summary.managerNumber = s.ManagerNumber;
        Debug.Log($"LONGPIGS_BOT ending: {how} at {GameSeconds:0}s game time");
    }

    // ------------------------------------------------------------------ main loop

    private void Update()
    {
        if (summaryWritten) return;

        // Timescale through PauseService: while a modal holds the pause this only sets the resume speed, so the bot
        // never fights the crisis memo's or the end screen's pause (and never writes timeScale itself).
        bool endShowing = EndScreenUI.Instance != null && EndScreenUI.Instance.IsShowing;
        if (!ending && (!Mathf.Approximately(PauseService.ResumeScale, targetTimeScale) ||
                        (!PauseService.IsPaused && Time.timeScale > 0f && !Mathf.Approximately(Time.timeScale, targetTimeScale))))
            PauseService.SetSpeed(targetTimeScale);

        try
        {
            if (!subscribed) Subscribe();
            AnswerCrisis();
        }
        catch (Exception e) { Debug.LogException(e, this); }

        // End: wait for the end screen (or a short grace period), then report and quit.
        if (ending)
        {
            float since = Time.realtimeSinceStartup - endingAt;
            if (endShowing && since > 1.5f || since > 6f) Finish(summary.ending);
            return;
        }

        if (GameSeconds >= MaxGameSeconds) { Finish("timeout"); return; }
        float realLimit = MaxGameSeconds / Mathf.Max(0.1f, targetTimeScale) * 3f + 300f;
        if (Time.realtimeSinceStartup - realStart > realLimit) { Finish("timeout_realtime"); return; }

        if (Time.timeScale <= 0f) return;   // paused by a modal: only the crisis answer runs
        if (Time.time < nextThink) return;
        nextThink = Time.time + ThinkInterval;

        try { Think(); }
        catch (Exception e) { Debug.LogException(e, this); }

        if (GameSeconds >= nextSample)
        {
            nextSample = GameSeconds + SampleInterval;
            SampleMoney();
        }
    }

    private void Think()
    {
        CollectOutput();
        HandleOrders();
        ManageAutomation();
        ManagePlants();
        ManagePens();
        BuyFeed();
        BuyUnits();
        SendUnits();
        Expand();
        HandleOrders();   // deliver what was just collected
    }

    // ------------------------------------------------------------------ crises

    private void AnswerCrisis()
    {
        if (!CrisisUI.IsOpen || !CrisisUI.CanChoose) return;
        CrisisInfo info = CrisisUI.Current;
        if (info == null) return;

        int count = info.Options != null ? info.Options.Length : 0;
        int choice = count > 0 ? count - 1 : 0;   // last option = quality assurance (cover-up)
        string kind = "other";
        if (info == PenCrises.OpenCrisis)
        {
            int def = PenCrises.OpenCrisisDefaultOption;
            if (def >= 0 && def < count) choice = def;
            switch (PenCrises.OpenCrisisKind)
            {
                case PenCrises.Kind.Fight: kind = "fight"; break;                        // free cover-up
                case PenCrises.Kind.Disease: kind = "disease"; choice = 0; break;          // cull the sick: stops the spread, costs nothing
                default: kind = "plague"; break;                                           // cover-up: cheaper than the whole herd
            }
        }
        if (CrisisUI.TryChoose(choice))
            summary.crisisChoices.Add($"{kind}:{choice}");
    }

    // ------------------------------------------------------------------ collect / deliver

    private void CollectOutput()
    {
        // Belted outputs leave by themselves; collect by hand only where no belt carries the goods away, or when the
        // cold store backs up (belt jammed).
        IReadOnlyList<Butcher> butchers = Butcher.ActiveButchers;
        for (int i = 0; i < butchers.Count; i++)
        {
            Butcher b = butchers[i];
            if (b == null || b.StoredMeat <= 0) continue;
            if (!b.HasOutputBelt || b.IsStorageFull) b.Collect();
        }

        IReadOnlyList<ProcessingPlant> plants = ProcessingPlant.All;
        for (int i = 0; i < plants.Count; i++)
        {
            ProcessingPlant p = plants[i];
            if (p == null || !p.HasOutput) continue;
            if (!p.HasOutputBelt || p.StoredBatches >= 3) p.Collect();
        }
    }

    private void HandleOrders()
    {
        OrderManager om = OrderManager.Instance;
        if (om == null) return;
        IReadOnlyList<Order> orders = om.Orders;

        // Offers.
        for (int i = 0; i < orders.Count; i++)
        {
            Order o = orders[i];
            if (o == null) continue;
            if (seenOrders.Add(o)) summary.ordersOffered++;
            if (o.State != OrderState.Offered) continue;

            if (CanMake(o.Product, o.Remaining))
            {
                if (om.Accept(o)) summary.ordersAccepted++;
            }
            else if (om.DeclineAllowed(o))
            {
                if (om.Decline(o)) summary.ordersDeclined++;
            }
            // Otherwise the decline window simply ends and the order is ours (rule 3).
        }

        // Deliveries: most urgent first.
        var accepted = new List<Order>();
        for (int i = 0; i < orders.Count; i++)
            if (orders[i] != null && orders[i].State == OrderState.Accepted) accepted.Add(orders[i]);
        accepted.Sort((a, b) => a.TimeLeft.CompareTo(b.TimeLeft));
        foreach (Order o in accepted)
            if (om.Deliverable(o) > 0) om.TryDeliver(o);
    }

    /// <summary>Whether an order for this product is realistic with what the farm has (or can build now).</summary>
    private bool CanMake(ResourceType product, int amount)
    {
        if (product == ResourceType.Meat) return true;
        if (ProcessingPlant.AnyExists) return true;
        GameBootstrap gb = GameBootstrap.Instance;
        int plantCost = gb != null && gb.PlantData != null ? gb.PlantData.CurrentCost : EconomyBalance.PlantCost;
        return Money >= plantCost;
    }

    // ------------------------------------------------------------------ processing plants

    private void ManagePlants()
    {
        IReadOnlyList<ProcessingPlant> plants = ProcessingPlant.All;
        if (plants.Count == 0) return;

        OrderManager om = OrderManager.Instance;
        ResourceType best = ResourceType.Mince;
        int bestNeed = 0;
        bool anyProcessedOffer = false;
        if (om != null)
        {
            foreach (ResourceType p in new[] { ResourceType.Mince, ResourceType.Sausage, ResourceType.Fillet })
            {
                int need = 0;
                foreach (Order o in om.Orders)
                {
                    if (o == null || o.Product != p) continue;
                    if (o.State == OrderState.Accepted) need += o.Remaining;
                    else if (o.State == OrderState.Offered) anyProcessedOffer = true;
                }
                need -= om.Stock(p);
                if (need > bestNeed) { bestNeed = need; best = p; }
            }
        }

        for (int i = 0; i < plants.Count; i++)
        {
            ProcessingPlant plant = plants[i];
            if (plant == null) continue;
            // Auto follows the open orders by itself (and passes Fresh Cuts through to stock for Meat orders);
            // `best` is only used to decide whether the line should run at all.
            if (plant.Choice != PlantProduct.Auto) plant.Choice = PlantProduct.Auto;
            // A belted line must keep running or its input belt jams back into the Butcher; the dock sells surplus.
            plant.LineOn = plant.HasInputBelt || bestNeed > 0 || (anyProcessedOffer && SpareMeat() > 2);
        }
        _ = best;
    }

    private int SpareMeat()
    {
        OrderManager om = OrderManager.Instance;
        int stock = Services.Resources != null ? Services.Resources.Get(ResourceType.Meat) : 0;
        return stock - (om != null ? om.ReservedMeat : 0);
    }

    // ------------------------------------------------------------------ pens, feed, units

    private static IEnumerable<Pen> LivePens()
    {
        IReadOnlyList<Pen> all = Pen.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null && !all[i].IsPreview && all[i].isActiveAndEnabled) yield return all[i];
    }

    private static int Money => Services.Resources != null ? Services.Resources.Get(ResourceType.Money) : 0;

    private static int FeedStock(FeedType f) =>
        Services.Resources != null ? Services.Resources.Get(PenSimulation.ToResource(f)) : 0;

    private int RationsPerFeeding()
    {
        int sum = 0;
        foreach (Pen pen in LivePens())
        {
            var sim = pen.GetComponent<PenSimulation>();
            sum += sim != null ? sim.RationsNeededPerFeeding : pen.AliveCount;
        }
        return sum;
    }

    private void ManagePens()
    {
        int rations = Mathf.Max(1, RationsPerFeeding());
        FeedType feed = FeedStock(FeedType.GrowMax) >= rations ? FeedType.GrowMax
                      : FeedStock(FeedType.Standard) >= rations ? FeedType.Standard
                      : FeedStock(FeedType.Cheap) >= rations ? FeedType.Cheap
                      : FeedType.GrowMax;
        foreach (Pen pen in LivePens())
            if (pen.Feed != feed) pen.Feed = feed;
    }

    private void BuyFeed()
    {
        FeedStore store = FeedStore.Primary;
        if (store == null) return;
        int rations = RationsPerFeeding();
        if (rations <= 0) return;
        int want = rations * FeedingsToKeep;

        // GrowMax first; when money is short keep the herd from starving with the cheapest that is affordable.
        if (TopUp(store, FeedType.GrowMax, want, keepBack: 0)) return;
        int total = FeedStock(FeedType.GrowMax) + FeedStock(FeedType.Standard) + FeedStock(FeedType.Cheap);
        if (total >= rations * 2) return;
        if (TopUp(store, FeedType.Standard, rations * 3, keepBack: 0)) return;
        TopUp(store, FeedType.Cheap, rations * 3, keepBack: 0);
    }

    /// <summary>Buys sacks of one feed until the stock reaches <paramref name="want"/>. True when enough is in stock.</summary>
    private bool TopUp(FeedStore store, FeedType type, int want, int keepBack)
    {
        int stock = FeedStock(type);
        if (stock >= want) return true;
        int idx = store.IndexOf(type);
        if (idx < 0) return false;
        int price = store.GetSackPrice(idx);
        FeedStore.FeedOffer offer = store.GetOffer(idx);
        int sackSize = offer != null ? Mathf.Max(1, offer.sackSize) : 10;
        int sacks = Mathf.CeilToInt((want - stock) / (float)sackSize);
        int affordable = price > 0 ? (Money - keepBack) / price : sacks;
        sacks = Mathf.Min(sacks, affordable);
        if (sacks <= 0) return false;
        FeedStore.PurchaseResult r = store.TryBuy(type, sacks);
        if (r.Status == FeedStore.PurchaseStatus.Bought || r.Status == FeedStore.PurchaseStatus.PartiallyBought)
            summary.feedSacksBought += r.Sacks;
        return FeedStock(type) >= want;
    }

    private void BuyUnits()
    {
        PenPanelUI panel = PenPanelUI.Instance;
        if (panel == null) return;
        int price = panel.UnitPrice;
        if (price <= 0) return;

        // Keep enough for a few feedings of the herd we are about to have.
        int store = FeedStore.Primary != null ? FeedStore.Primary.GetSackPrice(FeedStore.Primary.IndexOf(FeedType.GrowMax)) : 35;
        foreach (Pen pen in LivePens())
        {
            int target = Mathf.Min(pen.HardLimit, Mathf.CeilToInt(pen.Capacity * StockingTarget));
            int missing = target - pen.Pigs.Count;
            if (missing <= 0) continue;
            int reserve = PigCashReserve + (FeedStock(FeedType.GrowMax) < RationsPerFeeding() * 3 ? store * 2 : 0);
            int affordable = (Money - reserve) / price;
            int n = Mathf.Min(missing, affordable);
            if (n <= 0) continue;
            summary.unitsBought += panel.TryBuyUnits(pen, n);
        }
    }

    private void SendUnits()
    {
        PenPanelUI panel = PenPanelUI.Instance;
        if (panel == null) return;
        float ready = panel.ReadyWeightKg;
        float minKg = Butcher.MinSlaughterWeightKg;
        bool urgentMeat = UrgentMeatShortfall() > 0;

        var toSend = new List<KeyValuePair<Pen, LongPigData>>();
        foreach (Pen pen in LivePens())
        {
            var sim = pen.GetComponent<PenSimulation>();
            float market = sim != null ? sim.MarketWeightKg : ready;
            IReadOnlyList<LongPigData> pigs = pen.Pigs;
            for (int i = 0; i < pigs.Count; i++)
            {
                LongPigData p = pigs[i];
                if (p == null || !p.Alive) continue;
                // Auto-ship sends market-ready units over the belt; by hand only the failing / rushed ones.
                bool marketReady = !pen.AutoShip && p.Weight >= Mathf.Min(ready, market);
                bool failing = p.Weight >= minKg && p.Health < 0.25f;        // send before it dies in the pen
                bool rushed = urgentMeat && p.Weight >= minKg + 10f;
                if (marketReady || failing || rushed) toSend.Add(new KeyValuePair<Pen, LongPigData>(pen, p));
            }
        }
        foreach (var kv in toSend)
            if (panel.TrySendUnit(kv.Key, kv.Value)) summary.unitsSent++;
    }

    /// <summary>Meat missing for accepted Meat orders that lapse soon (stock + butcher output + queue counted).</summary>
    private int UrgentMeatShortfall()
    {
        OrderManager om = OrderManager.Instance;
        if (om == null) return 0;
        int owed = 0;
        foreach (Order o in om.Orders)
            if (o != null && o.State == OrderState.Accepted && o.Product == ResourceType.Meat && o.TimeLeft < LightSendSecondsLeft)
                owed += o.Remaining;
        if (owed == 0) return 0;
        int pipeline = om.Stock(ResourceType.Meat) + Butcher.TotalStoredMeat;
        foreach (Butcher b in Butcher.ActiveButchers) if (b != null) pipeline += b.Load * 4;
        return Mathf.Max(0, owed - pipeline);
    }

    // ------------------------------------------------------------------ automation

    private const int DockMoneyReserve = 150;
    private float nextAutomationTry;

    private void ManageAutomation()
    {
        // 1) Auto-ship on every pen that has an output belt.
        foreach (Pen pen in LivePens())
        {
            if (pen.AutoShip || !pen.CanAutoShip(out _)) continue;
            pen.AutoShip = true;
            if (pen.AutoShip) summary.autoShipPens++;
        }

        if (Time.time < nextAutomationTry) return;
        nextAutomationTry = Time.time + 2f;
        if (buildingSystem == null) buildingSystem = FindAnyObjectByType<BuildingSystem>();
        BuildingSystem bs = buildingSystem;
        GameBootstrap gb = GameBootstrap.Instance;
        if (bs == null || bs.Grid == null || gb == null) return;

        // 2) Pens without an output belt: belt them into the first Butcher.
        Butcher firstButcher = Butcher.ActiveButchers.Count > 0 ? Butcher.ActiveButchers[0] : null;
        Building butcherB = firstButcher != null ? firstButcher.GetComponentInParent<Building>() : null;
        foreach (Pen pen in LivePens())
        {
            if (pen.HasOutputBelt || butcherB == null || Money < 60) continue;
            Building penB = pen.OwnerBuilding;
            if (penB != null && ConnectBelt(bs, penB, butcherB)) return;
        }

        // 3) Butcher -> Processing Plant.
        ProcessingPlant plant = ProcessingPlant.All.Count > 0 ? ProcessingPlant.All[0] : null;
        Building plantB = plant != null ? plant.GetComponentInParent<Building>() : null;
        if (butcherB != null && plantB != null && !firstButcher.HasOutputBelt && Money >= 40)
        {
            ConnectBelt(bs, butcherB, plantB);
            return;
        }

        // 4) A Shipping Dock once the plant runs, then Plant -> Dock.
        if (plantB != null && ShippingDock.All.Count == 0 && gb.DockData != null &&
            Money >= gb.DockData.CurrentCost + DockMoneyReserve)
        {
            Vector2Int near = FirstCell(plantB) + new Vector2Int(4, 0);
            if (Build(bs, gb.DockData, near)) summary.docksBuilt++;
            return;
        }
        ShippingDock dock = ShippingDock.All.Count > 0 ? ShippingDock.All[0] : null;
        Building dockB = dock != null ? dock.GetComponentInParent<Building>() : null;
        if (dockB != null && plantB != null && !plant.HasOutputBelt && Money >= 40)
            ConnectBelt(bs, plantB, dockB);
    }

    private static Vector2Int FirstCell(Building b)
    {
        BeltPorts ports = BeltPorts.Of(b);
        if (ports == null || ports.Cells.Count == 0) return new Vector2Int(27, 24);
        Vector2Int min = ports.Cells[0];
        foreach (Vector2Int c in ports.Cells) { if (c.x < min.x || (c.x == min.x && c.y < min.y)) min = c; }
        return min;
    }

    private static readonly Vector2Int[] Dirs4 = { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down };

    /// <summary>
    /// Lays the shortest belt from <paramref name="from"/> (first tile points straight away from it = its output) to
    /// <paramref name="to"/> (last tile points into it = its input) over free cells. Bounded search (no spin).
    /// </summary>
    private bool ConnectBelt(BuildingSystem bs, Building from, Building to) =>
        ConnectBelt(bs, from, to, true) || ConnectBelt(bs, from, to, false);

    /// <param name="strict">Avoid cells next to other buildings: a tile there pointing away would become THAT
    /// building's output (e.g. a pen dumping units onto the plant's belt).</param>
    private bool ConnectBelt(BuildingSystem bs, Building from, Building to, bool strict)
    {
        BuildingGrid grid = bs.Grid;
        BeltPorts a = BeltPorts.Of(from), b = BeltPorts.Of(to);
        if (grid == null || a == null || b == null || a.Cells.Count == 0 || b.Cells.Count == 0) return false;

        bool Free(Vector2Int c)
        {
            if (c.x < 0 || c.y < 0 || c.x >= grid.Width || c.y >= grid.Height) return false;
            if (!grid.IsCellFree(c.x, c.y) || ConveyorNetwork.TryGetBelt(c, out _)) return false;
            if (!strict) return true;
            foreach (Vector2Int d in Dirs4)
            {
                Building nb = grid.GetBuildingAt(c + d);
                if (nb != null && nb != from && nb != to && nb.GetComponentInChildren<ConveyorBelt>() == null) return false;
            }
            return true;
        }

        // BFS over cells; a start tile p0 sits next to `from` and must point straight away from it.
        var prev = new Dictionary<Vector2Int, Vector2Int>();
        var queue = new Queue<Vector2Int>();
        foreach (Vector2Int cell in a.Cells)
        {
            foreach (Vector2Int d in Dirs4)
            {
                Vector2Int p0 = cell + d;
                if (a.Contains(p0) || !Free(p0) || prev.ContainsKey(p0)) continue;
                prev[p0] = cell;            // predecessor inside `from` marks a start tile
                queue.Enqueue(p0);
            }
        }
        Vector2Int end = default, endTarget = default;
        bool found = false;
        int guard = 0;
        while (queue.Count > 0 && guard++ < 4000 && !found)
        {
            Vector2Int c = queue.Dequeue();
            Vector2Int before = prev[c];
            bool isStart = a.Contains(before);
            Vector2Int forcedDir = c - before;
            foreach (Vector2Int d in Dirs4)
            {
                if (isStart && d != forcedDir) continue;   // the output tile must point straight away from `from`
                Vector2Int n = c + d;
                if (b.Contains(n)) { end = c; endTarget = n; found = true; break; }
                if (a.Contains(n) || prev.ContainsKey(n) || !Free(n)) continue;
                prev[n] = c;
                queue.Enqueue(n);
            }
        }
        if (!found) return false;

        // Walk back to the start tile.
        var path = new List<Vector2Int> { end };
        int walk = 0;
        while (!a.Contains(prev[path[path.Count - 1]]) && walk++ < 4000) path.Add(prev[path[path.Count - 1]]);
        path.Reverse();
        if (Money < path.Count * AutomationBalance.BeltCost + 20) return false;

        int placed = 0;
        for (int i = 0; i < path.Count; i++)
        {
            Vector2Int next = i + 1 < path.Count ? path[i + 1] : endTarget;
            if (bs.TryPlaceBelt(path[i], next - path[i], false) == null) break;
            placed++;
        }
        summary.beltTilesPlaced += placed;
        return placed == path.Count;
    }

    // ------------------------------------------------------------------ building

    private void Expand()
    {
        GameBootstrap gb = GameBootstrap.Instance;
        if (buildingSystem == null) buildingSystem = FindAnyObjectByType<BuildingSystem>();
        BuildingSystem bs = buildingSystem;
        if (gb == null || bs == null || bs.Grid == null) return;

        // 1) A processing plant as soon as it is affordable with a feed reserve left.
        if (!ProcessingPlant.AnyExists && gb.PlantData != null && Money >= gb.PlantData.CurrentCost + 60)
        {
            if (Build(bs, gb.PlantData, new Vector2Int(27, 24))) summary.plantsBuilt++;
            return;
        }

        // 2) More pens once the plant runs and money piles up (acts 1-2: they need time to pay back).
        int pens = 0;
        foreach (Pen _ in LivePens()) pens++;
        if (ProcessingPlant.AnyExists && gb.PenData != null && pens < 4 && GameState.Act <= 2 &&
            Money >= gb.PenData.CurrentCost + 350)
        {
            if (Build(bs, gb.PenData, new Vector2Int(20, 27))) summary.pensBuilt++;
            return;
        }

        // 3) A second butcher when the line backs up.
        int load = 0;
        foreach (Butcher b in Butcher.ActiveButchers) if (b != null) load += b.Load;
        if (Butcher.ActiveButchers.Count < 2 && gb.ButcherData != null && load >= 6 && Money >= gb.ButcherData.CurrentCost + 300)
            Build(bs, gb.ButcherData, new Vector2Int(24, 21));
    }

    /// <summary>Places a building at the preferred cell or the nearest free site around it.</summary>
    private bool Build(BuildingSystem bs, BuildingData data, Vector2Int preferred)
    {
        BuildingGrid grid = bs.Grid;
        int w = grid.Width, h = grid.Height;
        for (int r = 0; r <= 12; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dz = -r; dz <= r; dz++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r) continue;
                    var cell = new Vector2Int(preferred.x + dx, preferred.y + dz);
                    if (cell.x < 0 || cell.y < 0 || cell.x >= w || cell.y >= h) continue;
                    if (!bs.CanPlaceAt(data, cell)) continue;
                    // Keep a one-cell lane free around everything so later buildings still fit.
                    if (!HasClearance(bs, data, cell)) continue;
                    Building b = bs.TryPlaceAt(data, cell);
                    if (b == null) return false;
                    summary.buildingsPlaced++;
                    return true;
                }
            }
        }
        return false;
    }

    private static bool HasClearance(BuildingSystem bs, BuildingData data, Vector2Int cell)
    {
        BuildingGrid grid = bs.Grid;
        List<Vector3> cells = bs.GetFootprintAt(data, cell, out _);
        Vector3 o = grid.transform.position;
        foreach (Vector3 c in cells)
        {
            int x = Mathf.FloorToInt((c.x - o.x) / BuildingSystem.CellSize);
            int z = Mathf.FloorToInt((c.z - o.z) / BuildingSystem.CellSize);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= grid.Width || nz >= grid.Height) continue;
                    if (!grid.IsCellFree(nx, nz) && !ContainsCell(cells, o, nx, nz)) return false;
                }
        }
        return true;
    }

    private static bool ContainsCell(List<Vector3> cells, Vector3 origin, int x, int z)
    {
        foreach (Vector3 c in cells)
            if (Mathf.FloorToInt((c.x - origin.x) / BuildingSystem.CellSize) == x &&
                Mathf.FloorToInt((c.z - origin.z) / BuildingSystem.CellSize) == z) return true;
        return false;
    }

    // ------------------------------------------------------------------ reporting

    private void SampleMoney()
    {
        int money = Money;
        int units = 0;
        foreach (Pen pen in LivePens()) units += pen.AliveCount;
        summary.money.Add(new MoneySample
        {
            t = Mathf.RoundToInt(GameSeconds),
            money = money,
            act = Mathf.Clamp(GameState.Act, 1, 3),
            units = units,
        });
        summary.peakMoney = Mathf.Max(summary.peakMoney, money);
        summary.minMoney = Mathf.Min(summary.minMoney, money);
        summary.actReached = Mathf.Max(summary.actReached, Mathf.Clamp(GameState.Act, 1, 3));
    }

    private void WriteSummary(string how)
    {
        if (summaryWritten) return;
        summaryWritten = true;
        SampleMoney();
        summary.ending = how;
        summary.gameSeconds = Mathf.Round(GameSeconds * 10f) / 10f;
        summary.realSeconds = Mathf.Round((Time.realtimeSinceStartup - realStart) * 10f) / 10f;
        summary.finalMoney = Money;
        if (summary.minMoney == int.MaxValue) summary.minMoney = summary.finalMoney;
        summary.exceptions = exceptionCount;
        summary.errors = errorCount;

        RunTracker rt = RunTracker.Instance;
        if (rt != null)
        {
            // The run tracker is the game's own tally: prefer it where it exists.
            summary.ordersMet = rt.OrdersMet;
            summary.ordersMissed = rt.OrdersMissed;
            summary.processed = rt.Processed;
            summary.deaths = rt.Died;
            summary.coveredUp = rt.CoveredUp;
            if (summary.managerNumber == 0) summary.managerNumber = rt.ManagerNumber;
        }
        Debug.Log("LONGPIGS_SUMMARY " + JsonUtility.ToJson(summary));
    }

    private void Finish(string how)
    {
        WriteSummary(how);
        PauseService.SetSpeed(1f);
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit(0);
#endif
    }
}
