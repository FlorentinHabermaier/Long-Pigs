using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Simulates the long pigs inside any IPen on the same GameObject.
/// Every tick it changes weight, health and stress based on the pen's feed type and stocking density.
/// Feeding is manual (FeedAll, Feed button in the Pen panel): a fed pig stays fed fedDuration seconds, then it starves.
/// Pigs whose health reaches 0 are removed from the pen and GameEvents.PigDied is fired.
///
/// Design notes (see Docs/Tasks/T05-pen-simulation.md):
/// - There is no stable "humane" configuration. Defaults are tuned so that a pig shipped exactly at
///   market weight shows at least one visible condition during its life under every feed type and
///   every density: Cheap = bony (malnourished) and often sick, Standard = agitated from confinement
///   (and the most expensive per kg after GrowMax), GrowMax = hormonal aggression, then sickness / obesity.
///   Confinement stress rises the longer a pig is held, regardless of density. Low density only slows it.
/// - Nothing here is a welfare score. The component only exposes per-pig visible conditions
///   (starving, underweight, obese, sick, injured, agitated) for the sprite / panel layers.
///   Those layers should prefer GetCondition / TryGetCondition / ConditionChanged over deriving
///   conditions from the raw LongPigData fields, because Starving, Injured and malnourishment are
///   simulation state that is not stored in LongPigData.
/// - All rates are "per minute of game time" so they are easy to reason about against a 20 minute run.
/// </summary>
[DisallowMultipleComponent]
public class PenSimulation : MonoBehaviour
{
    /// <summary>Visible states a pig sprite can show. Flags, a pig can be several at once.</summary>
    [Flags]
    public enum Condition
    {
        None        = 0,
        Starving    = 1 << 0,   // got no ration recently
        Underweight = 1 << 1,   // visibly thin / bony (below underweightKg, or malnourished on Cheap feed)
        Obese       = 1 << 2,   // visibly overfed
        Sick        = 1 << 3,   // low health
        Injured     = 1 << 4,   // recently hurt in a fight / crush
        Agitated    = 1 << 5,   // high stress, fighting
        MarketReady = 1 << 6,   // reached processing weight
    }

    /// <summary>
    /// UI 1.0 Pen panel classes (plan 1.6). Each living inhabitant is counted exactly once; priority top to bottom:
    /// IllInjured (Sick or Injured), Starved (Starving or Underweight), Lightweight (&lt; Harvestry minimum 60 kg),
    /// Midweight (&lt; market weight 90 kg), Fat (&gt;= market weight: ready). Index = LPNames.PigClassSprite / PigClassName.
    /// </summary>
    public enum PigClass { Starved = 0, Lightweight = 1, Midweight = 2, Fat = 3, IllInjured = 4 }

    // ------------------------------------------------------------------ Tunables
    // Balance lives in GameConfig: PenSimulation (rates), PigBalance (weight / health thresholds) and the
    // FeedCatalog (growth profiles of Feed and GrowMax).

    private PenSimulationConfig cfg;
    private PigBalanceConfig bal;
    private PenSimulationConfig Cfg => cfg != null ? cfg : (cfg = GameConfig.Instance.PenSimulation);
    private PigBalanceConfig Bal => bal != null ? bal : (bal = GameConfig.Instance.PigBalance);
    private static PigBalanceConfig SharedBalance => GameConfig.Instance.PigBalance;

    [Header("Debug (isolated testing)")]
    [Tooltip("If no IPen is on this GameObject, create an internal stand-in pen so the simulation can be tested alone.")]
    [SerializeField] private bool useStandInPenIfMissing = true;
    [SerializeField, Min(1)] private int standInCapacity = 8;
    [Tooltip("Shift+F5 add pig, Shift+F6 GrowMax dose, Shift+F7 overlay, Shift+F8 +50 current feed, Shift+F9 kill feed stock, Shift+F10 sim speed x10.")]
    [SerializeField] private bool enableDebugKeys = false;
    [SerializeField] private bool showDebugOverlay = false;
    [SerializeField] private bool logEvents = true;

    // ------------------------------------------------------------------ Public API (optional, contract stays the IPen/GameEvents)

    /// <summary>Fired when a pig in this pen dies, after it was removed. GameEvents.PigDied is fired too.</summary>
    public event Action<LongPigData> PigDiedHere;
    /// <summary>Fired when a feeding could not feed every pig (true) or when feeding recovers (false).</summary>
    public event Action<bool> FeedShortageChanged;
    /// <summary>Fired when the stock of the current feed drops below / rises above what the next feeding needs.</summary>
    public event Action<bool> StockLowChanged;
    /// <summary>Fired when the visible conditions of a pig in this pen change (checked every tick and after feedings).</summary>
    public event Action<LongPigData, Condition> ConditionChanged;
    /// <summary>Same as ConditionChanged, for all pens. Lets a sprite / panel layer subscribe once without finding the pen.</summary>
    public static event Action<LongPigData, Condition> AnyConditionChanged;

    private static readonly List<PenSimulation> active = new List<PenSimulation>();

    /// <summary>Visible conditions of a pig in any active pen. False if no PenSimulation holds this pig.</summary>
    public static bool TryGetCondition(LongPigData pig, out Condition condition)
    {
        condition = Condition.None;
        if (pig == null) return false;
        foreach (var sim in active)
        {
            if (sim != null && sim.states.ContainsKey(pig))
            {
                condition = sim.GetCondition(pig);
                return true;
            }
        }
        return false;
    }

    public IPen Pen => pen;
    public bool FeedShortage { get; private set; }
    /// <summary>How many living pigs are starving right now (not fed within fedDuration).</summary>
    public int UnfedAtLastFeeding { get; private set; }
    /// <summary>Feed units one click on Feed costs right now (hungry pigs x rations).</summary>
    public int RationsNeededPerFeeding => HungryCount * Cfg.rationsPerPig;
    /// <summary>Seconds one feeding lasts (manual feeding; used for per-minute consumption estimates).</summary>
    public float FeedingInterval => Mathf.Max(5f, Cfg.fedDuration);
    /// <summary>Living pigs that can be fed now (less than hungryAtShareLeft of their ration left).</summary>
    public int HungryCount
    {
        get
        {
            if (pen == null) return 0;
            int n = 0;
            foreach (var p in pen.Pigs) if (p != null && p.Alive && IsHungry(GetState(p))) n++;
            return n;
        }
    }
    /// <summary>Living pigs that are starving right now.</summary>
    public int StarvingCount
    {
        get
        {
            if (pen == null) return 0;
            int n = 0;
            foreach (var p in pen.Pigs) if (p != null && p.Alive && IsStarving(GetState(p))) n++;
            return n;
        }
    }
    /// <summary>Seconds until the first living pig starts starving (0 = someone already starves, or no pigs).</summary>
    public float SecondsToNextFeeding
    {
        get
        {
            if (pen == null) return 0f;
            float best = float.MaxValue;
            foreach (var p in pen.Pigs)
                if (p != null && p.Alive) best = Mathf.Min(best, GetState(p).LastFedTime + Cfg.fedDuration - simTime);
            return best == float.MaxValue ? 0f : Mathf.Max(0f, best);
        }
    }
    /// <summary>True when the stock of the current feed will not cover the next feeding (warn the player before pigs starve).
    /// False without Services.Resources.</summary>
    public bool StockLowForNextFeeding =>
        pen != null && Services.Resources != null && RationsNeededPerFeeding > 0 &&
        Services.Resources.Get(ResourceType.FeedStandard) < CountAlive() * Cfg.rationsPerPig;
    /// <summary>Market weight of this pen: the pen's Auto-ship weight (per-pen stepper), else PigBalance.marketKg.
    /// Ring, panel classes, Auto-ship and MarketReady all use this one value.</summary>
    public float MarketWeightKg => MarketWeightOf(pen);
    /// <summary>Seconds one GrowMax dose lasts (game time).</summary>
    public float GrowMaxDoseSeconds => Cfg.growMaxDoseSeconds;

    /// <summary>Market weight of a pen (per-pen Auto-ship weight, else PigBalance.marketKg).</summary>
    public static float MarketWeightOf(IPen pen) => pen is global::Pen p ? p.AutoShipWeightKg : SharedBalance.marketKg;

    /// <summary>The simulation that holds this pig (null when none).</summary>
    public static PenSimulation FindSimOf(LongPigData pig)
    {
        if (pig == null) return null;
        foreach (var sim in active)
            if (sim != null && sim.states.ContainsKey(pig)) return sim;
        return null;
    }

    // ------------------------------------------------------------------ State

    private class PigState
    {
        public float LastFedTime;
        public float TimeInPen;
        public float LastInjuryTime = -999f;
        public float CheapMinutes;          // malnutrition counter
        public float PendingDamage;         // fight damage received this tick
        public float PendingStress;         // stress from being bitten this tick
        public bool HitThisTick;
        public Condition LastCondition;
        public float GrowMaxUntil = -1f;    // simTime until which the GrowMax dose works (UI 1.0)
    }

    private IPen pen;
    private readonly Dictionary<LongPigData, PigState> states = new Dictionary<LongPigData, PigState>();
    private readonly List<LongPigData> scratch = new List<LongPigData>();
    private readonly List<LongPigData> dead = new List<LongPigData>();
    private readonly List<LongPigData> notify = new List<LongPigData>();
    private float tickTimer;
    private float starveCheckTimer;
    private bool hungryBannerShown;
    private float simTime;          // local clock in game seconds (respects Time.timeScale)
    private float debugSpeed = 1f;
    private bool warnedNoResources;
    private bool stockLow;
    private static bool outOfFeedRaised;   // LPGameEvents.OutOfFeed once per empty period (all pens)
    private int debugNextId = 9000;
    private bool? freeFeedOverride;     // Shift+F9 toggle (never written back to the config asset)
    private bool FreeFeedWithoutResources => freeFeedOverride ?? Cfg.freeFeedWithoutResources;

    // ------------------------------------------------------------------ Unity

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        active.Clear();
        outOfFeedRaised = false;
    }

    private void OnEnable()
    {
        if (GetComponentInParent<BuildingPreview>(true) != null) { enabled = false; return; }
        if (!active.Contains(this)) active.Add(this);
    }
    private void OnDisable() { active.Remove(this); }

    private void Awake()
    {
        // The placement ghost (BuildingPreview) instantiates the same model: never simulate or eat feed there.
        if (GetComponentInParent<BuildingPreview>(true) != null)
        {
            enabled = false;
            return;
        }
        pen = FindPen();
        if (pen == null && useStandInPenIfMissing)
        {
            pen = new StandInPen(standInCapacity);
            if (logEvents) Debug.Log($"[PenSimulation] {name}: no IPen found, using a stand-in pen (capacity {standInCapacity}).", this);
        }
        if (pen == null)
        {
            Debug.LogWarning($"[PenSimulation] {name}: no IPen component on this GameObject. Simulation disabled.", this);
            enabled = false;
        }
    }

    private void Update()
    {
        if (enableDebugKeys) HandleDebugKeys();
        if (pen == null) return;

        float dt = Time.deltaTime * debugSpeed;
        if (dt <= 0f) return;
        simTime += dt;

        // Clamped: an interval of 0 (Inspector / JSON) must never spin these loops forever. The step cap keeps a long
        // hitch from running hundreds of feedings in one frame.
        float ti = Mathf.Max(0.05f, Cfg.tickInterval);

        // Manual feeding: nothing is eaten here. Once a second the starving count is refreshed (FeedShortage, banner).
        starveCheckTimer += dt;
        if (starveCheckTimer >= 1f)
        {
            starveCheckTimer = 0f;
            UpdateStarving();
        }
        int guard = 0;

        tickTimer += dt;
        guard = 0;
        while (tickTimer >= ti && guard++ < 64)
        {
            tickTimer -= ti;
            Tick(ti / 60f);
        }
        if (tickTimer >= ti) tickTimer %= ti;

        // "Out of feed" period ends as soon as Feed is back in stock.
        if (outOfFeedRaised && Services.Resources != null && Services.Resources.Get(ResourceType.FeedStandard) > 0)
            outOfFeedRaised = false;

        bool low = StockLowForNextFeeding;
        if (low != stockLow)
        {
            stockLow = low;
            if (logEvents && low) Debug.Log($"[PenSimulation] {name}: {pen.Feed} stock will not cover the next feeding ({RationsNeededPerFeeding} needed).", this);
            StockLowChanged?.Invoke(low);
        }
    }

    // ------------------------------------------------------------------ Queries

    /// <summary>Visible conditions of a pig in this pen (for sprites / tooltips). No numbers, no score.</summary>
    public Condition GetCondition(LongPigData pig)
    {
        if (pig == null || !pig.Alive) return Condition.None;
        PenSimulationConfig k = Cfg;
        PigBalanceConfig b = Bal;
        Condition c = Condition.None;
        PigState s = GetState(pig);
        if (IsStarving(s)) c |= Condition.Starving;
        if (pig.Weight < b.underweightKg || s.CheapMinutes >= k.malnourishedAfterMinutes) c |= Condition.Underweight;
        if (pig.Weight > b.obeseKg) c |= Condition.Obese;
        if (pig.Health < b.sickHealthThreshold) c |= Condition.Sick;
        if (simTime - s.LastInjuryTime < k.injuredDisplaySeconds) c |= Condition.Injured;
        if (pig.Stress >= k.fightStressThreshold) c |= Condition.Agitated;
        if (pig.Weight >= MarketWeightKg) c |= Condition.MarketReady;
        return c;
    }

    public bool IsMarketReady(LongPigData pig) => pig != null && pig.Alive && pig.Weight >= MarketWeightKg;

    // ------------------------------------------------------------------ Simulation

    // UI 1.0 (plan 2.2): the old "ran out -> switch feed" fallback is gone. Pens only ever eat Feed (FeedType.Standard);
    // when it runs out they starve, LPGameEvents.OutOfFeed is raised once and the player has to buy more.

    /// <summary>Feed button (manual feeding, team decision 2026-12-17): every hungry living pig gets one ration of Feed from
    /// stock, the hungriest first, as far as the stock goes. Returns how many were fed. Banners "NO FEED" when nothing was
    /// in stock (and raises LPGameEvents.OutOfFeed once per empty period).</summary>
    public int FeedAll()
    {
        if (pen == null) return 0;
        SyncStates();
        scratch.Clear();
        foreach (var p in pen.Pigs) if (p != null && p.Alive && IsHungry(GetState(p))) scratch.Add(p);
        int rationsPerPig = Cfg.rationsPerPig;
        if (scratch.Count == 0 || rationsPerPig <= 0) return 0;
        scratch.Sort((x, y) => GetState(x).LastFedTime.CompareTo(GetState(y).LastFedTime)); // longest unfed first

        IResources res = Services.Resources;
        var rm = res as ResourceManager;
        int fed = 0;
        foreach (var pig in scratch)
        {
            bool paid;
            if (res == null)
            {
                if (!warnedNoResources)
                {
                    warnedNoResources = true;
                    Debug.LogWarning($"[PenSimulation] Services.Resources is null. " +
                                     (FreeFeedWithoutResources ? "Feeding for free (test mode)." : "Pigs will starve."), this);
                }
                paid = FreeFeedWithoutResources;
            }
            else if (rm != null) paid = rm.TrySpendSilent(ResourceType.FeedStandard, rationsPerPig);
            else paid = res.Get(ResourceType.FeedStandard) >= rationsPerPig && res.TrySpend(ResourceType.FeedStandard, rationsPerPig);
            if (!paid) break;
            GetState(pig).LastFedTime = simTime;
            fed++;
        }

        if (fed == 0)
        {
            LPUI.Banner("NO FEED", LPBannerKind.Bad);
            if (!outOfFeedRaised) { outOfFeedRaised = true; LPGameEvents.RaiseOutOfFeed(); }
            return 0;
        }
        if (logEvents) Debug.Log($"[PenSimulation] {name}: fed {fed}/{scratch.Count}.", this);
        hungryBannerShown = false;
        UpdateStarving();
        RaiseConditionChanges();
        return fed;
    }

    /// <summary>Refreshes FeedShortage from the starving count; banners once when this pen starts starving.</summary>
    private void UpdateStarving()
    {
        SyncStates();
        int starving = StarvingCount;
        SetShortage(starving > 0, starving);
        if (starving > 0 && !hungryBannerShown)
        {
            hungryBannerShown = true;
            var bld = GetComponent<Building>();
            LPUI.Banner(((bld != null ? InspectorNames.Of(bld) : "A pen") + " is starving - feed it").ToUpperInvariant(), LPBannerKind.Bad);
        }
        else if (starving == 0) hungryBannerShown = false;
        if (starving > 0) RaiseConditionChanges();
    }

    private void Tick(float minutes)
    {
        SyncStates();
        int alive = CountAlive();
        if (alive == 0) return;

        PenSimulationConfig k = Cfg;
        PigBalanceConfig b = Bal;
        float comfortableOccupancy = k.comfortableOccupancy, crushOccupancy = k.crushOccupancy;
        float fightStressThreshold = k.fightStressThreshold;
        int capacity = Mathf.Max(1, pen.Capacity);
        float occupancy = (float)alive / capacity;   // may exceed 1 when the pen is overstocked
        float crowding = comfortableOccupancy >= 1f ? 0f
            : Mathf.Clamp((occupancy - comfortableOccupancy) / (1f - comfortableOccupancy), 0f, k.maxCrowdingFactor);
        float crushSpan = k.crushFullOccupancy - crushOccupancy;
        float crush = crushSpan <= 0f ? (occupancy > crushOccupancy ? 1f : 0f)
            : Mathf.Clamp01((occupancy - crushOccupancy) / crushSpan);
        FeedGrowthProfile feedProfile = Feeds.Get(FeedType.Standard).profile;
        FeedGrowthProfile growMaxProfile = Feeds.Get(FeedType.GrowMax).profile;

        // Pass 1: fights. Agitated pigs bite the lightest calm pen-mate; the weak suffer from the strong.
        scratch.Clear();
        foreach (var p in pen.Pigs)
        {
            if (p == null || !p.Alive) continue;
            scratch.Add(p);
            PigState st = GetState(p);
            st.PendingDamage = 0f;
            st.PendingStress = 0f;
            st.HitThisTick = false;
        }
        if (scratch.Count > 1 && fightStressThreshold < 1f)
        {
            foreach (var pig in scratch)
            {
                if (pig.Stress <= fightStressThreshold) continue;
                float damage = k.fightHealthPerMinute * (pig.Stress - fightStressThreshold) / (1f - fightStressThreshold);
                PigState own = GetState(pig);
                LongPigData victim = FindVictim(pig);
                if (victim != null)
                {
                    PigState vs = GetState(victim);
                    vs.PendingDamage += damage * k.fightVictimShare;
                    vs.PendingStress += k.victimStressPerMinute;
                    vs.HitThisTick = true;
                    own.PendingDamage += damage * (1f - k.fightVictimShare);
                }
                else own.PendingDamage += damage;   // everyone is agitated: a brawl
                own.HitThisTick = true;
            }
        }

        // Pass 2: body.
        dead.Clear();
        foreach (var pig in scratch)
        {
            PigState s = GetState(pig);
            s.TimeInPen += minutes * 60f;

            float dWeight, dHealth, dStress;
            bool starving = IsStarving(s);
            if (starving)
            {
                dWeight = -k.starvingWeightLossPerMinute;
                dHealth = k.starvingHealthPerMinute;
                dStress = k.starvingStressPerMinute;
            }
            else
            {
                // A GrowMax dose replaces the Feed profile while it lasts (the pig still needs its Feed ration).
                FeedGrowthProfile profile = s.GrowMaxUntil > simTime ? growMaxProfile : feedProfile;
                dWeight = profile.weightGainPerMinute;
                dHealth = profile.healthPerMinute;
                dStress = profile.stressPerMinute;
            }

            // Malnutrition counter (Filler is gone, so it only recovers; kept for old saves / debug pigs).
            s.CheapMinutes = Mathf.Max(0f, s.CheapMinutes - k.malnutritionRecoveryPerMinute * minutes);

            // Density
            if (crowding > 0f) dStress += k.crowdingStressPerMinute * crowding;
            else dStress -= k.spaceReliefPerMinute;

            bool injured = s.HitThisTick;
            if (crush > 0f) { dHealth -= k.crushHealthPerMinute * crush; injured = true; }

            dHealth -= s.PendingDamage;
            dStress += s.PendingStress;

            // Body condition
            if (pig.Weight > b.obeseKg) dHealth -= k.obesityHealthPer10KgPerMinute * (pig.Weight - b.obeseKg) / 10f;
            if (pig.Weight < b.underweightKg) dHealth -= k.underweightHealthPerMinute;

            pig.Weight = Mathf.Clamp(pig.Weight + dWeight * minutes, 1f, b.maxWeightKg);
            pig.Health = Mathf.Clamp01(pig.Health + dHealth * minutes);

            float floor = Mathf.Min(k.confinementStressFloorMax, k.confinementStressFloorPerMinute * s.TimeInPen / 60f);
            pig.Stress = Mathf.Clamp(pig.Stress + dStress * minutes, floor, 1f);

            if (injured) s.LastInjuryTime = simTime;
            if (pig.Health <= 0f) dead.Add(pig);
        }

        foreach (var pig in dead) Kill(pig);
        RaiseConditionChanges();
    }

    /// <summary>The lightest living pen-mate that is not agitated itself, or null if there is none.</summary>
    private LongPigData FindVictim(LongPigData aggressor)
    {
        LongPigData best = null;
        foreach (var p in scratch)
        {
            if (p == aggressor || p.Stress > Cfg.fightStressThreshold) continue;
            if (best == null || p.Weight < best.Weight) best = p;
        }
        return best;
    }

    private void RaiseConditionChanges()
    {
        if (pen == null) return;
        // Snapshot: listeners may add or remove pigs.
        notify.Clear();
        foreach (var p in pen.Pigs) if (p != null && p.Alive) notify.Add(p);
        foreach (var pig in notify)
        {
            if (!states.ContainsKey(pig) || !pig.Alive) continue;
            PigState s = GetState(pig);
            Condition c = GetCondition(pig);
            if (c == s.LastCondition) continue;
            s.LastCondition = c;
            ConditionChanged?.Invoke(pig, c);
            AnyConditionChanged?.Invoke(pig, c);
        }
    }

    private void Kill(LongPigData pig)
    {
        pig.Alive = false;
        pig.Health = 0f;
        Condition cause = DescribeCause(pig);
        pen.RemovePig(pig);
        states.Remove(pig);
        ConditionChanged?.Invoke(pig, Condition.None);
        AnyConditionChanged?.Invoke(pig, Condition.None);
        if (logEvents)
            Debug.Log($"[PenSimulation] Shrinkage recorded in {name}: {Label(pig)} ({cause}). Please adjust inventory.", this);
        PigDiedHere?.Invoke(pig);
        GameEvents.PigDied?.Invoke(pig);
    }

    private Condition DescribeCause(LongPigData pig)
    {
        PigState s = GetState(pig);
        Condition c = Condition.None;
        if (IsStarving(s)) c |= Condition.Starving;
        if (pig.Weight > Bal.obeseKg) c |= Condition.Obese;
        if (pig.Weight < Bal.underweightKg) c |= Condition.Underweight;
        if (simTime - s.LastInjuryTime < 1f) c |= Condition.Injured;
        return c == Condition.None ? Condition.Sick : c;
    }

    private void SetShortage(bool shortage, int unfed)
    {
        UnfedAtLastFeeding = unfed;
        if (shortage == FeedShortage) return;
        FeedShortage = shortage;
        if (logEvents)
        {
            if (shortage) Debug.Log($"[PenSimulation] {name}: ration shortfall, {unfed} unit(s) skipped this feeding ({pen.Feed}).", this);
            else Debug.Log($"[PenSimulation] {name}: rations restored.", this);
        }
        FeedShortageChanged?.Invoke(shortage);
    }

    // ------------------------------------------------------------------ GrowMax dose (UI 1.0, plan 2.2)

    /// <summary>True while this pig's GrowMax dose works.</summary>
    public bool IsOnGrowMax(LongPigData pig)
    {
        if (pig == null || !pig.Alive || !states.TryGetValue(pig, out var s)) return false;
        return s.GrowMaxUntil > simTime;
    }

    /// <summary>Seconds of the pig's GrowMax dose left (0 when not dosed).</summary>
    public float GrowMaxSecondsLeft(LongPigData pig)
    {
        if (pig == null || !states.TryGetValue(pig, out var s)) return 0f;
        return Mathf.Max(0f, s.GrowMaxUntil - simTime);
    }

    /// <summary>Living pigs currently under a GrowMax dose.</summary>
    public int GrowMaxActiveCount
    {
        get
        {
            if (pen == null) return 0;
            int n = 0;
            foreach (var p in pen.Pigs) if (IsOnGrowMax(p)) n++;
            return n;
        }
    }

    /// <summary>Living pigs that would take a dose right now (not already under GrowMax) = doses one click needs.</summary>
    public int GrowMaxCandidates
    {
        get
        {
            if (pen == null) return 0;
            int n = 0;
            foreach (var p in pen.Pigs) if (p != null && p.Alive && !IsOnGrowMax(p)) n++;
            return n;
        }
    }

    /// <summary>
    /// Gives one GrowMax dose to every living pig not already under GrowMax, lightest first, one FeedGrowMax unit each
    /// (silent spend). Stock short: as many as possible. Returns the doses given. 0 stock (and someone to dose): banner
    /// "NO GROWMAX". Raises <see cref="LPGameEvents.GrowMaxDosed"/> when at least one dose was given.
    /// </summary>
    public int DoseGrowMax()
    {
        if (pen == null) return 0;
        SyncStates();
        var candidates = new List<LongPigData>();
        foreach (var p in pen.Pigs) if (p != null && p.Alive && !IsOnGrowMax(p)) candidates.Add(p);
        if (candidates.Count == 0) return 0;
        candidates.Sort((a, b) => a.Weight.CompareTo(b.Weight));

        IResources res = Services.Resources;
        var rm = res as ResourceManager;
        int given = 0;
        foreach (var pig in candidates)
        {
            bool paid;
            if (res == null) paid = FreeFeedWithoutResources;           // isolated testing
            else if (rm != null) paid = rm.TrySpendSilent(ResourceType.FeedGrowMax, 1);
            else paid = res.Get(ResourceType.FeedGrowMax) > 0 && res.TrySpend(ResourceType.FeedGrowMax, 1);
            if (!paid) break;
            GetState(pig).GrowMaxUntil = simTime + Cfg.growMaxDoseSeconds;
            given++;
        }

        if (given == 0)
        {
            LPUI.Banner("NO GROWMAX", LPBannerKind.Bad);
            return 0;
        }
        if (logEvents) Debug.Log($"[PenSimulation] {name}: GrowMax dosed {given}/{candidates.Count}.", this);
        LPGameEvents.RaiseGrowMaxDosed(pen as global::Pen, given);
        RaiseConditionChanges();
        return given;
    }

    // ------------------------------------------------------------------ Classification (UI 1.0 Pen panel, plan 1.6)

    /// <summary>Class of a pig of this pen (rules on <see cref="PigClass"/>). Call for living pigs only.</summary>
    public PigClass ClassOf(LongPigData pig)
    {
        Condition c = GetCondition(pig);
        if ((c & (Condition.Sick | Condition.Injured)) != 0) return PigClass.IllInjured;
        if ((c & (Condition.Starving | Condition.Underweight)) != 0) return PigClass.Starved;
        if (pig.Weight < Bal.minSlaughterKg) return PigClass.Lightweight;
        if (pig.Weight < MarketWeightKg) return PigClass.Midweight;
        return PigClass.Fat;
    }

    /// <summary>
    /// Class of any pig. Uses the simulation that holds it (starving / injured / malnourished are sim state); a pig in no
    /// simulation is classed from its raw data (health, weight).
    /// </summary>
    public static PigClass Classify(LongPigData pig)
    {
        if (pig == null) return PigClass.Midweight;
        PenSimulation sim = FindSimOf(pig);
        if (sim != null) return sim.ClassOf(pig);
        PigBalanceConfig b = SharedBalance;
        if (pig.Health < b.sickHealthThreshold) return PigClass.IllInjured;
        if (pig.Weight < b.underweightKg) return PigClass.Starved;
        if (pig.Weight < b.minSlaughterKg) return PigClass.Lightweight;
        return pig.Weight < MarketWeightOf(global::Pen.FindPenOf(pig)) ? PigClass.Midweight : PigClass.Fat;
    }

    /// <summary>Counts the living pigs of this pen per class into <paramref name="five"/> (index = (int)PigClass, cleared first).</summary>
    public void CountClasses(int[] five)
    {
        if (five == null) return;
        for (int i = 0; i < five.Length; i++) five[i] = 0;
        if (pen == null) return;
        foreach (var p in pen.Pigs)
        {
            if (p == null || !p.Alive) continue;
            int k = (int)ClassOf(p);
            if (k < five.Length) five[k]++;
        }
    }

    // ------------------------------------------------------------------ Helpers

    private void SyncStates()
    {
        // Register new pigs, forget pigs that left the pen (sent to butcher, culled elsewhere).
        scratch.Clear();
        foreach (var p in pen.Pigs)
        {
            if (p == null) continue;
            scratch.Add(p);
            if (!states.ContainsKey(p))
            {
                if (p.Weight <= 0f) p.Weight = Bal.startWeightKg;
                if (p.Alive && p.Health <= 0f) p.Health = Bal.startHealth;
                p.Stress = Mathf.Clamp01(p.Stress);
                states[p] = new PigState { LastFedTime = NewPigFedTime };
            }
        }
        if (states.Count > scratch.Count)
        {
            dead.Clear();
            foreach (var key in states.Keys) if (!scratch.Contains(key)) dead.Add(key);
            foreach (var key in dead) states.Remove(key);
            dead.Clear();
        }
    }

    private PigState GetState(LongPigData pig)
    {
        if (!states.TryGetValue(pig, out var s))
        {
            s = new PigState { LastFedTime = NewPigFedTime };
            states[pig] = s;
        }
        return s;
    }

    /// <summary>New long pigs arrive hungry (feedable at once) but not starving yet.</summary>
    private float NewPigFedTime => simTime - Cfg.fedDuration * (1f - Cfg.hungryAtShareLeft) - 0.01f;

    private bool IsStarving(PigState s) => simTime - s.LastFedTime > Cfg.fedDuration;
    private bool IsHungry(PigState s) => simTime - s.LastFedTime > Cfg.fedDuration * (1f - Cfg.hungryAtShareLeft);

    private int CountAlive()
    {
        if (pen == null) return 0;
        int n = 0;
        foreach (var p in pen.Pigs) if (p != null && p.Alive) n++;
        return n;
    }

    private static FeedCatalog Feeds => GameConfig.Instance.Feeds;

    public static ResourceType ToResource(FeedType feed) => Feeds.Get(feed).resource;

    private IPen FindPen()
    {
        foreach (var mb in GetComponents<MonoBehaviour>())
            if (mb is IPen p) return p;
        return null;
    }

    private static string Label(LongPigData pig) =>
        string.IsNullOrEmpty(pig.Name) ? $"#{pig.Id:0000}" : $"{pig.Name} (#{pig.Id:0000})";

    // ------------------------------------------------------------------ Debug

    private void HandleDebugKeys()
    {
        var kb = Keyboard.current;
        if (kb == null || !kb.shiftKey.isPressed || pen == null) return;

        if (kb.f5Key.wasPressedThisFrame)
        {
            var pig = new LongPigData { Id = debugNextId++, Name = "Test " + debugNextId, Weight = Bal.startWeightKg, Health = Bal.startHealth, Stress = 0f };
            bool ok = pen.TryAddPig(pig);
            Debug.Log($"[PenSimulation] Debug add pig: {(ok ? "added" : "pen full")} ({CountAlive()}/{pen.Capacity}).", this);
        }
        if (kb.f6Key.wasPressedThisFrame)
        {
            int n = DoseGrowMax();
            Debug.Log($"[PenSimulation] Debug GrowMax dose: {n}.", this);
        }
        if (kb.f7Key.wasPressedThisFrame) showDebugOverlay = !showDebugOverlay;
        if (kb.f8Key.wasPressedThisFrame && Services.Resources != null)
        {
            Services.Resources.Add(ToResource(pen.Feed), 50);
            Debug.Log($"[PenSimulation] Debug +50 {ToResource(pen.Feed)}.", this);
        }
        if (kb.f9Key.wasPressedThisFrame)
        {
            if (Services.Resources != null)
            {
                var r = ToResource(pen.Feed);
                Services.Resources.TrySpend(r, Services.Resources.Get(r));
            }
            else freeFeedOverride = !FreeFeedWithoutResources;
            Debug.Log($"[PenSimulation] Debug feed stock emptied (free feed without resources: {FreeFeedWithoutResources}).", this);
        }
        if (kb.f10Key.wasPressedThisFrame)
        {
            debugSpeed = debugSpeed > 1f ? 1f : 10f;
            Debug.Log($"[PenSimulation] Debug simulation speed x{debugSpeed}.", this);
        }
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private void OnGUI()
    {
        if (!showDebugOverlay || pen == null) return;
        GUILayout.BeginArea(new Rect(10, 10, 420, Screen.height - 20), GUI.skin.box);
        GUILayout.Label($"[DEBUG] {name}  feed {pen.Feed}  {CountAlive()}/{pen.Capacity}  next feeding {SecondsToNextFeeding:0.0}s  x{debugSpeed}");
        int stock = Services.Resources != null ? Services.Resources.Get(ToResource(pen.Feed)) : -1;
        GUILayout.Label($"stock {(stock < 0 ? "n/a (no Services.Resources)" : stock.ToString())}  need {RationsNeededPerFeeding}/feeding  unfed last {UnfedAtLastFeeding}{(StockLowForNextFeeding ? "  STOCK LOW" : "")}");
        foreach (var p in pen.Pigs)
        {
            if (p == null) continue;
            GUILayout.Label($"{Label(p)}  {p.Weight:0}kg  H {p.Health:0.00}  S {p.Stress:0.00}  [{GetCondition(p)}]");
        }
        GUILayout.EndArea();
    }
#endif

    /// <summary>Minimal in-memory pen used only when no real IPen exists (isolated testing).</summary>
    private class StandInPen : IPen
    {
        private readonly List<LongPigData> pigs = new List<LongPigData>();
        public StandInPen(int capacity) { Capacity = capacity; }
        public IReadOnlyList<LongPigData> Pigs => pigs;
        public int Capacity { get; }
        public FeedType Feed { get; set; } = FeedType.Standard;
        public bool TryAddPig(LongPigData pig)
        {
            if (pig == null || pigs.Count >= Capacity || pigs.Contains(pig)) return false;
            pigs.Add(pig);
            return true;
        }
        public void RemovePig(LongPigData pig) => pigs.Remove(pig);
    }
}
