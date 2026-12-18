using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// T12 - Acts and ratchet (UI 1.0: seasons hidden).
/// Drives the 20-minute run clock (20:00 = promoted), splits it into three acts, writes GameState.Act and
/// GameState.TargetMultiplier and fires GameEvents.ActChanged: 1..3 when an act starts, 4 when the run time is up.
/// The ratchet is deliberately independent of performance: Corporate raises the target every act no matter what.
///
/// UI 1.0 (plan 2.9): no quarter / season names are ever shown and there is no HUD of its own. The clock does not start
/// by itself (<see cref="autoStart"/> false): RunFlow calls <see cref="StartRun"/> when the run (or the tutorial's end)
/// says so. On act 2 / 3 start: banner "TARGETS RAISED" + one Butch line; the advance notice is a Butch line.
/// </summary>
[DefaultExecutionOrder(-500)]
public class ActManager : MonoBehaviour
{
    public static ActManager Instance { get; private set; }

    /// <summary>(act, newMultiplier). Fired together with GameEvents.ActChanged.</summary>
    public static event Action<int, float> ActStartedLocal;

    /// <summary>
    /// Advance notice of the next act, fired once per act RunScheduleConfig.announceSeconds before its review:
    /// (next act, next multiplier, seconds until it applies, the Butch line that was said).
    /// </summary>
    public static event Action<int, float, float, string> ReviewAnnounced;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        ReviewAnnounced = null;
        ActStartedLocal = null;
    }

    [Header("Run")]
    [Tooltip("Start the clock automatically on Start(). Off in UI 1.0: RunFlow calls StartRun() (after the tutorial).")]
    [SerializeField] private bool autoStart = false;
    [Tooltip("Uses scaled time, so Time.timeScale = 0 (pause menus, crisis prompts) also pauses the run clock.")]
    [SerializeField] private bool useScaledTime = true;

    [Header("Announcements (UI 1.0)")]
    [Tooltip("Banner + Butch line when act 2 / 3 starts, Butch line for the advance notice. Off = silent ratchet.")]
    [SerializeField] private bool announce = true;
    [SerializeField] private string targetsRaisedBanner = "TARGETS RAISED";
    [SerializeField] private string targetsRaisedLine = "Corporate raised the targets. Bigger orders, less pay per piece.";
    [Tooltip("{0} = seconds until the review.")]
    [SerializeField] private string reviewNoticeLine = "Heads up: Corporate reviews the numbers in {0} seconds.";

    [Header("Debug (new Input System, editor / development builds only, off by default)")]
    [Tooltip("Ctrl+Alt + F9 = start / next act, F10 = +60 s, F11 = toggle 10x clock, F12 = log state.")]
    [SerializeField] private bool debugKeys = false;
    [SerializeField] private bool logActChanges = true;

    private float elapsed;          // seconds since run start
    private int currentAct;         // 0 = not started, 1..3 = act, 4 = time up
    private bool running;
    private float debugSpeed = 1f;
    private int announcedForAct;
    private RunScheduleConfig schedule;

    // Acts, lengths, multipliers and the announce lead come from GameConfig.RunSchedule.
    private RunScheduleConfig Schedule => schedule != null ? schedule : (schedule = GameConfig.Instance.RunSchedule);
    private List<RunScheduleConfig.ActDefinition> acts => Schedule.acts;


    // ---------------------------------------------------------------- public read API

    public int CurrentAct => currentAct;
    public bool IsRunning => running;
    /// <summary>True once StartRun() ran in this scene (also after the time is up).</summary>
    public bool HasStarted => currentAct > 0;
    public bool TimeIsUp => currentAct > ActCount;
    public int ActCount => Schedule.ActCount;
    public float ElapsedSeconds => elapsed;
    public float TotalRunSeconds => Schedule.TotalRunSeconds;
    public float RunTimeLeft => Mathf.Max(0f, TotalRunSeconds - elapsed);
    public float RunProgress01 => TotalRunSeconds > 0f ? Mathf.Clamp01(elapsed / TotalRunSeconds) : 1f;
    public float ActTimeLeft => Mathf.Max(0f, ActEndTime(currentAct) - elapsed);
    public float ActProgress01
    {
        get
        {
            if (currentAct < 1 || currentAct > ActCount) return currentAct > ActCount ? 1f : 0f;
            float start = ActEndTime(currentAct - 1);
            float len = acts[currentAct - 1].durationSeconds;
            return Mathf.Clamp01((elapsed - start) / len);
        }
    }
    /// <summary>Multiplier the next act will apply. Equals current in the last act.</summary>
    public float NextTargetMultiplier =>
        currentAct >= 1 && currentAct < ActCount ? acts[currentAct].targetMultiplier : GameState.TargetMultiplier;
    /// <summary>True once the next act's target has been announced (until that act starts).</summary>
    public bool NextTargetAnnounced => running && currentAct >= 1 && currentAct < ActCount && announcedForAct == currentAct;
    /// <summary>Run clock as the pause menu shows it: "12:41" (elapsed, counts up to 20:00).</summary>
    public string ClockText => FormatTime(Mathf.Floor(elapsed));
    /// <summary>"20:00".</summary>
    public string TotalText => FormatTime(TotalRunSeconds);

    // ---------------------------------------------------------------- lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("ActManager: second instance found, destroying it.", this);
            Destroy(this);
            return;
        }
        Instance = this;
        schedule = GameConfig.Instance.RunSchedule;
        ValidateActs();

        // Reset shared state so a reloaded scene (restart after Game Over) starts clean,
        // even with domain reload disabled in the editor.
        GameState.Act = 1;
        GameState.TargetMultiplier = ActCount > 0 ? acts[0].targetMultiplier : 1f;
    }

    private void OnEnable()
    {
        GameEvents.GameOver += HandleRunEnded;
        GameEvents.Promoted += HandleRunEnded;
    }

    private void OnDisable()
    {
        GameEvents.GameOver -= HandleRunEnded;
        GameEvents.Promoted -= HandleRunEnded;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        // Start() runs after every Awake/OnEnable, so listeners are subscribed before ActChanged(1).
        if (autoStart) StartRun();
    }

    private void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (debugKeys) HandleDebugKeys();
#endif

        if (running)
        {
            float dt = (useScaledTime ? Time.deltaTime : Time.unscaledDeltaTime) * debugSpeed;
            Advance(dt);
        }
    }

    // ---------------------------------------------------------------- control

    /// <summary>
    /// Starts the run clock at act 1. Ignored while the clock already runs (RunFlow and the tutorial may both ask);
    /// after the time is up (or before the first start) it starts a fresh clock.
    /// </summary>
    public void StartRun()
    {
        if (ActCount == 0)
        {
            Debug.LogError("ActManager: no acts configured.", this);
            return;
        }
        if (running) return;
        elapsed = 0f;
        currentAct = 0;
        announcedForAct = 0;
        running = true;
        GameState.TargetMultiplier = acts[0].targetMultiplier;
        EnterAct(1);
    }

    /// <summary>Stops the clock without firing anything (e.g. on Game Over).</summary>
    public void StopRun() => running = false;

    /// <summary>Pauses/resumes only the run clock (independent of Time.timeScale).</summary>
    public void SetPaused(bool paused)
    {
        if (TimeIsUp || currentAct == 0) return;
        running = !paused;
    }

    /// <summary>Jumps to the start of the next act (debug).</summary>
    public void SkipToNextAct()
    {
        if (!running || currentAct < 1 || TimeIsUp) return;
        Advance(ActEndTime(currentAct) - elapsed + 0.001f);
    }

    /// <summary>Debug: moves the clock forward (milestones, acts and time-up fire in order).</summary>
    public void DebugAdvance(float seconds)
    {
        if (running) Advance(seconds);
    }

    private void Advance(float dt)
    {
        if (dt <= 0f) return;
        elapsed += dt;

        // Loop so a large dt (debug skip, hitch) still fires every act in order, never skipping one.
        while (running && currentAct >= 1 && currentAct <= ActCount && elapsed >= ActEndTime(currentAct))
        {
            if (currentAct < ActCount) EnterAct(currentAct + 1);
            else TimeUp();
        }

        if (running && currentAct >= 1 && currentAct < ActCount && announcedForAct != currentAct && ActTimeLeft <= Schedule.announceSeconds)
            AnnounceNext();
    }

    /// <summary>Advance notice of the next act's target (once per act): one Butch line, plus the event.</summary>
    private void AnnounceNext()
    {
        announcedForAct = currentAct;
        RunScheduleConfig.ActDefinition next = acts[currentAct];
        float mult = Mathf.Max(GameState.TargetMultiplier, next.targetMultiplier);
        float left = ActTimeLeft;
        string line = SafeFormat(reviewNoticeLine, Mathf.Max(1, Mathf.RoundToInt(left)));
        line += CapacityNote(currentAct + 1);
        if (announce) LPUI.Say(line, LPMood.Thinking, 2);

        if (logActChanges)
            Debug.Log($"[ActManager] Act {currentAct + 1} announced {FormatTime(left)} ahead: x{mult:0.0#}");

        int nextAct = currentAct + 1;
        LPEvents.Each(ReviewAnnounced, h => h(nextAct, mult, left, line));
    }

    /// <summary>
    /// What the next act needs on the floor, appended to the advance notice: act 2 brings Mince / Sausage / Steak orders,
    /// act 3 volumes want a second Butchery. Empty when equipped.
    /// </summary>
    private static string CapacityNote(int nextAct)
    {
        if (nextAct == 2 && !ProcessingPlant.AnyExists)
            return " Better have a Butchery by then.";
        if (nextAct == 3 && ProcessingPlant.All.Count < 2)
            return " A second Butchery would help.";
        return "";
    }

    private void EnterAct(int act)
    {
        float next = acts[act - 1].targetMultiplier;

        currentAct = act;
        GameState.Act = act;
        // Ratchet: never lower the target, whatever the config or performance says.
        GameState.TargetMultiplier = Mathf.Max(GameState.TargetMultiplier, next);

        if (act > 1 && announce)
        {
            LPUI.Banner(targetsRaisedBanner, LPBannerKind.Neutral);
            LPUI.Say(targetsRaisedLine, LPMood.Annoyed, 2);
        }

        if (logActChanges)
            Debug.Log($"[ActManager] {acts[act - 1].displayName} started at {FormatTime(elapsed)}, TargetMultiplier = {GameState.TargetMultiplier:0.00}");

        Fire(act);
        float mult = GameState.TargetMultiplier;
        LPEvents.Each(ActStartedLocal, h => h(act, mult));
    }

    private void TimeUp()
    {
        running = false;
        currentAct = ActCount + 1;
        elapsed = TotalRunSeconds;
        // GameState.Act stays at the last act (3); "time is up" is signalled via ActChanged(4) -> RunTracker promotes.
        if (logActChanges)
            Debug.Log("[ActManager] Time is up -> ActChanged(4)");

        Fire(4);
    }

    private static void Fire(int value)
    {
        // Invoke each listener separately so one broken subscriber cannot stop the act flow.
        LPEvents.Each(GameEvents.ActChanged, h => h(value));
    }

    private void HandleRunEnded(RunSummary _) => StopRun();

    // ---------------------------------------------------------------- helpers

    /// <summary>Elapsed-time at which the given act ends (act 0 -> 0).</summary>
    private float ActEndTime(int act)
    {
        float t = 0f;
        int n = Mathf.Min(act, ActCount);
        for (int i = 0; i < n; i++) t += acts[i].durationSeconds;
        return t;
    }

    private void ValidateActs()
    {
        if (acts == null) return;
        // Warn only: the config asset is never modified at runtime; EnterAct never lowers the target anyway.
        for (int i = 0; i < acts.Count; i++)
        {
            if (acts[i] == null) Debug.LogError($"ActManager: act {i + 1} in RunScheduleConfig is empty.", this);
            else if (i > 0 && acts[i - 1] != null && acts[i].targetMultiplier < acts[i - 1].targetMultiplier)
                Debug.LogWarning($"ActManager: act {i + 1} multiplier is lower than act {i}. The ratchet only goes up.", this);
        }
    }

    public static string FormatTime(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return $"{s / 60}:{s % 60:00}";
    }

    private static string SafeFormat(string format, object arg)
    {
        try { return string.Format(format ?? "", arg); }
        catch (FormatException) { return format; }
    }

    // ---------------------------------------------------------------- debug

    private void HandleDebugKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        // Ctrl+Alt so no plain F-key collides with other systems' keys.
        if (!kb.ctrlKey.isPressed || !kb.altKey.isPressed) return;

        if (kb.f9Key.wasPressedThisFrame)
        {
            if (currentAct == 0 || TimeIsUp) StartRun();
            else SkipToNextAct();
        }
        if (kb.f10Key.wasPressedThisFrame && running) Advance(60f);
        if (kb.f11Key.wasPressedThisFrame)
        {
            debugSpeed = debugSpeed > 1f ? 1f : 10f;
            Debug.Log($"[ActManager] Debug clock speed x{debugSpeed}");
        }
        if (kb.f12Key.wasPressedThisFrame)
        {
            Debug.Log($"[ActManager] act={currentAct} GameState.Act={GameState.Act} mult={GameState.TargetMultiplier:0.00} " +
                      $"elapsed={FormatTime(elapsed)} actLeft={FormatTime(ActTimeLeft)} runLeft={FormatTime(RunTimeLeft)} running={running}");
        }
    }
}
