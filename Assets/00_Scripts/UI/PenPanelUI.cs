using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// T08 - Pen logic (buy, send, trend, wording). The right-docked pen panel is retired (ui-spec 13, audit A4-1, D5-1):
/// the pen is now shown by the one inspector (<see cref="InspectorUI"/>, view <see cref="PenInspector"/>), which calls
/// into this component. The public code API (tutorial, AutoPlayBot, automation) is unchanged.
///
/// Design notes kept from T08:
/// - There is NO welfare score. A long pig is described only by what you could see standing at the fence:
///   weight, weight trend and a few plain condition words ("coughing", "biting"), worst first.
/// - Act 1 shows names, Act 2+ IDs (LongPigNames.DisplayName), Act 3 lets the old names flicker through.
/// </summary>
[DefaultExecutionOrder(110)]
public class PenPanelUI : MonoBehaviour
{
    [Header("Economy")]
    [SerializeField, Min(0)] private int pigBasePrice = 40;
    [Tooltip("Price increase per act after Act 1 (0.25 = +25% per act). Part of the ratchet.")]
    [SerializeField, Min(0f)] private float priceRisePerAct = 0.0625f; // ECO1: 0.25 -> 0.0625 ($40/42/45: overstocking must be affordable)
    [Tooltip("The 'x5' button (and Shift+B) buys this many at once.")]
    [SerializeField, Min(1)] private int bulkBuyCount = 5;
    [SerializeField] private Vector2 newPigWeightRange = new Vector2(40f, 50f);

    [Header("Condition thresholds")]
    [Tooltip("Fallback market weight (kg) when a pen has no simulation (the pen's own market weight wins).")]
    [SerializeField] private float readyWeightKg = 90f;
    [SerializeField] private float underweightKg = 35f;
    [SerializeField] private float overweightKg = 120f;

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
        InspectorUI.Ensure(); // the pen is drawn by the one inspector
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ------------------------------------------------------------------ public code API (tutorial, automation, inspector)

    /// <summary>True while the inspector shows a pen.</summary>
    public bool IsShowing
    {
        get
        {
            var ui = InspectorUI.Instance;
            return ui != null && ui.IsOpen && ui.Current != null && BuildingRef.Of(ui.Current).Kind == BuildingKind.Pen;
        }
    }

    /// <summary>Width the open inspector occupies from the right screen edge (margin included), in canvas units.</summary>
    public float RightReservedWidth => IsShowing ? InspectorUI.Width + UITheme.SafeMargin : 0f;

    /// <summary>Price of one new unit right now (rises per act).</summary>
    public int UnitPrice => CurrentPigPrice();

    /// <summary>Units bought by the "x5" button / Shift+B.</summary>
    public int BulkBuyCount => bulkBuyCount;

    /// <summary>Weight the UI treats as "market ready" when a pen has no simulation.</summary>
    public float ReadyWeightKg => readyWeightKg;

    /// <summary>Market weight of this pen (its simulation's), else <see cref="ReadyWeightKg"/>.</summary>
    public float MarketWeightOf(IPen pen) => pen is Pen p ? p.AutoShipWeightKg : readyWeightKg;

    public static float MinSendWeight => Butcher.MinSlaughterWeightKg;

    /// <summary>
    /// Buys up to <paramref name="count"/> units into <paramref name="pen"/> (same price, same factory, refund at the
    /// hard limit). Returns the number bought.
    /// </summary>
    public int TryBuyUnits(IPen pen, int count) => TryBuyUnits(pen, count, out _);

    /// <summary>Why a pen at capacity takes nobody in Act 1.</summary>
    public const string Act1FullReason = "Snug as can be. Density optimization unlocks in Q2 - build another pen.";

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
        // Density optimization unlocks in Act 2.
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
            if (!res.TrySpend(ResourceType.Money, price))
            {
                int short_ = price - res.Get(ResourceType.Money);
                failReason = "Need " + UITheme.Money(Mathf.Max(1, short_)) + " more (" + UITheme.Money(price) + " per " + InspectorNames.Unit(false) + "). Deliver an order first.";
                break;
            }
            LongPigData pig = CreatePig();
            if (!pen.TryAddPig(pig))
            {
                res.Add(ResourceType.Money, price); // refund - the pen is at its hard limit
                failReason = GameState.Act == 1
                    ? "Not one more body fits in here. Build another pen. (Refunded)"
                    : "Physical limit reached. Build another pen. (Refunded)";
                break;
            }
            bought++;
        }
        if (bought > 0) Play(buyClip);
        else Play(errorClip);
        return bought;
    }

    /// <summary>
    /// Sends one unit of <paramref name="pen"/> to the Butcher (refused under the Butcher's minimum weight unless it is
    /// dead). Returns false when refused.
    /// </summary>
    public bool TrySendUnit(IPen pen, LongPigData pig)
    {
        if (pen == null || pig == null || !ContainsPig(pen, pig)) return false;
        if (pig.Alive && pig.Weight < MinSendWeight) return false;
        Dispatch(pen, pig);
        Play(sendClip);
        return true;
    }

    /// <summary>Sends every living unit at or above the pen's market weight. Returns how many left.</summary>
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

    /// <summary>Living units at or above the pen's market weight.</summary>
    public int ReadyCount(IPen pen)
    {
        if (pen is Pen p) return p.ReadyCount;
        if (pen == null || pen.Pigs == null) return 0;
        int n = 0;
        foreach (var x in pen.Pigs) if (x != null && x.Alive && x.Weight >= readyWeightKg) n++;
        return n;
    }

    /// <summary>Feedback line after a manual send (Marbles' euphemisms; the deed stays plain).</summary>
    public static string SentLine(LongPigData pig)
    {
        string label = LongPigNames.DisplayName(pig);
        if (!pig.Alive) return GameState.Act == 1 ? label + " has been gently rehomed to the Harvest Barn." : "Shrinkage salvaged: " + label + ".";
        if (GameState.Act == 1) return label + " is off to the Harvest Barn. Every body was somebody.";
        if (GameState.Act == 2) return "Unit " + label + " dispatched for processing.";
        return label + ". Processed. Next.";
    }

    // ------------------------------------------------------------------ trend + wording (read by the inspector)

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
        if (pig.Health < 0.2f) Add("collapsing", 2);
        else if (pig.Health < 0.4f) Add("coughing", 2);
        else if (pig.Health < 0.65f) Add("listless", 1);

        if (pig.Stress > 0.85f) Add("bleeding", 2);
        else if (pig.Stress > 0.7f) Add("biting", 2);
        else if (pig.Stress > 0.5f) Add("restless", 1);

        if (pig.Weight < underweightKg) Add("bony", 1);
        else if (pig.Weight > overweightKg) Add("can't stand", 2);
        else if (pig.Weight > overweightKg * 0.85f) Add("legs buckling", 1);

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

    private int CurrentPigPrice()
    {
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        return Mathf.RoundToInt(pigBasePrice * (1f + (act - 1) * priceRisePerAct));
    }

    private static bool ContainsPig(IPen pen, LongPigData pig)
    {
        if (pen.Pigs == null) return false;
        foreach (LongPigData p in pen.Pigs) if (p == pig) return true;
        return false;
    }

    /// <summary>New unit through the shared pen factory (unique id, Act-1 name bag from LongPigNames).</summary>
    private LongPigData CreatePig()
    {
        LongPigData pig = Pen.CreatePig(Random.Range(newPigWeightRange.x, newPigWeightRange.y));
        pig.Health = Random.Range(0.9f, 1f);
        pig.Stress = Random.Range(0.05f, 0.15f);
        return pig;
    }

    private void Play(AudioClip clip)
    {
        if (clip != null && audioSource != null) audioSource.PlayOneShot(clip);
    }
}
