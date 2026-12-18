// UI 1.0 (plan 2.2 / 5.2): replacement of UI/PenPanelUI.cs (logic only, class name unchanged).
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Pen logic used by the UI 1.0 Pen panel (<see cref="LPPenPanel"/>), the tutorial and automation: buy long pigs, harvest
/// the ready ones, trend and wording helpers. No UI of its own.
///
/// Design notes kept from T08:
/// - There is NO welfare score. A long pig is described only by what you could see standing at the fence.
/// - Act 1 shows names, Act 2+ IDs (LongPigNames.DisplayName), Act 3 lets the old names flicker through.
/// </summary>
[DefaultExecutionOrder(110)]
public class PenPanelUI : MonoBehaviour
{
    // Prices, bulk count and new-pig ranges: GameConfig.PigEconomy / PigBalance. Thresholds: PigBalance.
    private static PigEconomyConfig Economy => GameConfig.Instance.PigEconomy;
    private static PigBalanceConfig Balance => GameConfig.Instance.PigBalance;

    [Header("Trend")]
    [Tooltip("Seconds between weight samples used for the kg/min trend.")]
    [SerializeField, Min(1f)] private float trendSampleSeconds = 4f;

    [Header("Audio (optional)")]
    [SerializeField] private AudioClip buyClip;
    [SerializeField] private AudioClip sendClip;
    [SerializeField] private AudioClip errorClip;

    private AudioSource audioSource;
    private readonly Dictionary<LongPigData, TrendSample> trends = new Dictionary<LongPigData, TrendSample>();
    private float nextTrendPrune;

    private struct TrendSample
    {
        public float Time, Weight, KgPerMinute;
        public bool HasTrend;
    }

    // ------------------------------------------------------------------ lifecycle

    /// <summary>The pen logic of the running scene (null when none).</summary>
    public static PenPanelUI Instance { get; private set; }

    private void Awake()
    {
        Instance = this;
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ------------------------------------------------------------------ public code API (tutorial, automation, panel)

    /// <summary>True while the UI 1.0 building panel shows a pen.</summary>
    public bool IsShowing
    {
        get
        {
            Building b = LPUI.OpenPanelBuilding;
            return b != null && b.GetComponentInChildren<Pen>() != null;
        }
    }

    /// <summary>Price of one new long pig right now (rises per act).</summary>
    public int UnitPrice => CurrentPigPrice();

    /// <summary>Long pigs bought by Shift + Buy / Shift+B.</summary>
    public int BulkBuyCount => Mathf.Max(1, Economy.bulkBuyCount);

    /// <summary>Default market weight (PigBalance.marketKg); a pen's own Auto-ship weight wins.</summary>
    public float ReadyWeightKg => Balance.marketKg;

    /// <summary>Market weight of this pen (its Auto-ship weight), else <see cref="ReadyWeightKg"/>.</summary>
    public float MarketWeightOf(IPen pen) => PenSimulation.MarketWeightOf(pen);

    public static float MinSendWeight => Balance.minSlaughterKg;

    /// <summary>
    /// Buys up to <paramref name="count"/> long pigs into <paramref name="pen"/> (same price, same factory, refund at the
    /// hard limit). Returns the number bought.
    /// </summary>
    public int TryBuyUnits(IPen pen, int count) => TryBuyUnits(pen, count, out _);

    /// <summary>Why a pen at capacity takes nobody in Act 1.</summary>
    public const string Act1FullReason = "This pen is full. Build another Pen.";

    /// <summary>As <see cref="TryBuyUnits(IPen,int)"/>; <paramref name="failReason"/> says why it stopped early (null = all bought).</summary>
    public int TryBuyUnits(IPen pen, int count, out string failReason)
    {
        failReason = null;
        if (pen == null || count <= 0) return 0;
        IResources res = Services.Resources;
        if (res == null) { failReason = "The ledger is offline."; return 0; }
        int price = CurrentPigPrice();
        int bought = 0;
        // Balance round 2: stocking above capacity in Act 1 bankrupted exactly the newcomer who trusted "extra snug!".
        // Overstocking unlocks after Act 1 (no season names are shown any more).
        int act1Room = int.MaxValue;
        if (GameState.Act <= 1)
        {
            int alive = 0;
            if (pen.Pigs != null) foreach (LongPigData p in pen.Pigs) if (p != null && p.Alive) alive++;
            act1Room = Mathf.Max(0, pen.Capacity - alive);
            if (act1Room <= 0)
            {
                failReason = Act1FullReason;
                Play(errorClip);
                return 0;
            }
        }
        for (int i = 0; i < count; i++)
        {
            if (bought >= act1Room) { failReason = Act1FullReason; break; }
            // Normal TrySpend: a money shortfall raises ResourceManager.SpendFailed, which the HUD (M1) banners.
            if (!res.TrySpend(ResourceType.Money, price))
            {
                int short_ = price - res.Get(ResourceType.Money);
                failReason = "Need " + LPNames.Money(Mathf.Max(1, short_)) + " more (" + LPNames.Money(price) + " per long pig).";
                break;
            }
            LongPigData pig = CreatePig();
            if (!pen.TryAddPig(pig))
            {
                res.Add(ResourceType.Money, price); // refund - the pen is at its hard limit
                failReason = "This pen is full. Build another Pen. (Refunded)";
                break;
            }
            bought++;
        }
        if (bought > 0) Play(buyClip);
        else Play(errorClip);
        return bought;
    }

    /// <summary>
    /// Sends one long pig of <paramref name="pen"/> to the Harvestry (refused under the minimum weight unless it is dead).
    /// Returns false when refused.
    /// </summary>
    public bool TrySendUnit(IPen pen, LongPigData pig)
    {
        if (pen == null || pig == null || !ContainsPig(pen, pig)) return false;
        if (pig.Alive && pig.Weight < MinSendWeight) return false;
        Dispatch(pen, pig);
        Play(sendClip);
        return true;
    }

    /// <summary>Harvest: sends every living long pig at or above the pen's market weight to the Harvestry. Returns how many left.</summary>
    public int SendAllReady(IPen pen)
    {
        if (pen == null || pen.Pigs == null) return 0;
        float kg = MarketWeightOf(pen);
        var ready = new List<LongPigData>();
        foreach (LongPigData p in pen.Pigs)
            if (p != null && p.Alive && p.Weight >= kg && p.Weight >= MinSendWeight) ready.Add(p);
        foreach (LongPigData p in ready) Dispatch(pen, p);
        if (ready.Count > 0) Play(sendClip);
        return ready.Count;
    }

    /// <summary>Living long pigs at or above the pen's market weight.</summary>
    public int ReadyCount(IPen pen)
    {
        if (pen is Pen p) return p.ReadyCount;
        if (pen == null || pen.Pigs == null) return 0;
        int n = 0;
        float kg = MarketWeightOf(pen);
        foreach (var x in pen.Pigs) if (x != null && x.Alive && x.Weight >= kg) n++;
        return n;
    }

    /// <summary>Feedback line after a manual send (the deed stays plain).</summary>
    public static string SentLine(LongPigData pig)
    {
        string label = LongPigNames.DisplayName(pig);
        if (!pig.Alive) return GameState.Act == 1 ? label + " has been gently rehomed to the Harvestry." : "Shrinkage salvaged: " + label + ".";
        if (GameState.Act == 1) return label + " is off to the Harvestry. Every body was somebody.";
        if (GameState.Act == 2) return "Long pig " + label + " sent to the Harvestry.";
        return label + ". Processed. Next.";
    }

    // ------------------------------------------------------------------ trend + wording

    /// <summary>kg per minute over the last sample window (false until two samples exist). Sample at most 4 Hz.</summary>
    public bool TryGetTrend(LongPigData pig, out float kgPerMinute)
    {
        kgPerMinute = 0f;
        if (pig == null) return false;
        float now = Time.time;
        if (!trends.TryGetValue(pig, out TrendSample s))
        {
            trends[pig] = new TrendSample { Time = now, Weight = pig.Weight };
            return false;
        }
        float dt = now - s.Time;
        if (dt >= trendSampleSeconds)
        {
            s.KgPerMinute = (pig.Weight - s.Weight) / dt * 60f;
            s.HasTrend = true;
            s.Time = now;
            s.Weight = pig.Weight;
            trends[pig] = s;
        }
        kgPerMinute = s.KgPerMinute;
        if (now >= nextTrendPrune)
        {
            nextTrendPrune = now + 30f;
            var gone = new List<LongPigData>();
            foreach (var kv in trends) if (Pen.FindPenOf(kv.Key) == null) gone.Add(kv.Key);
            foreach (var g in gone) trends.Remove(g);
        }
        return s.HasTrend;
    }

    private static readonly string[] CalmWords = { "calm", "rooting about", "dozing", "curious", "humming" };

    /// <summary>Plain visible condition words (no score). Worst first, at most three. Severity: 0 calm, 1 warn, 2 bad.</summary>
    public void AppendConditionWords(StringBuilder sb, LongPigData pig, IPen pen, out int severity)
    {
        severity = 0;
        if (!pig.Alive) { sb.Append("motionless"); severity = 2; return; }
        int n = 0, sev = 0;
        void Add(string word, int level)
        {
            if (n >= 3) return;
            if (n > 0) sb.Append(", ");
            sb.Append(word);
            n++;
            if (level > sev) sev = level;
        }
        PigBalanceConfig b = Balance;
        if (pig.Health < 0.2f) Add("collapsing", 2);
        else if (pig.Health < b.sickHealthThreshold) Add("coughing", 2);
        else if (pig.Health < 0.65f) Add("listless", 1);

        if (pig.Stress > 0.85f) Add("bleeding", 2);
        else if (pig.Stress > GameConfig.Instance.PenSimulation.fightStressThreshold) Add("biting", 2);
        else if (pig.Stress > 0.5f) Add("restless", 1);

        if (pig.Weight < b.underweightKg) Add("bony", 1);
        else if (pig.Weight > b.obeseKg) Add("can't stand", 2);
        else if (pig.Weight > b.obeseKg * 0.85f) Add("legs buckling", 1);

        if (pen != null && pen.Pigs != null && pen.Pigs.Count > pen.Capacity && n < 3) Add("pressed to the fence", 1);
        if (n == 0) Add(CalmWords[Mathf.Abs(pig.Id) % CalmWords.Length], 0);
        severity = sev;
    }

    /// <summary>Euphemistic density ladder ("cozy" ... "density optimized 112%").</summary>
    public static string DensityWord(int count, int capacity)
    {
        int cap = Mathf.Max(1, capacity);
        float ratio = count / (float)cap;
        if (ratio > 1f) return GameState.Act == 1 ? "extra snug!" : "density optimized " + Mathf.RoundToInt(ratio * 100f) + "%";
        if (ratio >= 1f) return "snug as can be";
        if (ratio >= 0.8f) return "cozy";
        if (ratio >= 0.4f) return "comfortable";
        return count == 0 ? "empty" : "plenty of room";
    }

    // ------------------------------------------------------------------ helpers

    private void Dispatch(IPen pen, LongPigData pig)
    {
        pen.RemovePig(pig);
        trends.Remove(pig);
        GameEvents.PigSentToButcher?.Invoke(pig);
    }

    private static int CurrentPigPrice() => Economy.PigPrice(GameConfig.Instance.RunSchedule.ClampAct(GameState.Act));

    private static bool ContainsPig(IPen pen, LongPigData pig)
    {
        if (pen.Pigs == null) return false;
        foreach (LongPigData p in pen.Pigs) if (p == pig) return true;
        return false;
    }

    /// <summary>New long pig through the shared pen factory (unique id, Act-1 name bag from LongPigNames).</summary>
    private LongPigData CreatePig()
    {
        PigBalanceConfig b = Balance;
        LongPigData pig = Pen.CreatePig(Random.Range(b.spawnWeightRangeKg.x, b.spawnWeightRangeKg.y));
        pig.Health = Random.Range(b.newPigHealthRange.x, b.newPigHealthRange.y);
        pig.Stress = Random.Range(b.newPigStressRange.x, b.newPigStressRange.y);
        return pig;
    }

    private void Play(AudioClip clip)
    {
        if (clip != null && audioSource != null) audioSource.PlayOneShot(clip);
    }
}
