using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// UI 1.0 run flow (plan 2.9). Listens to <see cref="LPGameFlow.RunStartRequested"/> (main menu "NEW GAME", or the
/// end screen's "TRY AGAIN" straight after a reload):
///   - tutorial: order slots 1, offers held, the TutorialDirector walks the player through; the 20:00 clock
///     (ActManager) starts when the tutorial finishes (TutorialDirector.Finished or <see cref="StartRunClock"/>), then
///     slots 2 and offers released.
///   - no tutorial: slots 2, offers on, clock starts at once, one Butch line.
/// Also: the first Pen placed in a run gets the 4 starter long pigs (RunRulesConfig: count, mean weight +- spread) and a
/// Butch line; banners "5 MINUTES LEFT" (15:00) and "1 MINUTE LEFT" (19:00).
/// Lives in Game.unity ("--- Managers ---"); tolerates every missing manager.
/// </summary>
[DefaultExecutionOrder(-300)]
[DisallowMultipleComponent]
public class RunFlow : MonoBehaviour
{
    public static RunFlow Instance { get; private set; }

    /// <summary>True from a tutorial run's start until its clock starts (BrokeRule and others stay quiet meanwhile).</summary>
    public static bool InTutorial { get; private set; }

    /// <summary>Fired once per run when the 20:00 clock starts (after the tutorial, or at once without it).</summary>
    public static event Action ClockStarted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        InTutorial = false;
        ClockStarted = null;
    }

    // Slot counts, starter pigs and milestones come from GameConfig (RunRulesConfig, RunScheduleConfig, PigBalanceConfig).

    [Header("Butch")]
    [SerializeField] private string noTutorialLine = "Build a Pen, a Feed Store and a Harvestry. The first order is on its way.";
    [SerializeField] private string starterPigsLine = "Four fresh arrivals, courtesy of Corporate.";

    private bool handled;
    private bool tutorialRun;
    private bool clockStarted;
    private bool starterPigsGiven;
    private TutorialDirector hookedTutorial;
    private BuildingSystem buildingSystem;
    private Building pendingStarterPen;
    private int pendingStarterFrames;
    private int milestonesShown;

    /// <summary>True when this run started with the tutorial.</summary>
    public bool TutorialRun => tutorialRun;
    /// <summary>True once the 20:00 clock was started in this run.</summary>
    public bool IsClockStarted => clockStarted;

    // ---------------------------------------------------------------- lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        InTutorial = false;
        LongPigNames.ResetRun(); // every scene load is a fresh run: a fresh name bag
        LPGameFlow.RunStartRequested += OnRunStartRequested;
    }

    private void Start()
    {
        HookBuildingSystem();
        // The run may have been requested before this component existed (e.g. "TRY AGAIN" starts in an Awake).
        if (!handled && LPGameFlow.RunStarted) OnRunStartRequested(LPGameFlow.TutorialEnabled);
    }

    private void OnDestroy()
    {
        LPGameFlow.RunStartRequested -= OnRunStartRequested;
        if (buildingSystem != null) buildingSystem.BuildingPlaced -= OnBuildingPlaced;
        UnhookTutorial();
        if (Instance == this)
        {
            Instance = null;
            InTutorial = false;
        }
    }

    private void Update()
    {
        if (buildingSystem == null) HookBuildingSystem();
        TickStarterPen();
        TickTutorialEnd();
        TickMilestones();
    }

    // ---------------------------------------------------------------- run start

    private void OnRunStartRequested(bool tutorial)
    {
        if (handled) return;
        handled = true;
        tutorialRun = tutorial;
        OrderManager om = OrderManager.Instance;

        if (tutorial)
        {
            InTutorial = true;
            if (om != null)
            {
                om.SetSlotCount(GameConfig.Instance.RunRules.tutorialOrderSlots);
                om.OffersHeld = true;
            }
            StartTutorial();
        }
        else
        {
            InTutorial = false;
            StopStrayTutorial();
            if (om != null)
            {
                om.SetSlotCount(GameConfig.Instance.RunRules.runOrderSlots);
                om.OffersHeld = false;
            }
            StartRunClock();
            LPUI.Say(noTutorialLine, LPMood.Explaining, 1);
        }
    }

    /// <summary>
    /// Ends the tutorial phase and starts the 20:00 clock: order slots 2, offers released, ActManager.StartRun().
    /// Safe to call more than once (TutorialDirector may call it at its end; RunFlow also listens to Finished).
    /// </summary>
    public static void StartRunClock()
    {
        if (Instance != null) { Instance.BeginClock(); return; }
        // No RunFlow in the scene: do the minimum.
        InTutorial = false;
        if (ActManager.Instance != null) ActManager.Instance.StartRun();
    }

    private void BeginClock()
    {
        if (clockStarted) return;
        clockStarted = true;
        InTutorial = false;
        UnhookTutorial();

        OrderManager om = OrderManager.Instance;
        if (om != null)
        {
            om.SetSlotCount(GameConfig.Instance.RunRules.runOrderSlots);
            om.OffersHeld = false;
        }

        ActManager am = ActManager.Instance;
        if (am != null && !am.HasStarted) am.StartRun();
        milestonesShown = 0;
        LPEvents.Each(ClockStarted, h => h());
    }

    // ---------------------------------------------------------------- tutorial

    private void StartTutorial()
    {
        TutorialDirector td = TutorialDirector.Instance != null
            ? TutorialDirector.Instance
            : FindAnyObjectByType<TutorialDirector>(FindObjectsInactive.Include);
        if (td == null)
        {
            var go = new GameObject("TutorialDirector");
            td = go.AddComponent<TutorialDirector>();
        }
        HookTutorial(td);

        // Begin() is idempotent; the director also starts itself on RunStartRequested(true), whichever comes first.
        td.Begin();
    }

    private void HookTutorial(TutorialDirector td)
    {
        if (td == hookedTutorial) return;
        UnhookTutorial();
        hookedTutorial = td;
        if (td != null) td.Finished += OnTutorialFinished;
    }

    private void UnhookTutorial()
    {
        if (hookedTutorial != null) hookedTutorial.Finished -= OnTutorialFinished;
        hookedTutorial = null;
    }

    private void OnTutorialFinished() => BeginClock();

    /// <summary>Safety net: a tutorial run whose director vanished (destroyed / never created) still gets its clock.</summary>
    private void TickTutorialEnd()
    {
        if (!tutorialRun || clockStarted || !handled) return;
        if (hookedTutorial == null && TutorialDirector.Instance == null)
        {
            Debug.LogWarning("RunFlow: tutorial run without a TutorialDirector - starting the clock.", this);
            BeginClock();
        }
        else if (hookedTutorial == null && TutorialDirector.Instance != null)
        {
            HookTutorial(TutorialDirector.Instance);
        }
    }

    /// <summary>A run without the tutorial: a director that started on its own is wrapped up silently.</summary>
    private void StopStrayTutorial()
    {
        TutorialDirector td = TutorialDirector.Instance;
        if (td != null && td.IsRunning) td.SkipTutorial();
    }

    // ---------------------------------------------------------------- starter long pigs

    private void HookBuildingSystem()
    {
        if (buildingSystem != null) return;
        buildingSystem = FindAnyObjectByType<BuildingSystem>();
        if (buildingSystem != null) buildingSystem.BuildingPlaced += OnBuildingPlaced;
    }

    private void OnBuildingPlaced(Building building, int cost)
    {
        if (!GameConfig.Instance.RunRules.giveStarterPigs || starterPigsGiven || building == null) return;
        if (building.GetComponentInChildren<Pen>() == null) return;
        starterPigsGiven = true;
        // One frame later: the pen sets itself up (capacity, preview flag) in its own Awake / Start.
        pendingStarterPen = building;
        pendingStarterFrames = 2;
    }

    private void TickStarterPen()
    {
        if (pendingStarterPen == null) return;
        if (--pendingStarterFrames > 0) return;
        Building b = pendingStarterPen;
        pendingStarterPen = null;
        Pen pen = b.GetComponentInChildren<Pen>();
        if (pen == null) return;

        // Another pen already holds living long pigs (old starter farm): Corporate sends no extra ones.
        foreach (Pen other in Pen.All)
            if (other != null && other != pen && other.AliveCount > 0) return;

        RunRulesConfig rules = GameConfig.Instance.RunRules;
        PigBalanceConfig pigs = GameConfig.Instance.PigBalance;
        int added = 0;
        float kg = rules.starterPigWeightKg, spread = rules.starterWeightSpreadKg;
        for (int i = 0; i < rules.starterPigCount; i++)
        {
            LongPigData pig = Pen.CreatePig(UnityEngine.Random.Range(kg - spread, kg + spread));
            pig.Health = UnityEngine.Random.Range(pigs.newPigHealthRange.x, pigs.newPigHealthRange.y);
            pig.Stress = UnityEngine.Random.Range(pigs.newPigStressRange.x, pigs.newPigStressRange.y);
            if (pen.TryAddPig(pig)) added++;
        }
        if (added > 0) LPUI.Say(starterPigsLine, LPMood.Laughing, 1);
    }

    // ---------------------------------------------------------------- milestones

    private void TickMilestones()
    {
        ActManager am = ActManager.Instance;
        List<RunScheduleConfig.Milestone> milestones = GameConfig.Instance.RunSchedule.milestones;
        if (am == null || !am.IsRunning || milestones == null) return;
        while (milestonesShown < milestones.Count)
        {
            RunScheduleConfig.Milestone m = milestones[milestonesShown];
            if (m == null) { milestonesShown++; continue; }
            float at = m.secondsLeft;
            // A run shorter than a milestone never shows it (e.g. a debug clock of 3 minutes and "5 MINUTES LEFT").
            if (at >= am.TotalRunSeconds) { milestonesShown++; continue; }
            if (am.RunTimeLeft > at) break;
            string text = m.banner;
            milestonesShown++;
            if (!string.IsNullOrEmpty(text)) LPUI.Banner(text, LPBannerKind.Neutral);
        }
    }
}
