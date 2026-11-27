using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// T12 - Acts and ratchet.
/// Drives the 20-minute run clock, splits it into three acts ("fiscal quarters"),
/// writes GameState.Act and GameState.TargetMultiplier and fires GameEvents.ActChanged:
///   1..3 when an act starts, 4 when the run time is up.
/// The ratchet is deliberately independent of performance: Corporate raises the
/// target every act no matter how well or badly the player did.
/// Optional HUD hook: act label, time left in the quarter, and a short corporate memo
/// announcing each new target. No welfare values are shown anywhere.
/// </summary>
[DefaultExecutionOrder(-500)]
public class ActManager : MonoBehaviour
{
    [Serializable]
    public class ActConfig
    {
        [Tooltip("Shown on the HUD, e.g. 'Q1 - Spring Harvest'.")]
        public string displayName = "Q1";
        [Tooltip("Length of this act in seconds.")]
        [Min(1f)] public float durationSeconds = 420f;
        [Tooltip("GameState.TargetMultiplier for the whole act. Must never go down.")]
        [Min(0.1f)] public float targetMultiplier = 1f;
        [Tooltip("Corporate memo shown when the act starts. {0} = target change in percent, {1} = act number, {2} = multiplier, " +
                 "{4} = base deadline, {5} = pay cut in percent, {6} = declines allowed (values from the OrderManager).")]
        [TextArea(2, 4)] public string memo = "";
        [Tooltip("Advance notice shown before THIS act starts (memo, Marbles, order board). {0} = target change in percent, " +
                 "{1} = act number, {2} = new multiplier, {3} = time until the review, {4} = base deadline, {5} = pay cut in percent, " +
                 "{6} = declines allowed. Empty = a generic notice.")]
        [TextArea(2, 4)] public string announce = "";
    }

    public static ActManager Instance { get; private set; }

    /// <summary>HUD-friendly event: (act, newMultiplier). Fired together with GameEvents.ActChanged.</summary>
    public static event Action<int, float> ActStartedLocal;

    /// <summary>
    /// Advance notice of the next act, fired once per act <see cref="announceSeconds"/> before its review:
    /// (next act, next multiplier, seconds until it applies, memo text). Marbles, the alert feed and the order board
    /// listen, so the ratchet is announced before it hits.
    /// </summary>
    public static event Action<int, float, float, string> ReviewAnnounced;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetAnnounceStatics() => ReviewAnnounced = null;

    [Header("Acts (default: 0-7, 7-14, 14-20 min)")]
    [SerializeField] private ActConfig[] acts =
    {
        new ActConfig
        {
            displayName = "Q1 · Spring Harvest", durationSeconds = 420f, targetMultiplier = 1.0f,
            memo = "Welcome aboard! Sunny Acres Provisions believes in you. Every body was somebody, and every somebody counts!"
        },
        new ActConfig
        {
            displayName = "Q2 · Growth Phase", durationSeconds = 420f, targetMultiplier = 1.5f, // BAL3: 1.6 -> 1.5 (with the 165 s Act 2 deadline: the first-timer reaches Act 3 without strikes more often; sim_v5.py BAL3)
            memo = "Great news! Demand is up. Q2 targets: order volume x{2}, deadlines {4}, pay per unit -{5}%, {6} declines. Corporate now orders Mince, Sausage and Fillet.",
            announce = "Heads-up from Corporate: at the review in {3}, Q2 targets: order volume x{2}, deadlines {4}, pay per unit -{5}%, {6} declines. Corporate then orders Mince, Sausage and Fillet."
        },
        new ActConfig
        {
            displayName = "Q3 · Maximum Yield", durationSeconds = 360f, targetMultiplier = 4.6f, // ECO1: 2.3 -> 3.6; FE2: 3.6 -> 3.3; BAL1: 3.3 -> 3.8; BAL2: 3.8 -> 3.6; BAL3: 3.6 -> 3.9; SIMP2: 3.9 -> 4.6 together with Fillet 12 -> 10 s (ProcessingPlant): a farm that saves for its second plant from Q2 was promoted in 82-88 % (sim_v5 save_hard, review sim); x4.6 brings it to ~60-70 %, the faster Fillet line keeps one-plant farms (first-timers) alive. Every single Q3 order fits two plants; SIMPB2 (Fillet 9 s): the extreme pair (Fillet 11 + Sausage 32) needs ~99 s against 100-120 s (Docs/Design/rules-simplified.md, SIMP2 / SIMPB2)
            memo = "Shareholders expect continued growth. Q3 targets: order volume x{2}, deadlines {4}, pay per unit -{5}%, no declines: every order is yours. Keep smiling!",
            announce = "Advance notice: at the review in {3}, Q3 targets: order volume x{2}, deadlines {4}, pay per unit -{5}%, no declines: every order is yours."
        },
    };

    [Header("Run")]
    [Tooltip("Start the clock automatically on Start(). Disable if a menu/intro calls StartRun().")]
    [SerializeField] private bool autoStart = true;
    [Tooltip("Seconds before an act ends at which the HUD warns about the upcoming quarterly review.")]
    [SerializeField, Min(0f)] private float reviewWarningSeconds = 30f;
    [Tooltip("Seconds before an act ends at which Corporate announces the next target (memo, Marbles, order board).")]
    [SerializeField, Min(0f)] private float announceSeconds = 45f;
    [Tooltip("Uses scaled time, so Time.timeScale = 0 (pause menus, crisis popups) also pauses the run clock.")]
    [SerializeField] private bool useScaledTime = true;

    [Header("HUD hook (all optional; assigned by the bootstrap or created at runtime)")]
    [SerializeField] private TMP_Text actLabel;
    [SerializeField] private TMP_Text timeLeftLabel;
    [SerializeField] private TMP_Text memoLabel;
    [Tooltip("Optional panel toggled together with the memo (e.g. its background). Empty = the label itself.")]
    [SerializeField] private GameObject memoRoot;
    [Tooltip("If no HUD label was assigned by Start, build a small top-centre HUD (act, review clock, memo banner).")]
    [SerializeField] private bool autoCreateHud = true;
    [SerializeField, Min(0f)] private float memoVisibleSeconds = 8f;
    [SerializeField] private Color timeNormalColor = new Color(0.82f, 0.86f, 0.90f);
    [SerializeField] private Color timeWarningColor = new Color(0.90f, 0.55f, 0.45f);

    [Header("Debug (new Input System, editor / development builds only, off by default)")]
    [Tooltip("Ctrl+Alt + F9 = next act, F10 = +60 s, F11 = toggle 10x clock, F12 = log state.")]
    [SerializeField] private bool debugKeys = false;
    [SerializeField] private bool logActChanges = true;

    private float elapsed;          // seconds since run start
    private int currentAct;         // 0 = not started, 1..3 = act, 4 = time up
    private bool running;
    private float debugSpeed = 1f;
    private float memoHideAt = -1f;
    private int lastShownSecond = -1;
    private float actPulseUntil = -1f;
    private int announcedForAct;
    private const float ActPulseSeconds = 2.5f;

    /// <summary>
    /// Assigns HUD labels at runtime (bootstrap). Call before Start, or any time later; null keeps a label unset.
    /// The memo root (optional) is shown / hidden together with the memo text.
    /// </summary>
    public void SetHudLabels(TMP_Text act, TMP_Text timeLeft, TMP_Text memo, GameObject memoPanel = null)
    {
        actLabel = act;
        timeLeftLabel = timeLeft;
        memoLabel = memo;
        memoRoot = memoPanel;
        lastShownSecond = -1;
        if (MemoObject != null && memoHideAt < 0f) MemoObject.SetActive(false);
    }

    public bool HasHud => actLabel != null || timeLeftLabel != null || memoLabel != null;

    private GameObject MemoObject => memoRoot != null ? memoRoot : (memoLabel != null ? memoLabel.gameObject : null);

    // ---------------------------------------------------------------- public read API

    public int CurrentAct => currentAct;
    public bool IsRunning => running;
    public bool TimeIsUp => currentAct > ActCount;
    public int ActCount => acts != null ? acts.Length : 0;
    public float ElapsedSeconds => elapsed;
    public float TotalRunSeconds
    {
        get { float t = 0f; if (acts != null) foreach (var a in acts) t += a.durationSeconds; return t; }
    }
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
    /// <summary>Multiplier the next act will apply (for previews such as "next quarter: x1.9"). Equals current in the last act.</summary>
    public float NextTargetMultiplier =>
        currentAct >= 1 && currentAct < ActCount ? acts[currentAct].targetMultiplier : GameState.TargetMultiplier;
    /// <summary>True once the next act's target has been announced (until that act starts).</summary>
    public bool NextTargetAnnounced => running && currentAct >= 1 && currentAct < ActCount && announcedForAct == currentAct;
    /// <summary>Display name of the next act ("" in the last act).</summary>
    public string NextActName => currentAct >= 1 && currentAct < ActCount ? acts[currentAct].displayName : "";
    public string CurrentActName =>
        currentAct >= 1 && currentAct <= ActCount ? acts[currentAct - 1].displayName : (TimeIsUp ? "Fiscal Year Closed" : "");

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
        ValidateActs();

        // Reset shared state so a reloaded scene (restart after Game Over) starts clean,
        // even with domain reload disabled in the editor.
        GameState.Act = 1;
        GameState.TargetMultiplier = ActCount > 0 ? acts[0].targetMultiplier : 1f;

        if (MemoObject != null) MemoObject.SetActive(false);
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
        if (autoCreateHud && !HasHud) CreateRuntimeHud();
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

        UpdateHud();
    }

    // ---------------------------------------------------------------- control

    /// <summary>Starts (or restarts) the run clock at act 1.</summary>
    public void StartRun()
    {
        if (ActCount == 0)
        {
            Debug.LogError("ActManager: no acts configured.", this);
            return;
        }
        elapsed = 0f;
        currentAct = 0;
        announcedForAct = 0;
        running = true;
        lastShownSecond = -1;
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

    /// <summary>Jumps to the start of the next act (debug / tutorial skip).</summary>
    public void SkipToNextAct()
    {
        if (!running || currentAct < 1 || TimeIsUp) return;
        Advance(ActEndTime(currentAct) - elapsed + 0.001f);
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

        if (running && currentAct >= 1 && currentAct < ActCount && announcedForAct != currentAct && ActTimeLeft <= announceSeconds)
            AnnounceNext();
    }

    /// <summary>Advance notice of the next act's target (once per act): memo now, event for Marbles / feed / orders.</summary>
    private void AnnounceNext()
    {
        announcedForAct = currentAct;
        ActConfig next = acts[currentAct];
        float cur = GameState.TargetMultiplier;
        float mult = Mathf.Max(cur, next.targetMultiplier);
        int raisePercent = Mathf.RoundToInt((mult / Mathf.Max(0.0001f, cur) - 1f) * 100f);
        string multText = mult.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);
        string text = next.announce;
        if (string.IsNullOrEmpty(text)) text = "Advance notice: at the review in {3}, order volume rises to x{2} (+{0}%).";
        text = FormatActText(text, currentAct + 1, raisePercent, mult, ActTimeLeft);
        text += AnnounceCapacityNote(currentAct + 1);
        ShowMemo(text);

        if (logActChanges)
            Debug.Log($"[ActManager] Act {currentAct + 1} announced {FormatTime(ActTimeLeft)} ahead: x{multText}");

        var handler = ReviewAnnounced;
        if (handler == null) return;
        foreach (Action<int, float, float, string> listener in handler.GetInvocationList())
        {
            try { listener(currentAct + 1, mult, ActTimeLeft, text); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    /// <summary>
    /// Rule 5 placeholders for memo / announce texts: {0} raise %, {1} act, {2} multiplier, {3} time to the review,
    /// {4} base deadline (m:ss), {5} pay cut %, {6} declines allowed. Values come from the order board's config.
    /// </summary>
    private static string FormatActText(string text, int act, int raisePercent, float mult, float timeLeft)
    {
        if (string.IsNullOrEmpty(text)) return text;
        OrderManager om = OrderManager.Instance;
        string deadline = om != null ? Order.FormatTime(om.BaseDeadline(act)) : "?";
        int payCut = om != null ? Mathf.RoundToInt((1f - om.PayFactor(act)) * 100f) : 0;
        int declines = om != null ? Mathf.Max(0, om.DeclineQuota(act)) : 0;
        string multText = mult.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);
        try { return string.Format(text, raisePercent, act, multText, FormatTime(timeLeft), deadline, payCut, declines); }
        catch (FormatException) { return text; }
    }

    /// <summary>
    /// What the next quarter needs on the floor, appended to its advance notice. Q2 without a plant: rule 6 (Corporate
    /// orders every product from Q2). Q3 with fewer than two plants: the volumes need a second line. Empty when equipped.
    /// </summary>
    private string AnnounceCapacityNote(int nextAct)
    {
        if (nextAct == 2 && !ProcessingPlant.AnyExists)
            return " Build a Processing Plant before the review.";
        if (nextAct == 3 && ProcessingPlant.All.Count < 2)
            return " Q3 volumes need a second processing line.";
        return "";
    }

    private void EnterAct(int act)
    {
        float previous = act > 1 ? acts[act - 2].targetMultiplier : acts[0].targetMultiplier;
        float next = acts[act - 1].targetMultiplier;

        currentAct = act;
        GameState.Act = act;
        // Ratchet: never lower the target, whatever the config or performance says.
        GameState.TargetMultiplier = Mathf.Max(GameState.TargetMultiplier, next);

        int raisePercent = Mathf.RoundToInt((next / Mathf.Max(0.0001f, previous) - 1f) * 100f);
        string memo = FormatActText(acts[act - 1].memo, act, raisePercent, GameState.TargetMultiplier, 0f);
        ShowMemo(memo);
        if (act > 1) actPulseUntil = Time.unscaledTime + ActPulseSeconds;
        lastShownSecond = -1;

        if (logActChanges)
            Debug.Log($"[ActManager] Act {act} '{acts[act - 1].displayName}' started at {FormatTime(elapsed)}, TargetMultiplier = {GameState.TargetMultiplier:0.00}");

        Fire(act);
        ActStartedLocal?.Invoke(act, GameState.TargetMultiplier);
    }

    private void TimeUp()
    {
        running = false;
        currentAct = ActCount + 1;
        elapsed = TotalRunSeconds;
        // GameState.Act stays at the last act (3); "time is up" is signalled via ActChanged(4).
        ShowMemo("The fiscal year is closed. Corporate is reviewing your numbers.");

        if (logActChanges)
            Debug.Log("[ActManager] Time is up -> ActChanged(4)");

        Fire(4);
    }

    private static void Fire(int value)
    {
        // Invoke each listener separately so one broken subscriber cannot stop the act flow.
        var handler = GameEvents.ActChanged;
        if (handler == null) return;
        foreach (Action<int> listener in handler.GetInvocationList())
        {
            try { listener(value); }
            catch (Exception e) { Debug.LogException(e); }
        }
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
        for (int i = 1; i < acts.Length; i++)
        {
            if (acts[i].targetMultiplier < acts[i - 1].targetMultiplier)
            {
                Debug.LogWarning($"ActManager: act {i + 1} multiplier is lower than act {i}. The ratchet only goes up; clamping.", this);
                acts[i].targetMultiplier = acts[i - 1].targetMultiplier;
            }
        }
    }

    public static string FormatTime(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return $"{s / 60}:{s % 60:00}";
    }

    // ---------------------------------------------------------------- HUD

    private void ShowMemo(string text)
    {
        if (memoLabel == null || string.IsNullOrEmpty(text)) return;
        memoLabel.text = $"<b>MEMO · Sunny Acres Provisions</b>\n{text}";
        if (MemoObject != null) MemoObject.SetActive(true);
        memoHideAt = Time.unscaledTime + memoVisibleSeconds;
    }

    private void UpdateHud()
    {
        if (MemoObject != null && memoHideAt > 0f && Time.unscaledTime >= memoHideAt && !TimeIsUp)
        {
            MemoObject.SetActive(false);
            memoHideAt = -1f;
        }

        if (actLabel != null)
        {
            // New quarter: the act line pulses for a moment so the ratchet is noticed.
            bool pulsing = actPulseUntil > 0f && Time.unscaledTime < actPulseUntil;
            float k = pulsing ? Mathf.PingPong(Time.unscaledTime * 4f, 1f) : 0f;
            actLabel.transform.localScale = Vector3.one * (1f + 0.08f * k);
            actLabel.color = Color.Lerp(timeNormalColor, timeWarningColor, k);
        }

        if (actLabel == null && timeLeftLabel == null) return;

        int shownSecond = Mathf.CeilToInt(ActTimeLeft);
        if (shownSecond == lastShownSecond) return;   // only rebuild strings once per second
        lastShownSecond = shownSecond;

        if (actLabel != null)
        {
            actLabel.text = currentAct >= 1 && currentAct <= ActCount
                ? $"{CurrentActName}  <size=80%>target x{GameState.TargetMultiplier:0.0#}</size>"
                : CurrentActName;
        }

        if (timeLeftLabel != null)
        {
            if (TimeIsUp || currentAct == 0)
            {
                timeLeftLabel.text = TimeIsUp ? "Review in progress" : "";
                timeLeftLabel.color = timeNormalColor;
            }
            else
            {
                bool lastAct = currentAct == ActCount;
                bool warn = ActTimeLeft <= reviewWarningSeconds;
                string what = lastAct ? "Year-end review" : "Quarterly review";
                string next = !lastAct && warn ? $"  <size=80%>(next target x{NextTargetMultiplier:0.0#})</size>" : "";
                timeLeftLabel.text = $"{what} in {FormatTime(ActTimeLeft)}{next}  <size=80%><alpha=#99>· year ends in {FormatTime(RunTimeLeft)}</size>";
                timeLeftLabel.color = warn ? timeWarningColor : timeNormalColor;
            }
        }
    }

    // ---------------------------------------------------------------- debug

    private void CreateRuntimeHud()
    {
        TMP_Text act = CorporateHud.AddClusterLine("ActLabel", 24f, FontStyles.Bold, 0);
        TMP_Text time = CorporateHud.AddClusterLine("ReviewClock", 18f, FontStyles.Normal, 1);
        GameObject memoPanel = CorporateHud.CreateBanner("CorporateMemo", -250f, 780f, 19f, out TMP_Text memo);
        SetHudLabels(act, time, memo, memoPanel);
    }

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

/// <summary>
/// Small shared runtime HUD for the corporate layer (ActManager, RunTracker) when the bootstrap assigned no labels:
/// a top-centre cluster (act, review clock, performance notices) under the resource bar, and banners for memos.
/// Lives on its own overlay canvas (scene object, rebuilt after every scene reload). Nothing here blocks clicks.
/// </summary>
public static class CorporateHud
{
    public static readonly Color PanelColor = new Color(0.10f, 0.13f, 0.17f, 0.78f);
    public static readonly Color InkColor = new Color(0.86f, 0.89f, 0.93f, 1f);
    private const float TopOffset = -52f;     // below the 44 px resource bar

    private static Canvas canvas;
    private static RectTransform cluster;

    public static Canvas Canvas
    {
        get
        {
            if (canvas != null) return canvas;
            var go = new GameObject("CorporateHUD (runtime)", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            // No GraphicRaycaster: the HUD is read-only and must never eat world clicks.
            return canvas;
        }
    }

    private static RectTransform Cluster
    {
        get
        {
            if (cluster != null) return cluster;
            var go = new GameObject("CorporateCluster", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            cluster = (RectTransform)go.transform;
            cluster.SetParent(Canvas.transform, false);
            cluster.anchorMin = cluster.anchorMax = new Vector2(0.5f, 1f);
            cluster.pivot = new Vector2(0.5f, 1f);
            cluster.anchoredPosition = new Vector2(0f, TopOffset);
            var img = go.GetComponent<Image>();
            img.color = PanelColor;
            img.raycastTarget = false;
            var v = go.GetComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(18, 18, 6, 8);
            v.spacing = 1f;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = true; v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            var fit = go.GetComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return cluster;
        }
    }

    /// <summary>Adds one centred line to the top cluster. Lower order = higher up.</summary>
    public static TMP_Text AddClusterLine(string name, float size, FontStyles style, int order)
    {
        RectTransform parent = Cluster;
        TMP_Text t = NewText(name, parent, size, style);
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.gameObject.AddComponent<LayoutElement>().minWidth = 440f;
        // Keep the requested order even if the lines are created by different components.
        t.transform.SetSiblingIndex(Mathf.Clamp(order, 0, parent.childCount - 1));
        t.name = name + " #" + order;
        SortByOrder(parent);
        return t;
    }

    /// <summary>A centred banner (panel + wrapped text) at the given top offset. Returns the panel to show / hide.</summary>
    public static GameObject CreateBanner(string name, float top, float width, float size, out TMP_Text text)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        var rt = (RectTransform)go.transform;
        rt.SetParent(Canvas.transform, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, top);
        rt.sizeDelta = new Vector2(width, 0f);
        var img = go.GetComponent<Image>();
        img.color = new Color(0.87f, 0.88f, 0.85f, 0.96f);   // memo paper
        img.raycastTarget = false;
        var v = go.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(20, 20, 10, 12);
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        go.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        text = NewText(name + "Text", rt, size, FontStyles.Normal);
        text.color = new Color(0.15f, 0.19f, 0.24f, 1f);
        text.textWrappingMode = TextWrappingModes.Normal;
        go.SetActive(false);
        return go;
    }

    private static TMP_Text NewText(string name, Transform parent, float size, FontStyles style)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.fontSize = size;
        t.fontStyle = style;
        t.alignment = TextAlignmentOptions.Center;
        t.color = InkColor;
        t.richText = true;
        t.raycastTarget = false;
        return t;
    }

    private static void SortByOrder(RectTransform parent)
    {
        var children = new System.Collections.Generic.List<Transform>();
        foreach (Transform c in parent) children.Add(c);
        children.Sort((a, b) => OrderOf(a).CompareTo(OrderOf(b)));
        for (int i = 0; i < children.Count; i++) children[i].SetSiblingIndex(i);
    }

    private static int OrderOf(Transform t)
    {
        int i = t.name.LastIndexOf('#');
        return i >= 0 && int.TryParse(t.name.Substring(i + 1), out int o) ? o : 99;
    }
}
