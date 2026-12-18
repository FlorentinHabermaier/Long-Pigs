using UnityEngine;

/// <summary>
/// UI 1.0 run end "FIRED" (plan 2.8): the farm is BROKE when, for RunRulesConfig.brokeHoldSeconds of game time in a row,
/// ALL of these hold:
///   1. Money &lt; RunRulesConfig.brokeMinAffordable (default $5 = one unit of Feed, the cheapest purchase),
///   2. no product in stock that can become money (sellable at a Dispatchery, or fully covering an open order),
///   3. nothing in production (every Harvestry Load 0, no long pig "in holding" while a Harvestry exists, no Butchery
///      batch running, no long pig on a conveyor),
///   4. no living long pig that can still become money (it counts when a Harvestry exists AND it weighs at least the
///      Harvestry minimum (PigBalanceConfig.minSlaughterKg) or there is Feed in stock to grow it).
/// Checked every RunRulesConfig.brokeCheckInterval s of game time (paused game = no checks), only while the run clock runs (ActManager.IsRunning,
/// so never during the tutorial or before the run started) and only until the run ended.
/// Then: LPGameFlow.EndReason = "broke", banner "YOU'RE BROKE" (Bad), RunTracker.EndRun(false) -> GameEvents.GameOver.
/// Warning: the first time money is below the threshold while the farm still has assets, Butch says once per run
/// "We're running on fumes, boss. Sell something."
/// Lives in Game.unity ("--- Managers ---"); tolerates every missing manager.
/// </summary>
[DisallowMultipleComponent]
public class BrokeRule : MonoBehaviour
{
    public static BrokeRule Instance { get; private set; }

    [SerializeField] private string brokeBanner = "YOU'RE BROKE";
    [SerializeField] private string warningLine = "We're running on fumes, boss. Sell something.";
    [SerializeField] private bool logChecks = false;

    private RunRulesConfig rules;   // threshold, hold time and check interval
    private RunRulesConfig Rules => rules != null ? rules : (rules = GameConfig.Instance.RunRules);
    private float sinceCheck;
    private float brokeFor;
    private bool warned;
    private bool fired;

    /// <summary>Seconds the broke conditions have held so far (0 = farm is fine).</summary>
    public float BrokeFor => brokeFor;
    /// <summary>True once this rule ended the run.</summary>
    public bool Fired => fired;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        rules = GameConfig.Instance.RunRules;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (fired) return;
        if (!Active) { brokeFor = 0f; sinceCheck = 0f; return; }

        sinceCheck += Time.deltaTime;   // game time: a paused game never goes broke
        if (sinceCheck < Rules.brokeCheckInterval) return;
        float step = sinceCheck;
        sinceCheck = 0f;
        Check(step);
    }

    /// <summary>The rule only runs while the run clock runs and the run has not ended.</summary>
    private static bool Active
    {
        get
        {
            ActManager am = ActManager.Instance;
            if (am == null || !am.IsRunning) return false;
            RunTracker rt = RunTracker.Instance;
            if (rt != null && rt.RunEnded) return false;
            if (!string.IsNullOrEmpty(LPGameFlow.EndReason)) return false;
            if (RunFlow.InTutorial) return false;
            TutorialDirector td = TutorialDirector.Instance;
            if (td != null && td.IsRunning) return false;
            return true;
        }
    }

    private void Check(float step)
    {
        ResourceManager res = ResourceManager.Instance;
        if (res == null) { brokeFor = 0f; return; }

        bool noMoney = res.Get(ResourceType.Money) < Rules.brokeMinAffordable;
        if (!noMoney) { brokeFor = 0f; return; }

        bool broke = !HasProducts(res) && !HasProduction() && !HasRecoverablePig(res);
        if (logChecks) Debug.Log($"[BrokeRule] money < {Rules.brokeMinAffordable}, broke = {broke}, held {brokeFor:0.0} s", this);

        if (!broke)
        {
            brokeFor = 0f;
            if (!warned)
            {
                warned = true;
                LPUI.Say(warningLine, LPMood.Annoyed, 2);
            }
            return;
        }

        brokeFor += step;
        if (brokeFor >= Rules.brokeHoldSeconds) GoBroke();
    }

    /// <summary>
    /// Condition 2 inverted: stock that can still turn into money - stock a Dispatchery can sell at spot price (not
    /// held back for accepted orders), or stock that fully covers an open order. A leftover unit nobody can buy (e.g. 1 Fresh
    /// Cut with no Dispatchery and orders for 4) does not keep a farm with no money and no pigs alive (playtest
    /// 2026-12-17: such a farm sat at $0 for 15 minutes and was then promoted).
    /// </summary>
    private static bool HasProducts(ResourceManager res)
    {
        bool any = false;
        foreach (ResourceType p in LPNames.Products)
            if (res.Get(p) > 0) { any = true; break; }
        if (!any) return false;
        if (ShippingDock.All.Count > 0)
            foreach (ResourceType p in LPNames.Products)
                if (ShippingDock.Sellable(p) > 0) return true;   // spot sale (stock not held back for accepted orders)

        OrderManager om = OrderManager.Instance;
        if (om == null) return false;
        foreach (Order o in om.Orders)
        {
            if (o == null || !o.IsOpen || o.Lines.Count == 0) continue;
            bool covered = true;
            foreach (OrderLine l in o.Lines)
                if (res.Get(l.Product) < l.Amount) { covered = false; break; }
            if (covered) return true;
        }
        return false;
    }

    /// <summary>Condition 3 inverted: a long pig or a product is on its way to becoming stock.</summary>
    private static bool HasProduction()
    {
        var butchers = Butcher.ActiveButchers;
        if (butchers != null)
            for (int i = 0; i < butchers.Count; i++)
                if (butchers[i] != null && butchers[i].Load > 0) return true;
        // Long pigs "in holding" only count when a Harvestry exists to take them (otherwise they never become money).
        if (Butcher.UnassignedCount > 0 && Butcher.HasAnyStation) return true;

        var plants = ProcessingPlant.All;
        if (plants != null)
            for (int i = 0; i < plants.Count; i++)
                if (plants[i] != null && plants[i].IsBatchRunning) return true;

        return ConveyorNetwork.UnitsOnBelts > 0;
    }

    /// <summary>Condition 4 inverted: a living long pig that a Harvestry can (now, or after feeding) turn into Fresh Cut.</summary>
    private static bool HasRecoverablePig(ResourceManager res)
    {
        if (!HarvestryExists()) return false;
        bool feedInStock = res.Get(LPNames.FeedResource(FeedType.Standard)) > 0;
        float minKg = GameConfig.Instance.PigBalance.minSlaughterKg;

        var pens = Pen.All;
        if (pens == null) return false;
        for (int i = 0; i < pens.Count; i++)
        {
            Pen pen = pens[i];
            if (pen == null) continue;
            var pigs = pen.Pigs;
            if (pigs == null) continue;
            for (int j = 0; j < pigs.Count; j++)
            {
                LongPigData pig = pigs[j];
                if (pig == null || !pig.Alive) continue;
                if (feedInStock || pig.Weight >= minKg) return true;
            }
        }
        return false;
    }

    private static bool HarvestryExists() => Butcher.HasAnyStation;

    private void GoBroke()
    {
        if (fired) return;
        fired = true;
        LPGameFlow.EndReason = LPGameFlow.ReasonBroke;
        Debug.Log("[BrokeRule] The farm is broke -> fired.", this);
        LPUI.Banner(brokeBanner, LPBannerKind.Bad);

        RunTracker rt = RunTracker.Instance;
        if (rt != null) { rt.EndRun(false); return; }

        // No tracker (test scene): fire the event ourselves so the end screen still shows.
        if (ActManager.Instance != null) ActManager.Instance.StopRun();
        var summary = new RunSummary { ManagerNumber = RunTracker.PersistentManagerNumber, FirstNames = new string[0] };
        LPEvents.Each(GameEvents.GameOver, h => h(summary));
    }
}
