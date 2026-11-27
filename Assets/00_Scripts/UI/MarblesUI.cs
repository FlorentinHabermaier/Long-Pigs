using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Marbles, the grinning mascot in the corner. Portrait + speech bubble with a prioritised line queue and typewriter text.
///
/// Listens to every <see cref="GameEvents"/> trigger and picks a line from <see cref="MarblesLines"/> by trigger and act.
/// Tone shifts per act (colours, title, typing speed, wording: names in Act 1, IDs from Act 2). From Act 3 the portrait
/// glitches (jitter, colour split, corrupted text); other systems can hook into <see cref="GlitchPulse"/> / onGlitch.
///
/// Flow rules (keep the player's attention on decisions, not on Marbles):
///  - Critical/Important lines interrupt lower ones; routine chatter only speaks when the bubble is free and is rate-limited.
///  - The first time any trigger happens it always speaks (that's how the player learns what just happened).
///  - Several deaths in a short window are merged into one line; repeated order lines replace the older queued one.
///  - Click the bubble to finish typing / skip; click the portrait to replay the last line.
///  - Uses unscaled time, so it keeps talking while a crisis popup pauses the game.
/// Works with no references and no asset: it builds its own UI and uses the built-in default lines.
/// </summary>
[DisallowMultipleComponent]
public class MarblesUI : MonoBehaviour
{
    public static MarblesUI Instance { get; private set; }

    /// <summary>Act-3 glitch hook. Fired with intensity 0..1 each time Marbles glitches (screen shake, audio, VFX...).</summary>
    public static event Action<float> GlitchPulse;

    [Serializable]
    public class ActStyle
    {
        public string title = "Marbles";
        public Color bubbleColor = Color.white;
        public Color textColor = Color.black;
        public Color portraitTint = Color.white;
        [Min(5f)] public float charsPerSecond = 45f;
        [Tooltip("Base time a fully typed line stays up (plus holdPerChar per character).")]
        [Min(0.5f)] public float holdSeconds = 2.4f;
        [Tooltip("Seconds of silence before an Idle line. 0 = never.")]
        [Min(0f)] public float idleSeconds = 45f;
        [Tooltip("Placeholder face text when no portrait sprite is set.")]
        public string face = "^_^";
    }

    private class Line
    {
        public string text;
        public MarblesPriority priority;
        public MarblesTrigger trigger;
        public int act;
        public int group;
        public bool sticky;
        public float hold;   // > 0: explicit hold seconds (PushLine), otherwise computed from length
    }

    private struct Ctx
    {
        public LongPigData pig;
        public int count;
        public string crisis;
        public bool hasSummary;
        public RunSummary summary;
    }

    private enum Phase { Hidden, FadingIn, Typing, Holding, FadingOut, Gap }

    // ------------------------------------------------------------------ inspector

    [Header("Line table (optional; built-in defaults are used when empty)")]
    [SerializeField] private MarblesLines lines;

    [Header("References (leave empty to auto-build)")]
    [SerializeField] private Image portrait;
    [SerializeField] private TMP_Text nameLabel;
    [SerializeField] private Image bubble;
    [SerializeField] private TMP_Text bubbleText;
    [Tooltip("Small '>>' mark shown when more lines are waiting.")]
    [SerializeField] private TMP_Text continueMark;
    [Tooltip("Optional font/material source for auto-built texts.")]
    [SerializeField] private TMP_Text fontTemplate;
    [SerializeField] private Sprite bubbleSprite;
    [Tooltip("Auto-built bubble width in canvas units.")]
    [SerializeField, Min(200f)] private float bubbleWidth = 400f;
    [SerializeField, Min(16f)] private float fontSize = 18f;

    [Header("Portrait sprites (optional; index 0 = Act 1)")]
    [SerializeField] private Sprite[] portraitByAct = new Sprite[3];
    [Tooltip("Shown for single frames during an act-3 glitch.")]
    [SerializeField] private Sprite glitchPortrait;

    [Header("Tone per act (index 0 = Act 1)")]
    [SerializeField] private ActStyle[] actStyles = DefaultStyles();

    [Header("Timing")]
    [SerializeField, Min(0f)] private float holdPerChar = 0.03f;
    [SerializeField, Min(0.5f)] private float minHold = 2.0f;
    [SerializeField, Min(1f)] private float maxHold = 7.0f;
    [Tooltip("Hold time multiplier while more lines are waiting.")]
    [SerializeField, Range(0.2f, 1f)] private float queuedHoldFactor = 0.6f;
    [SerializeField, Min(0f)] private float gapSeconds = 0.35f;
    [SerializeField, Min(0.01f)] private float fadeSeconds = 0.18f;
    [SerializeField, Min(0f)] private float sentencePause = 0.18f;
    [SerializeField, Min(0f)] private float commaPause = 0.07f;
    [SerializeField, Range(1, 10)] private int maxQueue = 4;
    [Tooltip("Game Over / Promoted lines stay this long.")]
    [SerializeField, Min(1f)] private float endLineHold = 14f;

    [Header("Chatter control")]
    [SerializeField, Min(0f)] private float pigSentCooldown = 10f;
    [SerializeField, Min(0f)] private float pigProcessedCooldown = 18f;
    [SerializeField, Min(0f)] private float coveredUpCooldown = 6f;
    [SerializeField, Min(0f)] private float orderReceivedCooldown = 3f;
    [Tooltip("Deaths inside this window are merged into one PigDiedMany line.")]
    [SerializeField, Min(0f)] private float deathCoalesceWindow = 1.5f;
    [Tooltip("Minimum seconds between death lines. Deaths during the cooldown are added to the next line's {count}.")]
    [SerializeField, Min(0f)] private float deathLineCooldown = 6f;
    [SerializeField] private bool firstTimeAlwaysSpeaks = true;

    [Header("Orders")]
    [Tooltip("Used for {maxMissed}/{missedLeft} (GDD: game over after 3 missed orders).")]
    [SerializeField, Min(1)] private int maxMissedOrders = 3;

    [Header("Intro")]
    [Tooltip("If no ActChanged(1) arrives within this many seconds (no ActManager), play the Act 1 intro anyway. 0 = off.")]
    [SerializeField, Min(0f)] private float introFallbackDelay = 1.5f;

    [Header("Act-3 glitch")]
    [Tooltip("Glitching starts in this act. 0 = never.")]
    [SerializeField, Range(0, 3)] private int glitchFromAct = 3;
    [SerializeField, Min(0.5f)] private float glitchIntervalMin = 4f;
    [SerializeField, Min(0.5f)] private float glitchIntervalMax = 10f;
    [SerializeField, Min(0.05f)] private float glitchDuration = 0.35f;
    [SerializeField, Min(0f)] private float glitchJitter = 7f;
    [SerializeField, Range(0f, 1f)] private float glitchCorruptChance = 0.12f;
    [SerializeField] private Color glitchColorA = new Color(1f, 0.25f, 0.3f);
    [SerializeField] private Color glitchColorB = new Color(0.3f, 0.95f, 1f);
    [SerializeField] private string[] glitchFaces = { "O_O", "^_-", "x_x", "^__^", "#_#", "^_^" };
    [SerializeField] private UnityEvent onGlitch = new UnityEvent();

    [Header("Debug (hold Left Shift + Right Ctrl + key; see notes file)")]
    [Tooltip("Off by default: Shift+digits collide with FeedStore bulk-buy. When on, also hold Right Ctrl.")]
    [SerializeField] private bool debugKeys = false;
    [Tooltip("Off: debug keys only drive Marbles. On: they invoke the real GameEvents (other systems react too).")]
    [SerializeField] private bool debugFireGlobalEvents = false;
    [SerializeField] private bool logLines = false;

    // ------------------------------------------------------------------ runtime

    private MarblesLines table;
    private bool ownsTable;
    private Canvas canvas;
    private RectTransform bubbleRect;
    private RectTransform portraitRect;
    private CanvasGroup bubbleGroup;
    private Image bubbleTail;
    private TMP_Text placeholderFace;
    private Image placeholderHat;
    private Vector2 portraitBasePos;
    private Vector3 portraitBaseScale = Vector3.one;
    private Vector2 bubbleBaseSize;

    private readonly List<Line> queue = new List<Line>();
    private Line current;
    private Line lastSpoken;
    private Phase phase = Phase.Hidden;
    private float phaseT;
    private float holdLeft;
    private float typeTimer;
    private int shownChars;
    private string fullText = "";
    private string plainText = "";
    private int groupCounter;

    private readonly Dictionary<MarblesTrigger, float> nextAllowed = new Dictionary<MarblesTrigger, float>();
    private readonly HashSet<MarblesTrigger> seenTriggers = new HashSet<MarblesTrigger>();
    private readonly Dictionary<MarblesLineSet, List<int>> bags = new Dictionary<MarblesLineSet, List<int>>();
    private readonly Dictionary<MarblesLineSet, int> lastPicked = new Dictionary<MarblesLineSet, int>();

    private int missedOrders;
    private bool runEnded;
    private bool introPlayed;
    private float introTimer;
    private float idleTimer;

    private int pendingDeaths;
    private LongPigData pendingDeathPig;
    private float deathTimer;
    private float deathNextAllowed;

    private float glitchT;
    private float glitchIntensity;
    private float nextGlitchIn;
    private float corruptTick;
    private int debugActOverride;

    private static readonly string[] StubNames = { "Penny", "Hank", "Rosie", "Walter", "Mabel", "Otis", "June", "Earl" };
    private const string CorruptGlyphs = "#%&@$*!?/\\|01_=";

    /// <summary>The act Marbles is currently styled for (1..3).</summary>
    public int CurrentAct => debugActOverride > 0 ? debugActOverride : Mathf.Clamp(GameState.Act, 1, 3);
    public bool IsSpeaking => current != null;
    /// <summary>True while a line is showing or waiting in the queue.</summary>
    public bool IsBusy => current != null || queue.Count > 0;
    /// <summary>Set by the tutorial: idle tips stay quiet while true (they would repeat the tutorial).</summary>
    public bool SuppressIdle { get; set; }

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("MarblesUI: a second instance was found and disabled.", this);
            enabled = false;
            return;
        }
        Instance = this;

        if (lines != null) table = lines;
        else { table = MarblesLines.CreateDefault(); ownsTable = true; }

        EnsureUI();
        ScheduleNextGlitch();
        SetBubbleVisible(0f);
        ApplyStyle(CurrentAct);
    }

    private void OnEnable()
    {
        if (Instance != this) return;
        GameEvents.ActChanged += OnActChanged;
        GameEvents.OrderReceived += OnOrderReceived;
        GameEvents.OrderCompleted += OnOrderCompleted;
        GameEvents.OrderMissed += OnOrderMissed;
        GameEvents.CoveredUp += OnCoveredUp;
        GameEvents.PigSentToButcher += OnPigSentToButcher;
        GameEvents.PigProcessed += OnPigProcessed;
        GameEvents.PigDied += OnPigDied;
        GameEvents.CrisisStarted += OnCrisisStarted;
        GameEvents.GameOver += OnGameOver;
        GameEvents.Promoted += OnPromoted;
        ActManager.ReviewAnnounced += OnReviewAnnounced;
    }

    private void OnDisable()
    {
        GameEvents.ActChanged -= OnActChanged;
        GameEvents.OrderReceived -= OnOrderReceived;
        GameEvents.OrderCompleted -= OnOrderCompleted;
        GameEvents.OrderMissed -= OnOrderMissed;
        GameEvents.CoveredUp -= OnCoveredUp;
        GameEvents.PigSentToButcher -= OnPigSentToButcher;
        GameEvents.PigProcessed -= OnPigProcessed;
        GameEvents.PigDied -= OnPigDied;
        GameEvents.CrisisStarted -= OnCrisisStarted;
        GameEvents.GameOver -= OnGameOver;
        GameEvents.Promoted -= OnPromoted;
        ActManager.ReviewAnnounced -= OnReviewAnnounced;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (ownsTable && table != null) Destroy(table);
    }

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;

        if (debugKeys) HandleDebugKeys();
        HandleClicks();
        TickIntroFallback(dt);
        TickDeathCoalesce(dt);
        TickIdle(dt);
        TickSpeech(dt);
        TickGlitch(dt);
        TickPortrait();
        KeepClearOfLeftColumn();
    }

    // ------------------------------------------------------------------ public API

    /// <summary>Push a custom line (e.g. a tutorial hint from another system). Tokens are not replaced.</summary>
    public void Say(string text, MarblesPriority priority = MarblesPriority.Normal)
    {
        if (string.IsNullOrEmpty(text)) return;
        Enqueue(SplitParts(text), priority, MarblesTrigger.Idle, CurrentAct, false);
    }

    /// <summary>
    /// Push a custom line that stays up for <paramref name="duration"/> seconds once typed (&lt;= 0 = automatic).
    /// Rich text is allowed (e.g. &lt;b&gt;, &lt;color&gt;); "||" splits it into consecutive bubbles (each gets the duration).
    /// Normal priority: waits for the current line, never interrupts important ones.
    /// </summary>
    public void PushLine(string text, float duration) => PushLine(text, duration, MarblesPriority.Normal);

    /// <summary>As <see cref="PushLine(string, float)"/> with an explicit priority (Important interrupts chatter/normal lines).</summary>
    public void PushLine(string text, float duration, MarblesPriority priority)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (runEnded && priority < MarblesPriority.Critical) return;
        Enqueue(SplitParts(text), priority, MarblesTrigger.Idle, CurrentAct, false, duration);
    }

    /// <summary>
    /// Keep a trigger's automatic line quiet for a while (e.g. the tutorial already explains it).
    /// Lines of Important priority and above still speak.
    /// </summary>
    public void Mute(MarblesTrigger trigger, float seconds)
    {
        seenTriggers.Add(trigger);   // the "first time always speaks" rule no longer applies
        float until = Time.unscaledTime + Mathf.Max(0f, seconds);
        if (!nextAllowed.TryGetValue(trigger, out float cur) || cur < until) nextAllowed[trigger] = until;
    }

    /// <summary>Speak a line for a trigger in the current act (respects priority, cooldown and queue rules).</summary>
    public void SayTrigger(MarblesTrigger trigger) => Speak(trigger, default, 0);

    /// <summary>Glitch now (works in any act). duration &lt; 0 = default glitch duration.</summary>
    public void Glitch(float intensity = 1f, float duration = -1f)
    {
        glitchIntensity = Mathf.Clamp01(Mathf.Max(intensity, glitchT > 0f ? glitchIntensity : 0f));
        glitchT = Mathf.Max(glitchT, duration < 0f ? glitchDuration : duration);
        try { GlitchPulse?.Invoke(glitchIntensity); } catch (Exception e) { Debug.LogException(e); }
        try { onGlitch?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
    }

    /// <summary>Drop everything queued and hide the bubble.</summary>
    public void Clear()
    {
        queue.Clear();
        if (current != null) BeginFadeOut();
    }

    // ------------------------------------------------------------------ event handlers

    private void OnActChanged(int act)
    {
        Guard(() =>
        {
            if (act >= 1 && act <= 3)
            {
                debugActOverride = 0;
                if (act == 1)
                {
                    if (runEnded) ResetRun();
                    if (introPlayed) return;   // fallback intro already ran this run
                    introPlayed = true;
                }
                ApplyStyle(act);
                if (act >= glitchFromAct && glitchFromAct > 0) Glitch(0.8f, glitchDuration * 1.5f);
                Speak(MarblesTrigger.ActStart, default, act);
            }
            else if (act >= 4)
            {
                Speak(MarblesTrigger.TimeUp, default, 0);
            }
        });
    }

    /// <summary>The ratchet is announced before it hits: Marbles reads Corporate's advance notice in her voice.</summary>
    private void OnReviewAnnounced(int nextAct, float multiplier, float secondsLeft, string memo)
    {
        Guard(() =>
        {
            string m = "x" + multiplier.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);
            string t = UITheme.Duration(secondsLeft);
            string line = nextAct <= 2
                ? $"Ooh, news from upstairs! In <b>{t}</b> the quarterly review bumps every order to <b>{m}</b>. Bigger numbers, bigger smiles!" +
                  (ProcessingPlant.AnyExists ? "" : "||And from next quarter Corporate wants Mince, Sausage and Fillet too. Got a plant, sweetie?")
                : $"Review in <b>{t}</b>. Volume goes to <b>{m}</b>. Corporate will be counting. So will I.";
            PushLine(line, 7f, MarblesPriority.Important);
        });
    }

    private void OnOrderReceived()
    {
        Guard(() =>
        {
            // The run's first order is mandatory (no deadline, no decline): "check the deadline" would be wrong there.
            Order newest = NewestOffer();
            if (newest != null && newest.Mandatory)
            {
                // The tutorial mutes OrderReceived while its own step explains the first order.
                if (nextAllowed.TryGetValue(MarblesTrigger.OrderReceived, out float until) && Time.unscaledTime < until) return;
                Speak(MarblesTrigger.FirstContract, default, 0);
                return;
            }
            Speak(MarblesTrigger.OrderReceived, default, 0);
        });
    }

    private static Order NewestOffer()
    {
        OrderManager om = OrderManager.Instance;
        if (om == null) return null;
        var list = om.Orders;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i] != null && list[i].State == OrderState.Offered) return list[i];
        return null;
    }

    private void OnOrderCompleted() => Guard(() => Speak(MarblesTrigger.OrderCompleted, default, 0));

    private void OnOrderMissed()
    {
        Guard(() =>
        {
            missedOrders++;
            Speak(MarblesTrigger.OrderMissed, default, 0);
        });
    }

    private void OnCoveredUp() => Guard(() => Speak(MarblesTrigger.CoveredUp, default, 0));
    private void OnPigSentToButcher(LongPigData pig) => Guard(() => Speak(MarblesTrigger.PigSentToButcher, new Ctx { pig = pig }, 0));
    private void OnPigProcessed(LongPigData pig) => Guard(() => Speak(MarblesTrigger.PigProcessed, new Ctx { pig = pig }, 0));

    private void OnPigDied(LongPigData pig)
    {
        Guard(() =>
        {
            if (deathCoalesceWindow <= 0f)
            {
                Speak(MarblesTrigger.PigDied, new Ctx { pig = pig, count = 1 }, 0);
                return;
            }
            if (pendingDeaths == 0)
            {
                pendingDeathPig = pig;
                deathTimer = deathCoalesceWindow;
            }
            pendingDeaths++;
        });
    }

    private void OnCrisisStarted(CrisisInfo info)
    {
        Guard(() =>
        {
            string title = info != null && !string.IsNullOrEmpty(info.Title) ? info.Title : "a situation";
            Speak(MarblesTrigger.CrisisStarted, new Ctx { crisis = title }, 0);
            if (CurrentAct >= glitchFromAct && glitchFromAct > 0) Glitch(1f);
        });
    }

    private void OnGameOver(RunSummary s) => Guard(() => EndRun(MarblesTrigger.GameOver, s));
    private void OnPromoted(RunSummary s) => Guard(() => EndRun(MarblesTrigger.Promoted, s));

    private void EndRun(MarblesTrigger trigger, RunSummary s)
    {
        pendingDeaths = 0;   // the end screen owns the tally now
        queue.Clear();
        runEnded = true;
        Speak(trigger, new Ctx { hasSummary = true, summary = s }, 0);
        if (trigger == MarblesTrigger.GameOver && CurrentAct >= 2) Glitch(1f, glitchDuration * 2f);
    }

    private void ResetRun()
    {
        runEnded = false;
        introPlayed = false;
        missedOrders = 0;
        seenTriggers.Clear();
        nextAllowed.Clear();
        pendingDeaths = 0;
        deathNextAllowed = 0f;
        queue.Clear();
    }

    private static void Guard(Action a)
    {
        // One broken line must never break the event chain for other listeners.
        try { a(); } catch (Exception e) { Debug.LogException(e); }
    }

    // ------------------------------------------------------------------ choosing lines

    private void Speak(MarblesTrigger trigger, Ctx ctx, int explicitAct)
    {
        int act = explicitAct > 0 ? explicitAct : CurrentAct;
        var set = table != null ? table.Find(trigger, act) : MarblesLines.FindDefault(trigger, act);
        if (set == null) return;

        var priority = set.priority;
        bool first = seenTriggers.Add(trigger);
        if (first && firstTimeAlwaysSpeaks && priority < MarblesPriority.Normal) priority = MarblesPriority.Normal;

        if (runEnded && priority < MarblesPriority.Critical) return;

        float now = Time.unscaledTime;
        if (!first && nextAllowed.TryGetValue(trigger, out float allowedAt) && now < allowedAt && priority < MarblesPriority.Important)
            return;

        // Routine chatter only when Marbles has nothing better to say.
        if (priority == MarblesPriority.Chatter && (current != null || queue.Count > 0)) return;

        float cd = Cooldown(trigger);
        if (cd > 0f) nextAllowed[trigger] = now + cd;

        string raw = Pick(set);
        string text = Format(raw, ctx, act);
        bool sticky = trigger == MarblesTrigger.GameOver || trigger == MarblesTrigger.Promoted;
        Enqueue(SplitParts(text), priority, trigger, act, sticky);
    }

    private float Cooldown(MarblesTrigger t)
    {
        switch (t)
        {
            case MarblesTrigger.PigSentToButcher: return pigSentCooldown;
            case MarblesTrigger.PigProcessed: return pigProcessedCooldown;
            case MarblesTrigger.CoveredUp: return coveredUpCooldown;
            case MarblesTrigger.OrderReceived: return orderReceivedCooldown;
            default: return 0f;
        }
    }

    /// <summary>Shuffle bag: every line plays once before any repeats, and never the same line twice in a row.</summary>
    private string Pick(MarblesLineSet set)
    {
        int n = set.lines.Length;
        if (n == 1) return set.lines[0] ?? "";

        if (!bags.TryGetValue(set, out var bag) || bag.Count == 0)
        {
            bag = new List<int>(n);
            for (int i = 0; i < n; i++) bag.Add(i);
            for (int i = n - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (bag[i], bag[j]) = (bag[j], bag[i]);
            }
            if (lastPicked.TryGetValue(set, out int last) && bag[bag.Count - 1] == last)
            {
                (bag[0], bag[bag.Count - 1]) = (bag[bag.Count - 1], bag[0]);
            }
            bags[set] = bag;
        }

        int idx = bag[bag.Count - 1];
        bag.RemoveAt(bag.Count - 1);
        lastPicked[set] = idx;
        return set.lines[idx] ?? "";
    }

    private string Format(string s, Ctx ctx, int act)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOf('{') < 0) return s ?? "";

        string id = ctx.pig != null ? "#" + Mathf.Abs(ctx.pig.Id).ToString("D4") : "#0000";
        string name = ctx.pig != null && !string.IsNullOrEmpty(ctx.pig.Name) ? ctx.pig.Name : null;
        // Act 1 uses names; from Act 2 the beings become IDs.
        string pig = act <= 1 ? (name ?? (ctx.pig != null ? id : "our friend")) : (ctx.pig != null ? id : "the unit");

        int manager = ctx.hasSummary ? ctx.summary.ManagerNumber : 0;
        var sb = new StringBuilder(s);
        sb.Replace("{pig}", pig);
        sb.Replace("{name}", name ?? "a friend");
        sb.Replace("{id}", id);
        sb.Replace("{count}", Mathf.Max(1, ctx.count).ToString());
        sb.Replace("{crisis}", ctx.crisis ?? "a situation");
        sb.Replace("{missed}", missedOrders.ToString());
        sb.Replace("{maxMissed}", maxMissedOrders.ToString());
        sb.Replace("{missedLeft}", Mathf.Max(0, maxMissedOrders - missedOrders).ToString());
        sb.Replace("{manager}", manager > 0 ? manager.ToString() : "?");
        sb.Replace("{processed}", ctx.hasSummary ? ctx.summary.Processed.ToString() : "0");
        sb.Replace("{died}", ctx.hasSummary ? ctx.summary.Died.ToString() : "0");
        sb.Replace("{collectKey}", GameKeys.Name(GameKeys.Action.CollectAll));
        return sb.ToString();
    }

    private static string[] SplitParts(string text)
    {
        var parts = text.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<string>(parts.Length);
        foreach (var p in parts)
        {
            var t = p.Trim();
            if (t.Length > 0) list.Add(t);
        }
        return list.ToArray();
    }

    // ------------------------------------------------------------------ queue

    private void Enqueue(string[] parts, MarblesPriority priority, MarblesTrigger trigger, int act, bool sticky, float hold = 0f)
    {
        if (parts == null || parts.Length == 0) return;
        int group = ++groupCounter;

        // Newer info about the same thing replaces the older queued line (e.g. two order pings -> one).
        if (trigger != MarblesTrigger.Idle)
            queue.RemoveAll(l => l.trigger == trigger && l.priority <= priority && l.priority < MarblesPriority.Critical);

        // Insert after every queued line of the same or higher priority, keeping the parts in order.
        int insertAt = 0;
        while (insertAt < queue.Count && queue[insertAt].priority >= priority) insertAt++;
        for (int i = 0; i < parts.Length; i++)
        {
            queue.Insert(insertAt + i, new Line
            {
                text = parts[i], priority = priority, trigger = trigger, act = act, group = group, sticky = sticky, hold = hold
            });
        }

        // Trim from the back (lowest priority), never dropping critical lines.
        for (int i = queue.Count - 1; i >= 0 && queue.Count > maxQueue; i--)
        {
            if (queue[i].priority < MarblesPriority.Critical) queue.RemoveAt(i);
        }

        // Interrupt a less important line that is currently showing.
        if (current != null && priority >= MarblesPriority.Important && priority > current.priority
            && phase != Phase.FadingOut && phase != Phase.Gap)
        {
            // Drop the rest of the interrupted line's group: half a tutorial is worse than none.
            int g = current.group;
            queue.RemoveAll(l => l.group == g);
            BeginFadeOut();
        }
    }

    // ------------------------------------------------------------------ speech state machine

    private void TickSpeech(float dt)
    {
        phaseT += dt;
        switch (phase)
        {
            case Phase.Hidden:
            case Phase.Gap:
                if (phase == Phase.Gap && phaseT < gapSeconds) break;
                if (queue.Count > 0) StartLine(queue[0]);
                else if (phase == Phase.Gap) { phase = Phase.Hidden; phaseT = 0f; }
                break;

            case Phase.FadingIn:
                SetBubbleVisible(Mathf.Clamp01(phaseT / fadeSeconds));
                TickTyping(dt);
                if (phaseT >= fadeSeconds) phase = shownChars >= plainText.Length ? Phase.Holding : Phase.Typing;
                break;

            case Phase.Typing:
                TickTyping(dt);
                if (shownChars >= plainText.Length) { phase = Phase.Holding; phaseT = 0f; }
                break;

            case Phase.Holding:
                if (continueMark != null) continueMark.enabled = queue.Count > 0 && Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f;
                float hold = holdLeft * (queue.Count > 0 && (current == null || !current.sticky) ? queuedHoldFactor : 1f);
                if (phaseT >= hold) BeginFadeOut();
                break;

            case Phase.FadingOut:
                SetBubbleVisible(1f - Mathf.Clamp01(phaseT / fadeSeconds));
                if (phaseT >= fadeSeconds)
                {
                    current = null;
                    phase = Phase.Gap;
                    phaseT = 0f;
                    if (continueMark != null) continueMark.enabled = false;
                }
                break;
        }
    }

    private void StartLine(Line line)
    {
        queue.Remove(line);
        current = line;
        lastSpoken = line;
        idleTimer = 0f;

        int act = Mathf.Clamp(line.act > 0 ? line.act : CurrentAct, 1, 3);
        ApplyStyle(act);
        var style = Style(act);

        fullText = line.text;
        plainText = StripTags(fullText);
        shownChars = 0;
        typeTimer = 0f;
        // Sticky end-of-run lines: earlier parts read normally, the last part stays up for endLineHold.
        bool lastStickyPart = line.sticky && !queue.Exists(l => l.group == line.group);
        holdLeft = lastStickyPart ? endLineHold
            : line.hold > 0f ? line.hold
            : Mathf.Clamp(style.holdSeconds + plainText.Length * holdPerChar, minHold, maxHold);

        if (bubbleText != null)
        {
            bubbleText.text = fullText;
            bubbleText.maxVisibleCharacters = 0;
            FitBubble();
        }
        if (continueMark != null) continueMark.enabled = false;

        phase = Phase.FadingIn;
        phaseT = 0f;

        if (logLines) Debug.Log($"[Marbles] ({line.trigger}, act {act}, {line.priority}) {fullText}", this);
        if (act >= glitchFromAct && glitchFromAct > 0 && line.priority >= MarblesPriority.Important) Glitch(0.6f);
    }

    private void TickTyping(float dt)
    {
        if (bubbleText == null) { shownChars = plainText.Length; return; }
        var style = Style(CurrentStyleAct());
        float perChar = 1f / Mathf.Max(5f, style.charsPerSecond);

        typeTimer -= dt;
        while (typeTimer <= 0f && shownChars < plainText.Length)
        {
            shownChars++;
            char c = plainText[shownChars - 1];
            float pause = 0f;
            if (c == '.' || c == '!' || c == '?') pause = sentencePause;
            else if (c == ',' || c == ':' || c == ';') pause = commaPause;
            typeTimer += perChar + pause;
        }
        bubbleText.maxVisibleCharacters = shownChars;
    }

    private void FinishTyping()
    {
        shownChars = plainText.Length;
        if (bubbleText != null) bubbleText.maxVisibleCharacters = shownChars;
        if (phase == Phase.Typing || phase == Phase.FadingIn)
        {
            SetBubbleVisible(1f);
            phase = Phase.Holding;
            phaseT = 0f;
        }
    }

    private void BeginFadeOut()
    {
        if (phase == Phase.FadingOut || phase == Phase.Gap || phase == Phase.Hidden) return;
        phase = Phase.FadingOut;
        phaseT = 0f;
    }

    private int CurrentStyleAct() => Mathf.Clamp(current != null && current.act > 0 ? current.act : CurrentAct, 1, 3);

    // ------------------------------------------------------------------ tick helpers

    private void TickIntroFallback(float dt)
    {
        if (introPlayed || introFallbackDelay <= 0f || runEnded) return;
        introTimer += dt;
        if (introTimer < introFallbackDelay) return;
        introPlayed = true;
        Speak(MarblesTrigger.ActStart, default, Mathf.Clamp(GameState.Act, 1, 3));
    }

    private void TickDeathCoalesce(float dt)
    {
        if (pendingDeaths <= 0) return;
        deathTimer -= dt;
        if (deathTimer <= 0f) FlushDeaths(false);
    }

    private void FlushDeaths(bool force)
    {
        if (pendingDeaths <= 0) return;
        float now = Time.unscaledTime;
        if (!force && now < deathNextAllowed)
        {
            // Still cooling down: keep counting and speak once the cooldown is over.
            deathTimer = deathNextAllowed - now;
            return;
        }
        deathNextAllowed = now + deathLineCooldown;
        int n = pendingDeaths;
        var pig = pendingDeathPig;
        pendingDeaths = 0;
        pendingDeathPig = null;
        if (runEnded) return;
        Speak(n > 1 ? MarblesTrigger.PigDiedMany : MarblesTrigger.PigDied, new Ctx { pig = pig, count = n }, 0);
    }

    private void TickIdle(float dt)
    {
        if (runEnded || phase != Phase.Hidden || queue.Count > 0) { if (phase != Phase.Hidden) idleTimer = 0f; return; }
        if (SuppressIdle) { idleTimer = 0f; return; }
        float limit = Style(CurrentAct).idleSeconds;
        if (limit <= 0f) return;
        idleTimer += dt;
        if (idleTimer >= limit)
        {
            idleTimer = 0f;
            Speak(MarblesTrigger.Idle, default, 0);
        }
    }

    private void TickGlitch(float dt)
    {
        bool glitchAct = glitchFromAct > 0 && CurrentAct >= glitchFromAct && !runEnded;
        if (glitchAct)
        {
            nextGlitchIn -= dt;
            if (nextGlitchIn <= 0f)
            {
                Glitch(UnityEngine.Random.Range(0.35f, 0.9f));
                ScheduleNextGlitch();
            }
        }

        var style = Style(CurrentStyleAct());
        if (glitchT > 0f)
        {
            glitchT -= dt;
            float k = glitchIntensity;
            if (portraitRect != null)
                portraitRect.anchoredPosition = portraitBasePos + UnityEngine.Random.insideUnitCircle * glitchJitter * k;
            if (portrait != null)
            {
                float r = UnityEngine.Random.value;
                portrait.color = r < 0.33f ? glitchColorA : r < 0.66f ? glitchColorB : style.portraitTint;
                if (glitchPortrait != null && UnityEngine.Random.value < 0.4f * k) portrait.sprite = glitchPortrait;
                else portrait.sprite = PortraitSprite(CurrentStyleAct());
            }
            if (placeholderFace != null && placeholderFace.enabled && glitchFaces != null && glitchFaces.Length > 0)
                placeholderFace.text = glitchFaces[UnityEngine.Random.Range(0, glitchFaces.Length)];

            corruptTick -= dt;
            if (corruptTick <= 0f)
            {
                corruptTick = 0.05f;
                if (bubbleText != null && current != null) bubbleText.text = Corrupt(fullText, glitchCorruptChance * k);
                if (nameLabel != null) nameLabel.text = Corrupt(style.title, 0.35f * k);
            }

            if (glitchT <= 0f) RestoreAfterGlitch();
        }
    }

    private void RestoreAfterGlitch()
    {
        int act = CurrentStyleAct();
        var style = Style(act);
        if (portraitRect != null) portraitRect.anchoredPosition = portraitBasePos;
        if (portrait != null) { portrait.color = style.portraitTint; portrait.sprite = PortraitSprite(act); }
        if (placeholderFace != null) placeholderFace.text = style.face;
        if (bubbleText != null && current != null) bubbleText.text = fullText;
        if (nameLabel != null) nameLabel.text = style.title;
    }

    private void ScheduleNextGlitch()
    {
        nextGlitchIn = UnityEngine.Random.Range(glitchIntervalMin, Mathf.Max(glitchIntervalMin, glitchIntervalMax));
    }

    private void TickPortrait()
    {
        if (portraitRect == null) return;
        // Little "talking" bob while typing; still otherwise. Marbles' grin never moves.
        bool talking = phase == Phase.Typing || (phase == Phase.FadingIn && shownChars < plainText.Length);
        float s = talking ? 1f + 0.035f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 18f)) : 1f;
        portraitRect.localScale = new Vector3(portraitBaseScale.x, portraitBaseScale.y * s, portraitBaseScale.z);
    }

    private static string Corrupt(string s, float chance)
    {
        if (string.IsNullOrEmpty(s) || chance <= 0f) return s;
        var chars = s.ToCharArray();
        bool inTag = false;
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (c == '<') { inTag = true; continue; }
            if (c == '>') { inTag = false; continue; }
            if (inTag || !char.IsLetter(c)) continue;
            if (UnityEngine.Random.value < chance) chars[i] = CorruptGlyphs[UnityEngine.Random.Range(0, CorruptGlyphs.Length)];
        }
        return new string(chars);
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

    // ------------------------------------------------------------------ input

    /// <summary>One Enter = one system: a confirm popover, the help, the log or the pause menu own it while open.</summary>
    private static bool EnterOwnedElsewhere()
    {
        InspectorUI ins = InspectorUI.Instance;
        if (ins != null && ins.ConfirmOpen) return true;
        if (InspectorUI.ConfirmKeyUsedThisFrame) return true;
        if (HelpOverlayUI.IsOpen || PauseMenuUI.IsOpen) return true;
        AlertFeedUI feed = AlertFeedUI.Instance;
        return feed != null && feed.LogOpen;
    }

    private void HandleClicks()
    {
        // Enter advances the bubble (skip typing / next line) without having to hit it with the mouse (ui-spec 7.7).
        var kb = Keyboard.current;
        if (kb != null && current != null && !InputGate.BlockingModalOpen && !EnterOwnedElsewhere()
            && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))
        {
            if (phase == Phase.Typing || phase == Phase.FadingIn) FinishTyping();
            else if (phase == Phase.Holding) BeginFadeOut();
            return;
        }

        var mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
        Vector2 pos = mouse.position.ReadValue();
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;

        if (current != null && bubbleRect != null && bubbleGroup != null && bubbleGroup.alpha > 0.05f
            && RectTransformUtility.RectangleContainsScreenPoint(bubbleRect, pos, cam))
        {
            if (phase == Phase.Typing || phase == Phase.FadingIn) FinishTyping();
            else if (phase == Phase.Holding) BeginFadeOut();   // sticky end lines can be dismissed too
            return;
        }

        if (portraitRect != null && RectTransformUtility.RectangleContainsScreenPoint(portraitRect, pos, cam))
        {
            if (current == null && queue.Count == 0 && lastSpoken != null)
            {
                // Replay what Marbles just said, in case the player missed it.
                queue.Add(new Line
                {
                    text = lastSpoken.text, priority = MarblesPriority.Normal, trigger = lastSpoken.trigger,
                    act = lastSpoken.act, group = ++groupCounter, sticky = lastSpoken.sticky, hold = lastSpoken.hold
                });
            }
            else if (phase == Phase.Typing || phase == Phase.FadingIn) FinishTyping();
        }
    }

    private void HandleDebugKeys()
    {
        var kb = Keyboard.current;
        if (kb == null || !kb.leftShiftKey.isPressed || !kb.rightCtrlKey.isPressed) return;

        if (kb.digit1Key.wasPressedThisFrame) Fire(() => GameEvents.OrderReceived?.Invoke(), OnOrderReceived);
        else if (kb.digit2Key.wasPressedThisFrame) Fire(() => GameEvents.OrderCompleted?.Invoke(), OnOrderCompleted);
        else if (kb.digit3Key.wasPressedThisFrame) Fire(() => GameEvents.OrderMissed?.Invoke(), OnOrderMissed);
        else if (kb.digit4Key.wasPressedThisFrame) { var p = StubPig(); Fire(() => GameEvents.PigSentToButcher?.Invoke(p), () => OnPigSentToButcher(p)); }
        else if (kb.digit5Key.wasPressedThisFrame) { var p = StubPig(); Fire(() => GameEvents.PigProcessed?.Invoke(p), () => OnPigProcessed(p)); }
        else if (kb.digit6Key.wasPressedThisFrame) { var p = StubPig(); Fire(() => GameEvents.PigDied?.Invoke(p), () => OnPigDied(p)); }
        else if (kb.digit7Key.wasPressedThisFrame) Fire(() => GameEvents.CoveredUp?.Invoke(), OnCoveredUp);
        else if (kb.digit8Key.wasPressedThisFrame) { var c = StubCrisis(); Fire(() => GameEvents.CrisisStarted?.Invoke(c), () => OnCrisisStarted(c)); }
        else if (kb.digit9Key.wasPressedThisFrame)
        {
            int next = CurrentAct >= 3 ? 1 : CurrentAct + 1;
            if (debugFireGlobalEvents)
            {
                GameState.Act = next;
                GameEvents.ActChanged?.Invoke(next);
            }
            else
            {
                if (next == 1) { ResetRun(); introPlayed = false; }
                OnActChanged(next);
                debugActOverride = next;   // local only: do not touch the shared GameState
                ApplyStyle(next);
            }
        }
        else if (kb.digit0Key.wasPressedThisFrame) Glitch(1f, glitchDuration * 2f);
        else if (kb.minusKey.wasPressedThisFrame) { var s = StubSummary(false); Fire(() => GameEvents.GameOver?.Invoke(s), () => OnGameOver(s)); }
        else if (kb.equalsKey.wasPressedThisFrame) { var s = StubSummary(true); Fire(() => GameEvents.Promoted?.Invoke(s), () => OnPromoted(s)); }
        else if (kb.backspaceKey.wasPressedThisFrame)
        {
            // Burst of deaths to test coalescing.
            for (int i = 0; i < 4; i++) { var p = StubPig(); Fire(() => GameEvents.PigDied?.Invoke(p), () => OnPigDied(p)); }
        }
    }

    private void Fire(Action global, Action local)
    {
        if (debugFireGlobalEvents) global();
        else local();
    }

    private static LongPigData StubPig()
    {
        return new LongPigData
        {
            Id = UnityEngine.Random.Range(1, 9999),
            Name = StubNames[UnityEngine.Random.Range(0, StubNames.Length)],
            Weight = UnityEngine.Random.Range(40f, 120f),
            Health = UnityEngine.Random.value,
            Stress = UnityEngine.Random.value,
            Alive = true
        };
    }

    private static CrisisInfo StubCrisis()
    {
        string[] titles = { "Pen Dispute", "Respiratory Event", "Unscheduled Shrinkage", "Inspector Visit" };
        return new CrisisInfo
        {
            Title = titles[UnityEngine.Random.Range(0, titles.Length)],
            Description = "Debug crisis.",
            Options = new[] { "Rehome", "Medicate", "Quality assurance" },
            Choose = _ => { }
        };
    }

    private static RunSummary StubSummary(bool promoted)
    {
        return new RunSummary
        {
            Processed = 42, Died = 9, CoveredUp = 3, OrdersMet = 7, OrdersMissed = promoted ? 1 : 3,
            ManagerNumber = 4, FirstNames = new[] { "Penny", "Hank" }, Promoted = promoted
        };
    }

    // ------------------------------------------------------------------ style

    private ActStyle Style(int act)
    {
        if (actStyles == null || actStyles.Length == 0) actStyles = DefaultStyles();
        int i = Mathf.Clamp(act - 1, 0, actStyles.Length - 1);
        return actStyles[i] ?? (actStyles[i] = new ActStyle());
    }

    private Sprite PortraitSprite(int act)
    {
        if (portraitByAct == null || portraitByAct.Length == 0) return null;
        int i = Mathf.Clamp(act - 1, 0, portraitByAct.Length - 1);
        for (; i >= 0; i--) if (portraitByAct[i] != null) return portraitByAct[i];
        return null;
    }

    private void ApplyStyle(int act)
    {
        var st = Style(act);
        if (bubble != null) bubble.color = st.bubbleColor;
        if (bubbleTail != null) bubbleTail.color = st.bubbleColor;
        if (bubbleText != null) bubbleText.color = st.textColor;
        if (continueMark != null) continueMark.color = st.textColor;
        if (nameLabel != null) nameLabel.text = st.title;

        if (portrait != null && glitchT <= 0f)
        {
            var sprite = PortraitSprite(act);
            portrait.sprite = sprite;
            portrait.color = st.portraitTint;
            bool placeholder = sprite == null;
            if (placeholderFace != null) { placeholderFace.enabled = placeholder; placeholderFace.text = st.face; }
            if (placeholderHat != null) placeholderHat.enabled = placeholder;
        }
    }

    private static ActStyle[] DefaultStyles()
    {
        return new[]
        {
            new ActStyle
            {
                title = "Marbles · Your Farm Pal",
                bubbleColor = new Color(0.99f, 0.96f, 0.88f), textColor = new Color(0.33f, 0.22f, 0.16f),
                portraitTint = new Color(1f, 0.73f, 0.77f), charsPerSecond = 42f, holdSeconds = 2.6f, idleSeconds = 40f, face = "^_^"
            },
            new ActStyle
            {
                title = "Marbles · Compliance Liaison",
                bubbleColor = new Color(0.87f, 0.89f, 0.92f), textColor = new Color(0.19f, 0.23f, 0.29f),
                portraitTint = new Color(0.88f, 0.71f, 0.75f), charsPerSecond = 50f, holdSeconds = 2.2f, idleSeconds = 60f, face = "^_^"
            },
            new ActStyle
            {
                title = "MARBLES",
                bubbleColor = new Color(0.71f, 0.76f, 0.82f), textColor = new Color(0.11f, 0.13f, 0.17f),
                portraitTint = new Color(0.8f, 0.64f, 0.68f), charsPerSecond = 64f, holdSeconds = 1.7f, idleSeconds = 75f, face = "^_^"
            },
        };
    }

    // ------------------------------------------------------------------ UI building

    private void SetBubbleVisible(float a)
    {
        if (bubbleGroup != null)
        {
            bubbleGroup.alpha = a;
            bubbleGroup.blocksRaycasts = a > 0.05f;   // block world clicks only while visible
            bubbleGroup.interactable = false;
        }
        else if (bubble != null)
        {
            bubble.enabled = a > 0.01f;
            if (bubbleText != null) bubbleText.enabled = a > 0.01f;
        }
        if (bubbleRect != null)
        {
            float s = Mathf.Lerp(0.92f, 1f, a);
            bubbleRect.localScale = new Vector3(s, s, 1f);
        }
    }

    /// <summary>Bubble never grows above 168 px (ui-spec 7.7): it stays clear of the alert feed above it.</summary>
    private const float MaxBubbleHeight = 168f;

    private RectTransform builtRoot;

    /// <summary>On a short canvas (wide window, big UI scale) Marbles moves right of the build bar's batch row.</summary>
    private void KeepClearOfLeftColumn()
    {
        if (builtRoot == null) return;
        float x = HudLayout.MarblesX;
        if (Mathf.Abs(builtRoot.anchoredPosition.x - x) > 0.5f) builtRoot.anchoredPosition = new Vector2(x, HudLayout.Margin);
    }

    private void FitBubble()
    {
        if (bubbleRect == null || bubbleText == null) return;
        var m = bubbleText.margin;
        float innerW = Mathf.Max(50f, bubbleRect.rect.width - m.x - m.z);
        Vector2 pref = bubbleText.GetPreferredValues(fullText, innerW, 0f);
        float h = Mathf.Clamp(pref.y + m.y + m.w + 6f, bubbleBaseSize.y, MaxBubbleHeight);
        bubbleRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, h);
    }

    private void EnsureUI()
    {
        canvas = GetComponentInParent<Canvas>();

        if (portrait != null && bubbleText != null)
        {
            // Hand-built UI: pick up what we need.
            portraitRect = portrait.rectTransform;
            if (bubble == null) bubble = bubbleText.GetComponentInParent<Image>();
            bubbleRect = bubble != null ? bubble.rectTransform : bubbleText.rectTransform;
            bubbleGroup = bubbleRect.GetComponent<CanvasGroup>();
            if (bubbleGroup == null) bubbleGroup = bubbleRect.gameObject.AddComponent<CanvasGroup>();
            bubbleText.richText = true;
            bubbleText.raycastTarget = false;
            portraitBasePos = portraitRect.anchoredPosition;
            portraitBaseScale = portraitRect.localScale;
            bubbleBaseSize = bubbleRect.rect.size;
            return;
        }

        // One canvas for the whole UI (ui-spec 1): Marbles lives in UIRoot's HUD layer, bottom-left.
        RectTransform parent = UIRoot.Layer(UILayer.HUD);
        canvas = parent.GetComponent<Canvas>();

        // Root: bottom-left corner. Portrait 112 at (16,16), bubble 400 wide at (136,16), max 168 high.
        var root = NewRect("Marbles", parent);
        root.anchorMin = root.anchorMax = root.pivot = Vector2.zero;
        root.anchoredPosition = new Vector2(HudLayout.MarblesX, HudLayout.Margin);
        builtRoot = root;
        root.sizeDelta = new Vector2(120f + bubbleWidth, MaxBubbleHeight);

        // Portrait (placeholder: pink block, chef hat, ASCII grin). Click = replay the last line.
        portrait = NewImage("Portrait", root, Color.white);
        portrait.sprite = UITheme.RoundedSprite(UITheme.RadiusLarge);
        portrait.type = Image.Type.Sliced;
        portraitRect = portrait.rectTransform;
        portraitRect.anchorMin = portraitRect.anchorMax = portraitRect.pivot = Vector2.zero;
        portraitRect.anchoredPosition = Vector2.zero;
        portraitRect.sizeDelta = new Vector2(112f, 112f);
        portrait.preserveAspect = false;
        portrait.raycastTarget = true;
        UITheme.Tooltip(portrait.gameObject, "Marbles", "Your Sunny Acres liaison. Click to hear the last line again. Enter skips / advances.", "Enter");

        placeholderHat = NewImage("ChefHat", portraitRect, new Color(0.97f, 0.97f, 0.95f));
        var hat = placeholderHat.rectTransform;
        hat.anchorMin = hat.anchorMax = new Vector2(0.5f, 1f);
        hat.pivot = new Vector2(0.5f, 0f);
        hat.anchoredPosition = new Vector2(0f, -12f);
        hat.sizeDelta = new Vector2(68f, 30f);
        placeholderHat.raycastTarget = false;

        placeholderFace = NewText("Face", portraitRect, 36f);
        var face = placeholderFace.rectTransform;
        face.anchorMin = Vector2.zero; face.anchorMax = Vector2.one;
        face.offsetMin = new Vector2(0f, 0f); face.offsetMax = new Vector2(0f, -22f);
        placeholderFace.alignment = TextAlignmentOptions.Center;
        placeholderFace.color = new Color(0.25f, 0.13f, 0.15f);
        placeholderFace.fontStyle = FontStyles.Bold;

        // Speech bubble to the right of the portrait, growing upwards.
        bubble = NewImage("Bubble", root, Color.white);
        bubble.sprite = bubbleSprite != null ? bubbleSprite : UITheme.RoundedSprite(UITheme.RadiusLarge);
        bubble.type = Image.Type.Sliced;
        bubbleRect = bubble.rectTransform;
        bubbleRect.anchorMin = bubbleRect.anchorMax = bubbleRect.pivot = Vector2.zero;
        bubbleRect.anchoredPosition = new Vector2(120f, 0f);
        bubbleRect.sizeDelta = new Vector2(bubbleWidth, 64f);
        bubble.raycastTarget = true;
        bubbleGroup = bubble.gameObject.AddComponent<CanvasGroup>();
        bubbleBaseSize = bubbleRect.sizeDelta;

        bubbleTail = NewImage("Tail", bubbleRect, Color.white);
        var tail = bubbleTail.rectTransform;
        tail.anchorMin = tail.anchorMax = new Vector2(0f, 0f);
        tail.pivot = new Vector2(0.5f, 0.5f);
        tail.anchoredPosition = new Vector2(0f, 28f);
        tail.sizeDelta = new Vector2(16f, 16f);
        tail.localRotation = Quaternion.Euler(0f, 0f, 45f);
        bubbleTail.raycastTarget = false;
        tail.SetAsFirstSibling();

        bubbleText = NewText("Text", bubbleRect, fontSize);
        var bt = bubbleText.rectTransform;
        bt.anchorMin = Vector2.zero; bt.anchorMax = Vector2.one;
        bt.offsetMin = Vector2.zero; bt.offsetMax = Vector2.zero;
        bubbleText.margin = new Vector4(16f, 30f, 16f, 10f);
        bubbleText.alignment = TextAlignmentOptions.TopLeft;
        bubbleText.textWrappingMode = TextWrappingModes.Normal;
        bubbleText.overflowMode = TextOverflowModes.Truncate; // max 168 px; the font has no ellipsis glyph
        bubbleText.lineSpacing = UITheme.LineSpacing * 0.5f;
        bubbleText.richText = true;

        // Name / title on the bubble's first line (brand voice, darkened for contrast on the cream bubble).
        nameLabel = NewText("Name", bubbleRect, UITheme.SizeSmall);
        var nl = nameLabel.rectTransform;
        nl.anchorMin = new Vector2(0f, 1f);
        nl.anchorMax = new Vector2(1f, 1f);
        nl.pivot = new Vector2(0f, 1f);
        nl.offsetMin = new Vector2(16f, -28f);
        nl.offsetMax = new Vector2(-16f, -6f);
        nameLabel.alignment = TextAlignmentOptions.TopLeft;
        nameLabel.color = Color.Lerp(UITheme.BrandDeep, UITheme.Ink, 0.45f);
        nameLabel.fontStyle = FontStyles.Bold;
        nameLabel.textWrappingMode = TextWrappingModes.NoWrap;
        nameLabel.overflowMode = TextOverflowModes.Truncate;

        continueMark = NewText("More", bubbleRect, UITheme.SizeSmall);
        var cm = continueMark.rectTransform;
        cm.anchorMin = cm.anchorMax = cm.pivot = new Vector2(1f, 0f);
        cm.anchoredPosition = new Vector2(-8f, 2f);
        cm.sizeDelta = new Vector2(40f, 20f);
        continueMark.fontStyle = FontStyles.Bold;
        continueMark.alignment = TextAlignmentOptions.BottomRight;
        continueMark.text = ">>";
        continueMark.enabled = false;

        portraitBasePos = portraitRect.anchoredPosition;
        portraitBaseScale = portraitRect.localScale;
        UIRoot.Reserve(portraitRect);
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

    private TMP_Text NewText(string name, Transform parent, float size)
    {
        var rt = NewRect(name, parent);
        rt.gameObject.layer = 5;
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (fontTemplate != null)
        {
            t.font = fontTemplate.font;
            t.fontSharedMaterial = fontTemplate.fontSharedMaterial;
        }
        else if (UITheme.Font != null) t.font = UITheme.Font;
        t.fontSize = Mathf.Max(UITheme.SizeMin, size);
        t.raycastTarget = false;
        return t;
    }
}
