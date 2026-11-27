using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// First-five-minutes onboarding. Marbles (through <see cref="MarblesUI.PushLine(string, float)"/>) tells the player
/// what to do next, and a "Next step" note at the top of the screen keeps the current goal visible with live status
/// (e.g. "heaviest unit: 78 / 90 kg"). A small callout pin floats over the building the step is about.
///
/// Steps (each advances on the real event, and is skipped when it is already done):
///  1. accept the first order            (OrderManager.OrderAccepted / any non-offered order)
///  2. select the pen                    (BuildingSelection.SelectedBuilding has an IPen)
///  3. send ready units to processing    (GameEvents.PigSentToButcher)
///  4. click the Butcher to collect      (Butcher stored meat drops while the Meat stock rises)
///  5. deliver the order                 (OrderManager.OrderDelivered / GameEvents.OrderCompleted)
///  6. restock the empty pen            (living residents rise again; skipped if the pens still hold residents)
///  7. buy feed at the Feed Store        (FeedStore.PurchaseAttempted: Bought / PartiallyBought)
///  8. build with the toolbar / hotkeys  (BuildingSystem.BuildingPlaced)
///  9. Processing Plant for mince        (a placed ProcessingPlant, then ProcessingPlant.Collected)
/// 10. switch on pen Auto-ship           (Pen.AutoShip / AutomationEvents.AutoShipEnabled; the starter belt is the route)
/// 11. belt the Butcher's output         (a Butcher with an output belt)
/// 12. production choice                 (AutomationEvents.ProductionChoiceChanged, or the plant inspected for 3 s)
/// 13. Shipping Dock                     (a dock with an input belt)
///
/// Pure observer: never pauses, never blocks input, never gates a system. The chevron on the note collapses/expands
/// it; the note body itself never takes clicks (audit A4-4). Lives in UIRoot (HUD layer for the note, WorldMarkers
/// for the pin). Stops at Game Over / Promotion. When Act 2 starts the basics are skipped and only the automation
/// steps remain; Act 3 wraps up silently. Returning players (PlayerPrefs) get the note only, without the Marbles
/// walkthrough. Creates itself in the Game scene if nothing else adds it.
/// </summary>
[DefaultExecutionOrder(200)]
[DisallowMultipleComponent]
public class TutorialDirector : MonoBehaviour
{
    public static TutorialDirector Instance { get; private set; }

    /// <summary>Fired with the 0-based index of each finished (or skipped) step.</summary>
    public event Action<int> StepCompleted;
    /// <summary>Fired once when every step is done (or the tutorial was wrapped up).</summary>
    public event Action Finished;

    public const string PrefsSeenKey = "LongPigs.TutorialSeen";

    private enum StepId { AcceptOrder, SelectPen, SendReady, CollectMeat, Deliver, Restock, BuyFeed, Build, Plant,
                          AutoShip, BeltOut, PlantChoice, Dock }
    private const int StepCount = 13;

    [Header("Flow")]
    [Tooltip("Seconds after scene start before the first step shows (lets the Marbles intro speak first).")]
    [SerializeField, Min(0f)] private float startDelay = 3.5f;
    [Tooltip("Repeat the current hint through Marbles after this many seconds without progress. 0 = never.")]
    [SerializeField, Min(0f)] private float nudgeInterval = 40f;
    [Tooltip("How long a tutorial line stays in Marbles' bubble once typed.")]
    [SerializeField, Min(1f)] private float lineHold = 6.5f;
    [Tooltip("Push the step line anyway after waiting this long for Marbles to finish talking.")]
    [SerializeField, Min(0f)] private float maxWaitForMarbles = 4f;
    [Tooltip("Weight at which the pen panel marks a unit ready (PenPanelUI default).")]
    [SerializeField] private float readyWeightKg = 90f;
    [Tooltip("Run the Marbles walkthrough even if the player has finished it before.")]
    [SerializeField] private bool alwaysFullTutorial = false;

    [Header("Layout")]
    [SerializeField] private float noteTopOffset = 80f;
    [SerializeField] private float noteWidth = 560f;
    [Tooltip("Horizontal offset of the note from the top centre (reference pixels).")]
    [SerializeField] private float noteCenterX = 0f;
    [SerializeField] private int canvasSortOrder = 45;
    [SerializeField] private bool showWorldPointer = true;

    [Header("Debug")]
    [SerializeField] private bool logSteps = false;

    // ------------------------------------------------------------------ colours (greyish-blue, warm "sunny" accent)

    private static Color NoteColor => UITheme.BgPanel;
    private static Color AccentColor => UITheme.Brand;
    private static Color DoneColor => UITheme.Ok;
    private static Color TextColor => UITheme.Text;
    private const string NoteHl = "#F2C38B";      // brand highlight on the dark note
    private const string BubbleHl = "#B4532A";    // highlight on Marbles' cream bubble

    // ------------------------------------------------------------------ runtime state

    private int step;                 // current StepId index, StepCount = finished
    private bool running;
    private bool finished;
    private bool quiet;               // returning player: note only, no Marbles walkthrough
    private float startTimer;
    private float stepTime;
    private float sinceNudge;
    private float waitForMarbles;
    private bool stepLinePending;
    private bool collapsed;
    private float pulse;
    private float doneFlash;
    private float hideAfterFinish = -1f;
    private float lastRescan = -99f;
    private float runTime;

    // flags set by events (persist, so already-done steps are skipped)
    private bool fAccepted, fPenSelected, fPigSent, fMeatCollected, fDelivered, fRestocked, fFeedBought, fBuilt, fPlantBuilt, fPlantCollected;
    private bool fAutoShip, fChoice;
    private float plantInspectedFor;
    private bool saidLighterTip, saidClockLine;   // one-off lessons (F07, F08)

    // polled
    private int prevStoredMeat = -1, prevMeatStock = -1, prevAlive = -1;

    // dependencies
    private OrderManager orders;
    private BuildingSystem buildingSystem;
    private BuildingSelection selection;
    private MarblesUI marbles;
    private readonly HashSet<FeedStore> hookedStores = new HashSet<FeedStore>();
    private readonly HashSet<ProcessingPlant> hookedPlants = new HashSet<ProcessingPlant>();
    private readonly List<FeedStore> stores = new List<FeedStore>();
    private readonly List<ProcessingPlant> plants = new List<ProcessingPlant>();

    // UI (built into UIRoot layers; no own canvas)
    private RectTransform canvasRect;
    private RectTransform pointerLayer;
    private UIButton collapseButton;
    private RectTransform noteRect;
    private Image noteBg, noteAccent;
    private TMP_Text stepLabel, hintText, footerText;
    private CanvasGroup noteGroup;
    private RectTransform pointerRect;
    private TMP_Text pointerText;
    private Image pointerStem;
    private CanvasGroup pointerGroup;
    private RectTransform edgeRect;
    private TMP_Text edgeText;
    private CanvasGroup edgeGroup;
    private string lastHint = "";
    private bool lastCollapsed = true;

    /// <summary>0-based index of the current step (== StepCount when done).</summary>
    public int CurrentStep => step;
    public int TotalSteps => StepCount;
    public bool IsRunning => running && !finished;
    /// <summary>True until the tutorial finished or was skipped (the pause menu shows "Skip tutorial" then).</summary>
    public bool CanSkip => !finished;
    /// <summary>
    /// Moves the "NEXT STEP" note (bootstrap layout): top edge <paramref name="top"/> px below the screen top,
    /// horizontally offset by <paramref name="centerX"/> px from the centre.
    /// </summary>
    public void SetNoteLayout(float top, float centerX)
    {
        noteTopOffset = top;
        noteCenterX = centerX;
        if (noteRect != null) noteRect.anchoredPosition = new Vector2(noteCenterX, -noteTopOffset);
    }

    /// <summary>Height in reference pixels the note currently takes on screen (0 while hidden).</summary>
    public float NoteVisibleHeight =>
        noteRect != null && noteGroup != null && noteGroup.alpha > 0.05f && noteRect.gameObject.activeInHierarchy
            ? noteRect.sizeDelta.y : 0f;

    /// <summary>The plain text of the current hint (for other UI / tests).</summary>
    public string CurrentHint => StripTags(lastHint);

    // ------------------------------------------------------------------ self-bootstrap

    private static bool hooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        hooked = false;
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

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);   // GameBootstrap or the auto-creator already made one
            return;
        }
        Instance = this;
        quiet = !alwaysFullTutorial && SafeGetSeen();
        BuildUI();
        SetNoteVisible(false);
    }

    private void OnEnable()
    {
        if (Instance != this) return;
        GameEvents.PigSentToButcher += OnPigSent;
        GameEvents.OrderCompleted += OnOrderCompleted;
        GameEvents.ActChanged += OnActChanged;
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
        AutomationEvents.AutoShipEnabled += OnAutoShipEnabled;
        AutomationEvents.ProductionChoiceChanged += OnProductionChoice;
        AutomationEvents.BeltPlaced += OnBeltPlaced;
    }

    // Belts never raise BuildingPlaced (no plaque per tile), but laying a run is building from the toolbar too.
    private void OnBeltPlaced(int placed, int rerouted) { if (placed > 0 && runTime >= 1f) fBuilt = true; }

    private void OnAutoShipEnabled(Pen p) => fAutoShip = true;
    private void OnProductionChoice(ProcessingPlant p, PlantProduct c) => fChoice = true;

    private void OnDisable()
    {
        AutomationEvents.AutoShipEnabled -= OnAutoShipEnabled;
        AutomationEvents.ProductionChoiceChanged -= OnProductionChoice;
        AutomationEvents.BeltPlaced -= OnBeltPlaced;
        GameEvents.PigSentToButcher -= OnPigSent;
        GameEvents.OrderCompleted -= OnOrderCompleted;
        GameEvents.ActChanged -= OnActChanged;
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        if (orders != null)
        {
            orders.OrderAccepted -= OnOrderAccepted;
            orders.OrderDelivered -= OnOrderDelivered;
            orders.OrderArrived -= OnOrderArrived;
        }
        if (buildingSystem != null) buildingSystem.BuildingPlaced -= OnBuildingPlaced;
        foreach (var s in hookedStores) if (s != null) s.PurchaseAttempted -= OnPurchase;
        foreach (var p in hookedPlants) if (p != null) p.Collected -= OnPlantCollected;
        if (marbles != null) marbles.SuppressIdle = false;
        if (noteRect != null) Destroy(noteRect.gameObject);
        if (pointerRect != null) Destroy(pointerRect.gameObject);
        if (edgeRect != null) Destroy(edgeRect.gameObject);
    }

    private void Update()
    {
        if (Instance != this) return;
        float dt = Time.unscaledDeltaTime;
        runTime += dt;

        Rescan();
        PollFlags();

        if (finished)
        {
            TickFinishedNote(dt);
            return;
        }

        if (!running)
        {
            startTimer += dt;
            if (startTimer < startDelay) return;
            running = true;
            step = -1;
            Advance(true);
        }

        // Skip forward over everything that is already done.
        if (step < StepCount && IsDone((StepId)step)) Advance(false);
        if (finished) return;

        stepTime += dt;
        if (!Modal()) sinceNudge += dt;
        TickStepLine(dt);
        TickNudge();
        RefreshNote(dt);
        RefreshPointer();
    }

    // ------------------------------------------------------------------ dependencies

    private void Rescan()
    {
        if (Time.unscaledTime - lastRescan < 0.5f) return;
        lastRescan = Time.unscaledTime;

        if (orders == null && OrderManager.Instance != null)
        {
            orders = OrderManager.Instance;
            orders.OrderAccepted += OnOrderAccepted;
            orders.OrderDelivered += OnOrderDelivered;
            orders.OrderArrived += OnOrderArrived;
        }
        if (buildingSystem == null)
        {
            buildingSystem = FindAnyObjectByType<BuildingSystem>();
            if (buildingSystem != null) buildingSystem.BuildingPlaced += OnBuildingPlaced;
        }
        if (selection == null) selection = FindAnyObjectByType<BuildingSelection>();
        if (marbles == null && MarblesUI.Instance != null)
        {
            marbles = MarblesUI.Instance;
            if (!finished)
            {
                marbles.SuppressIdle = true;   // idle tips would repeat the tutorial
                if (!quiet && !fAccepted) marbles.Mute(MarblesTrigger.OrderReceived, 30f);   // step 1 explains the first order
            }
        }

        stores.Clear();
        foreach (var s in FindObjectsByType<FeedStore>(FindObjectsSortMode.None))
        {
            if (s == null || s.GetComponentInParent<BuildingPreview>(true) != null) continue;
            stores.Add(s);
            if (hookedStores.Add(s)) s.PurchaseAttempted += OnPurchase;
        }

        plants.Clear();
        foreach (var p in FindObjectsByType<ProcessingPlant>(FindObjectsSortMode.None))
        {
            if (p == null || p.GetComponentInParent<Building>() == null) continue;   // placement ghosts have no Building
            plants.Add(p);
            if (hookedPlants.Add(p)) p.Collected += OnPlantCollected;
        }
        if (plants.Count > 0) fPlantBuilt = true;
    }

    private void PollFlags()
    {
        if (orders != null && !fAccepted)
        {
            if (orders.CompletedCount > 0) fAccepted = true;
            else
            {
                var list = orders.Orders;
                for (int i = 0; i < list.Count; i++)
                    if (list[i] != null && list[i].State != OrderState.Offered && list[i].State != OrderState.Declined)
                        fAccepted = true;
            }
        }
        if (orders != null && orders.CompletedCount > 0) fDelivered = true;

        if (!fPenSelected && SelectedPen() != null) fPenSelected = true;

        // Butcher collect: stored meat drops while the Meat stock rises in the same frame.
        int stored = Butcher.TotalStoredMeat;
        int meat = Services.Resources != null ? Services.Resources.Get(ResourceType.Meat) : 0;
        if (prevStoredMeat >= 0 && stored < prevStoredMeat && meat > prevMeatStock) fMeatCollected = true;
        prevStoredMeat = stored;
        prevMeatStock = meat;

        // Automation: auto-ship switched on anywhere; a plant looked at in the inspector for a moment counts as "seen
        // the production choice" (new plants start on Auto, so there may be nothing to change).
        foreach (var p in Pen.All) if (p != null && !p.IsPreview && p.AutoShip) fAutoShip = true;
        bool plantSelected = selection != null && selection.SelectedBuilding != null
                             && selection.SelectedBuilding.GetComponentInChildren<ProcessingPlant>() != null;
        plantInspectedFor = plantSelected ? plantInspectedFor + Time.unscaledDeltaTime : 0f;
        if (plantInspectedFor >= 3f) fChoice = true;

        // Restock: the number of living residents goes up (a purchase; pens never breed).
        int alive = TotalAlive();
        if (prevAlive >= 0 && alive > prevAlive && fDelivered)
        {
            if (!fRestocked) OnFirstRestock();
            fRestocked = true;
        }
        prevAlive = alive;
    }

    // F07: the real lever against the restock gap is a lower harvest weight (the "Harvest from" stepper).
    private void OnFirstRestock()
    {
        if (saidLighterTip) return;
        saidLighterTip = true;
        if (quiet || finished || marbles == null) return;
        marbles.PushLine(Hl("Lighter units yield less but ship sooner: lower <hl>Harvest from</hl> when orders are due.", true), lineHold);
    }

    // F08: the first order with a real deadline is the first one that can cost a strike.
    private void OnOrderArrived(Order o)
    {
        if (saidClockLine || o == null || o.Mandatory || o.Deadline >= Order.NoDeadline) return;
        saidClockLine = true;
        if (quiet || finished || marbles == null) return;
        marbles.Mute(MarblesTrigger.OrderReceived, 8f);   // instead of the generic "new order" line
        int window = OrderManager.Instance != null ? Mathf.RoundToInt(o.OfferWindow > 0f ? o.OfferWindow : OrderManager.Instance.DeclineWindow) : 25;
        marbles.PushLine(Hl($"This one has a clock, and it is already running! Decline within <hl>{window} s</hl> or it's yours. Miss it and Corporate writes a <hl>strike</hl>.", true), lineHold);
    }

    /// <summary>Few residents left: fewer than 3 (or a third of the capacity) across all pens.</summary>
    private static bool PensRunningLow()
    {
        int alive = 0, cap = 0;
        foreach (var p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            alive += p.AliveCount;
            cap += p.Capacity;
        }
        if (cap <= 0) return false;
        return alive < Mathf.Max(3, cap / 3);
    }

    private static int TotalAlive()
    {
        int n = 0;
        foreach (var p in Pen.All) if (p != null && !p.IsPreview) n += p.AliveCount;
        return n;
    }

    // ------------------------------------------------------------------ events

    private void OnOrderAccepted(Order o) => fAccepted = true;
    private void OnOrderDelivered(Order o) { fDelivered = true; fAccepted = true; }
    private void OnOrderCompleted() { fDelivered = true; fAccepted = true; }
    private void OnPigSent(LongPigData pig) { fPigSent = true; fPenSelected = true; }

    private void OnBuildingPlaced(Building b, int cost)
    {
        if (runTime < 1f) return;   // starter buildings placed during setup do not count
        fBuilt = true;
        if (b != null && b.GetComponentInChildren<ProcessingPlant>(true) != null) fPlantBuilt = true;
    }

    private void OnPurchase(FeedStore.PurchaseResult r)
    {
        if (r.Status == FeedStore.PurchaseStatus.Bought || r.Status == FeedStore.PurchaseStatus.PartiallyBought)
            fFeedBought = true;
    }

    private void OnPlantCollected(ResourceType type, int amount)
    {
        if (amount > 0) { fPlantCollected = true; fPlantBuilt = true; }
    }

    private void OnActChanged(int act)
    {
        if (finished) return;
        // Act 3: the training wheels come off quietly.
        if (act >= 3) { Finish(false); return; }
        // Act 2: the basics are skipped, the automation steps stay (Corporate wants throughput now). Without a plant
        // the Plant step comes first: from Q2 Corporate orders every product (rule 6).
        if (act != 2 || !running) return;
        if (!ProcessingPlant.AnyExists)
        {
            if (step < (int)StepId.Plant)
            {
                step = (int)StepId.Plant - 1;
                Advance(false);
            }
        }
        else if (step < (int)StepId.AutoShip)
        {
            step = (int)StepId.AutoShip - 1;
            Advance(false);
        }
    }

    private static bool AnyButcherBelted()
    {
        foreach (var b in Butcher.ActiveButchers) if (b != null && b.HasOutputBelt) return true;
        return false;
    }

    private static bool AnyDockBelted()
    {
        foreach (var d in ShippingDock.All) if (d != null && d.HasInputBelt) return true;
        return false;
    }

    private static bool AnyPenBelted()
    {
        foreach (var p in Pen.All) if (p != null && !p.IsPreview && p.HasOutputBelt) return true;
        return false;
    }

    private void OnRunEnded(RunSummary s)
    {
        if (!finished) Finish(false);
        hideAfterFinish = 0f;
        SetNoteVisible(false);
        SetPointer(false);
        SetEdge(false);
    }

    // ------------------------------------------------------------------ steps

    private bool IsDone(StepId id)
    {
        switch (id)
        {
            case StepId.AcceptOrder: return fAccepted;
            case StepId.SelectPen: return fPenSelected || fPigSent;
            case StepId.SendReady: return fPigSent;
            case StepId.CollectMeat: return fMeatCollected || fDelivered;
            case StepId.Deliver: return fDelivered || (fMeatCollected && !HasAcceptedOrder() && stepTime > 3f);
            case StepId.Restock: return fRestocked || !PensRunningLow();
            case StepId.BuyFeed: return fFeedBought;
            case StepId.Build: return fBuilt || fPlantBuilt;
            case StepId.Plant: return fPlantCollected;
            case StepId.AutoShip: return fAutoShip;
            case StepId.BeltOut: return AnyButcherBelted();
            case StepId.PlantChoice: return fChoice && plants.Count > 0;
            case StepId.Dock: return AnyDockBelted();
            default: return true;
        }
    }

    private void Advance(bool first)
    {
        int from = step;
        bool skipped = false;
        do
        {
            if (step >= 0 && step < StepCount)
            {
                if (logSteps) Debug.Log($"[Tutorial] step {step + 1} ({(StepId)step}) done", this);
                try { StepCompleted?.Invoke(step); } catch (Exception e) { Debug.LogException(e); }
            }
            step++;
            if (step > from + 1) skipped = true;
        } while (step < StepCount && IsDone((StepId)step));

        if (step >= StepCount)
        {
            Finish(true);
            return;
        }

        stepTime = 0f;
        sinceNudge = 0f;
        waitForMarbles = 0f;
        stepLinePending = !quiet;
        pulse = 1f;
        if (!first) doneFlash = skipped ? 0.4f : 0.9f;
        if (logSteps) Debug.Log($"[Tutorial] step {step + 1}: {(StepId)step}", this);
    }

    private void Finish(bool completed, bool markSeen = false)
    {
        // A first run lost early must not silence the walkthrough for the next manager: "seen" only once the basics
        // are behind the player (Plant step reached), the tutorial completed, or the player skipped it on purpose.
        bool reachedPlant = step >= (int)StepId.Plant;
        finished = true;
        running = true;
        step = StepCount;
        if (completed || markSeen || reachedPlant) SafeSetSeen();
        collapsed = false;
        if (marbles != null) marbles.SuppressIdle = false;
        SetPointer(false);
        SetEdge(false);

        if (completed)
        {
            if (!quiet && marbles != null)
                marbles.PushLine(Hl("That's the whole job, Manager! <hl>Accept, grow, process, deliver.</hl> And now it runs hands-free. The rest is just... scale.", true), lineHold);
            SetHint("<b>All set.</b> Keep the orders flowing. Corporate will be in touch.", "TRAINING COMPLETE");
            if (noteAccent != null) noteAccent.color = DoneColor;
            if (noteRect != null) noteRect.localScale = Vector3.one;
            hideAfterFinish = 6f;
            SetNoteVisible(true);
        }
        else
        {
            hideAfterFinish = 0f;
            SetNoteVisible(false);
        }
        try { Finished?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
    }

    private void TickFinishedNote(float dt)
    {
        if (hideAfterFinish < 0f) return;
        hideAfterFinish -= dt;
        if (noteGroup != null && hideAfterFinish < 1f) noteGroup.alpha = Mathf.Clamp01(hideAfterFinish);
        if (hideAfterFinish <= 0f) { SetNoteVisible(false); hideAfterFinish = -1f; }
    }

    /// <summary>Ends the tutorial now (pause menu "Skip tutorial"). Marks it as seen.</summary>
    public void SkipTutorial()
    {
        if (!finished) Finish(false, true);
        else SafeSetSeen();
    }

    /// <summary>Forgets that the tutorial was seen: the next run plays the full walkthrough again.</summary>
    public static void ResetSeen()
    {
        try { PlayerPrefs.DeleteKey(PrefsSeenKey); PlayerPrefs.Save(); } catch { }
    }

    // ------------------------------------------------------------------ Marbles lines

    private void TickStepLine(float dt)
    {
        if (!stepLinePending || marbles == null) return;
        waitForMarbles += dt;
        if (marbles.IsBusy && waitForMarbles < maxWaitForMarbles) return;
        if (Modal() && waitForMarbles < maxWaitForMarbles * 3f) return;
        // Talk about the first order once it is actually on the board.
        if (step == (int)StepId.AcceptOrder && FirstOrder(OrderState.Offered) == null && waitForMarbles < 12f) return;
        stepLinePending = false;
        marbles.PushLine(Hl(StepLine((StepId)step), true), lineHold);
        sinceNudge = 0f;
    }

    private void TickNudge()
    {
        if (quiet || nudgeInterval <= 0f || marbles == null || stepLinePending) return;
        if (sinceNudge < nudgeInterval || marbles.IsBusy || Modal()) return;
        sinceNudge = 0f;
        pulse = 1f;
        marbles.PushLine(Hl(NudgeLine((StepId)step), true), lineHold);
    }

    private string StepLine(StepId id)
    {
        switch (id)
        {
            case StepId.AcceptOrder:
            {
                var o = FirstOrder(OrderState.Offered);
                string what = o != null ? Order.ProductName(o.Product) : "fresh product";
                if (o != null && o.Mandatory)
                    return $"Your first contract! A client wants <hl>{what}</hl>. Press <hl>Accept</hl> on the order card, top right. No rush on this one: they pay on delivery!";
                return $"First things first! A client wants <hl>{what}</hl>. Press <hl>Accept</hl> on the order card, top right. They pay on delivery!";
            }
            case StepId.SelectPen:
                return "Lovely! Now <hl>click the Pen</hl> to meet your residents. Every one of them is somebody!";
            case StepId.SendReady:
            {
                if (ReadyCount() > 0)
                    return $"Residents at <hl>{MarketKg():0} kg</hl> are ready for harvest. Press <hl>{HarvestWord()}</hl> ({K(GameKeys.Action.ProcessAll)}) in the pen's panel. Quick and tidy!";
                float secs = SecondsToReady();
                string wait = secs > 0f ? $"about <hl>{Secs(secs)}</hl> to go" : "not long now";
                return $"They're growing: {wait}. Speed up time with <hl>{GameKeys.SpeedUpKey}</hl>. At <hl>{MarketKg():0} kg</hl> press <hl>{HarvestWord()}</hl> ({K(GameKeys.Action.ProcessAll)}) in the pen's panel.";
            }
            case StepId.CollectMeat:
                return $"The <hl>{ButcherWord()}</hl> does the processing for us. When the cuts are ready, press <hl>Collect all</hl> on the left (or <hl>{K(GameKeys.Action.CollectAll)}</hl>)!";
            case StepId.Deliver:
            {
                var o = DeliverTarget();
                string clock = o != null && o.Mandatory ? " No rush on this one, but Corporate is watching!" : " Do it before the clock runs out.";
                return "Fresh Cuts in the pantry! " + DeliverHow(o) + clock;
            }
            case StepId.Restock:
                return $"The pen is getting quiet! New residents need about <hl>{GrowText()}</hl> to grow, so <hl>click the Pen</hl> and press <hl>{BuyLabel()}</hl> ({K(GameKeys.Action.Buy)}) before the next order comes in.";
            case StepId.BuyFeed:
            {
                // SIMP2: the feed step names the whole GrowMax move (buy it, then pick it in the pen), because a pen
                // that stays on Harvest Blend barely pays for itself. Already on GrowMax: just restock it.
                Pen pen = LivePen();
                return pen != null && pen.Feed != FeedType.GrowMax
                    ? "Hungry residents don't grow! Click the <hl>Feed Store</hl> and buy <hl>GrowMax</hl> sacks, then pick <hl>GrowMax</hl> in the pen's panel. It has a little wellness additive!"
                    : "Hungry residents don't grow! Click the <hl>Feed Store</hl> and buy <hl>GrowMax</hl> sacks: that's what your pen eats. It has a little wellness additive!";
            }
            case StepId.Build:
                return "Growth is the only direction, Manager! Pick a building from the <hl>build bar on the left</hl> or press <hl>1-6</hl>, then click a free spot.";
            case StepId.Plant:
                if (plants.Count == 0)
                {
                    if (GameState.Act >= 2)
                        return $"From Q2 Corporate orders Mince, Sausage and Fillet! Build a <hl>Processing Plant</hl> ({PlantKeyHint()}).";
                    return "Fresh Cuts are nice, but <hl>Mince</hl> pays better! Build a <hl>Processing Plant</hl> (" + PlantKeyHint() + "). It works all by itself.";
                }
                return $"Your <hl>Processing Plant</hl> turns Fresh Cuts into Mince all by itself. Press <hl>Collect all</hl> ({K(GameKeys.Action.CollectAll)}) when it's ready!";
            case StepId.AutoShip:
                return AnyPenBelted()
                    ? $"Hands-free processing! The little belt by the pen already runs to the {ButcherWord()}. Select the <hl>Pen</hl> and switch on <hl>{AutoWord()}</hl> ({K(GameKeys.Action.AutoToggle)}). They walk over by themselves!"
                    : $"Hands-free processing! Lay a <hl>Conveyor</hl> ({BeltKey()}) from the pen's fence to the {ButcherWord()}, then switch on <hl>{AutoWord()}</hl> in the pen's panel.";
            case StepId.BeltOut:
                return $"Let the cuts ride too! Press <hl>{BeltKey()}</hl> and <hl>drag a belt</hl> from the {ButcherWord()}'s edge to the Plant. Points away = out, points in = in.";
            case StepId.PlantChoice:
                return "Select the <hl>Processing Plant</hl>: pick Mince, Fillet or Sausage, or <hl>Auto</hl> and it follows the open orders. No thinking required!";
            case StepId.Dock:
                return $"Last piece, Manager! Build a <hl>Shipping Dock</hl> ({DockKey()}) and belt the plant's output into it. It ships to orders by itself. You've earned a little me-time.";
            default: return "";
        }
    }

    private string NudgeLine(StepId id)
    {
        switch (id)
        {
            case StepId.AcceptOrder: return "Psst! The order card, top right. <hl>Accept</hl> it. Corporate loves a yes!";
            case StepId.SelectPen: return "Your residents are waiting! <hl>Click the Pen</hl>.";
            case StepId.SendReady:
                return ReadyCount() > 0
                    ? $"Some residents are ready! <hl>{HarvestWord()}</hl> ({K(GameKeys.Action.ProcessAll)}) in the pen's panel."
                    : LivePen() is Pen lp && lp.Feed == FeedType.GrowMax
                        ? $"Nobody's at {MarketKg():0} kg yet. Wait (<hl>{GameKeys.SpeedUpKey}</hl> speeds it up) or send someone early from their row: {EarlyYieldText()}."
                        : $"Nobody's at {MarketKg():0} kg yet. Wait (<hl>{GameKeys.SpeedUpKey}</hl> speeds it up), switch to <hl>GrowMax</hl>, or send someone early from their row: {EarlyYieldText()}.";
            case StepId.CollectMeat:
                return Butcher.TotalStoredMeat > 0
                    ? $"The cuts are waiting! <hl>Collect all</hl> ({K(GameKeys.Action.CollectAll)}), left bar."
                    : $"The {ButcherWord()} is still busy. Collect as soon as the cuts are ready!";
            case StepId.Deliver:
                return AcceptedCount() == 1
                    ? $"Don't keep the client waiting! <hl>Deliver</hl> on the order card ({K(GameKeys.Action.DeliverAll)})."
                    : "Don't keep the client waiting! <hl>Deliver</hl> on that order's own card.";
            case StepId.Restock: return $"A quiet pen fills no orders! <hl>Click the Pen</hl>, then <hl>{BuyLabel()}</hl> ({K(GameKeys.Action.Buy)}).";
            case StepId.BuyFeed: return "Rations run low fast. Click the <hl>Feed Store</hl> and buy a few sacks.";
            case StepId.Build: return "Idle money is wasted density! Open the <hl>build bar</hl> and build something.";
            case StepId.Plant:
                return plants.Count == 0
                    ? "Mince, Manager! Build a <hl>Processing Plant</hl> from the build bar."
                    : $"The Plant needs Fresh Cuts to make Mince. Collect from the <hl>{ButcherWord()}</hl> ({K(GameKeys.Action.CollectAll)}) and it starts by itself.";
            case StepId.AutoShip: return $"Still carrying them over by hand? Select the Pen and switch on <hl>{AutoWord()}</hl> ({K(GameKeys.Action.AutoToggle)}).";
            case StepId.BeltOut: return $"Belts, Manager! <hl>{BeltKey()}</hl>, then drag from the {ButcherWord()} to the Plant.";
            case StepId.PlantChoice: return "Click the <hl>Processing Plant</hl> and choose what it makes. <hl>Auto</hl> follows the orders.";
            case StepId.Dock: return $"A <hl>Shipping Dock</hl> ({DockKey()}) at the end of the line, and nobody has to touch anything.";
            default: return "";
        }
    }

    // ------------------------------------------------------------------ the note

    private void RefreshNote(float dt)
    {
        bool hide = Modal();
        SetNoteVisible(!hide);
        if (hide) return;

        SetHint(Hl(NoteText((StepId)step), false), $"NEXT STEP  {step + 1}/{StepCount}");

        pulse = Mathf.Max(0f, pulse - dt * 0.8f);
        doneFlash = Mathf.Max(0f, doneFlash - dt);
        if (noteAccent != null)
        {
            float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 7f);
            Color c = doneFlash > 0f ? DoneColor : AccentColor;
            c.a = Mathf.Lerp(0.75f, 1f, pulse * wave + (1f - pulse));
            noteAccent.color = c;
        }
        if (noteRect != null)
        {
            float s = 1f + 0.04f * pulse * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 9f));
            noteRect.localScale = new Vector3(s, s, 1f);
        }
    }

    private string NoteText(StepId id)
    {
        string collect = K(GameKeys.Action.CollectAll);
        switch (id)
        {
            case StepId.AcceptOrder:
            {
                var o = FirstOrder(OrderState.Offered);
                if (o == null) return "An order is on its way. Watch the <hl>orders column, top right</hl>.";
                return $"Press <hl>Accept</hl> on the order card (top right): {o.Amount} x {Order.ProductName(o.Product)} for ${o.Reward}."
                       + (o.Mandatory ? " No deadline on this one." : "");
            }
            case StepId.SelectPen:
                return LivePen() == null
                    ? $"Build a <hl>Pen</hl> ({PenKey()}), then click it to see your units."
                    : "<hl>Click the Pen</hl> to see your units: weight, condition, feed.";
            case StepId.SendReady:
            {
                int ready = ReadyCount();
                float market = MarketKg();
                string prefix = SelectedPen() == null ? "<hl>Click the Pen</hl>, then " : "";
                if (ready > 0)
                    return $"{prefix}Press <hl>{HarvestWord()}</hl> ({K(GameKeys.Action.ProcessAll)}) - {ready} at {market:0} kg+ - to send them to the {ButcherWord()}.";
                float secs = SecondsToReady();
                string wait = secs > 0f ? $", about <hl>{Secs(secs)}</hl> to go" : "";
                return $"Growing: heaviest {HeaviestWeight():0} / {market:0} kg{wait}. Speed up time: <hl>{GameKeys.SpeedUpKey}</hl>. Sending early from a row works, but {EarlyYieldText()}.";
            }
            case StepId.CollectMeat:
            {
                if (!Butcher.HasAnyStation) return $"Build a <hl>{ButcherWord()}</hl> ({ButcherKey()}). Sent units wait in holding.";
                int stored = Butcher.TotalStoredMeat;
                if (stored > 0) return $"{stored} Fresh Cuts wait at the {ButcherWord()}: press <hl>Collect all</hl> ({collect}, left bar).";
                return $"The {ButcherWord()} is processing... press <hl>Collect all</hl> ({collect}) as soon as Fresh Cuts show up.";
            }
            case StepId.Deliver:
            {
                var o = DeliverTarget();
                if (o == null) return "Press <hl>Deliver</hl> on the order card (top right).";
                int have = orders != null ? orders.Stock(o.Product) : 0;
                string product = Order.ProductName(o.Product);
                if (have <= 0)
                    return $"Need {o.Remaining} {product}, have 0. Send units to the {ButcherWord()}, collect ({collect}), then <hl>Deliver</hl>.";
                return DeliverHow(o) + $" {Mathf.Min(have, o.Remaining)}/{o.Remaining} {product} ready." + (o.Mandatory ? " No deadline." : $" {o.DueText} left.");
            }
            case StepId.Restock:
            {
                string buy = $"<hl>{BuyLabel()}</hl> ({K(GameKeys.Action.Buy)})";
                Pen pen = LivePen();
                string feed = pen != null ? " on " + InspectorNames.Feed(pen.Feed) : "";
                return SelectedPen() == null
                    ? $"Only {TotalAlive()} left. <hl>Click the Pen</hl>, then press {buy}: a new unit needs ~{GrowText()}{feed} to reach {MarketKg():0} kg."
                    : $"Press {buy} in the pen's panel. A new unit needs ~{GrowText()}{feed} to reach {MarketKg():0} kg.";
            }
            case StepId.BuyFeed:
                return stores.Count == 0
                    ? $"Feed runs out fast. Build a <hl>Feed Store</hl> ({FeedStoreKey()}) and buy sacks there."
                    : "<hl>Click the Feed Store</hl> and buy sacks in its panel. The status bar shows how many minutes each feed lasts.";
            case StepId.Build:
                return "Expand: pick a building in the <hl>build bar (left)</hl> or press <hl>1-6</hl>, left-click a free spot. Esc / right-click cancels.";
            case StepId.Plant:
            {
                if (plants.Count == 0)
                {
                    string build = "Build a <hl>Processing Plant</hl> (" + PlantKeyHint() + ")";
                    if (GameState.Act >= 2) return "From Q2 Corporate orders Mince, Sausage and Fillet! " + build + ".";
                    return build + " to turn Fresh Cuts into <hl>Mince</hl>. Mince orders pay more.";
                }
                var p = plants[0];
                int meat = Services.Resources != null ? Services.Resources.Get(ResourceType.Meat) : 0;
                switch (p.State)
                {
                    case ProcessingPlant.PlantState.StorageFull:
                        return $"Output full: press <hl>Collect all</hl> ({collect}).";
                    case ProcessingPlant.PlantState.Off:
                        return $"The line is switched off: turn it on in its panel ({K(GameKeys.Action.LineToggle)}).";
                    case ProcessingPlant.PlantState.Reserved:
                        return "Your Fresh Cuts are promised to an order. Deliver it or collect more cuts and the Plant starts.";
                    case ProcessingPlant.PlantState.Processing:
                        return p.StoredBatches > 0
                            ? $"The Plant is working and has finished goods: press <hl>Collect all</hl> ({collect})."
                            : $"The Plant is working... press <hl>Collect all</hl> ({collect}) when it's done.";
                }
                if (p.StoredBatches > 0) return $"The plant has finished goods: press <hl>Collect all</hl> ({collect}).";
                if (meat <= 0)
                    return $"The Plant needs <hl>Fresh Cuts</hl>. Collect from the {ButcherWord()} ({collect}); it starts by itself.";
                if (p.AutoIdleNoDemand)
                    return "On <hl>Auto</hl> the Plant waits for a matching order. Select it and pick <hl>Mince</hl> to start now.";
                return $"The Plant is waiting for input: select it to check its product, or collect more Fresh Cuts ({collect}).";
            }
            case StepId.AutoShip:
                return AnyPenBelted()
                    ? $"Select the Pen and switch on <hl>{AutoWord()}</hl> ({K(GameKeys.Action.AutoToggle)}): ready units ride the belt to the {ButcherWord()} by themselves."
                    : $"Lay a <hl>Conveyor</hl> ({BeltKey()}) from the pen's fence to the {ButcherWord()}, then switch on <hl>{AutoWord()}</hl> ({K(GameKeys.Action.AutoToggle)}) in the pen.";
            case StepId.BeltOut:
                return ProcessingPlant.AnyExists
                    ? $"Press <hl>{BeltKey()}</hl> and <hl>drag</hl> a belt from the {ButcherWord()}'s edge to the Plant ({K(GameKeys.Action.RotateBelt)} turns, Esc ends). Fresh Cuts leave in crates."
                    : $"Press <hl>{BeltKey()}</hl> and <hl>drag</hl> a belt away from the {ButcherWord()}'s edge, to a Plant ({PlantKey()}) or a Shipping Dock ({DockKey()}).";
            case StepId.PlantChoice:
                return plants.Count == 0
                    ? $"Build a <hl>Processing Plant</hl> ({PlantKey()}), then select it to choose what it makes."
                    : "Select the <hl>Processing Plant</hl>: Mince, Fillet, Sausage, or <hl>Auto</hl> = follow the open orders.";
            case StepId.Dock:
                return ShippingDock.All.Count == 0
                    ? $"Build a <hl>Shipping Dock</hl> ({DockKey()}) and belt the Plant's (or {ButcherWord()}'s) output into it: it ships to orders by itself."
                    : "Belt the Plant's output <hl>into the Shipping Dock</hl>: crates ship to orders, surplus sells at half price.";
            default: return "";
        }
    }

    private void SetHint(string hint, string label)
    {
        bool layoutDirty = collapsed != lastCollapsed || Mathf.Abs(fittedWidth - NoteWidthNow) > 0.5f;
        if (hintText != null && hint != lastHint)
        {
            lastHint = hint;
            hintText.text = hint;
            layoutDirty = true;
        }
        if (stepLabel != null && stepLabel.text != label) stepLabel.text = label;
        if (!layoutDirty) return;
        lastCollapsed = collapsed;
        if (collapseButton != null)
        {
            collapseButton.SetText(collapsed ? "Show" : "Hide");
            collapseButton.Tip.Title = collapsed ? "Show the tip" : "Hide the tip";
        }
        if (hintText != null) hintText.gameObject.SetActive(!collapsed);
        FitNote();
    }

    private void ToggleCollapsed()
    {
        collapsed = !collapsed;
        if (!finished && step < StepCount) SetHint(lastHint, stepLabel != null ? stepLabel.text : "");
    }

    // ------------------------------------------------------------------ pointers

    private void RefreshPointer()
    {
        if (Modal() || collapsed) { SetPointer(false); SetEdge(false); return; }

        StepId id = (StepId)step;
        Building target = null;
        string label = null;
        switch (id)
        {
            case StepId.SelectPen:
                if (LivePen() != null) { target = LivePen().GetComponentInParent<Building>(); label = "Pen"; }
                break;
            case StepId.SendReady:
                if (SelectedPen() == null && LivePen() != null) { target = LivePen().GetComponentInParent<Building>(); label = "Pen"; }
                break;
            case StepId.CollectMeat:
                if (Butcher.ActiveButchers.Count > 0 && Butcher.ActiveButchers[0] != null)
                {
                    target = Butcher.ActiveButchers[0].GetComponentInParent<Building>();
                    label = Butcher.TotalStoredMeat > 0 ? "Ready: Collect all (" + K(GameKeys.Action.CollectAll) + ")" : ButcherWord();
                }
                break;
            case StepId.Restock:
                if (SelectedPen() == null && LivePen() != null) { target = LivePen().GetComponentInParent<Building>(); label = "Pen"; }
                break;
            case StepId.BuyFeed:
                if (stores.Count > 0 && !stores[0].IsOpen) { target = stores[0].GetComponentInParent<Building>(); label = "Feed Store"; }
                break;
            case StepId.Plant:
                if (plants.Count > 0 && plants[0].StoredBatches > 0) { target = plants[0].GetComponentInParent<Building>(); label = "Ready: Collect all (" + K(GameKeys.Action.CollectAll) + ")"; }
                break;
            case StepId.AutoShip:
                if (LivePen() != null && SelectedPen() == null) { target = LivePen().GetComponentInParent<Building>(); label = AutoWord() + " (" + K(GameKeys.Action.AutoToggle) + ")"; }
                break;
            case StepId.BeltOut:
                if (Butcher.ActiveButchers.Count > 0 && Butcher.ActiveButchers[0] != null)
                { target = Butcher.ActiveButchers[0].GetComponentInParent<Building>(); label = "Belt out from here (" + BeltKey() + ")"; }
                break;
            case StepId.PlantChoice:
                if (plants.Count > 0 && (selection == null || selection.SelectedBuilding != plants[0].GetComponentInParent<Building>()))
                { target = plants[0].GetComponentInParent<Building>(); label = "Production choice"; }
                break;
        }

        Order deliverTo = id == StepId.Deliver ? DeliverTarget() : null;
        bool edge = id == StepId.AcceptOrder ? FirstOrder(OrderState.Offered) != null
                  : deliverTo != null && orders != null && orders.Stock(deliverTo.Product) > 0;
        SetEdge(edge, id == StepId.AcceptOrder ? "Accept  >>" : "Deliver  >>");

        if (!showWorldPointer || target == null) { SetPointer(false); return; }
        Camera cam = Camera.main;
        if (cam == null) { SetPointer(false); return; }
        Vector3 sp = cam.WorldToScreenPoint(target.GetUIAnchorPosition());
        if (sp.z <= 0f) { SetPointer(false); return; }
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out Vector2 local)) { SetPointer(false); return; }

        float bob = 8f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3.2f));
        pointerRect.anchoredPosition = local + new Vector2(0f, 18f + bob);
        if (pointerText.text != label) pointerText.text = label;
        SetPointer(true);
    }

    private void SetPointer(bool on)
    {
        if (pointerGroup != null) pointerGroup.alpha = on ? 1f : 0f;
    }

    private void SetEdge(bool on, string text = null)
    {
        if (edgeGroup == null) return;
        if (on)
        {
            if (text != null && edgeText.text != text) edgeText.text = text;
            float nudge = 10f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3.5f));
            // Left of the orders column (x 1564), level with the first card's buttons.
            edgeRect.anchoredPosition = new Vector2(-364f + nudge, -236f);
        }
        edgeGroup.alpha = on ? 1f : 0f;
    }

    private void SetNoteVisible(bool on)
    {
        if (noteGroup == null) return;
        noteGroup.alpha = on ? 1f : 0f;
        noteGroup.blocksRaycasts = noteGroup.alpha > 0.05f;   // only the chevron button is a raycast target
        noteGroup.interactable = on;
    }

    // ------------------------------------------------------------------ queries

    private static bool Modal()
    {
        if (CrisisUI.IsOpen) return true;
        var end = EndScreenUI.Instance;
        return end != null && end.IsShowing;
    }

    private Order FirstOrder(OrderState state)
    {
        if (orders == null) return null;
        var list = orders.Orders;
        for (int i = 0; i < list.Count; i++)
            if (list[i] != null && list[i].State == state) return list[i];
        return null;
    }

    private bool HasAcceptedOrder() => FirstOrder(OrderState.Accepted) != null;

    private IPen SelectedPen()
    {
        if (selection == null) return null;
        var b = selection.SelectedBuilding;
        if (b == null) return null;
        var pen = b.GetComponentInChildren<IPen>();
        if (pen is UnityEngine.Object uo && uo == null) return null;
        return pen;
    }

    private Pen LivePen()
    {
        Pen best = null;
        foreach (var p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            if (best == null || p.AliveCount > best.AliveCount) best = p;
        }
        return best;
    }

    /// <summary>Units at or above their pen's harvest weight ("Harvest from N kg"; same count as the panel button).</summary>
    private int ReadyCount()
    {
        int n = 0;
        foreach (var p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            n += p.ReadyCount;
        }
        return n;
    }

    /// <summary>Harvest weight of the main pen (the "Harvest from" value), or the default market weight.</summary>
    private float MarketKg()
    {
        Pen p = LivePen();
        return p != null ? p.AutoShipWeightKg : readyWeightKg;
    }

    /// <summary>Game seconds until the first unit reaches its pen's harvest weight on the current feed (-1 = unknown).</summary>
    private static float SecondsToReady()
    {
        float best = -1f;
        foreach (var p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            float gain = GainPerMinute(p);
            if (gain <= 0f) continue;
            float heaviest = 0f;
            foreach (var pig in p.Pigs) if (pig != null && pig.Alive && pig.Weight > heaviest) heaviest = pig.Weight;
            if (heaviest <= 0f) continue;
            float s = Mathf.Max(0f, (p.AutoShipWeightKg - heaviest) / gain * 60f);
            if (best < 0f || s < best) best = s;
        }
        return best;
    }

    /// <summary>kg per minute a fed unit gains on the pen's current feed (PenSimulation feed profile).</summary>
    private static float GainPerMinute(Pen p)
    {
        if (p == null) return 0f;
        var sim = p.GetComponent<PenSimulation>();
        return sim != null ? sim.GetFeedProfile(p.Feed).weightGainPerMinute : 0f;
    }

    /// <summary>"35s" below a minute, otherwise "1:12".</summary>
    private static string Secs(float s)
    {
        s = Mathf.Ceil(s / 5f) * 5f;
        return s < 60f ? Mathf.CeilToInt(s) + "s" : UITheme.Duration(s);
    }

    /// <summary>Fresh Cuts a healthy unit of this weight gives (same estimate as the pen panel).</summary>
    private static int CutsAt(float kg)
    {
        var probe = new LongPigData { Weight = kg, Health = 1f, Stress = 0f, Alive = true };
        Butcher b = null;
        foreach (var x in Butcher.ActiveButchers) if (x != null) { b = x; break; }
        return b != null ? b.EstimateMeat(probe) : Mathf.Max(1, Mathf.FloorToInt((kg - 50f) * 0.12f)); // mirrors Butcher yield
    }

    /// <summary>"early = fewer cuts: 70 kg gives 2, 90 kg gives 4" from the heaviest unit and the harvest weight.</summary>
    private string EarlyYieldText()
    {
        float market = MarketKg();
        float min = Butcher.MinSlaughterWeightKg;
        float h = Mathf.Floor(HeaviestWeight());
        if (h < min) return $"nobody is at the {min:0} kg minimum yet";
        return $"early = fewer cuts: {h:0} kg gives {CutsAt(h)}, {market:0} kg gives {CutsAt(market)}";
    }

    // New units arrive at 40-50 kg (PenPanelUI.newPigWeightRange).
    private const float NewUnitMinKg = 40f, NewUnitMaxKg = 50f;

    /// <summary>Grow time of a new unit to the harvest weight on the main pen's current feed, e.g. "4.5-5.5 min".</summary>
    private string GrowText()
    {
        Pen p = LivePen();
        float gain = GainPerMinute(p);
        if (gain <= 0f) return "a few minutes";
        float market = MarketKg();
        float lo = Mathf.Max(0.5f, Mathf.Round((market - NewUnitMaxKg) / gain * 2f) / 2f);
        float hi = Mathf.Max(lo, Mathf.Round((market - NewUnitMinKg) / gain * 2f) / 2f);
        string f(float v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        return Mathf.Approximately(lo, hi) ? f(lo) + " min" : f(lo) + "-" + f(hi) + " min";
    }

    private int AcceptedCount()
    {
        if (orders == null) return 0;
        int n = 0;
        var list = orders.Orders;
        for (int i = 0; i < list.Count; i++) if (list[i] != null && list[i].State == OrderState.Accepted) n++;
        return n;
    }

    /// <summary>The accepted order the player can serve now (stock on hand), else the first accepted one.</summary>
    private Order DeliverTarget()
    {
        if (orders == null) return null;
        Order first = null;
        var list = orders.Orders;
        for (int i = 0; i < list.Count; i++)
        {
            var o = list[i];
            if (o == null || o.State != OrderState.Accepted) continue;
            if (first == null) first = o;
            if (orders.Stock(o.Product) > 0) return o;
        }
        return first;
    }

    /// <summary>
    /// How to deliver: the card's own Deliver button. Deliver all serves the earliest deadline first (the mandatory
    /// first order last), so it is only offered when exactly one order is accepted.
    /// </summary>
    private string DeliverHow(Order o)
    {
        string card = o != null && !string.IsNullOrEmpty(o.Client) ? $"the <hl>{o.Client}</hl> card" : "the order card";
        string v = K(GameKeys.Action.DeliverAll);
        if (AcceptedCount() <= 1) return $"Press <hl>Deliver</hl> on {card} (or <hl>{v}</hl>).";
        return $"Press <hl>Deliver</hl> on {card} itself: {v} serves the earliest deadline first.";
    }

    private float HeaviestWeight()
    {
        float w = 0f;
        foreach (var p in Pen.All)
        {
            if (p == null || p.IsPreview) continue;
            foreach (var pig in p.Pigs) if (pig != null && pig.Alive && pig.Weight > w) w = pig.Weight;
        }
        return w;
    }

    /// <summary>The pen footer button: "Harvest all (n)" in Act 1, "Process all (n)" later (PenInspector).</summary>
    private static string HarvestWord() => InspectorNames.ProcessVerb + " all";
    /// <summary>The pen's automation toggle, as labelled in the pen panel per act.</summary>
    private static string AutoWord() => GameState.Act <= 1 ? "Hands-free harvesting" : GameState.Act == 2 ? "Auto-dispatch" : "OUTFLOW";
    /// <summary>The Butcher is called "Station" in the build bar from Act 2.</summary>
    private static string ButcherWord() => GameState.Act <= 1 ? "Butcher" : "Station";
    /// <summary>The pen's buy button: "Welcome $40" in Act 1, "Acquire $42" later.</summary>
    private static string BuyLabel()
    {
        int price = PenPanelUI.Instance != null ? PenPanelUI.Instance.UnitPrice : 0;
        string word = GameState.Act <= 1 ? "Welcome" : "Acquire";
        return price > 0 ? word + " " + UITheme.Money(price) : word;
    }
    /// <summary>Current (rebindable) key of an action.</summary>
    private static string K(GameKeys.Action a) => GameKeys.Name(a);

    /// <summary>Replaces &lt;hl&gt;..&lt;/hl&gt; with a bold highlight colour suited to the background.</summary>
    private static string Hl(string s, bool bubble)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        string open = bubble ? $"<b><color={BubbleHl}>" : $"<b><color={NoteHl}>";
        return s.Replace("<hl>", open).Replace("</hl>", "</color></b>");
    }

    private static string StripTags(string s)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOf('<') < 0) return s ?? "";
        var sb = new StringBuilder(s.Length);
        bool inTag = false;
        foreach (char c in s)
        {
            if (c == '<') { inTag = true; continue; }
            if (c == '>' && inTag) { inTag = false; continue; }
            if (!inTag) sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool SafeGetSeen()
    {
        try { return PlayerPrefs.GetInt(PrefsSeenKey, 0) == 1; } catch { return false; }
    }

    private static void SafeSetSeen()
    {
        try { PlayerPrefs.SetInt(PrefsSeenKey, 1); PlayerPrefs.Save(); } catch { }
    }

    // ------------------------------------------------------------------ UI building

    private void BuildUI()
    {
        canvasRect = UIRoot.Layer(UILayer.HUD);
        pointerLayer = UIRoot.Layer(UILayer.WorldMarkers);

        // ---- the note (top centre, 560 wide): bg-panel, brand 6 px left accent. The body never takes clicks.
        noteBg = UITheme.Box(canvasRect, "TutorialNote", NoteColor, UITheme.RadiusMedium, false);
        noteRect = noteBg.rectTransform;
        noteRect.anchorMin = noteRect.anchorMax = new Vector2(0.5f, 1f);
        noteRect.pivot = new Vector2(0.5f, 1f);
        noteRect.anchoredPosition = new Vector2(noteCenterX, -noteTopOffset);
        noteRect.sizeDelta = new Vector2(NoteWidthNow, 74f);
        noteGroup = noteBg.gameObject.AddComponent<CanvasGroup>();

        noteAccent = UITheme.Box(noteRect, "Accent", AccentColor, 2, false, false);
        var ar = noteAccent.rectTransform;
        ar.anchorMin = new Vector2(0f, 0f);
        ar.anchorMax = new Vector2(0f, 1f);
        ar.pivot = new Vector2(0f, 0.5f);
        ar.sizeDelta = new Vector2(6f, 0f);
        ar.anchoredPosition = Vector2.zero;

        stepLabel = UITheme.Label(noteRect, "", UITheme.SizeSmall, AccentColor, true, TextAlignmentOptions.TopLeft, "Step");
        var sl = stepLabel.rectTransform;
        sl.anchorMin = new Vector2(0f, 1f);
        sl.anchorMax = new Vector2(1f, 1f);
        sl.pivot = new Vector2(0f, 1f);
        sl.offsetMin = new Vector2(20f, -28f);
        sl.offsetMax = new Vector2(-90f, -6f);
        stepLabel.characterSpacing = 4f;

        // collapse control: the only clickable part of the note (32 px high, tooltip, hotkey-free)
        collapseButton = UITheme.Button(noteRect, "Hide", ToggleCollapsed, UIIcon.None, null, UIButtonStyle.Ghost,
            new Vector2(72f, 32f), "Collapse the tip to its title line. Nothing is skipped.");
        UITheme.Place(collapseButton.Rect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-6f, -4f), new Vector2(72f, 32f));
        collapseButton.Label.fontSize = UITheme.SizeSmall;
        footerText = collapseButton.Label;

        hintText = UITheme.Label(noteRect, "", UITheme.SizeBody, TextColor, false, TextAlignmentOptions.TopLeft, "Hint", true);
        var hr = hintText.rectTransform;
        hr.anchorMin = new Vector2(0f, 0f);
        hr.anchorMax = new Vector2(1f, 1f);
        hr.offsetMin = new Vector2(20f, 10f);
        hr.offsetMax = new Vector2(-16f, -34f);
        hintText.richText = true;
        hintText.overflowMode = TextOverflowModes.Overflow;

        // ---- world callout pin (label box + stem), anchored at the bottom of the stem, in the WorldMarkers layer
        var pin = UITheme.Rect(pointerLayer, "TutorialPointer");
        pointerRect = pin;
        pin.anchorMin = pin.anchorMax = new Vector2(0.5f, 0.5f);   // positioned in layer-centre local space
        pin.pivot = new Vector2(0.5f, 0f);
        pin.sizeDelta = new Vector2(10f, 10f);
        pointerGroup = pin.gameObject.AddComponent<CanvasGroup>();
        pointerGroup.blocksRaycasts = false;
        pointerGroup.interactable = false;

        pointerStem = NewImage("Stem", pin, AccentColor);
        var st = pointerStem.rectTransform;
        st.anchorMin = st.anchorMax = new Vector2(0.5f, 0f);
        st.pivot = new Vector2(0.5f, 0f);
        st.sizeDelta = new Vector2(4f, 34f);
        st.anchoredPosition = Vector2.zero;
        pointerStem.raycastTarget = false;

        var tip = NewImage("Tip", pin, AccentColor);
        var tp = tip.rectTransform;
        tp.anchorMin = tp.anchorMax = new Vector2(0.5f, 0f);
        tp.pivot = new Vector2(0.5f, 0.5f);
        tp.sizeDelta = new Vector2(14f, 14f);
        tp.anchoredPosition = new Vector2(0f, 4f);
        tp.localRotation = Quaternion.Euler(0f, 0f, 45f);
        tip.raycastTarget = false;

        var box = UITheme.Box(pin, "Box", NoteColor, UITheme.RadiusSmall, false);
        var br = box.rectTransform;
        br.anchorMin = br.anchorMax = new Vector2(0.5f, 0f);
        br.pivot = new Vector2(0.5f, 0f);
        br.anchoredPosition = new Vector2(0f, 32f);
        var fitter = box.gameObject.AddComponent<HorizontalLayoutGroup>();
        fitter.padding = new RectOffset(12, 12, 5, 5);
        fitter.childControlWidth = fitter.childControlHeight = true;
        fitter.childForceExpandWidth = fitter.childForceExpandHeight = false;
        var csf = box.gameObject.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var boxLine = NewImage("BoxLine", br, AccentColor);
        var bl = boxLine.rectTransform;
        bl.anchorMin = new Vector2(0f, 0f); bl.anchorMax = new Vector2(1f, 0f);
        bl.pivot = new Vector2(0.5f, 0f); bl.sizeDelta = new Vector2(0f, 2f);
        boxLine.raycastTarget = false;
        boxLine.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

        pointerText = UITheme.Label(br, "", UITheme.SizeBody, AccentColor, true, TextAlignmentOptions.Center, "Label");
        SetPointer(false);

        // ---- screen-edge callout for the order card (left of the orders column)
        var edgeImg = UITheme.Box(canvasRect, "TutorialEdge", AccentColor, UITheme.RadiusSmall, false);
        edgeRect = edgeImg.rectTransform;
        edgeRect.anchorMin = edgeRect.anchorMax = new Vector2(1f, 1f);
        edgeRect.pivot = new Vector2(1f, 0.5f);
        edgeRect.sizeDelta = new Vector2(140f, 36f);
        edgeGroup = edgeImg.gameObject.AddComponent<CanvasGroup>();
        edgeGroup.blocksRaycasts = false;
        edgeText = UITheme.Label(edgeRect, "Accept  >>", UITheme.SizeBody, UITheme.BrandInk, true, TextAlignmentOptions.Center, "Label");
        UITheme.Stretch(edgeText.rectTransform);
        SetEdge(false);
    }

    /// <summary>"toolbar or key 3" for the Processing Plant, from the live build catalog.</summary>
    private string PlantKeyHint()
    {
        GameBootstrap gb = GameBootstrap.Instance;
        int key = gb != null && buildingSystem != null ? buildingSystem.GetHotkey(gb.PlantData) : 0;
        return key > 0 ? "toolbar or key <hl>" + key + "</hl>" : "toolbar";
    }

    /// <summary>Digit hotkey of a building in the live build catalog (fallback: the default slot).</summary>
    private string BuildKey(Func<GameBootstrap, BuildingData> pick, int fallback)
    {
        GameBootstrap gb = GameBootstrap.Instance;
        BuildingData data = gb != null ? pick(gb) : null;
        int key = data != null && buildingSystem != null ? buildingSystem.GetHotkey(data) : 0;
        return (key > 0 ? key : fallback).ToString();
    }

    private string PenKey() => BuildKey(g => g.PenData, 1);
    private string ButcherKey() => BuildKey(g => g.ButcherData, 2);
    private string PlantKey() => BuildKey(g => g.PlantData, 3);
    private string FeedStoreKey() => BuildKey(g => g.FeedStoreData, 4);
    private string BeltKey() => BuildKey(g => g.BeltData, 5);
    private string DockKey() => BuildKey(g => g.DockData, 6);

    private float fittedWidth = -1f;

    /// <summary>Note width for this canvas: 560, or 440 below 1600 reference px (ui-spec 2).</summary>
    private float NoteWidthNow => HudLayout.NoteWidth(noteWidth);

    private void FitNote()
    {
        if (noteRect == null || hintText == null) return;
        float h;
        if (collapsed || !hintText.gameObject.activeSelf) h = 40f;
        else
        {
            float innerW = Mathf.Max(100f, NoteWidthNow - 36f);
            Vector2 pref = hintText.GetPreferredValues(hintText.text, innerW, 0f);
            h = Mathf.Clamp(pref.y + 34f + 12f, 72f, 120f);   // max 120 (ui-spec 7.6)
        }
        fittedWidth = NoteWidthNow;
        noteRect.sizeDelta = new Vector2(collapsed ? 300f : fittedWidth, h);
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static Image NewImage(string name, Transform parent, Color c)
    {
        var rt = NewRect(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.color = c;
        return img;
    }

    private static TMP_Text NewText(string name, Transform parent, float size)
    {
        var rt = NewRect(name, parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.fontSize = size;
        t.raycastTarget = false;
        return t;
    }
}
