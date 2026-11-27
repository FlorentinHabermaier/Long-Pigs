using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// T13 - Run tracking and Game Over.
///
/// Listens to GameEvents and tallies the run into a RunSummary:
///   processed, died, covered up, orders met / missed, first names seen.
/// Rules it enforces:
///   - The third missed order (tunable) fires GameEvents.GameOver ("contract terminated").
///   - ActChanged(4) ("time is up") fires GameEvents.Promoted.
///   - Exactly one of the two fires per run; after that the tally is frozen.
/// Persistence (PlayerPrefs, survives restarts):
///   - Manager number: starts at 1, increments on the next run after a Game Over
///     ("A replacement manager has been assigned.").
///   - Cumulative body count: every processed or dead long pig, across all runs.
///     Written the moment it happens, so quitting does not erase anyone.
///
/// This is deliberately NOT a welfare meter. The only number shown during play is the
/// contract strike counter ("performance notices"), which is a clear corporate goal,
/// not a moral score. The full tally is only handed over at the end (RunSummary).
/// </summary>
[DefaultExecutionOrder(-400)]
public class RunTracker : MonoBehaviour
{
    // ------------------------------------------------------------ PlayerPrefs keys

    public const string PrefManagerNumber = "LongPigs.ManagerNumber";
    public const string PrefBodyCount = "LongPigs.BodyCount";
    public const string PrefReplacementPending = "LongPigs.ReplacementPending";
    public const string PrefRunInProgress = "LongPigs.RunInProgress";
    public const string PrefRunsStarted = "LongPigs.RunsStarted";
    public const string PrefTerminations = "LongPigs.Terminations";
    public const string PrefPromotions = "LongPigs.Promotions";

    // ------------------------------------------------------------ static access

    public static RunTracker Instance { get; private set; }

    /// <summary>(missedSoFar, maxMissed). Fired after every missed order, before a possible Game Over.</summary>
    public static event Action<int, int> StrikeReceived;
    /// <summary>Fired whenever any tally value changes (cheap, for optional HUD widgets).</summary>
    public static event Action TallyChanged;

    /// <summary>Current manager number from PlayerPrefs (works without an instance, e.g. in a menu).</summary>
    public static int PersistentManagerNumber => Mathf.Max(1, PlayerPrefs.GetInt(PrefManagerNumber, 1));
    /// <summary>Every body across every run, including the current one.</summary>
    public static int LifetimeBodyCount => Mathf.Max(0, PlayerPrefs.GetInt(PrefBodyCount, 0));
    public static int LifetimeRunsStarted => PlayerPrefs.GetInt(PrefRunsStarted, 0);
    public static int LifetimeTerminations => PlayerPrefs.GetInt(PrefTerminations, 0);
    public static int LifetimePromotions => PlayerPrefs.GetInt(PrefPromotions, 0);

    // ------------------------------------------------------------ inspector

    [Header("Contract")]
    [Tooltip("Missed orders that terminate the contract (GDD: 3).")]
    [SerializeField, Min(1)] private int maxMissedOrders = 3;
    [Tooltip("Act value of GameEvents.ActChanged that means 'time is up' and promotes the player.")]
    [SerializeField] private int timeUpAct = 4;
    [Tooltip("A promoted manager also leaves the farm, so the next run gets a new manager number. " +
             "Off by default: the GDD only replaces managers after a termination.")]
    [SerializeField] private bool replaceManagerAfterPromotion = false;
    [Tooltip("A build that is quit mid-run counts as a termination on next launch (no escaping the counter). " +
             "Never applies in the Editor, where stopping Play mode is normal.")]
    [SerializeField] private bool abandonedRunCountsAsTermination = true;

    [Header("Names")]
    [Tooltip("Periodically read pigs from every IPen in the scene so names the player SAW are remembered, " +
             "even if the being later shows up as an ID (Act 2+).")]
    [SerializeField] private bool scanPensForNames = true;
    [SerializeField, Min(0.25f)] private float penScanIntervalSeconds = 2f;
    [Tooltip("Upper bound for RunSummary.FirstNames (one entry per body, in order of death / processing).")]
    [SerializeField, Min(1)] private int maxFirstNames = 500;
    [Tooltip("First tokens that are labels, not names (e.g. 'Unit #0347').")]
    [SerializeField] private string[] nonNameTokens = { "Unit", "Subject", "ID", "Batch", "Lot", "No", "Nr" };

    [Header("HUD hook (all optional; assigned by the bootstrap or created at runtime)")]
    [Tooltip("If no HUD label was assigned by Start, create a greeting banner and a strike line in the corporate HUD.")]
    [SerializeField] private bool autoCreateHud = true;
    [Tooltip("Shows 'Manager #N' greeting at run start, then hides.")]
    [SerializeField] private TMP_Text greetingLabel;
    [Tooltip("Optional panel toggled together with the greeting. Empty = the label itself.")]
    [SerializeField] private GameObject greetingRoot;
    [SerializeField, Min(0f)] private float greetingVisibleSeconds = 6f;
    [Tooltip("Persistent strike display, e.g. 'Performance notices  ■ □ □'.")]
    [SerializeField] private TMP_Text strikesLabel;
    [SerializeField] private Color strikesNormalColor = new Color(0.82f, 0.86f, 0.90f);
    [SerializeField] private Color strikesFinalColor = new Color(0.90f, 0.55f, 0.45f);
    [SerializeField, Min(0f)] private float strikePulseSeconds = 1.2f;

    [Header("Copy (Marbles / Corporate voice)")]
    [SerializeField] private string greetingFirstRun = "Welcome to Sunny Acres, Manager #{0}! Fill the orders. Three missed orders and Corporate lets you go.";
    [SerializeField] private string greetingReplacement = "Welcome, Manager #{0}! Your predecessor has been... rehomed. Fresh start! Three missed orders, remember.";
    [SerializeField] private string strikesPrefix = "Performance notices";
    [SerializeField] private string strikesFinalSuffix = "  - FINAL NOTICE";
    [Tooltip("Strike glyphs. If the TMP font lacks the squares, use e.g. 'X' and 'o'.")]
    [SerializeField] private string strikeFilledMark = "\u25A0";
    [SerializeField] private string strikeEmptyMark = "\u25A1";

    [Header("Debug (new Input System, hold Ctrl+Alt; editor / development builds only, off by default)")]
    [Tooltip("Ctrl+Alt + M miss order, K complete order, P process pig, D pig dies, U cover-up, " +
             "T time up, L log summary, R wipe persistent data.")]
    [SerializeField] private bool debugKeys = false;
    [SerializeField] private bool logEvents = true;

    // ------------------------------------------------------------ run state

    private int processed, died, coveredUp, ordersMet, ordersMissed, ordersReceived, sentToButcher;
    private int managerNumber;
    private bool runEnded, promoted;
    private bool pendingGameOver, pendingPromotion;
    private bool wasReplacement;

    private readonly HashSet<LongPigData> processedPigs = new HashSet<LongPigData>();
    private readonly HashSet<LongPigData> deadPigs = new HashSet<LongPigData>();
    private readonly Dictionary<LongPigData, string> nameByPig = new Dictionary<LongPigData, string>();
    private readonly List<string> firstNames = new List<string>();      // names of the bodies, in order
    private readonly HashSet<LongPigData> namedBodies = new HashSet<LongPigData>();

    private float nextPenScan;
    private float greetingHideAt = -1f;
    private float strikePulseUntil = -1f;
    private int debugPigCounter;

    // ------------------------------------------------------------ public read API

    public int ManagerNumber => managerNumber;
    public int Processed => processed;
    public int Died => died;
    public int CoveredUp => coveredUp;
    public int OrdersMet => ordersMet;
    public int OrdersMissed => ordersMissed;
    public int OrdersReceived => ordersReceived;
    public int SentToButcher => sentToButcher;
    public int MaxMissedOrders => maxMissedOrders;
    public int StrikesLeft => Mathf.Max(0, maxMissedOrders - ordersMissed);
    public bool IsFinalNotice => !runEnded && ordersMissed == maxMissedOrders - 1;
    public bool RunEnded => runEnded;
    public bool WasPromoted => promoted;
    /// <summary>True when this run's manager replaced a terminated one.</summary>
    public bool IsReplacementManager => wasReplacement;
    /// <summary>First names of every body of this run (processed or died), in order. Unnamed bodies are not listed.</summary>
    public IReadOnlyList<string> FirstNamesSeen => firstNames;

    /// <summary>Assigns HUD labels at runtime (bootstrap). Call before Start; null keeps a label unset.</summary>
    public void SetHudLabels(TMP_Text greeting, TMP_Text strikes, GameObject greetingPanel = null)
    {
        greetingLabel = greeting;
        strikesLabel = strikes;
        greetingRoot = greetingPanel;
        RefreshStrikesLabel();
    }

    public bool HasHud => greetingLabel != null || strikesLabel != null;

    private GameObject GreetingObject => greetingRoot != null ? greetingRoot : (greetingLabel != null ? greetingLabel.gameObject : null);

    /// <summary>Snapshot of the run so far (also valid mid-run, e.g. for a pause screen).</summary>
    public RunSummary BuildSummary()
    {
        return new RunSummary
        {
            Processed = processed,
            Died = died,
            CoveredUp = coveredUp,
            OrdersMet = ordersMet,
            OrdersMissed = ordersMissed,
            ManagerNumber = managerNumber,
            FirstNames = firstNames.ToArray(),
            Promoted = promoted,
        };
    }

    // ------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("RunTracker: second instance found, destroying it.", this);
            Destroy(this);
            return;
        }
        Instance = this;
        BeginRunPersistence();
    }

    private void OnEnable()
    {
        GameEvents.PigSentToButcher += OnPigSentToButcher;
        GameEvents.PigProcessed += OnPigProcessed;
        GameEvents.PigDied += OnPigDied;
        GameEvents.OrderReceived += OnOrderReceived;
        GameEvents.OrderCompleted += OnOrderCompleted;
        GameEvents.OrderMissed += OnOrderMissed;
        GameEvents.CoveredUp += OnCoveredUp;
        GameEvents.ActChanged += OnActChanged;
    }

    private void OnDisable()
    {
        GameEvents.PigSentToButcher -= OnPigSentToButcher;
        GameEvents.PigProcessed -= OnPigProcessed;
        GameEvents.PigDied -= OnPigDied;
        GameEvents.OrderReceived -= OnOrderReceived;
        GameEvents.OrderCompleted -= OnOrderCompleted;
        GameEvents.OrderMissed -= OnOrderMissed;
        GameEvents.CoveredUp -= OnCoveredUp;
        GameEvents.ActChanged -= OnActChanged;
    }

    private void Start()
    {
        if (autoCreateHud && !HasHud)
        {
            TMP_Text strikes = CorporateHud.AddClusterLine("PerformanceNotices", 18f, FontStyles.Normal, 2);
            GameObject panel = CorporateHud.CreateBanner("ManagerGreeting", -152f, 900f, 22f, out TMP_Text greeting);
            greeting.fontStyle = FontStyles.Bold;
            SetHudLabels(greeting, strikes, panel);
        }
        ShowGreeting();
        RefreshStrikesLabel();
        nextPenScan = Time.unscaledTime + 0.5f;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        PlayerPrefs.Save();
    }

    private void OnApplicationQuit()
    {
#if UNITY_EDITOR
        // Stopping Play mode is not an abandoned run.
        if (!runEnded) PlayerPrefs.SetInt(PrefRunInProgress, 0);
#endif
        PlayerPrefs.Save();
    }

    private void Update()
    {
        if (scanPensForNames && !runEnded && Time.unscaledTime >= nextPenScan)
        {
            nextPenScan = Time.unscaledTime + penScanIntervalSeconds;
            ScanPens();
        }

        UpdateHud();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (debugKeys) HandleDebugKeys();
#endif
    }

    private void LateUpdate()
    {
        // End-of-run events are fired one step after the triggering event, so every other
        // OrderMissed / ActChanged listener (strike UI, sounds, Marbles lines) finishes first
        // and the end screen never interrupts another handler halfway.
        if (pendingGameOver) { pendingGameOver = false; FireGameOver(); }
        else if (pendingPromotion) { pendingPromotion = false; FirePromotion(); }
    }

    // ------------------------------------------------------------ persistence

    private void BeginRunPersistence()
    {
        bool replacement = PlayerPrefs.GetInt(PrefReplacementPending, 0) == 1;

        if (!replacement && abandonedRunCountsAsTermination && PlayerPrefs.GetInt(PrefRunInProgress, 0) == 1)
        {
            // The previous manager walked out mid-quarter. Corporate treats that as a termination.
            replacement = true;
            PlayerPrefs.SetInt(PrefTerminations, LifetimeTerminations + 1);
            Log("Previous run was abandoned -> counted as termination.");
        }

        managerNumber = PersistentManagerNumber;
        if (replacement)
        {
            managerNumber++;
            PlayerPrefs.SetInt(PrefManagerNumber, managerNumber);
        }
        else if (!PlayerPrefs.HasKey(PrefManagerNumber))
        {
            PlayerPrefs.SetInt(PrefManagerNumber, managerNumber);
        }

        wasReplacement = replacement;
        PlayerPrefs.SetInt(PrefReplacementPending, 0);
        PlayerPrefs.SetInt(PrefRunInProgress, 1);
        PlayerPrefs.SetInt(PrefRunsStarted, LifetimeRunsStarted + 1);
        PlayerPrefs.Save();

        Log($"Run started. Manager #{managerNumber}{(replacement ? " (replacement)" : "")}, lifetime bodies {LifetimeBodyCount}.");
    }

    private void AddBodyToLifetimeCount()
    {
        // Written immediately (saved at run end / quit): nobody is un-counted by quitting.
        PlayerPrefs.SetInt(PrefBodyCount, LifetimeBodyCount + 1);
    }

    /// <summary>Debug / options menu: wipes manager number, body count and lifetime stats.</summary>
    public static void ResetPersistentData()
    {
        PlayerPrefs.DeleteKey(PrefManagerNumber);
        PlayerPrefs.DeleteKey(PrefBodyCount);
        PlayerPrefs.DeleteKey(PrefReplacementPending);
        PlayerPrefs.DeleteKey(PrefRunInProgress);
        PlayerPrefs.DeleteKey(PrefRunsStarted);
        PlayerPrefs.DeleteKey(PrefTerminations);
        PlayerPrefs.DeleteKey(PrefPromotions);
        PlayerPrefs.Save();
    }

    // ------------------------------------------------------------ event handlers

    private void OnPigSentToButcher(LongPigData pig)
    {
        if (runEnded) return;
        RememberName(pig);
        sentToButcher++;
        TallyChanged?.Invoke();
    }

    private void OnPigProcessed(LongPigData pig)
    {
        if (runEnded) return;
        RememberName(pig);
        // A being is one body: never count the same one twice (processed after dying, double events...).
        if (pig != null && (processedPigs.Contains(pig) || deadPigs.Contains(pig))) return;
        if (pig != null) processedPigs.Add(pig);
        processed++;
        RecordBodyName(pig);
        AddBodyToLifetimeCount();
        Log($"Processed {Describe(pig)} (run {processed}).");
        TallyChanged?.Invoke();
    }

    private void OnPigDied(LongPigData pig)
    {
        if (runEnded) return;
        RememberName(pig);
        if (pig != null && (deadPigs.Contains(pig) || processedPigs.Contains(pig))) return;
        if (pig != null) deadPigs.Add(pig);
        died++;
        RecordBodyName(pig);
        AddBodyToLifetimeCount();
        Log($"Shrinkage: {Describe(pig)} (run {died}).");
        TallyChanged?.Invoke();
    }

    private void OnCoveredUp()
    {
        if (runEnded) return;
        coveredUp++;
        Log($"Quality assurance performed (run {coveredUp}).");
        TallyChanged?.Invoke();
    }

    private void OnOrderReceived()
    {
        if (runEnded) return;
        ordersReceived++;
        TallyChanged?.Invoke();
    }

    private void OnOrderCompleted()
    {
        if (runEnded) return;
        ordersMet++;
        TallyChanged?.Invoke();
    }

    private void OnOrderMissed()
    {
        if (runEnded || pendingGameOver) return;
        ordersMissed++;
        Log($"Order missed: performance notice {ordersMissed}/{maxMissedOrders}.");

        strikePulseUntil = Time.unscaledTime + strikePulseSeconds;
        RefreshStrikesLabel();
        StrikeReceived?.Invoke(ordersMissed, maxMissedOrders);
        TallyChanged?.Invoke();

        if (ordersMissed >= maxMissedOrders) pendingGameOver = true;
    }

    private void OnActChanged(int act)
    {
        if (runEnded) return;
        if (act >= timeUpAct && !pendingGameOver) pendingPromotion = true;
    }

    // ------------------------------------------------------------ run end

    private void FireGameOver()
    {
        if (runEnded) return;
        runEnded = true;
        promoted = false;

        PlayerPrefs.SetInt(PrefReplacementPending, 1);
        PlayerPrefs.SetInt(PrefRunInProgress, 0);
        PlayerPrefs.SetInt(PrefTerminations, LifetimeTerminations + 1);
        PlayerPrefs.Save();

        RunSummary summary = BuildSummary();
        Log($"GAME OVER - contract terminated. {SummaryLine(summary)}");
        RefreshStrikesLabel();
        GameEvents.GameOver?.Invoke(summary);
    }

    private void FirePromotion()
    {
        if (runEnded) return;
        runEnded = true;
        promoted = true;

        PlayerPrefs.SetInt(PrefReplacementPending, replaceManagerAfterPromotion ? 1 : 0);
        PlayerPrefs.SetInt(PrefRunInProgress, 0);
        PlayerPrefs.SetInt(PrefPromotions, LifetimePromotions + 1);
        PlayerPrefs.Save();

        RunSummary summary = BuildSummary();
        Log($"PROMOTED - Regional Manager. {SummaryLine(summary)}");
        RefreshStrikesLabel();
        GameEvents.Promoted?.Invoke(summary);
    }

    // ------------------------------------------------------------ names

    private void ScanPens()
    {
        var behaviours = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
        foreach (var b in behaviours)
        {
            if (!(b is IPen pen)) continue;
            var pigs = pen.Pigs;
            if (pigs == null) continue;
            for (int i = 0; i < pigs.Count; i++) RememberName(pigs[i]);
        }
    }

    private void RememberName(LongPigData pig)
    {
        if (pig == null || nameByPig.ContainsKey(pig)) return;
        string first = ExtractFirstName(pig.Name);
        // Only remember beings once they have a real name; an ID-only being stays unrecorded
        // until (if ever) a name is seen. This mirrors the GDD: names fade into IDs.
        if (first == null) return;
        nameByPig[pig] = first;
    }

    /// <summary>The end screen lists the bodies, not everyone who was ever seen: one entry per dead / processed being.</summary>
    private void RecordBodyName(LongPigData pig)
    {
        if (pig == null || !namedBodies.Add(pig)) return;
        if (!nameByPig.TryGetValue(pig, out string first)) return;
        if (firstNames.Count < maxFirstNames) firstNames.Add(first);
    }

    private string ExtractFirstName(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return null;
        string trimmed = fullName.Trim();
        int space = trimmed.IndexOfAny(new[] { ' ', '\t', '-', '_' });
        string token = space > 0 ? trimmed.Substring(0, space) : trimmed;
        if (token.Length == 0 || !char.IsLetter(token[0]) || token.IndexOf('#') >= 0) return null;
        bool hasDigit = false;
        foreach (char c in token) if (char.IsDigit(c)) { hasDigit = true; break; }
        if (hasDigit) return null;  // "U0347", "LP12" are IDs, not names
        if (nonNameTokens != null)
            foreach (var label in nonNameTokens)
                if (!string.IsNullOrEmpty(label) && string.Equals(token, label, StringComparison.OrdinalIgnoreCase))
                    return null;
        return token;
    }

    private string Describe(LongPigData pig)
    {
        if (pig == null) return "unit (no data)";
        if (nameByPig.TryGetValue(pig, out var n)) return $"{n} (#{pig.Id:D4})";
        return $"#{pig.Id:D4}";
    }

    // ------------------------------------------------------------ HUD

    private void ShowGreeting()
    {
        if (greetingLabel == null) return;
        string format = wasReplacement ? greetingReplacement : greetingFirstRun;
        greetingLabel.text = SafeFormat(format, managerNumber);
        if (GreetingObject != null) GreetingObject.SetActive(true);
        greetingHideAt = greetingVisibleSeconds > 0f ? Time.unscaledTime + greetingVisibleSeconds : -1f;
    }

    private void UpdateHud()
    {
        if (GreetingObject != null && greetingHideAt > 0f && Time.unscaledTime >= greetingHideAt)
        {
            GreetingObject.SetActive(false);
            greetingHideAt = -1f;
        }

        if (strikesLabel != null)
        {
            Color baseColor = IsFinalNotice || runEnded && !promoted ? strikesFinalColor : strikesNormalColor;
            if (strikePulseUntil > 0f && Time.unscaledTime < strikePulseUntil)
            {
                // Short pulse so a new strike is noticed even mid-crisis.
                float t = Mathf.PingPong(Time.unscaledTime * 6f, 1f);
                strikesLabel.color = Color.Lerp(baseColor, strikesFinalColor, t);
                strikesLabel.transform.localScale = Vector3.one * (1f + 0.08f * t);
            }
            else
            {
                strikesLabel.color = baseColor;
                strikesLabel.transform.localScale = Vector3.one;
            }
        }
    }

    private void RefreshStrikesLabel()
    {
        if (strikesLabel == null) return;
        var sb = new System.Text.StringBuilder();
        if (managerNumber > 0) sb.Append("Manager #").Append(managerNumber).Append("  ·  ");
        sb.Append(strikesPrefix);
        sb.Append("  ");
        for (int i = 0; i < maxMissedOrders; i++)
        {
            sb.Append(i < ordersMissed ? strikeFilledMark : strikeEmptyMark);
            if (i < maxMissedOrders - 1) sb.Append(' ');
        }
        if (IsFinalNotice) sb.Append(strikesFinalSuffix);
        strikesLabel.text = sb.ToString();
    }

    private static string SafeFormat(string format, object arg)
    {
        try { return string.Format(format ?? "", arg); }
        catch (FormatException) { return format; }
    }

    // ------------------------------------------------------------ debug

    private void HandleDebugKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        // Ctrl+Alt like every other debug key (agreed convention). K = complete (Ctrl+Alt+C is the crisis memo sample).
        bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
        bool alt = kb.leftAltKey.isPressed || kb.rightAltKey.isPressed;
        if (!ctrl || !alt) return;

        if (kb.mKey.wasPressedThisFrame) GameEvents.OrderMissed?.Invoke();
        if (kb.kKey.wasPressedThisFrame) GameEvents.OrderCompleted?.Invoke();
        if (kb.uKey.wasPressedThisFrame) GameEvents.CoveredUp?.Invoke();
        if (kb.tKey.wasPressedThisFrame) GameEvents.ActChanged?.Invoke(timeUpAct);
        if (kb.pKey.wasPressedThisFrame) GameEvents.PigProcessed?.Invoke(MakeDebugPig());
        if (kb.dKey.wasPressedThisFrame) GameEvents.PigDied?.Invoke(MakeDebugPig());
        if (kb.lKey.wasPressedThisFrame)
            Debug.Log($"[RunTracker] Manager #{managerNumber} | {SummaryLine(BuildSummary())} | " +
                      $"received {ordersReceived}, sent to butcher {sentToButcher} | lifetime bodies {LifetimeBodyCount}, " +
                      $"runs {LifetimeRunsStarted}, terminations {LifetimeTerminations}, promotions {LifetimePromotions}");
        if (kb.rKey.wasPressedThisFrame)
        {
            ResetPersistentData();
            // Keep the current run valid after the wipe.
            PlayerPrefs.SetInt(PrefManagerNumber, managerNumber = 1);
            PlayerPrefs.SetInt(PrefRunInProgress, runEnded ? 0 : 1);
            PlayerPrefs.Save();
            Debug.Log("[RunTracker] Persistent data wiped (manager #1, body count 0).");
        }
    }

    private static readonly string[] DebugNames =
        { "Rosie", "Henry", "Mabel", "Otis", "Clara", "Walter", "June", "Arthur", "Edith", "Frank" };

    private LongPigData MakeDebugPig()
    {
        debugPigCounter++;
        // Act 1 stubs have names, later acts only IDs - matches the GDD and exercises the name filter.
        bool named = GameState.Act <= 1;
        return new LongPigData
        {
            Id = 9000 + debugPigCounter,
            Name = named ? DebugNames[(debugPigCounter - 1) % DebugNames.Length] : $"#{9000 + debugPigCounter:D4}",
            Weight = 80f,
            Health = 0.5f,
            Stress = 0.5f,
            Alive = false,
        };
    }

    private static string SummaryLine(RunSummary s) =>
        $"processed {s.Processed}, died {s.Died}, covered up {s.CoveredUp}, orders met {s.OrdersMet}, " +
        $"missed {s.OrdersMissed}, names {(s.FirstNames != null ? s.FirstNames.Length : 0)}";

    private void Log(string msg)
    {
        if (logEvents) Debug.Log($"[RunTracker] {msg}", this);
    }
}
