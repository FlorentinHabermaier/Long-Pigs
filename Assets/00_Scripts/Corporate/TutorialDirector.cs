using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// UI 1.0 tutorial (plan 2.10): Butch walks the new manager through the first farm. One sticky Butch line per step
/// (<c>LPButch.ShowSticky</c>, stays until the step is done), the <see cref="LPTutorialPointer"/> on the target, and
/// every step completes on the real event (and is skipped when it is already true).
///
///  0. intro (two lines, clicked through)           LPButch.LineAdvanced
///  1. build a Pen                                    a Pen is placed       (pointer: hammer, then build entry)
///  2. build a Feed Store                             a Feed Store placed
///  3. buy Feed at the Feed Store                     LPGameEvents.FeedBought (Feed, not GrowMax)
///  4. feed the Pen (Feed button, manual feeding)    LPGameEvents.PenFed
///  5. build a Harvestry                              a Harvestry placed
///  6. harvest from the Pen                           GameEvents.PigSentToButcher (or a Pen output belt exists)
///  7. accept the first order (offers released)      OrderManager.OrderAccepted
///  8. ship it                                        LPGameEvents.OrderShipped
///  end: two order slots, offers on, run clock starts, pref <see cref="PrefsSeenKey"/> = 1, <see cref="Finished"/>.
///
/// Started by RunFlow through <see cref="Begin"/> (or by <see cref="LPGameFlow.RunStartRequested"/> with tutorial = true;
/// both are idempotent). Never pauses, never blocks input, never gates a system. Repeats the step line after 40 s
/// without progress. "Skip tutorial" (pause menu) = <see cref="SkipTutorial"/>. Stops at Game Over / Promotion.
/// </summary>
[DefaultExecutionOrder(200)]
[DisallowMultipleComponent]
public class TutorialDirector : MonoBehaviour
{
    public static TutorialDirector Instance { get; private set; }

    /// <summary>Fired with the 0-based index of each finished (or skipped) step.</summary>
    public event Action<int> StepCompleted;
    /// <summary>Fired once when the tutorial is done or skipped (not when the run ends during it).</summary>
    public event Action Finished;

    public const string PrefsSeenKey = "LongPigs.TutorialSeen";

    private enum StepId { Intro, BuildPen, BuildFeedStore, BuyFeed, FeedPen, BuildHarvestry, Harvest, AcceptOrder, ShipOrder }
    private const int StepCount = 9;

    [Header("Flow")]
    [Tooltip("Seconds after Begin() before Butch starts talking.")]
    [SerializeField, Min(0f)] private float startDelay = 1.0f;
    [Tooltip("Repeat the current step line after this many seconds without progress. 0 = never.")]
    [SerializeField, Min(0f)] private float nudgeInterval = 40f;
    [Tooltip("Intro: advance by itself after this many seconds if the player never clicks Butch.")]
    [SerializeField, Min(5f)] private float introTimeout = 45f;
    [Tooltip("Step 6: wait at most this long for the first order to show up before Butch talks about it.")]
    [SerializeField, Min(0f)] private float orderWait = 10f;

    [Header("Debug")]
    [SerializeField] private bool logSteps = false;

    // ------------------------------------------------------------------ texts (ASCII only)

    private const string IntroLine1 =
        "Howdy Human, so you must be the replacement for our manager who had to... relocate? I'm Butch. I handle the knives around here.";
    private const string IntroLine2 = "Corporate wants meat. You want to keep your job. Let's build you a farm.";
    private const string PenLine = "Click the hammer and build a Pen.";
    private const string FeedStoreLine = "They'll get hungry. Build a Feed Store.";
    private const string BuyFeedLine = "Click the Feed Store and buy some Feed.";
    private const string FeedPenLine = "They only eat when you feed them. Click the Pen and press FEED.";
    private const string HarvestryLine = "Now the fun part: build a Harvestry.";
    private static string HarvestLine =>
        $"Click the Pen. Long pigs at {GameConfig.Instance.PigBalance.marketKg:0} kg are ready: press HARVEST.";
    private const string AcceptLine = "An order! Accept it with the green check.";
    private const string ShipLine = "When all numbers turn green, press the check to ship it.";
    private static string EndLine =>
        "That's the job. From now on Corporate sends two orders at a time. Don't go broke, and make it to "
        + LPMenu.Clock(ActManager.Instance != null ? ActManager.Instance.TotalRunSeconds : GameConfig.Instance.RunSchedule.TotalRunSeconds) + ".";

    // ------------------------------------------------------------------ runtime state

    private int step = -1;            // current StepId index, StepCount = finished
    private bool begun;               // Begin() was called
    private bool running;             // talking / tracking steps
    private bool finished;
    private float startTimer;
    private float stepTime;
    private float sinceNudge;
    private bool lineShown;           // the current step's line is on screen
    private int introLine;            // 0 / 1 while in the intro
    private float introLineTime;
    private float lastScan = -99f;

    // flags set by events (persist: already-done steps are skipped)
    private bool fFeedBought, fPenFed, fHarvested, fAccepted, fShipped;
    private int lineAdvances;
    private Action lineHandler;      // cached OnLineAdvanced delegate

    // polled world state
    private Building anyPen, anyFeedStore, anyHarvestry;

    // dependencies
    private OrderManager orders;
    private BuildingSystem buildingSystem;

    /// <summary>0-based index of the current step (== StepCount when done, -1 before the start).</summary>
    public int CurrentStep => step;
    public int TotalSteps => StepCount;
    /// <summary>True while the walkthrough runs (BrokeRule is off, the pause menu offers "Skip tutorial").</summary>
    public bool IsRunning => begun && !finished;
    /// <summary>True while the tutorial can be skipped (= <see cref="IsRunning"/>).</summary>
    public bool CanSkip => IsRunning;
    /// <summary>True once the tutorial was finished or skipped in this run.</summary>
    public bool IsFinished => finished;
    /// <summary>Plain text of the current step line ("" when none).</summary>
    public string CurrentHint => running && step >= 0 && step < StepCount ? LineFor((StepId)step) : "";

    /// <summary>True when the player has finished (or skipped) the tutorial before.</summary>
    public static bool Seen
    {
        get { try { return PlayerPrefs.GetInt(PrefsSeenKey, 0) != 0; } catch { return false; } }
    }

    // ------------------------------------------------------------------ self-bootstrap (idle until Begin)

    private static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        hooked = false;
        ButchLink.Reset();
        OrderLink.Reset();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoCreate()
    {
        if (!hooked)
        {
            hooked = true;
            SceneManager.sceneLoaded += (s, m) => EnsureFor(s);
        }
        EnsureFor(SceneManager.GetActiveScene());
    }

    private static void EnsureFor(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded) return;
        bool gameScene = scene.name == "Game"
                         || FindAnyObjectByType<BuildingSystem>() != null
                         || FindAnyObjectByType<OrderManager>() != null;
        if (!gameScene) return;
        if (Instance != null || FindAnyObjectByType<TutorialDirector>() != null) return;
        var go = new GameObject("TutorialDirector");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<TutorialDirector>();
    }

    /// <summary>The tutorial director of this scene (created on demand).</summary>
    public static TutorialDirector Ensure()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<TutorialDirector>(FindObjectsInactive.Include);
        if (existing != null) return existing;
        return new GameObject("TutorialDirector").AddComponent<TutorialDirector>();
    }

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);   // the scene or the auto-creator already has one
            return;
        }
        Instance = this;
        LPGameFlow.RunStartRequested += OnRunStartRequested;
    }

    private void OnEnable()
    {
        if (Instance != this) return;
        GameEvents.PigSentToButcher += OnPigSent;
        GameEvents.OrderCompleted += OnOrderCompleted;
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
        LPGameEvents.FeedBought += OnFeedBought;
        LPGameEvents.PenFed += OnPenFed;
        LPGameEvents.OrderShipped += OnOrderShipped;
    }

    private void OnDisable()
    {
        GameEvents.PigSentToButcher -= OnPigSent;
        GameEvents.OrderCompleted -= OnOrderCompleted;
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;
        LPGameEvents.FeedBought -= OnFeedBought;
        LPGameEvents.PenFed -= OnPenFed;
        LPGameEvents.OrderShipped -= OnOrderShipped;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        LPGameFlow.RunStartRequested -= OnRunStartRequested;
        if (orders != null)
        {
            orders.OrderAccepted -= OnOrderAccepted;
            orders.OrderFulfilled -= OnOrderFulfilled;
        }
        if (buildingSystem != null) buildingSystem.BuildingPlaced -= OnBuildingPlaced;
        ButchLink.Unhook(lineHandler);
        LPTutorialPointer.Hide();
    }

    // ------------------------------------------------------------------ public API

    /// <summary>
    /// Starts the walkthrough (RunFlow calls it when the run starts with the tutorial on). Idempotent. Sets one order
    /// slot and holds the offers until step 6.
    /// </summary>
    public void Begin()
    {
        if (begun || finished || Instance != this) return;
        begun = true;
        running = false;
        startTimer = 0f;
        step = -1;
        OrderLink.SetSlotCount(GameConfig.Instance.RunRules.tutorialOrderSlots);
        OrderLink.SetOffersHeld(true);
        if (logSteps) Debug.Log("[Tutorial] begin", this);
    }

    /// <summary>Ends the tutorial now (pause menu "Skip tutorial"): two slots, offers on, run clock starts, marked seen.</summary>
    public void SkipTutorial()
    {
        if (!finished && begun) Finish(true);
        else if (!finished) { finished = true; SafeSetSeen(); }
        else SafeSetSeen();
    }

    /// <summary>Forgets that the tutorial was seen (main menu toggle defaults to ON again).</summary>
    public static void ResetSeen()
    {
        try { PlayerPrefs.DeleteKey(PrefsSeenKey); PlayerPrefs.Save(); } catch { }
    }

    // ------------------------------------------------------------------ events

    private void OnRunStartRequested(bool tutorial)
    {
        if (tutorial) Begin();
    }

    private void OnPigSent(LongPigData pig) { if (IsRunning) fHarvested = true; }
    private void OnFeedBought(FeedType type, int units, int spent) { if (IsRunning && type != FeedType.GrowMax && units > 0) fFeedBought = true; }
    private void OnPenFed(Pen pen, int fed) { if (IsRunning && fed > 0) fPenFed = true; }
    private void OnOrderAccepted(Order o) { if (IsRunning) fAccepted = true; }
    private void OnOrderShipped(Order o, int reward) { if (IsRunning) fShipped = true; }
    private void OnOrderFulfilled(Order o) { if (IsRunning) fShipped = true; }
    private void OnOrderCompleted() { if (IsRunning) fShipped = true; }
    private void OnBuildingPlaced(Building b, int cost) { lastScan = -99f; }   // rescan at once
    private void OnLineAdvanced() { lineAdvances++; }

    private void OnRunEnded(RunSummary s)
    {
        if (finished) return;
        // The run ended mid-tutorial: stop quietly (no prefs, no Finished, no slot changes).
        finished = true;
        running = false;
        step = StepCount;
        ButchLink.ClearSticky();
        LPTutorialPointer.Hide();
    }

    // ------------------------------------------------------------------ per frame

    private void Update()
    {
        if (Instance != this || !begun || finished) return;
        float dt = Time.unscaledDeltaTime;

        Rescan();
        if (lineHandler == null) lineHandler = OnLineAdvanced;
        ButchLink.Hook(lineHandler);

        if (!running)
        {
            startTimer += dt;
            if (startTimer < startDelay) return;
            running = true;
            OrderLink.SetSlotCount(GameConfig.Instance.RunRules.tutorialOrderSlots);   // again, in case OrderManager did not exist at Begin()
            OrderLink.SetOffersHeld(true);
            EnterStep(0);
        }

        // Skip forward over everything that is already done.
        int guard = 0;
        while (!finished && step < StepCount && IsDone((StepId)step) && guard++ < StepCount + 1)
            CompleteStep();
        if (finished) return;

        stepTime += dt;
        if (!Blocked()) sinceNudge += dt;

        TickLine(dt);
        TickNudge();
        RefreshPointer();
    }

    private void Rescan()
    {
        if (Time.unscaledTime - lastScan < 0.5f) return;
        lastScan = Time.unscaledTime;

        if (orders == null && OrderManager.Instance != null)
        {
            orders = OrderManager.Instance;
            orders.OrderAccepted += OnOrderAccepted;
            orders.OrderFulfilled += OnOrderFulfilled;
        }
        if (buildingSystem == null)
        {
            buildingSystem = FindAnyObjectByType<BuildingSystem>();
            if (buildingSystem != null) buildingSystem.BuildingPlaced += OnBuildingPlaced;
        }

        anyPen = anyFeedStore = anyHarvestry = null;
        foreach (Building b in FindObjectsByType<Building>(FindObjectsSortMode.None))
        {
            if (b == null || !b.isActiveAndEnabled || b.GetComponentInParent<BuildingPreview>(true) != null) continue;
            if (anyPen == null)
            {
                Pen p = b.GetComponentInChildren<Pen>();
                if (p != null && !p.IsPreview) { anyPen = b; continue; }
            }
            if (anyFeedStore == null && b.GetComponentInChildren<FeedStore>() != null) { anyFeedStore = b; continue; }
            if (anyHarvestry == null && b.GetComponentInChildren<Butcher>() != null) anyHarvestry = b;
        }

        // A Pen with an output belt sends its ready long pigs by itself: counts as harvesting (plan 2.10 step 5).
        if (!fHarvested && step >= (int)StepId.Harvest)
            foreach (Pen p in Pen.All)
                if (p != null && p.HasOutputBelt) { fHarvested = true; break; }

        // Step 6: an order that is already accepted (e.g. accepted before the step) counts.
        if (!fAccepted && orders != null && step >= (int)StepId.AcceptOrder)
            foreach (Order o in orders.Orders)
                if (o != null && o.State == OrderState.Accepted) { fAccepted = true; break; }

    }

    // ------------------------------------------------------------------ steps

    private bool IsDone(StepId id)
    {
        switch (id)
        {
            case StepId.Intro:
                if (introLine >= 2) return true;
                // the player already started building: the intro has done its job
                return anyPen != null || anyFeedStore != null || anyHarvestry != null;
            case StepId.BuildPen: return anyPen != null;
            case StepId.BuildFeedStore: return anyFeedStore != null;
            case StepId.BuyFeed: return fFeedBought;
            case StepId.FeedPen: return fPenFed;
            case StepId.BuildHarvestry: return anyHarvestry != null;
            case StepId.Harvest: return fHarvested;
            case StepId.AcceptOrder: return fAccepted || fShipped;
            case StepId.ShipOrder: return fShipped;
        }
        return true;
    }

    private void EnterStep(int index)
    {
        step = index;
        stepTime = 0f;
        sinceNudge = 0f;
        lineShown = false;
        if (step >= StepCount) { Finish(false); return; }

        StepId id = (StepId)step;
        if (logSteps) Debug.Log($"[Tutorial] step {step}: {id}", this);

        if (id == StepId.AcceptOrder)
        {
            OrderLink.SetOffersHeld(false);   // the mandatory first order arrives in slot 0
            ButchLink.ClearSticky();          // no stale harvest line while the order is on its way
        }
        if (id == StepId.Intro) { introLine = 0; introLineTime = 0f; lineAdvances = 0; }
    }

    private void CompleteStep()
    {
        int done = step;
        if (logSteps) Debug.Log($"[Tutorial] step {done} ({(StepId)done}) done", this);
        try { StepCompleted?.Invoke(done); }
        catch (Exception ex) { Debug.LogException(ex, this); }
        EnterStep(done + 1);
    }

    private void TickLine(float dt)
    {
        StepId id = (StepId)step;

        if (id == StepId.Intro)
        {
            if (!lineShown)
            {
                lineShown = true;
                lineAdvances = 0;
                introLineTime = 0f;
                ShowLine(introLine == 0 ? IntroLine1 : IntroLine2, introLine == 0 ? LPMood.Regular : LPMood.Laughing, true);
                return;
            }
            introLineTime += dt;
            // Clicked through (LPButch.LineAdvanced), or no Butch to click, or the player ignores him for too long.
            float readTime = Mathf.Max(4f, 0.06f * (introLine == 0 ? IntroLine1.Length : IntroLine2.Length)) + 1.5f;
            bool advance = lineAdvances > 0
                           || (!ButchLink.Available && introLineTime >= readTime)
                           || introLineTime >= introTimeout;
            if (!advance) return;
            introLine++;
            lineShown = false;
            return;   // IsDone(Intro) picks up introLine >= 2 next frame
        }

        if (lineShown) return;

        // Step 6: talk about the order once it is actually on the board.
        if (id == StepId.AcceptOrder && !OrderOffered() && stepTime < orderWait) return;

        lineShown = true;
        ShowLine(LineFor(id), MoodFor(id));
    }

    private void TickNudge()
    {
        if (nudgeInterval <= 0f || step <= (int)StepId.Intro || !lineShown) return;
        if (sinceNudge < nudgeInterval) return;
        sinceNudge = 0f;
        ShowLine(LineFor((StepId)step), MoodFor((StepId)step));
    }

    private void RefreshPointer()
    {
        if (step < 0 || step >= StepCount || !lineShown)
        {
            LPTutorialPointer.Hide();
            return;
        }
        switch ((StepId)step)
        {
            case StepId.BuildPen: PointAtBuild(BuildingKind.Pen); break;
            case StepId.BuildFeedStore: PointAtBuild(BuildingKind.FeedStore); break;
            case StepId.BuildHarvestry: PointAtBuild(BuildingKind.Butcher); break;
            case StepId.BuyFeed:
                if (PanelOpenFor<FeedStore>()) PointAtUI(LPTargets.FeedBuy(FeedType.Standard, 5));
                else LPTutorialPointer.PointAt(anyFeedStore);
                break;
            case StepId.FeedPen:
                if (PanelOpenFor<Pen>()) PointAtUI(LPTargets.PenFeed);
                else LPTutorialPointer.PointAt(anyPen);
                break;
            case StepId.Harvest:
                if (PanelOpenFor<Pen>()) PointAtUI(LPTargets.PenHarvest);
                else LPTutorialPointer.PointAt(anyPen);
                break;
            case StepId.AcceptOrder: PointAtUI(LPTargets.OrderAccept(0)); break;
            case StepId.ShipOrder: PointAtUI(LPTargets.OrderShip(0)); break;
            default: LPTutorialPointer.Hide(); break;
        }
    }

    /// <summary>Hammer while the build list is closed, the entry while it is open, nothing while placing.</summary>
    private void PointAtBuild(BuildingKind kind)
    {
        if (buildingSystem != null && buildingSystem.ActivePlacement != null)
        {
            LPTutorialPointer.Hide();
            return;
        }
        string entry = LPTargets.BuildEntry(kind);
        if (LPUI.BuildMenuOpen && LPUI.FindTarget(entry) != null) LPTutorialPointer.PointAt(entry);
        else LPTutorialPointer.PointAt(LPTargets.Hammer);
    }

    private static void PointAtUI(string id) => LPTutorialPointer.PointAt(id);

    private static bool PanelOpenFor<T>() where T : Component
    {
        Building b = LPUI.OpenPanelBuilding;
        return b != null && b.GetComponentInChildren<T>() != null;
    }

    private bool OrderOffered()
    {
        if (orders == null) return false;
        foreach (Order o in orders.Orders)
            if (o != null && (o.State == OrderState.Offered || o.State == OrderState.Accepted)) return true;
        return false;
    }

    private static string LineFor(StepId id)
    {
        switch (id)
        {
            case StepId.Intro: return IntroLine1;
            case StepId.BuildPen: return PenLine;
            case StepId.BuildFeedStore: return FeedStoreLine;
            case StepId.BuyFeed: return BuyFeedLine;
            case StepId.FeedPen: return FeedPenLine;
            case StepId.BuildHarvestry: return HarvestryLine;
            case StepId.Harvest: return HarvestLine;
            case StepId.AcceptOrder: return AcceptLine;
            case StepId.ShipOrder: return ShipLine;
        }
        return "";
    }

    private static LPMood MoodFor(StepId id)
    {
        switch (id)
        {
            case StepId.Intro: return LPMood.Regular;
            case StepId.BuildHarvestry: return LPMood.Cool;
            case StepId.AcceptOrder: return LPMood.Approving;
            default: return LPMood.Explaining;
        }
    }

    /// <summary>Crisis prompts, menus and the end screen hold the nudge clock.</summary>
    private static bool Blocked() => InputGate.MenuOpen || LPCrisis.IsOpen || LPUI.EndScreenShowing;

    /// <summary>Sticky Butch line; <paramref name="clickToContinue"/> shows the continue marker (intro lines).</summary>
    private static void ShowLine(string text, LPMood mood, bool clickToContinue = false)
    {
        if (!ButchLink.ShowSticky(text, mood, clickToContinue)) LPUI.Say(text, mood, 3);
    }

    // ------------------------------------------------------------------ finish

    private void Finish(bool skipped)
    {
        if (finished) return;
        finished = true;
        running = false;
        step = StepCount;
        if (logSteps) Debug.Log(skipped ? "[Tutorial] skipped" : "[Tutorial] finished", this);

        ButchLink.ClearSticky();
        LPTutorialPointer.Hide();
        if (!skipped) LPUI.Say(EndLine, LPMood.Approving, 3);

        OrderLink.SetSlotCount(GameConfig.Instance.RunRules.runOrderSlots);
        OrderLink.SetOffersHeld(false);
        SafeSetSeen();
        // The 20:00 clock starts now: RunFlow (slots 2, offers on, ActManager.StartRun, milestones). Idempotent; RunFlow
        // also listens to Finished.
        RunFlow.StartRunClock();

        try { Finished?.Invoke(); }
        catch (Exception ex) { Debug.LogException(ex, this); }
    }

    private static void SafeSetSeen()
    {
        try { PlayerPrefs.SetInt(PrefsSeenKey, 1); PlayerPrefs.Save(); } catch { }
    }

    // ================================================================== links to other modules

    /// <summary>Butch (M4a LPButch): sticky tutorial lines and the click-through event.</summary>
    private static class ButchLink
    {
        private static Action hooked;

        public static void Reset() { hooked = null; }

        /// <summary>True when an LPButch is alive to show the lines.</summary>
        public static bool Available => LPButch.Instance != null;

        public static bool ShowSticky(string text, LPMood mood, bool clickToContinue = false)
        {
            if (LPButch.Instance == null) return false;
            LPButch.ShowSticky(text, mood, clickToContinue);
            return true;
        }

        public static void ClearSticky() => LPButch.ClearSticky();

        /// <summary>Hooks the handler once (LineAdvanced is static; the subscription is dropped in Unhook).</summary>
        public static void Hook(Action handler)
        {
            if (handler == null || hooked == handler) return;
            Unhook(hooked);
            LPButch.LineAdvanced += handler;
            hooked = handler;
        }

        public static void Unhook(Action handler)
        {
            if (handler == null || hooked != handler) return;
            LPButch.LineAdvanced -= handler;
            hooked = null;
        }
    }

    /// <summary>Order slots / offer hold (M2 OrderManager, plan 2.7). No-op without an OrderManager.</summary>
    private static class OrderLink
    {
        public static void Reset() { }

        public static void SetSlotCount(int n)
        {
            OrderManager om = OrderManager.Instance;
            if (om != null) om.SetSlotCount(n);
        }

        public static void SetOffersHeld(bool held)
        {
            OrderManager om = OrderManager.Instance;
            if (om != null) om.OffersHeld = held;
        }
    }
}
