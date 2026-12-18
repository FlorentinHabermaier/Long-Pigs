using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// T13 - Run tracking and run end (UI 1.0, plan 2.8).
///
/// Listens to GameEvents and tallies the run into a RunSummary:
///   processed, died, covered up, orders met / missed, first names seen.
/// Run end (exactly one per run, after that the tally is frozen):
///   - FIRED: <see cref="BrokeRule"/> calls <see cref="EndRun"/>(false) when the farm is broke -> GameEvents.GameOver.
///   - PROMOTED: ActChanged(4) (the 20:00 clock ran out) -> EndRun(true) -> GameEvents.Promoted.
///   Missed orders only count (no strikes). LPGameFlow.EndReason is set before the event fires.
/// Persistence (PlayerPrefs, survives restarts):
///   - Manager number: starts at 1, increments on the next run after being fired
///     ("A replacement manager has been assigned.").
///   - Cumulative body count: every processed or dead long pig, across all runs.
///     Written the moment it happens, so quitting does not erase anyone.
///   - A run counts as "in progress" from LPGameFlow.StartRun (not while the main menu shows). Leaving a run
///     voluntarily (pause menu MAIN MENU, restart / scene reload, quitting the app) is NOT a termination: only a
///     real end (FIRED via BrokeRule, PROMOTED at 20:00) touches the manager number / termination counter.
/// Nothing here is shown during play; the full tally is only handed over at the end (RunSummary).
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

    /// <summary>Fired whenever any tally value changes (cheap, for optional HUD widgets).</summary>
    public static event Action TallyChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => TallyChanged = null;

    /// <summary>Current manager number from PlayerPrefs (works without an instance, e.g. in a menu).</summary>
    public static int PersistentManagerNumber => Mathf.Max(1, PlayerPrefs.GetInt(PrefManagerNumber, 1));
    /// <summary>Every body across every run, including the current one.</summary>
    public static int LifetimeBodyCount => Mathf.Max(0, PlayerPrefs.GetInt(PrefBodyCount, 0));
    public static int LifetimeRunsStarted => PlayerPrefs.GetInt(PrefRunsStarted, 0);
    public static int LifetimeTerminations => PlayerPrefs.GetInt(PrefTerminations, 0);
    public static int LifetimePromotions => PlayerPrefs.GetInt(PrefPromotions, 0);

    // ------------------------------------------------------------ inspector

    [Header("Run end")]
    [Tooltip("Act value of GameEvents.ActChanged that means 'time is up' and promotes the player.")]
    [SerializeField] private int timeUpAct = 4;
    [Tooltip("A promoted manager also leaves the farm, so the next run gets a new manager number. " +
             "Off by default: the GDD only replaces managers after a termination.")]
    [SerializeField] private bool replaceManagerAfterPromotion = false;

    [Header("Names")]
    [Tooltip("Periodically read pigs from every IPen in the scene so names the player SAW are remembered, " +
             "even if the being later shows up as an ID (Act 2+).")]
    [SerializeField] private bool scanPensForNames = true;
    [SerializeField, Min(0.25f)] private float penScanIntervalSeconds = 2f;
    [Tooltip("Upper bound for RunSummary.FirstNames (one entry per body, in order of death / processing).")]
    [SerializeField, Min(1)] private int maxFirstNames = 500;
    [Tooltip("First tokens that are labels, not names (e.g. 'Unit #0347').")]
    [SerializeField] private string[] nonNameTokens = { "Unit", "Subject", "ID", "Batch", "Lot", "No", "Nr" };

    [Header("Debug (new Input System, hold Ctrl+Alt; editor / development builds only, off by default)")]
    [Tooltip("Ctrl+Alt + M miss order, K complete order, P process pig, D pig dies, U cover-up, " +
             "T time up, B fired (broke), L log summary, R wipe persistent data.")]
    [SerializeField] private bool debugKeys = false;
    [SerializeField] private bool logEvents = true;

    // ------------------------------------------------------------ run state

    private int processed, died, coveredUp, ordersMet, ordersMissed, ordersReceived, sentToButcher;
    private int managerNumber;
    private bool runEnded, promoted;
    private bool pendingPromotion;
    private bool runMarkedInProgress;
    private bool wasReplacement;

    private readonly HashSet<LongPigData> processedPigs = new HashSet<LongPigData>();
    private readonly HashSet<LongPigData> deadPigs = new HashSet<LongPigData>();
    private readonly Dictionary<LongPigData, string> nameByPig = new Dictionary<LongPigData, string>();
    private readonly List<string> firstNames = new List<string>();      // names of the bodies, in order
    private readonly HashSet<LongPigData> namedBodies = new HashSet<LongPigData>();

    private float nextPenScan;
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
    public bool RunEnded => runEnded;
    public bool WasPromoted => promoted;
    /// <summary>True when this run's manager replaced a terminated one.</summary>
    public bool IsReplacementManager => wasReplacement;
    /// <summary>First names of every body of this run (processed or died), in order. Unnamed bodies are not listed.</summary>
    public IReadOnlyList<string> FirstNamesSeen => firstNames;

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
        LPGameFlow.RunStartRequested += OnRunStartRequested;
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
        LPGameFlow.RunStartRequested -= OnRunStartRequested;
    }

    private void Start()
    {
        // The run may have been started before this component existed (menu skipped on "Try again").
        if (LPGameFlow.RunStarted) MarkRunInProgress();
        nextPenScan = Time.unscaledTime + 0.5f;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        // Scene reload (MAIN MENU, restart / Try again) destroys this tracker: leaving voluntarily is not a walk-out.
        ClearRunInProgress();
        PlayerPrefs.Save();
    }

    private void OnApplicationQuit()
    {
        // Quitting the app (or stopping Play mode) mid-run is not a termination either.
        ClearRunInProgress();
        PlayerPrefs.Save();
    }

    private void ClearRunInProgress()
    {
        if (!runMarkedInProgress) return;
        runMarkedInProgress = false;
        PlayerPrefs.SetInt(PrefRunInProgress, 0);
    }

    private void Update()
    {
        if (scanPensForNames && !runEnded && Time.unscaledTime >= nextPenScan)
        {
            nextPenScan = Time.unscaledTime + penScanIntervalSeconds;
            ScanPens();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (debugKeys) HandleDebugKeys();
#endif
    }

    private void LateUpdate()
    {
        // Promotion fires one step after ActChanged(4), so every other ActChanged listener finishes first
        // and the end screen never interrupts another handler halfway.
        if (pendingPromotion) { pendingPromotion = false; EndRun(true); }
    }

    // ------------------------------------------------------------ persistence

    private void BeginRunPersistence()
    {
        // Only a real end sets this: EndRun(false) (fired) or a promotion with replaceManagerAfterPromotion.
        // A stale RunInProgress flag (left run via menu / restart / quit, or a crash) is ignored on purpose.
        bool replacement = PlayerPrefs.GetInt(PrefReplacementPending, 0) == 1;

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
        // The previous session's flag is consumed; this scene's run is marked when it really starts (not in the menu).
        PlayerPrefs.SetInt(PrefRunInProgress, 0);
        PlayerPrefs.Save();

        Log($"Manager #{managerNumber}{(replacement ? " (replacement)" : "")} assigned, lifetime bodies {LifetimeBodyCount}.");
    }

    private void OnRunStartRequested(bool tutorial) => MarkRunInProgress();

    /// <summary>The run really started (LPGameFlow.StartRun): quitting from now on counts as walking out.</summary>
    private void MarkRunInProgress()
    {
        if (runMarkedInProgress || runEnded) return;
        runMarkedInProgress = true;
        PlayerPrefs.SetInt(PrefRunInProgress, 1);
        PlayerPrefs.SetInt(PrefRunsStarted, LifetimeRunsStarted + 1);
        PlayerPrefs.Save();
        Log($"Run started. Manager #{managerNumber}.");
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
        if (runEnded) return;
        // UI 1.0: missed orders only count (the penalty is OrderManager's); no strikes, no game over.
        ordersMissed++;
        Log($"Order missed ({ordersMissed} this run).");
        TallyChanged?.Invoke();
    }

    private void OnActChanged(int act)
    {
        if (runEnded) return;
        if (act >= timeUpAct) pendingPromotion = true;
    }

    // ------------------------------------------------------------ run end

    /// <summary>
    /// Ends the run once (later calls are ignored): promoted = 20:00 reached (GameEvents.Promoted), otherwise fired
    /// (GameEvents.GameOver; BrokeRule). Sets <see cref="LPGameFlow.EndReason"/> first, then saves the persistent
    /// counters, then fires the event (listeners isolated).
    /// </summary>
    public void EndRun(bool promoted)
    {
        if (runEnded) return;
        runEnded = true;
        pendingPromotion = false;
        this.promoted = promoted;
        LPGameFlow.EndReason = promoted ? LPGameFlow.ReasonPromoted : LPGameFlow.ReasonBroke;

        if (promoted)
        {
            PlayerPrefs.SetInt(PrefReplacementPending, replaceManagerAfterPromotion ? 1 : 0);
            PlayerPrefs.SetInt(PrefPromotions, LifetimePromotions + 1);
        }
        else
        {
            PlayerPrefs.SetInt(PrefReplacementPending, 1);
            PlayerPrefs.SetInt(PrefTerminations, LifetimeTerminations + 1);
        }
        PlayerPrefs.SetInt(PrefRunInProgress, 0);
        PlayerPrefs.Save();

        RunSummary summary = BuildSummary();
        Log((promoted ? "PROMOTED - Regional Manager. " : "FIRED - the farm went broke. ") + SummaryLine(summary));
        if (promoted) LPEvents.Each(GameEvents.Promoted, h => h(summary));
        else LPEvents.Each(GameEvents.GameOver, h => h(summary));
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
        if (kb.bKey.wasPressedThisFrame) EndRun(false);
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
