using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Simulates the long pigs inside any IPen on the same GameObject.
/// Every tick it changes weight, health and stress based on the pen's feed type and stocking density.
/// Every feeding cycle it consumes feed from Services.Resources; pigs that get no ration starve.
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

    // ------------------------------------------------------------------ Tunables

    [Header("Simulation")]
    [Tooltip("Seconds of game time between simulation ticks. Rates below are per minute and are scaled by this.")]
    [SerializeField, Min(0.05f)] private float tickInterval = 0.5f;

    [Header("Feeding")]
    [Tooltip("Seconds between feedings. Each living pig needs rations once per cycle.")]
    [SerializeField, Min(1f)] private float feedingInterval = 15f;
    [Tooltip("Feed units each pig eats per feeding.")]
    [SerializeField, Min(0)] private int rationsPerPig = 1;
    [Tooltip("A pig counts as starving once it has not been fed for feedingInterval * this factor.")]
    [SerializeField, Min(1f)] private float starvingGraceFactor = 1.2f;
    [Tooltip("If Services.Resources is missing (isolated testing), pigs are fed for free instead of starving.")]
    [SerializeField] private bool freeFeedWithoutResources = true;

    [Serializable]
    public struct FeedProfile
    {
        [Tooltip("kg gained per minute while fed.")] public float weightGainPerMinute;
        [Tooltip("Health change per minute while fed (negative = damage).")] public float healthPerMinute;
        [Tooltip("Stress change per minute while fed.")] public float stressPerMinute;
    }

    [Header("Feed types (per minute, while fed)")]
    [Tooltip("Filler: slowest growth, malnutrition (health loss), shows 'bony' after a while.")]
    [SerializeField] private FeedProfile cheapFeed    = new FeedProfile { weightGainPerMinute = 7f,  healthPerMinute = -0.07f, stressPerMinute = 0.03f };
    [Tooltip("Decent feed: no health loss, but boredom stress and the confinement floor still apply.")]
    [SerializeField] private FeedProfile standardFeed = new FeedProfile { weightGainPerMinute = 9f,  healthPerMinute =  0.00f, stressPerMinute = 0.02f }; // ECO: 10 -> 9 kg/min (sim_v4.py)
    [Tooltip("Growth hormones: fastest, heart strain and hormonal aggression (agitated within ~3 min, sooner when crowded).")]
    [SerializeField] private FeedProfile growMaxFeed  = new FeedProfile { weightGainPerMinute = 18f, healthPerMinute = -0.06f, stressPerMinute = 0.25f };

    [Header("Malnutrition (Cheap feed)")]
    [Tooltip("Minutes of Cheap feed after which a pig counts as malnourished and shows Underweight ('bony'), whatever its kg.")]
    [SerializeField, Min(0f)] private float malnourishedAfterMinutes = 2f;
    [Tooltip("How fast the malnutrition counter goes down per minute on other feed.")]
    [SerializeField, Min(0f)] private float malnutritionRecoveryPerMinute = 1f;

    [Header("Starvation (per minute, while starving)")]
    [SerializeField] private float starvingWeightLossPerMinute = 10f;
    [SerializeField] private float starvingHealthPerMinute = -0.25f;
    [SerializeField] private float starvingStressPerMinute = 0.30f;

    [Header("Density")]
    [Tooltip("Occupancy (alive / capacity) below which crowding adds no stress.")]
    [SerializeField, Range(0f, 1f)] private float comfortableOccupancy = 0.9f;
    [Tooltip("Extra stress per minute at 100% occupancy (scales linearly from comfortableOccupancy, keeps rising when overstocked).")]
    [SerializeField] private float crowdingStressPerMinute = 0.12f;
    [Tooltip("Upper limit of the crowding factor (1 = at capacity). Pens can be overstocked above capacity (density optimization).")]
    [SerializeField, Min(1f)] private float maxCrowdingFactor = 1f; // ECO1: 2 -> 1 (overstock stress capped at the at-capacity level)
    [Tooltip("Occupancy above which pigs get crushed / injured (1 = at capacity).")]
    [SerializeField, Range(0f, 3f)] private float crushOccupancy = 1.3f; // ECO1: 1 -> 1.3 (crushing starts near the hard limit, ~12/9)
    [Tooltip("Occupancy at which crush damage is at its maximum.")]
    [SerializeField, Range(0.1f, 3f)] private float crushFullOccupancy = 1.5f;
    [Tooltip("Health loss per minute at crushFullOccupancy (scales from crushOccupancy).")]
    [SerializeField] private float crushHealthPerMinute = 0.04f; // ECO1: 0.15 -> 0.04 (crush made density optimization a trap)
    [Tooltip("Stress relief per minute when below comfortable occupancy (never below the confinement floor).")]
    [SerializeField] private float spaceReliefPerMinute = 0.05f;

    [Header("Confinement (no pen is a good pen)")]
    [Tooltip("The minimum stress rises by this per minute a pig has been held.")]
    [SerializeField] private float confinementStressFloorPerMinute = 0.18f;
    [Tooltip("Upper limit of the confinement stress floor. Above fightStressThreshold means long-held pigs always fight.")]
    [SerializeField, Range(0f, 1f)] private float confinementStressFloorMax = 0.78f;

    [Header("Fighting")]
    [Tooltip("Stress above which pigs fight each other.")]
    [SerializeField, Range(0f, 1f)] private float fightStressThreshold = 0.7f;
    [Tooltip("Health loss per minute caused by one pig at stress 1 (scales from the threshold). Needs at least 2 pigs.")]
    [SerializeField] private float fightHealthPerMinute = 0.12f;
    [Tooltip("Share of an agitated pig's fight damage that goes to the lightest calm pen-mate (the victim). The rest hurts the aggressor. With no calm pen-mate the aggressors take it all.")]
    [SerializeField, Range(0f, 1f)] private float fightVictimShare = 0.5f;
    [Tooltip("Stress per minute a victim gains from each pig biting it (victims become agitated too).")]
    [SerializeField] private float victimStressPerMinute = 0.3f;
    [Tooltip("Seconds a pig keeps the 'Injured' look after taking fight or crush damage.")]
    [SerializeField, Min(0f)] private float injuredDisplaySeconds = 4f;

    [Header("Weight")]
    [Tooltip("Weight given to a pig that enters the pen without one.")]
    [SerializeField, Min(1f)] private float startWeight = 45f;
    [Tooltip("Health given to a pig that enters the pen without one.")]
    [SerializeField, Range(0.01f, 1f)] private float startHealth = 1f;
    [SerializeField, Min(1f)] private float underweightKg = 35f;
    [SerializeField, Min(1f)] private float marketWeightKg = 90f;
    [SerializeField, Min(1f)] private float obeseKg = 120f;
    [Tooltip("Health loss per minute per 10 kg above obeseKg (heart strain, legs give out).")]
    [SerializeField] private float obesityHealthPer10KgPerMinute = 0.05f;
    [SerializeField, Min(1f)] private float maxWeightKg = 180f;
    [Tooltip("Health loss per minute while underweight.")]
    [SerializeField] private float underweightHealthPerMinute = 0.08f;

    [Header("Thresholds for visible conditions")]
    [SerializeField, Range(0f, 1f)] private float sickHealthThreshold = 0.4f;

    [Header("Debug (isolated testing)")]
    [Tooltip("If no IPen is on this GameObject, create an internal stand-in pen so the simulation can be tested alone.")]
    [SerializeField] private bool useStandInPenIfMissing = true;
    [SerializeField, Min(1)] private int standInCapacity = 8;
    [Tooltip("Shift+F5 add pig, Shift+F6 cycle feed, Shift+F7 overlay, Shift+F8 +50 current feed, Shift+F9 kill feed stock, Shift+F10 sim speed x10.")]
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
    /// <summary>How many pigs went without a ration at the last feeding.</summary>
    public int UnfedAtLastFeeding { get; private set; }
    /// <summary>Feed units needed per feeding at the current headcount.</summary>
    public int RationsNeededPerFeeding => CountAlive() * rationsPerPig;
    /// <summary>Seconds between feedings (read-only tunable, for the inspector).</summary>
    public float FeedingInterval => Mathf.Max(0.05f, feedingInterval);
    /// <summary>Per-minute effects of a feed (read-only tunable, for the inspector).</summary>
    public FeedProfile GetFeedProfile(FeedType feed) => Profile(feed);
    /// <summary>Seconds until the next feeding.</summary>
    public float SecondsToNextFeeding => Mathf.Max(0f, feedingInterval - feedTimer);
    /// <summary>True when the stock of the current feed will not cover the next feeding (warn the player before pigs starve).
    /// False without Services.Resources.</summary>
    public bool StockLowForNextFeeding =>
        pen != null && Services.Resources != null && RationsNeededPerFeeding > 0 &&
        Services.Resources.Get(ToResource(pen.Feed)) < RationsNeededPerFeeding;
    public float MarketWeightKg => marketWeightKg;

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
    }

    private IPen pen;
    private readonly Dictionary<LongPigData, PigState> states = new Dictionary<LongPigData, PigState>();
    private readonly List<LongPigData> scratch = new List<LongPigData>();
    private readonly List<LongPigData> dead = new List<LongPigData>();
    private readonly List<LongPigData> notify = new List<LongPigData>();
    private float tickTimer;
    private float feedTimer;
    private float simTime;          // local clock in game seconds (respects Time.timeScale)
    private float debugSpeed = 1f;
    private bool warnedNoResources;
    private bool stockLow;
    private int debugNextId = 9000;

    // ------------------------------------------------------------------ Unity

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
        float fi = Mathf.Max(0.05f, feedingInterval);
        float ti = Mathf.Max(0.05f, tickInterval);

        feedTimer += dt;
        int guard = 0;
        while (feedTimer >= fi && guard++ < 8)
        {
            feedTimer -= fi;
            Feed();
        }
        if (feedTimer >= fi) feedTimer %= fi;

        tickTimer += dt;
        guard = 0;
        while (tickTimer >= ti && guard++ < 64)
        {
            tickTimer -= ti;
            Tick(ti / 60f);
        }
        if (tickTimer >= ti) tickTimer %= ti;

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
        Condition c = Condition.None;
        PigState s = GetState(pig);
        if (IsStarving(s)) c |= Condition.Starving;
        if (pig.Weight < underweightKg || s.CheapMinutes >= malnourishedAfterMinutes) c |= Condition.Underweight;
        if (pig.Weight > obeseKg) c |= Condition.Obese;
        if (pig.Health < sickHealthThreshold) c |= Condition.Sick;
        if (simTime - s.LastInjuryTime < injuredDisplaySeconds) c |= Condition.Injured;
        if (pig.Stress >= fightStressThreshold) c |= Condition.Agitated;
        if (pig.Weight >= marketWeightKg) c |= Condition.MarketReady;
        return c;
    }

    public bool IsMarketReady(LongPigData pig) => pig != null && pig.Alive && pig.Weight >= marketWeightKg;

    // ------------------------------------------------------------------ Simulation

    /// <summary>
    /// The chosen feed is gone but another one is in stock: the troughs get whatever is on hand, so a broke farm
    /// does not starve its units next to 60 sacks of Filler Mix. Marbles says so; the player can switch back any time.
    /// </summary>
    private void SwitchFeedIfOut(IResources res)
    {
        if (res == null || res.Get(ToResource(pen.Feed)) > 0) return;
        FeedType best = pen.Feed;
        int bestStock = 0;
        foreach (FeedType f in new[] { FeedType.Standard, FeedType.Cheap, FeedType.GrowMax })
        {
            int stock = res.Get(ToResource(f));
            if (stock > bestStock) { best = f; bestStock = stock; }
        }
        if (best == pen.Feed || bestStock <= 0) return;

        FeedType old = pen.Feed;
        pen.Feed = best;
        if (logEvents) Debug.Log($"[PenSimulation] {name}: {old} ran out, switched to {best} ({bestStock} in stock).", this);
        if (MarblesUI.Instance != null)
        {
            int act = Mathf.Clamp(GameState.Act, 1, 3);
            string feedName = FeedName(best);
            MarblesUI.Instance.Say(act == 1
                ? $"The {FeedName(old)} ran out, so I topped up the troughs with {feedName}. Nobody goes hungry on my watch!"
                : act == 2
                    ? $"{FeedName(old)} depleted. Rations substituted with {feedName}. Change it in the pen panel."
                    : $"{FeedName(old).ToUpperInvariant()} GONE. {feedName.ToUpperInvariant()} DEPLOYED. EAT.",
                MarblesPriority.Important);
        }
    }

    private static string FeedName(FeedType f) =>
        f == FeedType.Cheap ? "Filler Mix" : f == FeedType.GrowMax ? "GrowMax" : "Harvest Blend";

    private void Feed()
    {
        SyncStates();
        int alive = CountAlive();
        if (alive == 0 || rationsPerPig <= 0)
        {
            SetShortage(false, 0);
            return;
        }

        int fedCount = alive;
        IResources res = Services.Resources;
        if (res == null)
        {
            if (!warnedNoResources)
            {
                warnedNoResources = true;
                Debug.LogWarning($"[PenSimulation] Services.Resources is null. " +
                                 (freeFeedWithoutResources ? "Feeding for free (test mode)." : "Pigs will starve."), this);
            }
            if (!freeFeedWithoutResources) fedCount = 0;
        }
        else
        {
            SwitchFeedIfOut(res);
            ResourceType feedRes = ToResource(pen.Feed);
            int needed = alive * rationsPerPig;
            if (!res.TrySpend(feedRes, needed))
            {
                // Not enough for everyone: spend what is there, the rest go without.
                fedCount = Mathf.Clamp(res.Get(feedRes) / rationsPerPig, 0, alive);
                if (fedCount > 0 && !res.TrySpend(feedRes, fedCount * rationsPerPig)) fedCount = 0;
            }
        }

        // The dominant (heaviest) pigs get to the trough first; the weak lose out.
        scratch.Clear();
        foreach (var p in pen.Pigs) if (p != null && p.Alive) scratch.Add(p);
        scratch.Sort((a, b) => b.Weight.CompareTo(a.Weight));
        for (int i = 0; i < fedCount && i < scratch.Count; i++)
            GetState(scratch[i]).LastFedTime = simTime;

        SetShortage(fedCount < alive, alive - fedCount);
        RaiseConditionChanges();
    }

    private void Tick(float minutes)
    {
        SyncStates();
        int alive = CountAlive();
        if (alive == 0) return;

        int capacity = Mathf.Max(1, pen.Capacity);
        float occupancy = (float)alive / capacity;   // may exceed 1 when the pen is overstocked
        float crowding = comfortableOccupancy >= 1f ? 0f
            : Mathf.Clamp((occupancy - comfortableOccupancy) / (1f - comfortableOccupancy), 0f, maxCrowdingFactor);
        float crushSpan = crushFullOccupancy - crushOccupancy;
        float crush = crushSpan <= 0f ? (occupancy > crushOccupancy ? 1f : 0f)
            : Mathf.Clamp01((occupancy - crushOccupancy) / crushSpan);
        FeedProfile profile = Profile(pen.Feed);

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
                float damage = fightHealthPerMinute * (pig.Stress - fightStressThreshold) / (1f - fightStressThreshold);
                PigState own = GetState(pig);
                LongPigData victim = FindVictim(pig);
                if (victim != null)
                {
                    PigState vs = GetState(victim);
                    vs.PendingDamage += damage * fightVictimShare;
                    vs.PendingStress += victimStressPerMinute;
                    vs.HitThisTick = true;
                    own.PendingDamage += damage * (1f - fightVictimShare);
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
                dWeight = -starvingWeightLossPerMinute;
                dHealth = starvingHealthPerMinute;
                dStress = starvingStressPerMinute;
            }
            else
            {
                dWeight = profile.weightGainPerMinute;
                dHealth = profile.healthPerMinute;
                dStress = profile.stressPerMinute;
            }

            // Malnutrition counter: only rises while actually eating the filler.
            if (!starving && pen.Feed == FeedType.Cheap) s.CheapMinutes += minutes;
            else s.CheapMinutes = Mathf.Max(0f, s.CheapMinutes - malnutritionRecoveryPerMinute * minutes);

            // Density
            if (crowding > 0f) dStress += crowdingStressPerMinute * crowding;
            else dStress -= spaceReliefPerMinute;

            bool injured = s.HitThisTick;
            if (crush > 0f) { dHealth -= crushHealthPerMinute * crush; injured = true; }

            dHealth -= s.PendingDamage;
            dStress += s.PendingStress;

            // Body condition
            if (pig.Weight > obeseKg) dHealth -= obesityHealthPer10KgPerMinute * (pig.Weight - obeseKg) / 10f;
            if (pig.Weight < underweightKg) dHealth -= underweightHealthPerMinute;

            pig.Weight = Mathf.Clamp(pig.Weight + dWeight * minutes, 1f, maxWeightKg);
            pig.Health = Mathf.Clamp01(pig.Health + dHealth * minutes);

            float floor = Mathf.Min(confinementStressFloorMax, confinementStressFloorPerMinute * s.TimeInPen / 60f);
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
            if (p == aggressor || p.Stress > fightStressThreshold) continue;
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
        if (pig.Weight > obeseKg) c |= Condition.Obese;
        if (pig.Weight < underweightKg) c |= Condition.Underweight;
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
                if (p.Weight <= 0f) p.Weight = startWeight;
                if (p.Alive && p.Health <= 0f) p.Health = startHealth;
                p.Stress = Mathf.Clamp01(p.Stress);
                states[p] = new PigState { LastFedTime = simTime };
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
            s = new PigState { LastFedTime = simTime };
            states[pig] = s;
        }
        return s;
    }

    private bool IsStarving(PigState s) => simTime - s.LastFedTime > feedingInterval * starvingGraceFactor;

    private int CountAlive()
    {
        if (pen == null) return 0;
        int n = 0;
        foreach (var p in pen.Pigs) if (p != null && p.Alive) n++;
        return n;
    }

    private FeedProfile Profile(FeedType feed)
    {
        switch (feed)
        {
            case FeedType.Cheap: return cheapFeed;
            case FeedType.GrowMax: return growMaxFeed;
            default: return standardFeed;
        }
    }

    public static ResourceType ToResource(FeedType feed)
    {
        switch (feed)
        {
            case FeedType.Cheap: return ResourceType.FeedCheap;
            case FeedType.GrowMax: return ResourceType.FeedGrowMax;
            default: return ResourceType.FeedStandard;
        }
    }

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
            var pig = new LongPigData { Id = debugNextId++, Name = "Test " + debugNextId, Weight = startWeight, Health = startHealth, Stress = 0f };
            bool ok = pen.TryAddPig(pig);
            Debug.Log($"[PenSimulation] Debug add pig: {(ok ? "added" : "pen full")} ({CountAlive()}/{pen.Capacity}).", this);
        }
        if (kb.f6Key.wasPressedThisFrame)
        {
            pen.Feed = (FeedType)(((int)pen.Feed + 1) % 3);
            Debug.Log($"[PenSimulation] Debug feed type: {pen.Feed}.", this);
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
            else freeFeedWithoutResources = !freeFeedWithoutResources;
            Debug.Log($"[PenSimulation] Debug feed stock emptied (free feed without resources: {freeFeedWithoutResources}).", this);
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
