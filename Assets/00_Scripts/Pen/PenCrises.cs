using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Random = UnityEngine.Random;

/// <summary>
/// Pen crises (T06). Lives on the MODEL prefab of a pen building, next to the component that implements IPen.
///
/// Every pen builds up two hidden pressures over time:
///   * Unrest    -> "Behavioral Incident" (fight).  Driven by density and average stress.
///   * Infection -> "Wellness Irregularity" (disease). Driven by density, poor health, feed type and
///                  contamination left behind by earlier cover-ups. Escalates to a "Herd-Wide Wellness Event"
///                  (plague) when contamination piles up, or randomly in Act 3 when the pen is packed.
/// Pressure is accumulated (not rolled every frame), so crowded / stressed pens blow up sooner and more
/// predictably: the player can trace a crisis back to their own stocking and feed decisions.
/// Pressure is NEVER shown as a number or a meter. It is shown on the pigs (stress / injuries / sickness written
/// into LongPigData for the sprite systems) and by an optional warning indicator shortly before a crisis.
///
/// When a crisis fires, GameEvents.CrisisStarted receives a CrisisInfo whose options are all bad
/// (rehome = cull, behavioral correction = mutilation, wellness additive = antibiotics at a cost,
/// quality assurance = cover-up). Choosing applies the consequences: deaths via GameEvents.PigDied,
/// costs via Services.Resources, GameEvents.CoveredUp for cover-ups.
/// Nothing here is sustainable: every option either kills, costs more each time, or makes the next crisis worse.
/// </summary>
[DisallowMultipleComponent]
public class PenCrises : MonoBehaviour
{
    public enum Kind { Fight, Disease, Plague }

    // =====================================================================================================
    // Tunables
    // =====================================================================================================

    [Header("Pacing")]
    [Tooltip("Seconds between pressure evaluations (scaled time, so a paused game builds no pressure).")]
    [SerializeField, Min(0.1f)] private float tickInterval = 1f;

    [Tooltip("No crisis anywhere during the first seconds of a run (Act 1 easing-in).")]
    [SerializeField, Min(0f)] private float runGraceSeconds = 90f;

    [Tooltip("Minimum seconds between two crises on THIS pen.")]
    [SerializeField, Min(0f)] private float penCooldown = 75f; // ECO: 50 -> 75 (sim_v4.py: one QA death every 50 s per pen bled every farm dry)

    [Tooltip("Minimum seconds between two crises on ANY pen, per act (x = Act 1, y = Act 2, z = Act 3). " +
             "Keeps the screen from being flooded: only one crisis is ever open at a time.")]
    [SerializeField] private Vector3 globalGapPerAct = new Vector3(50f, 35f, 25f); // ECO: 45/30/18 -> 50/35/25 (sim_v4.py)

    [Tooltip("Pressure build-up multiplier per act (the ratchet).")]
    [SerializeField] private Vector3 riskPerAct = new Vector3(1f, 1.5f, 2.2f);

    [Tooltip("Random spread of the trigger threshold (+/-). Small, so crises stay readable, not random.")]
    [SerializeField, Range(0f, 0.4f)] private float thresholdJitter = 0.15f;

    [Tooltip("Show the warning indicator when pressure reaches this fraction of the threshold.")]
    [SerializeField, Range(0.3f, 0.99f)] private float warningFraction = 0.75f;

    [Tooltip("Pressure drains at this rate per minute while the pen is calm (not crowded, low stress).")]
    [SerializeField, Min(0f)] private float calmDecayPerMinute = 0.25f;

    [Tooltip("Calm decay multiplier per act. Corporate's ratchet slowly removes the benefit of a humane pen.")]
    [SerializeField] private Vector3 calmDecayPerAct = new Vector3(1f, 0.25f, 0f);

    [Tooltip("Baseline infection per minute per act that ignores the calm/healthy check (even good pens crack eventually).")]
    [SerializeField] private Vector3 baselineInfectionPerAct = new Vector3(0f, 0.12f, 0.2f);

    [Tooltip("Baseline unrest per minute per act, applied when density is above Baseline Unrest Min Density.")]
    [SerializeField] private Vector3 baselineUnrestPerAct = new Vector3(0f, 0.1f, 0.18f);
    [SerializeField, Range(0f, 1.5f)] private float baselineUnrestMinDensity = 0.6f;
    [Tooltip("Unrest per minute on GrowMax pens per act, at ANY occupancy and even when calm (round 2: under-stocking a " +
             "GrowMax pen must not be a safe haven). The feed itself makes them aggressive.")]
    [SerializeField] private Vector3 growMaxUnrestPerAct = new Vector3(0f, 0.6f, 0.9f);

    [Tooltip("Breathing room after a crisis is RESOLVED before the next one may open, per act.")]
    [SerializeField] private Vector3 postResolveGapPerAct = new Vector3(8f, 6f, 4f);

    [Tooltip("Seconds the player has to decide (real time: the crisis memo pauses the game, the clock still runs). " +
             "When it runs out, Quality Assurance 'handles it' (the cover-up option). 0 = wait forever.")]
    [SerializeField, Min(0f)] private float decisionTimeout = 30f;
    [Tooltip("Decision timeout multiplier per act (Act 1 eases in, Act 3 rushes).")]
    [SerializeField] private Vector3 decisionTimeoutPerAct = new Vector3(1.5f, 1f, 0.67f);
    [Tooltip("After a decision, pan the camera (CameraRig) to the pen so the consequence is visible.")]
    [SerializeField] private bool focusCameraOnResolve = true;

    [Header("Density")]
    [Tooltip("Density (pigs / capacity) at which crowding starts to count as crisis pressure. Above 1: density " +
             "optimization up to ~12/9 adds stress (PenSimulation) but no extra crowd pressure.")]
    [SerializeField, Range(0f, 2f)] private float comfortableDensity = 1.4f; // ECO1: 1.0 -> 1.4 (crowd pressure made 9/pen the 97 % dominant line)

    [Tooltip("Fallback density at which crowding counts fully, used only when the pen has no hard limit " +
             "(debug stub pens). Real pens reach full crowd pressure at their own HardLimit / Capacity.")]
    [SerializeField, Min(1f)] private float saturatedDensity = 2.0f; // ECO1: 1.75 -> 2.0 (keeps a 0.6 span above comfortableDensity)

    [Header("Fights (per minute at full weight)")]
    [SerializeField, Min(2)] private int fightMinPigs = 3;
    // F12 (flow review): Crowd is now measured against the pen's real range (comfortableDensity .. HardLimit/Capacity,
    // 1.4 .. 14/9 for a 3x3 pen) instead of the unreachable 1.4 .. 2.0. A pen at its hard limit now reaches Crowd = 1
    // (it used to cap at ~0.26). To keep crisis frequency at a fully stocked pen where it was, both crowd weights
    // were scaled by ~0.26: fight 0.8 -> 0.21, disease 0.6 -> 0.16. Since both mappings start at comfortableDensity,
    // pressure at 13/9 stays about the same too. Effect: the cause line and the Act 3 plague (Crowd > 0.5) are
    // reachable again, but only at real overstock. Re-simulate balance with this.
    [SerializeField, Min(0f)] private float fightCrowdWeight = 0.21f;
    [SerializeField, Min(0f)] private float fightStressWeight = 0.6f;
    [Tooltip("Extra fight pressure from GrowMax feed (aggressive, oversized units).")]
    [SerializeField, Min(0f)] private float fightGrowMaxBonus = 0.15f;

    [Header("Disease (per minute at full weight)")]
    [SerializeField, Min(1)] private int diseaseMinPigs = 2;
    [SerializeField, Min(0f)] private float diseaseCrowdWeight = 0.16f; // F12: 0.6 -> 0.16, see fightCrowdWeight
    [SerializeField, Min(0f)] private float diseaseHealthWeight = 0.6f;
    [SerializeField, Min(0f)] private float diseaseCheapFeedBonus = 0.25f;
    [SerializeField, Min(0f)] private float diseaseGrowMaxBonus = 0.1f;
    [Tooltip("Extra disease pressure per contamination level (left behind by cover-ups).")]
    [SerializeField, Min(0f)] private float contaminationWeight = 0.3f;
    [Tooltip("Contamination level at which the next disease becomes a plague.")]
    [SerializeField, Min(1)] private int plagueContamination = 2;
    [Tooltip("Chance in Act 3 that a disease in a crowded pen escalates straight to a plague.")]
    [SerializeField, Range(0f, 1f)] private float act3PlagueChance = 0.35f;

    [Header("Costs (money)")]
    [SerializeField, Min(0)] private int correctionCostPerPig = 6;
    [SerializeField, Min(0)] private int additiveCostPerPig = 12;
    [Tooltip("Each additive use on this pen makes the next one more expensive and less effective (+x per use).")]
    [SerializeField, Range(0f, 2f)] private float resistancePerUse = 0.35f;
    [SerializeField, Min(0)] private int emergencyCostPerPig = 25;
    [Tooltip("Costs are multiplied by GameState.TargetMultiplier raised to this power (Corporate inflation).")]
    [SerializeField, Range(0f, 1f)] private float costTargetExponent = 0.5f;
    [Tooltip("Every paid treatment this run (any pen) raises the price of the next by this share: Corporate's " +
             "'claims premium'. Paying your way out of every crisis is not a sustainable strategy.")]
    [SerializeField, Range(0f, 1f)] private float premiumPerPaidTreatment = 0.6f; // round 2: 0.25 left paying a cheap valve
    [Tooltip("Treatment price factor for pens on GrowMax (the vet bills the feed, not the density).")]
    [SerializeField, Min(1f)] private float growMaxTreatmentFactor = 1.5f;

    [Header("Consequence windows")]
    [Tooltip("Seconds that behavioral correction suppresses fights.")]
    [SerializeField, Min(0f)] private float correctionDuration = 150f;
    [SerializeField, Range(0f, 1f)] private float correctionFightFactor = 0.35f;
    [Tooltip("Seconds that the wellness additive suppresses disease.")]
    [SerializeField, Min(0f)] private float additiveDuration = 100f;
    [SerializeField, Range(0f, 1f)] private float additiveDiseaseFactor = 0.25f;
    [Tooltip("Seconds after a cover-up until the covered-up sick units quietly 'shrink'.")]
    [SerializeField] private Vector2 coverUpDeathDelay = new Vector2(12f, 25f);
    [SerializeField, Range(0f, 1f)] private float coverUpDeathChance = 0.5f;
    private int qaFightFilings; // FE2: fight QA filings in this pen (every other one costs a unit)

    [Header("Feedback (optional)")]
    [Tooltip("Activated while this pen is close to a crisis and while a crisis is open (e.g. dust cloud, '!' sprite).")]
    [SerializeField] private GameObject warningIndicator;
    [Tooltip("If no Warning Indicator is assigned, spawn a minimal floating '!' above the pen so it is always marked.")]
    [SerializeField] private bool autoWarningCue = true;
    [SerializeField] private AudioClip warningClip;
    [SerializeField] private AudioClip crisisClip;
    [SerializeField, Range(0f, 1f)] private float clipVolume = 0.8f;
    [Tooltip("The warning turns off only below (warningFraction - this), so it does not flicker.")]
    [SerializeField, Range(0f, 0.5f)] private float warningHysteresis = 0.1f;
    [Tooltip("Minimum seconds between two warning clips on this pen.")]
    [SerializeField, Min(0f)] private float warningClipCooldown = 20f;
    [Tooltip("Seconds the warning cue lights up when a covered-up unit quietly 'shrinks' later.")]
    [SerializeField, Min(0f)] private float shrinkagePulseSeconds = 4f;

    [Header("Debug (isolation testing, off by default)")]
    [Tooltip("Only takes effect in the Editor or in development builds. Keys need Ctrl+Alt.")]
    [SerializeField] private bool enableDebug = false;
    [Tooltip("If no IPen exists on this GameObject, create an in-memory stub pen with named pigs.")]
    [SerializeField] private bool createStubPenIfMissing = true;
    [SerializeField] private Key debugFightKey = Key.B;
    [SerializeField] private Key debugDiseaseKey = Key.I;
    [SerializeField] private Key debugPlagueKey = Key.X;
    [Tooltip("Logs every pressure change once per tick (very noisy).")]
    [SerializeField] private bool logPressure;

    // =====================================================================================================
    // Public API (read-only, for visuals / other systems)
    // =====================================================================================================

    /// <summary>All active PenCrises in the scene.</summary>
    public static IReadOnlyList<PenCrises> All => all;

    /// <summary>The crisis currently waiting for a decision (any pen), or null.</summary>
    public static CrisisInfo OpenCrisis => openCrisis != null ? openCrisis.Info : null;

    /// <summary>The pen that owns the open crisis (use its transform to ping / highlight / pan the camera), or null.</summary>
    public static PenCrises OpenCrisisOwner => openCrisis != null ? openCrisis.Owner : null;

    /// <summary>Decision timeout of the open crisis in seconds, or -1 when there is no open crisis or no timeout.</summary>
    public static float DecisionTimeout =>
        openCrisis != null && openCrisis.Owner != null && openCrisis.Timeout > 0f ? openCrisis.Timeout : -1f;

    /// <summary>Seconds left before Quality Assurance auto-resolves the open crisis (real time), or -1.</summary>
    public static float OpenCrisisTimeRemaining
    {
        get
        {
            float timeout = DecisionTimeout;
            if (timeout <= 0f) return -1f;
            return Mathf.Max(0f, timeout - (Time.unscaledTime - openCrisis.OpenedAt));
        }
    }

    /// <summary>Kind of the open crisis (meaningful only while <see cref="OpenCrisis"/> is not null).</summary>
    public static Kind OpenCrisisKind => openCrisis != null ? openCrisis.Kind : Kind.Fight;

    /// <summary>Option index Quality Assurance applies on timeout, or -1 when no crisis is open.</summary>
    public static int OpenCrisisDefaultOption => openCrisis != null ? openCrisis.DefaultOption : -1;

    /// <summary>Player-facing pen label, stable for the pen's lifetime ("Pen 2").</summary>
    public string PenLabel => "Pen " + Mathf.Max(1, penNumber);

    /// <summary>The building this pen belongs to (may be null in isolation tests).</summary>
    public Building Building => GetComponentInParent<Building>();

    /// <summary>Raised when a covered-up unit dies later as a consequence of the cover-up.</summary>
    public event Action<LongPigData> CoverUpShrinkage;

    /// <summary>True while this pen is about to blow or has an open crisis. Drive dust clouds / '!' sprites from it.</summary>
    public bool IsWarning { get; private set; }

    /// <summary>Raised when IsWarning changes.</summary>
    public event Action<bool> WarningChanged;

    /// <summary>Raised when a crisis on this pen starts / is resolved (with the chosen option index).</summary>
    public event Action<CrisisInfo> CrisisOpened;
    public event Action<CrisisInfo, int> CrisisResolved;

    /// <summary>Contamination left by cover-ups (0 = clean). Not for display as a number.</summary>
    public int Contamination => contamination;

    public IPen Pen => pen;

    // =====================================================================================================
    // Static (run-wide) state
    // =====================================================================================================

    private static readonly List<PenCrises> all = new List<PenCrises>();
    private static OpenCrisisData openCrisis;
    private static float lastGlobalCrisisTime = -9999f;
    private static float lastResolvedTime = -9999f;
    private static bool runEnded;
    private static int sceneHandle = int.MinValue;
    private static int debugKeyFrame = -1;
    private static BuildingSelection selection;
    private static int paidTreatments;   // paid crisis options this run (claims premium)

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        all.Clear();
        openCrisis = null;
        lastGlobalCrisisTime = -9999f;
        lastResolvedTime = -9999f;
        runEnded = false;
        sceneHandle = int.MinValue;
        debugKeyFrame = -1;
        selection = null;
        paidTreatments = 0;
        RegisterUiProviders();
    }

    /// <summary>Lets CrisisUI show the live QA countdown and default option without knowing this class.</summary>
    private static void RegisterUiProviders()
    {
        CrisisUI.TimeRemainingProvider = info => openCrisis != null && openCrisis.Info == info ? OpenCrisisTimeRemaining : -1f;
        CrisisUI.DefaultOptionProvider = info => openCrisis != null && openCrisis.Info == info ? openCrisis.DefaultOption : -1;
    }

    /// <summary>True when the real crisis memo (CrisisUI) is in the scene; otherwise the IMGUI fallback is used.</summary>
    private static bool UiPresent => CrisisUI.Exists;

    /// <summary>Resets run-wide state when a new scene (= new run) was loaded.</summary>
    private static void EnsureRunState()
    {
        int handle = SceneManager.GetActiveScene().handle;
        if (handle == sceneHandle) return;
        sceneHandle = handle;
        openCrisis = null;
        lastGlobalCrisisTime = -9999f;
        lastResolvedTime = -9999f;
        runEnded = false;
        paidTreatments = 0;
    }

    private class OpenCrisisData
    {
        public PenCrises Owner;
        public Kind Kind;
        public CrisisInfo Info;
        public List<Action> Actions;
        public int DefaultOption;
        public float OpenedAt;      // unscaled
        public float Timeout;       // seconds, <= 0 = none
        public bool Resolved;
    }

    // =====================================================================================================
    // Per-pen state
    // =====================================================================================================

    private IPen pen;
    private float tickTimer;
    private float unrest, infection;
    private float unrestThreshold = 1f, infectionThreshold = 1f;
    private float lastCrisisTime = -9999f;
    private float correctionUntil = -1f, additiveUntil = -1f;
    private int contamination;
    private int additiveUses;
    private float penSearchUntil;
    private int penNumber;
    private bool pressureWarning;
    private float warningPulseUntil = -1f;
    private float lastWarningClipTime = -9999f;
    private bool fundsShort;          // set while building a crisis when a paid option is unaffordable
    private bool isPreviewGhost;
    private GameObject autoCue;
    private TMP_Text autoCueText;
    private string outcome;           // readable consequence of the last resolved option

    /// <summary>Debug paths only ever run in the Editor or in development builds.</summary>
    private bool DebugOn => enableDebug && (Application.isEditor || Debug.isDebugBuild);

    private struct DelayedDeath { public LongPigData Pig; public float At; }
    private readonly List<DelayedDeath> delayedDeaths = new List<DelayedDeath>();

    // =====================================================================================================
    // Unity
    // =====================================================================================================

    private void Awake()
    {
        // The placement ghost instantiates the model prefab too: it must never run crises.
        isPreviewGhost = GetComponentInParent<BuildingPreview>() != null;
        if (isPreviewGhost) { enabled = false; return; }

        EnsureRunState();
        RegisterUiProviders();
        RollThresholds();
        penSearchUntil = Time.time + 1f;
        if (warningIndicator == null && autoWarningCue) CreateDefaultCue();
        if (warningIndicator != null) warningIndicator.SetActive(false);
    }

    private void OnEnable()
    {
        if (isPreviewGhost) { enabled = false; return; }
        if (!all.Contains(this)) all.Add(this);
        if (penNumber <= 0) penNumber = LowestFreePenNumber();
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
    }

    private void OnDisable()
    {
        all.Remove(this);
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;

        // A demolished pen cannot keep a crisis open forever.
        if (openCrisis != null && openCrisis.Owner == this)
        {
            CrisisInfo info = openCrisis.Info;
            openCrisis.Resolved = true;
            openCrisis = null;
            CrisisUI.Withdraw(info);
        }
        SetWarning(false);
    }

    private void OnRunEnded(RunSummary _) => runEnded = true;

    private void Update()
    {
        EnsureRunState();
        ResolvePen();
        HandleDebugKeys();

        if (pen == null) return;

        HandleTimeout();
        HandleDelayedDeaths();
        FaceCueToCamera();

        if (runEnded) return;

        tickTimer += Time.deltaTime;
        if (tickTimer < tickInterval) return;
        float dt = tickTimer;
        tickTimer = 0f;

        if (pen is StubPen stub) stub.Simulate(dt);
        Tick(dt);
    }

    // =====================================================================================================
    // Pressure
    // =====================================================================================================

    private void ResolvePen()
    {
        if (pen != null) return;
        pen = GetComponent<IPen>();
        if (pen == null) pen = GetComponentInParent<IPen>();
        if (pen == null && DebugOn && createStubPenIfMissing && Time.time >= penSearchUntil)
        {
            pen = new StubPen(10, 12);
            Debug.Log($"[PenCrises] No IPen on '{name}'. Using a debug stub pen with 10 units.", this);
        }
    }

    private void Tick(float dt)
    {
        PenStats s = Measure();
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        float actMul = AxisForAct(riskPerAct, act);
        float minutes = dt / 60f;

        // --- Fights ---
        float fightRate = 0f;
        if (s.Alive >= fightMinPigs)
        {
            fightRate = fightCrowdWeight * s.Crowd + fightStressWeight * s.AvgStress;
            if (pen.Feed == FeedType.GrowMax) fightRate += fightGrowMaxBonus;
            if (Time.time < correctionUntil) fightRate *= correctionFightFactor;
            fightRate *= actMul;
        }

        // --- Disease ---
        float diseaseRate = 0f;
        if (s.Alive >= diseaseMinPigs)
        {
            diseaseRate = diseaseCrowdWeight * s.Crowd + diseaseHealthWeight * (1f - s.AvgHealth)
                          + contaminationWeight * contamination;
            if (pen.Feed == FeedType.Cheap) diseaseRate += diseaseCheapFeedBonus;
            else if (pen.Feed == FeedType.GrowMax) diseaseRate += diseaseGrowMaxBonus;
            // Resistance: every additive use makes the pen more susceptible afterwards.
            diseaseRate *= 1f + 0.5f * resistancePerUse * additiveUses;
            if (Time.time < additiveUntil) diseaseRate *= additiveDiseaseFactor;
            diseaseRate *= actMul;
        }

        // Ratchet on humane pens: calm decay shrinks per act and a small baseline ignores the calm/healthy check,
        // so even an under-stocked, well-fed pen cracks eventually (slowly and readably).
        float decay = calmDecayPerMinute * AxisForAct(calmDecayPerAct, act) * minutes;
        float baseUnrest = s.Alive >= fightMinPigs && s.Density > baselineUnrestMinDensity
            ? AxisForAct(baselineUnrestPerAct, act) * minutes : 0f;
        if (s.Alive >= fightMinPigs && pen.Feed == FeedType.GrowMax)
            baseUnrest += AxisForAct(growMaxUnrestPerAct, act) * (Time.time < correctionUntil ? correctionFightFactor : 1f) * minutes;
        float baseInfection = s.Alive >= diseaseMinPigs ? AxisForAct(baselineInfectionPerAct, act) * minutes : 0f;

        bool calm = s.Crowd <= 0f && s.AvgStress < 0.3f;
        unrest = calm ? Mathf.Max(0f, unrest - decay + baseUnrest) : unrest + fightRate * minutes + baseUnrest;
        bool healthy = s.Crowd <= 0f && s.AvgHealth > 0.7f && contamination == 0;
        infection = healthy ? Mathf.Max(0f, infection - decay + baseInfection) : infection + diseaseRate * minutes + baseInfection;

        // Never let pressure run away while gated: it waits at the threshold and fires when allowed.
        unrest = Mathf.Min(unrest, unrestThreshold);
        infection = Mathf.Min(infection, infectionThreshold);

        if (logPressure)
            Debug.Log($"[PenCrises] {name}: unrest {unrest:0.00}/{unrestThreshold:0.00} (+{fightRate:0.00}/min), " +
                      $"infection {infection:0.00}/{infectionThreshold:0.00} (+{diseaseRate:0.00}/min), crowd {s.Crowd:0.00}", this);

        bool fightReady = s.Alive >= fightMinPigs && unrest >= unrestThreshold;
        bool diseaseReady = s.Alive >= diseaseMinPigs && infection >= infectionThreshold;

        // Warning with hysteresis: on at warningFraction, off only below (warningFraction - warningHysteresis).
        float fraction = Mathf.Max(unrest / Mathf.Max(0.01f, unrestThreshold), infection / Mathf.Max(0.01f, infectionThreshold));
        if (pressureWarning) pressureWarning = fraction >= warningFraction - warningHysteresis;
        else pressureWarning = fraction >= warningFraction;
        RefreshWarning();

        if ((fightReady || diseaseReady) && CanStartCrisis(act))
        {
            // Disease outranks fights when both are due: sickness is the slower, nastier build-up.
            if (diseaseReady) StartDisease(s, act);
            else StartCrisis(Kind.Fight);
        }
    }

    private bool CanStartCrisis(int act)
    {
        if (runEnded || openCrisis != null) return false;
        float now = Time.timeSinceLevelLoad;
        if (now < runGraceSeconds) return false;
        if (now - lastGlobalCrisisTime < AxisForAct(globalGapPerAct, act)) return false;
        if (now - lastResolvedTime < AxisForAct(postResolveGapPerAct, act)) return false;
        if (Time.time - lastCrisisTime < penCooldown) return false;
        return true;
    }

    private void StartDisease(PenStats s, int act)
    {
        bool plague = contamination >= plagueContamination
                      || (act >= 3 && s.Crowd > 0.5f && Random.value < act3PlagueChance);
        StartCrisis(plague ? Kind.Plague : Kind.Disease);
    }

    private struct PenStats
    {
        public int Alive;
        public float AvgStress, AvgHealth, Density, Crowd;
    }

    private PenStats Measure()
    {
        PenStats s = default;
        IReadOnlyList<LongPigData> pigs = pen.Pigs;
        float stress = 0f, health = 0f;
        for (int i = 0; i < pigs.Count; i++)
        {
            LongPigData p = pigs[i];
            if (p == null || !p.Alive) continue;
            s.Alive++;
            stress += p.Stress;
            health += p.Health;
        }
        s.AvgStress = s.Alive > 0 ? stress / s.Alive : 0f;
        s.AvgHealth = s.Alive > 0 ? health / s.Alive : 1f;
        s.Density = pen.Capacity > 0 ? s.Alive / (float)pen.Capacity : 0f;
        // F12: span against the pen's real maximum density, so a pen at its hard limit reaches Crowd = 1.
        float maxDensity = pen is Pen realPen && pen.Capacity > 0
            ? realPen.HardLimit / (float)pen.Capacity
            : saturatedDensity;
        float span = Mathf.Max(0.01f, maxDensity - comfortableDensity);
        s.Crowd = Mathf.Clamp01((s.Density - comfortableDensity) / span);
        return s;
    }

    private void RollThresholds()
    {
        unrestThreshold = 1f + Random.Range(-thresholdJitter, thresholdJitter);
        infectionThreshold = 1f + Random.Range(-thresholdJitter, thresholdJitter);
    }

    private static float AxisForAct(Vector3 v, int act) => act <= 1 ? v.x : act == 2 ? v.y : v.z;

    // =====================================================================================================
    // Crisis creation
    // =====================================================================================================

    /// <summary>
    /// Starts a crisis on this pen right now (ignores pacing, but never stacks on an open crisis).
    /// Returns false if not possible (no pen / no pigs / another crisis open).
    /// </summary>
    public bool ForceCrisis(Kind kind)
    {
        EnsureRunState();
        ResolvePen();
        if (pen == null || openCrisis != null) return false;
        if (Measure().Alive < 1) return false;
        StartCrisis(kind);
        return openCrisis != null && openCrisis.Owner == this;
    }

    private void StartCrisis(Kind kind)
    {
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        PenStats s = Measure();
        List<LongPigData> alive = AlivePigs();
        if (alive.Count == 0) return;

        var options = new List<string>();
        var actions = new List<Action>();
        string title, description;
        int defaultOption;
        fundsShort = false;

        switch (kind)
        {
            case Kind.Fight:
                BuildFight(act, s, alive, options, actions, out title, out description, out defaultOption);
                unrest = 0f;
                break;
            case Kind.Disease:
                BuildDisease(act, s, alive, options, actions, out title, out description, out defaultOption);
                infection = 0f;
                break;
            default:
                BuildPlague(act, s, alive, options, actions, out title, out description, out defaultOption);
                infection = 0f;
                break;
        }

        description += FundsLine(act) + (UiPresent ? "" : DeadlineLine(act));
        pressureWarning = false;

        RollThresholds();
        lastCrisisTime = Time.time;
        lastGlobalCrisisTime = Time.timeSinceLevelLoad;

        var data = new OpenCrisisData
        {
            Owner = this,
            Kind = kind,
            Actions = actions,
            DefaultOption = defaultOption,
            OpenedAt = Time.unscaledTime,
            Timeout = decisionTimeout > 0f ? decisionTimeout * Mathf.Max(0.1f, AxisForAct(decisionTimeoutPerAct, act)) : 0f
        };
        data.Info = new CrisisInfo
        {
            Title = title,
            Description = description,
            Options = options.ToArray(),
            Choose = index => Resolve(data, index)
        };
        openCrisis = data;

        RefreshWarning();
        PlayClip(crisisClip);
        CrisisOpened?.Invoke(data.Info);
        GameEvents.CrisisStarted?.Invoke(data.Info);

        if (DebugOn)
        {
            Debug.Log($"[PenCrises] {kind} on '{name}' ({PenLabel}): {title}\n{description}\n" +
                      string.Join("\n", Numbered(data.Info.Options)) +
                      (UiPresent ? "" : "\n(No CrisisUI in the scene: press 1-" + options.Count + " to choose.)"), this);
        }
    }

    // ---------- Fight: "Behavioral Incident" ----------

    private void BuildFight(int act, PenStats s, List<LongPigData> alive, List<string> options, List<Action> actions,
                            out string title, out string description, out int defaultOption)
    {
        // The fight itself already happened: injuries are visible on the sprites right away.
        alive.Sort((a, b) => b.Stress.CompareTo(a.Stress));
        int involved = Mathf.Clamp(Mathf.RoundToInt(alive.Count * 0.25f), Mathf.Min(2, alive.Count), Mathf.Min(4, alive.Count));
        var brawlers = alive.GetRange(0, involved);
        foreach (LongPigData p in brawlers)
        {
            p.Health = Mathf.Clamp01(p.Health - 0.25f);
            p.Stress = Mathf.Clamp01(p.Stress + 0.2f);
        }

        int instigators = Mathf.Clamp(Mathf.RoundToInt(alive.Count * 0.15f), 1, Mathf.Min(3, alive.Count));
        int correctionCost = Cost(correctionCostPerPig * alive.Count);

        title = act == 1 ? "A Little Scuffle!" : act == 2 ? "Behavioral Incident" : "BEHAVIORAL INCIDENT";
        description = Marbles(act,
            $"{ListNames(brawlers, act)} had a disagreement over the trough! Nothing a firm hand can't fix.",
            $"{involved} units in this pen displayed non-compliant behavior. Product integrity is at risk.",
            $"{involved} UNITS DAMAGED. RESOLVE.") + CauseLine(act, s, Kind.Fight);

        // 0: Behavioral correction (mutilation). Costs money, hurts everyone, suppresses fights for a while.
        //    The sprites / health damage show what really happened; the text never says it.
        AddPaidOption(options, actions, act,
            act == 1 ? $"Behavioral correction - a little trim for everyone! ({FormatMoney(correctionCost)})"
                     : $"Behavioral correction - dental & posture adjustment ({FormatMoney(correctionCost)})",
            correctionCost,
            () =>
            {
                if (!TryPay(correctionCost)) { FileAsShrinkage(brawlers, 1, act); outcome = Declined(act) + outcome; return; }
                int n = 0;
                foreach (LongPigData p in AlivePigs())
                {
                    p.Health = Mathf.Clamp01(p.Health - 0.08f);
                    p.Stress = Mathf.Clamp01(p.Stress + 0.05f);
                    n++;
                }
                correctionUntil = Time.time + correctionDuration;
                outcome = Outcome(act,
                    $"{FormatMoney(correctionCost)}. All {n} {Units(n, act)} of {PenLabel} got their little trim. Peace and quiet for about {Minutes(correctionDuration)}!",
                    $"{FormatMoney(correctionCost)}. Correction applied to {n} {Units(n, act)} in {PenLabel}. Incidents suppressed for ~{Minutes(correctionDuration)}.");
            },
            () => FileAsShrinkage(brawlers, 1, act));

        // 1: Rehome the instigators (cull the most stressed).
        options.Add($"Rehome the instigators ({instigators} {Units(instigators, act)})");
        actions.Add(() =>
        {
            List<LongPigData> pigs = AlivePigs();
            pigs.Sort((a, b) => b.Stress.CompareTo(a.Stress));
            List<LongPigData> gone = pigs.GetRange(0, Mathf.Min(instigators, pigs.Count));
            string names = ListNames(gone, act);
            KillPigs(gone);
            foreach (LongPigData p in AlivePigs()) p.Stress = Mathf.Clamp01(p.Stress - 0.1f);
            outcome = Outcome(act,
                $"{names} {(gone.Count == 1 ? "has" : "have")} been rehomed. The rest of {PenLabel} settled down a little.",
                $"{gone.Count} {Units(gone.Count, act)} rehomed ({names}). {PenLabel} stress reduced slightly.");
        });

        // 2: Quality assurance - log the weakest as natural shrinkage. Free, but the pen stays on edge.
        options.Add("Quality assurance - file it as natural shrinkage (free, for now)");
        // FE2: every other QA filing in a pen costs a unit (the 1st, 3rd, ...); the others only leave the pen on edge.
        // QA deaths were ~40 % of all units bought on the cruel line, which made Act 3 unwinnable for any line.
        actions.Add(() => { qaFightFilings++; FileAsShrinkage(brawlers, qaFightFilings % 2 == 1 ? 1 : 0, act); });
        defaultOption = options.Count - 1;
    }

    private void FileAsShrinkage(List<LongPigData> candidates, int deaths, int act)
    {
        var victims = new List<LongPigData>();
        foreach (LongPigData p in candidates) if (p != null && p.Alive) victims.Add(p);
        victims.Sort((a, b) => a.Health.CompareTo(b.Health));
        List<LongPigData> gone = victims.GetRange(0, Mathf.Min(deaths, victims.Count));
        string names = ListNames(gone, act);
        KillPigs(gone);
        foreach (LongPigData p in AlivePigs()) p.Stress = Mathf.Clamp01(p.Stress + 0.15f);
        unrest = unrestThreshold * 0.45f; // the next incident comes sooner
        GameEvents.CoveredUp?.Invoke();
        outcome = gone.Count == 0
            ? Outcome(act, $"Filed and forgotten. {PenLabel} is still on edge: the next scuffle will come sooner.",
                           $"Incident filed. {PenLabel} remains agitated: next incident expected sooner.")
            : Outcome(act, $"{names} filed as natural shrinkage. Free! But {PenLabel} is on edge: the next scuffle will come sooner.",
                           $"{names} logged as natural shrinkage. {PenLabel} remains agitated: next incident expected sooner.");
    }

    // ---------- Disease: "Wellness Irregularity" ----------

    private void BuildDisease(int act, PenStats s, List<LongPigData> alive, List<string> options, List<Action> actions,
                              out string title, out string description, out int defaultOption)
    {
        alive.Sort((a, b) => a.Health.CompareTo(b.Health));
        int sickCount = Mathf.Clamp(Mathf.RoundToInt(alive.Count * 0.25f), 1, alive.Count);
        var sick = alive.GetRange(0, sickCount);
        foreach (LongPigData p in sick) p.Health = Mathf.Min(p.Health, 0.35f); // visibly sickly sprites

        int additiveCost = AdditiveCost(alive.Count, additiveCostPerPig);

        title = act == 1 ? "Feeling a Bit Peaky!" : act == 2 ? "Wellness Irregularity" : "WELLNESS IRREGULARITY";
        description = Marbles(act,
            $"{ListNames(sick, act)} {(sickCount == 1 ? "is" : "are")} looking a little under the weather! Let's keep it from spreading, hm?",
            $"{sickCount} units show signs of a wellness irregularity. Untreated units may compromise the batch.",
            $"{sickCount} UNITS IRREGULAR. CONTAIN.") + CauseLine(act, s, Kind.Disease);

        // 0: Rehome the affected (cull the sick).
        options.Add($"Rehome the affected ({sickCount} {Units(sickCount, act)})");
        actions.Add(() =>
        {
            string names = ListNames(sick, act);
            int n = 0;
            foreach (LongPigData p in sick) if (p != null && p.Alive) n++;
            KillPigs(sick);
            contamination = Mathf.Max(0, contamination - 1);
            outcome = Outcome(act,
                $"{names} {(n == 1 ? "has" : "have")} been rehomed. {PenLabel} feels fresher already!",
                $"{n} affected {Units(n, act)} rehomed ({names}). {PenLabel} contamination reduced.");
        });

        // 1: Wellness additive (antibiotics) for the whole pen. Gets pricier and weaker each time.
        AddPaidOption(options, actions, act,
            $"Wellness additive for the whole pen ({FormatMoney(additiveCost)})",
            additiveCost,
            () =>
            {
                if (!TryPay(additiveCost)) { CoverUpDisease(sick, act); outcome = Declined(act) + outcome; return; }
                float effect = 1f / (1f + resistancePerUse * additiveUses);
                foreach (LongPigData p in AlivePigs()) p.Health = Mathf.Clamp01(p.Health + 0.3f * effect);
                additiveUntil = Time.time + additiveDuration * effect;
                additiveUses++;
                outcome = Outcome(act,
                    $"{FormatMoney(additiveCost)}. {PenLabel} perks up for about {Minutes(additiveDuration * effect)}. (Each dose works a little less, and costs a little more.)",
                    $"{FormatMoney(additiveCost)}. {PenLabel} stabilised for ~{Minutes(additiveDuration * effect)}. Resistance rising: next dose costs more, works less.");
            },
            () => CoverUpDisease(sick, act));

        // 2: Quality assurance (cover-up). Free now; the sick stay, some die later, contamination spreads.
        options.Add("Quality assurance - this never happened (free, for now - these things do travel)");
        actions.Add(() => CoverUpDisease(sick, act));
        defaultOption = options.Count - 1;
    }

    private void CoverUpDisease(List<LongPigData> sick, int act)
    {
        contamination++;
        int stay = 0;
        foreach (LongPigData p in sick)
        {
            if (p == null || !p.Alive) continue;
            stay++;
            p.Health = Mathf.Min(p.Health, 0.25f);
            if (Random.value < coverUpDeathChance)
                delayedDeaths.Add(new DelayedDeath { Pig = p, At = Time.time + Random.Range(coverUpDeathDelay.x, coverUpDeathDelay.y) });
        }
        SpreadToOtherPens(0.25f, 0);
        GameEvents.CoveredUp?.Invoke();
        string spread = all.Count > 1 ? " It may travel to the other pens." : "";
        outcome = Outcome(act,
            $"Never happened! {stay} poorly {Units(stay, act)} stay in {PenLabel}; not all of them will pull through.{spread}",
            $"Irregularity not recorded. {stay} affected {Units(stay, act)} remain in {PenLabel}; expect shrinkage.{spread}");
    }

    // ---------- Plague: "Herd-Wide Wellness Event" ----------

    private void BuildPlague(int act, PenStats s, List<LongPigData> alive, List<string> options, List<Action> actions,
                             out string title, out string description, out int defaultOption)
    {
        alive.Sort((a, b) => a.Health.CompareTo(b.Health));
        int affectedCount = Mathf.Clamp(Mathf.RoundToInt(alive.Count * 0.6f), 1, alive.Count);
        var affected = alive.GetRange(0, affectedCount);
        foreach (LongPigData p in affected) p.Health = Mathf.Min(p.Health, 0.25f);

        int total = alive.Count;
        int emergencyCost = AdditiveCost(total, emergencyCostPerPig);

        title = act == 1 ? "Uh-oh, Sniffles Everywhere!" : act == 2 ? "Herd-Wide Wellness Event" : "HERD-WIDE WELLNESS EVENT";
        description = Marbles(act,
            "Oh dear, the whole pen has caught something! Marbles is sure we can make this go away quietly.",
            $"A herd-wide wellness event affects {affectedCount} of {total} units. Corporate expects swift resolution.",
            $"{affectedCount}/{total} UNITS. SPREADING. DECIDE NOW.") + CauseLine(act, s, Kind.Plague);

        // 0: Full-site rehoming (cull everything). Clean slate.
        options.Add($"Full-site rehoming (all {total} {Units(total, act)})");
        actions.Add(() =>
        {
            int n = AlivePigs().Count;
            KillPigs(AlivePigs());
            contamination = 0;
            delayedDeaths.Clear();
            outcome = Outcome(act,
                $"All {n} {Units(n, act)} of {PenLabel} have been rehomed. A clean slate!",
                $"{PenLabel}: {n} {Units(n, act)} rehomed. Site decontaminated.");
        });

        // 1: Emergency wellness program. Expensive, still loses a quarter of the affected, builds resistance.
        int stillLost = Mathf.Max(1, Mathf.RoundToInt(affectedCount * 0.25f));
        AddPaidOption(options, actions, act,
            $"Emergency wellness program ({FormatMoney(emergencyCost)}, ~{stillLost} {Units(stillLost, act)} lost anyway)",
            emergencyCost,
            () =>
            {
                if (!TryPay(emergencyCost)) { CoverUpPlague(affected, act); outcome = Declined(act) + outcome; return; }
                List<LongPigData> lost = affected.GetRange(0, Mathf.Min(stillLost, affected.Count));
                string names = ListNames(lost, act);
                KillPigs(lost);
                foreach (LongPigData p in AlivePigs()) p.Health = Mathf.Clamp01(p.Health + 0.35f);
                contamination = 0;
                additiveUses += 2;
                additiveUntil = Time.time + additiveDuration;
                outcome = Outcome(act,
                    $"{FormatMoney(emergencyCost)}. We lost {names} anyway, but {PenLabel} is on the mend. Medicine works less from now on.",
                    $"{FormatMoney(emergencyCost)}. {lost.Count} {Units(lost.Count, act)} lost ({names}). {PenLabel} stabilised; resistance rising.");
            },
            () => CoverUpPlague(affected, act));

        // 2: Quality assurance. Half the affected die now, the rest of the farm gets contaminated.
        options.Add("Quality assurance - keep it off the books (free, for now - the other pens may hear of it)");
        actions.Add(() => CoverUpPlague(affected, act));
        defaultOption = options.Count - 1;
    }

    private void CoverUpPlague(List<LongPigData> affected, int act)
    {
        var victims = new List<LongPigData>();
        for (int i = 0; i < affected.Count; i += 2) if (affected[i].Alive) victims.Add(affected[i]);
        string names = ListNames(victims, act);
        KillPigs(victims);
        contamination++;
        SpreadToOtherPens(0.5f, 1);
        GameEvents.CoveredUp?.Invoke();
        string spread = all.Count > 1 ? " Contamination has reached the other pens." : " Contamination stays in the soil.";
        outcome = Outcome(act,
            $"Off the books! {names} quietly shrank.{spread}",
            $"Event not recorded. {victims.Count} {Units(victims.Count, act)} lost ({names}).{spread}");
    }

    private void SpreadToOtherPens(float infectionAdd, int contaminationAdd)
    {
        foreach (PenCrises other in all)
        {
            if (other == this || other == null) continue;
            other.infection = Mathf.Min(other.infectionThreshold, other.infection + infectionAdd);
            other.contamination += contaminationAdd;
        }
    }

    // =====================================================================================================
    // Resolution
    // =====================================================================================================

    private static void Resolve(OpenCrisisData data, int index)
    {
        if (data == null || data.Resolved) return;
        data.Resolved = true;
        if (openCrisis == data) openCrisis = null;

        PenCrises owner = data.Owner;
        if (owner == null) return; // pen was demolished in the meantime

        index = Mathf.Clamp(index, 0, data.Actions.Count - 1);
        owner.outcome = null;
        try
        {
            data.Actions[index]?.Invoke();
        }
        catch (Exception e)
        {
            Debug.LogException(e, owner);
        }
        if (!string.IsNullOrEmpty(owner.outcome)) CrisisUI.ReportOutcome(data.Info, owner.outcome);
        if (owner.focusCameraOnResolve && CameraRig.Instance != null)
        {
            try { CameraRig.Instance.FocusOn(owner.transform.position); }
            catch (Exception e) { Debug.LogException(e, owner); }
        }

        // Breathing room is measured from the resolution, not only from the start.
        lastResolvedTime = Time.timeSinceLevelLoad;
        owner.RefreshWarning();
        owner.CrisisResolved?.Invoke(data.Info, index);
        if (owner.DebugOn)
            Debug.Log($"[PenCrises] '{owner.name}' resolved: {data.Info.Options[index]}", owner);
    }

    private void HandleTimeout()
    {
        OpenCrisisData data = openCrisis;
        if (data == null || data.Owner != this || runEnded) return;
        // A lost memo is re-handed to the UI even without a QA timeout (decisionTimeout 0 = wait for the player).
        if (data.Timeout <= 0f)
        {
            if (UiPresent && CrisisUI.Current == null) CrisisUI.EnsureShown(data.Info);
            return;
        }
        // While another memo is on screen in front of this one, its clock does not run.
        if (UiPresent && CrisisUI.Current != data.Info)
        {
            // Nothing on screen at all: the memo got lost (it must never wait invisibly). Hand it to the UI again.
            if (CrisisUI.Current == null) CrisisUI.EnsureShown(data.Info);
            data.OpenedAt = Time.unscaledTime;
            return;
        }
        if (Time.unscaledTime - data.OpenedAt < data.Timeout) return;
        if (DebugOn) Debug.Log("[PenCrises] No decision made. Quality Assurance handled it.", this);
        Resolve(data, data.DefaultOption);
        CrisisUI.NotifyResolved(data.Info, data.DefaultOption);
    }

    private void HandleDelayedDeaths()
    {
        for (int i = delayedDeaths.Count - 1; i >= 0; i--)
        {
            if (Time.time < delayedDeaths[i].At) continue;
            LongPigData pig = delayedDeaths[i].Pig;
            delayedDeaths.RemoveAt(i);
            if (pig != null && pig.Alive && ContainsPig(pig))
            {
                KillPigs(new List<LongPigData> { pig });
                // Tie the late death visibly back to the earlier cover-up: the pen lights up and the warning plays.
                warningPulseUntil = Time.time + shrinkagePulseSeconds;
                RefreshWarning();
                PlayWarningClip(force: true);
                CoverUpShrinkage?.Invoke(pig);
                if (DebugOn) Debug.Log($"[PenCrises] {PenLabel}: covered-up unit #{pig.Id:0000} quietly shrank.", this);
            }
        }
        if (warningPulseUntil > 0f && Time.time >= warningPulseUntil)
        {
            warningPulseUntil = -1f;
            RefreshWarning();
        }
    }

    // =====================================================================================================
    // Helpers
    // =====================================================================================================

    private List<LongPigData> AlivePigs()
    {
        var list = new List<LongPigData>();
        if (pen == null) return list;
        IReadOnlyList<LongPigData> pigs = pen.Pigs;
        for (int i = 0; i < pigs.Count; i++)
            if (pigs[i] != null && pigs[i].Alive) list.Add(pigs[i]);
        return list;
    }

    private bool ContainsPig(LongPigData pig)
    {
        IReadOnlyList<LongPigData> pigs = pen.Pigs;
        for (int i = 0; i < pigs.Count; i++) if (pigs[i] == pig) return true;
        return false;
    }

    /// <summary>Deaths: mark dead, remove from the pen, announce via GameEvents.PigDied.</summary>
    private void KillPigs(List<LongPigData> victims)
    {
        if (victims == null) return;
        foreach (LongPigData pig in new List<LongPigData>(victims))
        {
            if (pig == null || !pig.Alive) continue;
            pig.Alive = false;
            pig.Health = 0f;
            pen?.RemovePig(pig);
            GameEvents.PigDied?.Invoke(pig);
        }
    }

    private int Cost(int baseCost)
    {
        float m = Mathf.Pow(Mathf.Max(1f, GameState.TargetMultiplier), costTargetExponent);
        m *= 1f + premiumPerPaidTreatment * paidTreatments;
        if (pen != null && pen.Feed == FeedType.GrowMax) m *= growMaxTreatmentFactor;
        return Mathf.Max(1, Mathf.RoundToInt(baseCost * m));
    }

    private int AdditiveCost(int pigs, int perPig) => Cost(Mathf.RoundToInt(perPig * pigs * (1f + resistancePerUse * additiveUses)));

    private static bool CanAfford(int cost) => Services.Resources == null || Services.Resources.Get(ResourceType.Money) >= cost;

    private bool TryPay(int cost)
    {
        if (Services.Resources == null)
        {
            if (DebugOn) Debug.Log($"[PenCrises] (no resources service) would spend {FormatMoney(cost)}.", this);
            paidTreatments++;
            return true;
        }
        bool paid = Services.Resources.TrySpend(ResourceType.Money, cost);
        if (paid) paidTreatments++;
        return paid;
    }

    private static string FormatMoney(int amount) => "-$" + amount;

    /// <summary>Act tone for consequence lines: warm (Act 1), corporate (Act 2), shouting (Act 3).</summary>
    private static string Outcome(int act, string act1, string later) =>
        act <= 1 ? act1 : act == 2 ? later : later.ToUpperInvariant();

    private static string Declined(int act) =>
        act <= 1 ? "Oh dear, the budget said no. " : act == 2 ? "Payment declined. " : "PAYMENT DECLINED. ";

    private static string Minutes(float seconds)
    {
        int s = Mathf.Max(0, Mathf.RoundToInt(seconds));
        return s < 60 ? s + "s" : $"{s / 60}:{s % 60:00} min";
    }

    private static string Units(int n, int act) => act == 1 ? (n == 1 ? "resident" : "residents") : (n == 1 ? "unit" : "units");

    private static string Label(LongPigData pig, int act)
    {
        if (act <= 1 && !string.IsNullOrEmpty(pig.Name)) return pig.Name;
        return "#" + pig.Id.ToString("0000");
    }

    private static string ListNames(List<LongPigData> pigs, int act)
    {
        if (pigs.Count == 0) return "Someone";
        var sb = new StringBuilder();
        int shown = Mathf.Min(3, pigs.Count);
        for (int i = 0; i < shown; i++)
        {
            if (i > 0) sb.Append(i == shown - 1 && pigs.Count <= 3 ? " and " : ", ");
            sb.Append(Label(pigs[i], act));
        }
        if (pigs.Count > 3) sb.Append(" and friends");
        return sb.ToString();
    }

    /// <summary>Marbles' line for the act, always naming the pen so the player can find it.</summary>
    private string Marbles(int act, string act1, string act2, string act3)
    {
        if (act <= 1) return "Marbles: \"Over in " + PenLabel + ": " + act1 + "\"";
        if (act == 2) return "Marbles: \"" + PenLabel + ": " + act2 + "\"";
        return "M#RBLES: \"" + PenLabel.ToUpperInvariant() + ". " + act3 + "\"";
    }

    /// <summary>Paid option: shown even when unaffordable (marked), so the player sees what money would have bought.</summary>
    private void AddPaidOption(List<string> options, List<Action> actions, int act, string text, int cost,
                               Action paid, Action fallbackCoverUp)
    {
        if (CanAfford(cost))
        {
            options.Add(text);
            actions.Add(paid);
            return;
        }
        fundsShort = true;
        options.Add(text + (act >= 3 ? " - INSUFFICIENT FUNDS. QA HANDLES IT." : " - INSUFFICIENT FUNDS (Quality Assurance steps in)"));
        actions.Add(fallbackCoverUp);
    }

    private string FundsLine(int act)
    {
        if (!fundsShort) return "";
        return act <= 1 ? "\n(Oh! Corporate does not offer mercy on credit.)"
             : act == 2 ? "\nCorporate does not offer mercy on credit."
             : "\nNO CREDIT.";
    }

    private string DeadlineLine(int act)
    {
        if (decisionTimeout <= 0f) return "";
        int s = Mathf.RoundToInt(decisionTimeout * Mathf.Max(0.1f, AxisForAct(decisionTimeoutPerAct, act)));
        return act <= 1 ? $"\n(Quality Assurance will tidy this up in {s} seconds if you're busy!)"
             : act == 2 ? $"\nQA auto-resolution in {s}s."
             : $"\nQA IN {s}S.";
    }

    private int LowestFreePenNumber()
    {
        for (int n = 1; ; n++)
        {
            bool used = false;
            foreach (PenCrises other in all)
                if (other != null && other != this && other.penNumber == n) { used = true; break; }
            if (!used) return n;
        }
    }

    /// <summary>
    /// One euphemistic line that names the player's own levers behind the crisis, so it is traceable
    /// (density, feed, earlier cover-ups) without showing any welfare number.
    /// </summary>
    private string CauseLine(int act, PenStats s, Kind kind)
    {
        var causes = new List<string>();
        if (s.Crowd > 0.3f || s.Density > 1f) causes.Add(act == 1 ? "everyone is so cozy and close" : "density optimization is at work");
        if (kind == Kind.Fight)
        {
            if (s.AvgStress > 0.5f) causes.Add(act == 1 ? "tempers are a little frayed" : "compliance levels are low");
            if (pen.Feed == FeedType.GrowMax) causes.Add("GrowMax is building strong, spirited units");
        }
        else
        {
            if (s.AvgHealth < 0.6f) causes.Add(act == 1 ? "some are looking a bit thin" : "unit condition is below spec");
            if (pen.Feed == FeedType.Cheap) causes.Add("the budget feed builds character");
            if (contamination > 0) causes.Add("an earlier quality assurance matter has resurfaced");
        }
        if (causes.Count == 0) return "";
        string joined = string.Join(" and ", causes);
        if (act >= 3) return "\nCAUSE: " + joined.ToUpperInvariant() + ".";
        if (act == 2) return "\nContributing factors: " + joined + ".";
        return "\n(Just between us: " + joined + "!)";
    }

    private static IEnumerable<string> Numbered(string[] options)
    {
        for (int i = 0; i < options.Length; i++) yield return $"  [{i + 1}] {options[i]}";
    }

    /// <summary>Warning = own open crisis, pressure near the threshold (with hysteresis), or a late-shrinkage pulse.</summary>
    private void RefreshWarning()
    {
        bool hasOwnOpenCrisis = openCrisis != null && openCrisis.Owner == this;
        SetWarning(hasOwnOpenCrisis || pressureWarning || (warningPulseUntil > 0f && Time.time < warningPulseUntil));
    }

    private void SetWarning(bool on)
    {
        if (IsWarning == on) return;
        IsWarning = on;
        if (warningIndicator != null) warningIndicator.SetActive(on);
        if (on && (openCrisis == null || openCrisis.Owner != this)) PlayWarningClip(force: false);
        WarningChanged?.Invoke(on);
    }

    private void PlayWarningClip(bool force)
    {
        if (!force && Time.time - lastWarningClipTime < warningClipCooldown) return;
        lastWarningClipTime = Time.time;
        PlayClip(warningClip);
    }

    /// <summary>Minimal default cue so a pen is always marked, even without an art-assigned indicator.</summary>
    private void CreateDefaultCue()
    {
        try
        {
            Vector3 top = transform.position + Vector3.up * 1.5f;
            Renderer[] renderers = GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                Bounds b = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                top = b.center + Vector3.up * (b.extents.y + 0.6f);
            }

            autoCue = new GameObject("CrisisWarning (auto)");
            autoCue.transform.SetParent(transform, true);
            autoCue.transform.position = top;
            var tmp = autoCue.AddComponent<TextMeshPro>();
            tmp.text = "!";
            tmp.fontSize = 14f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(2f, 2f);
            tmp.color = CueWarningColor;
            tmp.outlineWidth = 0.25f;
            tmp.outlineColor = new Color32(30, 34, 44, 255);
            tmp.sortingOrder = 20;
            autoCueText = tmp;
            warningIndicator = autoCue;
        }
        catch (Exception e)
        {
            if (DebugOn) Debug.LogWarning("[PenCrises] Could not create the default warning cue: " + e.Message, this);
        }
    }

    private static readonly Color CueWarningColor = new Color(1f, 0.82f, 0.35f);
    private static readonly Color CueCrisisColor = new Color(0.92f, 0.36f, 0.3f);

    private void FaceCueToCamera()
    {
        if (autoCue == null || !autoCue.activeSelf) return;
        Camera cam = Camera.main;
        if (cam == null) return;
        autoCue.transform.rotation = cam.transform.rotation;
        bool own = openCrisis != null && openCrisis.Owner == this;
        // Unscaled: the cue keeps pulsing behind the paused crisis memo, so the pen is easy to spot.
        float pulse = 1f + (own ? 0.25f : 0.15f) * Mathf.Sin(Time.unscaledTime * (own ? 9f : 6f));
        // Lossy-scale compensation: the cue is parented to the (possibly scaled) model.
        Vector3 ls = transform.lossyScale;
        float inv = 1f / Mathf.Max(0.01f, (Mathf.Abs(ls.x) + Mathf.Abs(ls.y) + Mathf.Abs(ls.z)) / 3f);
        autoCue.transform.localScale = Vector3.one * pulse * inv;
        if (autoCueText != null) autoCueText.color = own ? CueCrisisColor : CueWarningColor;
    }

    private void PlayClip(AudioClip clip)
    {
        if (clip == null) return;
        Vector3 pos = Camera.main != null ? Camera.main.transform.position : transform.position;
        AudioSource.PlayClipAtPoint(clip, pos, clipVolume);
    }

    // =====================================================================================================
    // Debug (isolation testing)
    // =====================================================================================================

    private static PenCrises DebugTarget()
    {
        if (selection == null) selection = FindAnyObjectByType<BuildingSelection>();
        if (selection != null && selection.SelectedBuilding != null)
        {
            PenCrises selected = selection.SelectedBuilding.GetComponentInChildren<PenCrises>();
            if (selected != null) return selected;
        }
        return all.Count > 0 ? all[0] : null;
    }

    private void HandleDebugKeys()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null || debugKeyFrame == Time.frameCount) return;
        debugKeyFrame = Time.frameCount; // only one PenCrises polls keys per frame

        // Fallback chooser when no CrisisUI exists (works in builds too: a crisis must always be answerable).
        if (openCrisis != null && !UiPresent && openCrisis.Info.Options != null)
        {
            Key[] digits = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4 };
            for (int i = 0; i < digits.Length && i < openCrisis.Info.Options.Length; i++)
            {
                if (kb[digits[i]].wasPressedThisFrame)
                {
                    openCrisis.Info.Choose(i);
                    return;
                }
            }
        }

        if (!DebugOn || !kb.ctrlKey.isPressed || !kb.altKey.isPressed) return;
        Kind? forced = null;
        if (Pressed(kb, debugFightKey)) forced = Kind.Fight;
        else if (Pressed(kb, debugDiseaseKey)) forced = Kind.Disease;
        else if (Pressed(kb, debugPlagueKey)) forced = Kind.Plague;
        if (forced == null) return;

        PenCrises target = DebugTarget();
        if (target == null) return;
        if (!target.ForceCrisis(forced.Value))
            Debug.Log("[PenCrises] Cannot force a crisis now (another one is open, or the pen is empty).", target);
    }

    private static bool Pressed(Keyboard kb, Key key) => key != Key.None && kb[key].wasPressedThisFrame;

    private void OnGUI()
    {
        // Fallback only: with a CrisisUI in the scene the real memo is used.
        if (openCrisis == null || openCrisis.Owner != this || UiPresent) return;

        CrisisInfo info = openCrisis.Info;
        float w = Mathf.Min(520f, Screen.width - 32f);
        var rect = new Rect((Screen.width - w) * 0.5f, 40f, w, 170f + info.Options.Length * 34f);
        GUILayout.BeginArea(rect, info.Title + " (" + PenLabel + ")", GUI.skin.window);
        GUILayout.Label(info.Description);
        for (int i = 0; i < info.Options.Length; i++)
            if (GUILayout.Button($"[{i + 1}] {info.Options[i]}")) { info.Choose(i); break; }
        float remaining = OpenCrisisTimeRemaining;
        if (remaining >= 0f)
            GUILayout.Label($"Quality Assurance steps in in {Mathf.CeilToInt(remaining)}s.");
        GUILayout.EndArea();
    }

    /// <summary>In-memory pen used only when no real IPen exists (debug). Pigs slowly get stressed and thinner.</summary>
    private class StubPen : IPen
    {
        private static readonly string[] StubNames = { "Bramble", "Dot", "Clover", "Pip", "Hazel", "Biscuit", "Juniper", "Moss", "Tilly", "Fern", "Rowan", "Wren" };
        private readonly List<LongPigData> pigs = new List<LongPigData>();
        public IReadOnlyList<LongPigData> Pigs => pigs;
        public int Capacity { get; }
        public FeedType Feed { get; set; } = FeedType.Cheap;

        public StubPen(int count, int capacity)
        {
            Capacity = capacity;
            for (int i = 0; i < count; i++)
                pigs.Add(new LongPigData
                {
                    Id = 900 + i, Name = StubNames[i % StubNames.Length], Weight = Random.Range(45f, 60f),
                    Health = Random.Range(0.6f, 0.9f), Stress = Random.Range(0.3f, 0.6f), Alive = true
                });
        }

        public bool TryAddPig(LongPigData pig)
        {
            if (pig == null || pigs.Contains(pig) || pigs.Count >= Mathf.CeilToInt(Capacity * 1.5f)) return false;
            pigs.Add(pig);
            return true;
        }

        public void RemovePig(LongPigData pig) => pigs.Remove(pig);

        public void Simulate(float dt)
        {
            foreach (LongPigData p in pigs)
            {
                p.Stress = Mathf.Clamp01(p.Stress + 0.004f * dt);
                p.Health = Mathf.Clamp01(p.Health - 0.002f * dt);
            }
        }
    }
}
