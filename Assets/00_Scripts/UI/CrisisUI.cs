using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// Modal crisis popup ("Incident Memo" from Sunny Acres Provisions).
/// Listens to <see cref="GameEvents.CrisisStarted"/>, queues every <see cref="CrisisInfo"/> and shows them one at a time
/// with title, description and one button per option. While a crisis is open the game is paused (Time.timeScale = 0);
/// the previous time scale is restored once the queue is empty.
///
/// Flow details:
/// - There is no close / cancel / escape. The only way out is one of the offered options (pillar: no ethical path).
/// - Buttons are armed after a short delay so a click meant for the farm can't pick an option by accident.
/// - Options can also be picked with the number keys 1..9 (shown on the buttons).
/// - The chosen option gets an "APPROVED" stamp and a short hold before the next memo, so the choice feels consequential.
/// - Tone follows the act: warm in Act 1, bureaucratic IDs in Act 2, frantic and glitching in Act 3.
/// The whole UI is built at runtime under its own overlay Canvas; nothing has to be wired in the Inspector.
/// </summary>
[DefaultExecutionOrder(-100)]
public class CrisisUI : MonoBehaviour
{
    // ------------------------------------------------------------------ public read API (optional, not contract)

    /// <summary>True while a crisis memo is on screen. Other systems can ignore world clicks / hotkeys while true.</summary>
    public static bool IsOpen { get; private set; }

    /// <summary>Crises waiting behind the one on screen.</summary>
    public static int PendingCount => instance != null ? instance.queue.Count : 0;

    /// <summary>Local notification after an option was chosen (crisis, chosen index). Not part of the shared contract.</summary>
    public static event Action<CrisisInfo, int> Resolved;

    /// <summary>True while a CrisisUI is alive in the scene. Crisis producers use it to skip their own fallback UI.</summary>
    public static bool Exists => instance != null && instance.isActiveAndEnabled;

    /// <summary>The memo currently on screen (null when none).</summary>
    public static CrisisInfo Current => instance != null ? instance.current : null;

    /// <summary>True when the memo on screen accepts a choice right now (armed, not already decided).</summary>
    public static bool CanChoose =>
        instance != null && instance.current != null && !instance.deciding &&
        Time.unscaledTime - instance.shownAt >= instance.armDelay;

    /// <summary>Chooses an option of the memo on screen exactly like a click (automation, tests).</summary>
    public static bool TryChoose(int index)
    {
        if (!CanChoose) return false;
        CrisisInfo before = instance.current;
        instance.Pick(index);
        return instance.deciding && instance.current == before;
    }

    /// <summary>
    /// The producer resolved a crisis by itself (decision timeout: Quality Assurance "handled it").
    /// If it is on screen, the given option is stamped without calling Choose again; if it is queued, it is dropped.
    /// </summary>
    public static void NotifyResolved(CrisisInfo info, int index)
    {
        if (instance == null || info == null) return;
        instance.HandleExternalResolve(info, index);
    }

    /// <summary>The crisis can no longer be answered (pen demolished). Removes it from screen / queue silently.</summary>
    public static void Withdraw(CrisisInfo info)
    {
        if (instance == null || info == null) return;
        instance.HandleWithdraw(info);
    }

    /// <summary>
    /// Readable consequence of the choice ("2 residents rehomed. -$40."), shown under the stamp before the memo closes.
    /// Call it from inside CrisisInfo.Choose (or right after an external resolve).
    /// </summary>
    public static void ReportOutcome(CrisisInfo info, string outcome)
    {
        if (instance == null || info == null || string.IsNullOrEmpty(outcome)) return;
        instance.outcomeInfo = info;
        instance.outcomeString = outcome;
        if (instance.current == info && instance.deciding) instance.ApplyOutcome();
    }

    /// <summary>Optional countdown source: seconds left before the crisis auto-resolves, or negative for none.</summary>
    public static Func<CrisisInfo, float> TimeRemainingProvider;
    /// <summary>Optional: index of the option that is applied when the countdown runs out (-1 = unknown).</summary>
    public static Func<CrisisInfo, int> DefaultOptionProvider;

    private static CrisisUI instance;

    // ------------------------------------------------------------------ inspector

    [Header("Timing (unscaled seconds)")]
    [Tooltip("Buttons ignore input for this long after a memo appears (prevents accidental picks).")]
    [SerializeField] private float armDelay = 0.45f;
    [Tooltip("Digit keys (1-9) ignore input for this long after a memo appears. Longer than the mouse delay because " +
             "the same digits are build hotkeys (flow review F21). Digits held when the memo opens count only after release.")]
    [SerializeField] private float keyboardArmDelay = 1.2f;
    [Tooltip("How long the APPROVED stamp stays before the next memo / unpause.")]
    [SerializeField] private float decisionHold = 0.55f;
    [SerializeField] private float appearDuration = 0.18f;
    [Tooltip("How long the consequence line stays readable before the memo closes by itself.")]
    [SerializeField] private float outcomeHold = 3.2f;
    [Tooltip("After this long the consequence can be dismissed early with a click / Space / Enter.")]
    [SerializeField] private float outcomeSkipDelay = 0.6f;

    [Header("Behaviour")]
    [SerializeField] private bool pauseTime = true;
    [Tooltip("Keep Time.timeScale at 0 while open even if another script (e.g. game speed buttons) changes it.")]
    [SerializeField] private bool enforcePause = true;
    [SerializeField] private bool numberKeyShortcuts = true;
    [Tooltip("Drop the queue and close when the run ends (GameOver / Promoted).")]
    [SerializeField] private bool clearOnRunEnd = true;

    [Header("Look (optional)")]
    [SerializeField] private TMP_FontAsset font;
    [Tooltip("Marbles portrait shown in the memo header. Empty = a text placeholder.")]
    [SerializeField] private Sprite marblesPortrait;
    [SerializeField] private int canvasSortingOrder = 500;
    [SerializeField] private Vector2 referenceResolution = new Vector2(1920, 1080);
    [SerializeField] private float cardWidth = 640f;
    [Tooltip("Card offset from the screen centre (reference px): the affected pen is framed left of it, at x 560.")]
    [SerializeField] private Vector2 cardOffset = new Vector2(240f, 0f);

    [Header("Colours (greyish-blue farm palette)")]
    [SerializeField] private Color backdropColor = new Color(0.05f, 0.07f, 0.10f, 0.62f);
    [SerializeField] private Color cardColor = new Color(0.87f, 0.88f, 0.85f, 1f);
    [SerializeField] private Color headerColor = new Color(0.95f, 0.82f, 0.46f, 1f);
    [SerializeField] private Color headerColorAct3 = new Color(0.78f, 0.42f, 0.36f, 1f);
    [SerializeField] private Color inkColor = new Color(0.15f, 0.19f, 0.24f, 1f);
    [SerializeField] private Color buttonColor = new Color(0.32f, 0.41f, 0.51f, 1f);
    [SerializeField] private Color buttonHoverColor = new Color(0.42f, 0.52f, 0.63f, 1f);
    [SerializeField] private Color stampColor = new Color(0.66f, 0.18f, 0.17f, 1f);

    [Header("Audio (optional)")]
    [SerializeField] private AudioClip openClip;
    [SerializeField] private AudioClip chooseClip;
    [SerializeField, Range(0f, 1f)] private float volume = 0.8f;

    [Header("Debug (editor / development builds only, off by default)")]
    [SerializeField] private bool debugKeys = false;
    [Tooltip("Hold Ctrl+Alt + this key: fire one sample crisis.")]
    [SerializeField] private Key debugSingleKey = Key.C;
    [Tooltip("Hold Ctrl+Alt + this key: fire three sample crises at once (tests the queue).")]
    [SerializeField] private Key debugBurstKey = Key.V;

    // ------------------------------------------------------------------ act tone

    private static readonly string[] HeaderByAct =
    {
        "A little hiccup on the farm!",          // Act 1
        "INCIDENT REPORT #{0:0000}",             // Act 2
        "URGENT  -  INCIDENT #{0:0000}"          // Act 3
    };

    private static readonly string[] MarblesByAct =
    {
        "Marbles says: \"Every problem is just a chance to optimize! Pick whichever feels right.\"",
        "Marbles says: \"Please select a resolution. The units are waiting.\"",
        "Marbles says: \"Decide. Decide. Q3 targets do not pause for feelings.\""
    };

    private static readonly string[] MoreByAct =
    {
        "+{0} more memo{1} in your inbox",
        "+{0} further incident{1} pending",
        "+{0} MORE. +{0} MORE."
    };

    // ------------------------------------------------------------------ runtime state

    private readonly Queue<CrisisInfo> queue = new Queue<CrisisInfo>();
    private CrisisInfo current;
    private int incidentCounter;
    private float shownAt;          // unscaled time the current memo appeared
    private bool deciding;          // option clicked, stamp hold running
    private float decidedAt;
    private int chosenIndex = -1;
    private float lastForcedReleaseAt = -999f;
    private int debugSampleIndex;
    private CrisisInfo outcomeInfo;
    private string outcomeString;
    private bool outcomeShown;
    private bool autoResolved;

    // built UI
    private Canvas canvas;
    private CanvasScaler scaler;
    private int heldDigitMask;      // digits (bit i = key i+1) that were down when the memo opened and not released yet
    private CanvasGroup rootGroup;
    private RectTransform card;
    private Image headerBand;
    private TMP_Text headerText, titleText, descriptionText, footerText, moreText, stampText, portraitPlaceholder, timerText, outcomeText, pausedText;
    private Image portraitImage;
    private RectTransform optionsRoot;
    private readonly List<OptionButton> buttons = new List<OptionButton>();
    private AudioSource audioSource;
    private string headerRaw = "";
    private float nextGlitchAt;
    private Vector2 cardBasePos;

    // visuals (ui-spec 7.9): backdrop with a hole around the affected pen, a ring, a PAUSED chip, "decision required"
    private RectTransform canvasRect;
    private readonly Image[] backdropParts = new Image[4];
    private Image holeRing;
    private RectTransform pausedChip;
    private TMP_Text requiredText;
    private float requiredUntil = -1f, shakeUntil = -1f;
    private bool rightDown;
    private Vector2 rightDownPos;
    private static readonly Vector3[] corners = new Vector3[8];
    private PenCrises holePen;
    private Transform holeRoot;
    private Renderer[] holeRenderers = new Renderer[0];

    private class OptionButton
    {
        public GameObject go;
        public Button button;
        public Image bg;
        public TMP_Text label;
        public CanvasGroup group;
        public bool hovered;
    }

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("[CrisisUI] A second CrisisUI was found and destroyed. Use one per scene.", this);
            Destroy(this);
            return;
        }
        instance = this;
        IsOpen = false;
        BuildUI();
        SetVisible(false);
    }

    private void OnEnable()
    {
        if (instance != this) return;
        GameEvents.CrisisStarted += OnCrisisStarted;
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
    }

    private void OnDisable()
    {
        if (instance != this) return;
        GameEvents.CrisisStarted -= OnCrisisStarted;
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;
        // Never leave the game frozen behind a hidden popup (scene reload, object disabled).
        ReleasePause();
        IsOpen = false;
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            ReleasePause();
            IsOpen = false;
            instance = null;
        }
    }

    // ------------------------------------------------------------------ event handlers

    private void OnCrisisStarted(CrisisInfo info)
    {
        if (info == null) return;
        queue.Enqueue(info);
        // A crisis raised from inside Choose() (chain reaction) is just queued; it is shown after the stamp hold.
        // Only "is a memo on screen" matters here: a stale 'deciding' flag must never hide a new crisis.
        if (current == null) ShowNext();
        else RefreshMoreLabel();
    }

    private void OnRunEnded(RunSummary _)
    {
        if (!clearOnRunEnd) return;
        queue.Clear();
        current = null;
        deciding = false;
        SetVisible(false);
        IsOpen = false;
        // Restore what the game had before the crisis; the end screen sets its own time scale after this if it wants.
        ReleasePause();
    }

    // ------------------------------------------------------------------ flow

    private void ShowNext()
    {
        if (queue.Count == 0)
        {
            // FREEZE FIX: 'deciding' used to stay true here, so the NEXT crisis was only queued and never shown.
            // PenCrises kept it open forever (its QA clock froze while another memo was "in front"), InputGate stayed
            // blocked and the camera / build menu / selection looked frozen.
            current = null;
            deciding = false;
            chosenIndex = -1;
            outcomeInfo = null;
            outcomeString = null;
            SetVisible(false);
            IsOpen = false;
            ReleasePause();
            return;
        }

        current = queue.Dequeue();
        incidentCounter++;
        deciding = false;
        chosenIndex = -1;
        outcomeShown = false;
        autoResolved = false;
        shownAt = Time.unscaledTime;
        heldDigitMask = CaptureHeldDigits();

        if (canvas == null) BuildUI();
        ApplyUiScale();
        EnsureEventSystem();
        try { Populate(current); }
        catch (Exception e)
        {
            // Never leave a half-built memo: show at least the title and a fallback button.
            Debug.LogException(e, this);
            PopulateFallback(current);
        }
        SetVisible(true);
        IsOpen = true;
        AcquirePause();
        FramePen();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        Play(openClip);
    }

    /// <summary>The producer could not be asked politely: a crisis is known but not on screen. Shows it.</summary>
    public static void EnsureShown(CrisisInfo info)
    {
        if (instance == null || info == null || instance.current == info) return;
        if (!instance.queue.Contains(info)) instance.queue.Enqueue(info);
        if (instance.current == null) instance.ShowNext();
        else instance.RefreshMoreLabel();
    }

    private void PopulateFallback(CrisisInfo info)
    {
        if (titleText != null) titleText.text = string.IsNullOrEmpty(info.Title) ? "Operational irregularity" : info.Title;
        if (descriptionText != null) descriptionText.text = info.Description ?? "";
        int count = OptionCount(info);
        EnsureButtons(count);
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            bool active = i < count;
            b.go.SetActive(active);
            if (!active) continue;
            string opt = info.Options != null && i < info.Options.Length ? info.Options[i] : "Noted.";
            b.label.text = $"[{i + 1}]  " + (string.IsNullOrEmpty(opt) ? "..." : opt);
            b.group.alpha = 1f;
            b.button.interactable = true;
        }
    }

    private void Pick(int index)
    {
        if (current == null || deciding) return;
        if (Time.unscaledTime - shownAt < armDelay) return;
        int count = OptionCount(current);
        if (index < 0 || index >= count) return;

        deciding = true;
        decidedAt = Time.unscaledTime;
        chosenIndex = index;

        CrisisInfo info = current;
        // Call the producer first so its consequences (deaths, cost, cover-up) happen on the frame of the click.
        if (info.Options != null && info.Options.Length > 0)
        {
            try { info.Choose?.Invoke(index); }
            catch (Exception e) { Debug.LogException(e, this); }
        }
        try { Resolved?.Invoke(info, index); }
        catch (Exception e) { Debug.LogException(e, this); }

        ShowStamp(index);
        Play(chooseClip);
    }

    // ------------------------------------------------------------------ update

    private void Update()
    {
        HandleDebugKeys();

        if (current == null)
        {
            // Self-heal: a memo waiting in the queue with nothing on screen is shown right away.
            if (queue.Count > 0) ShowNext();
            if (current == null) return;
        }

        float t = Time.unscaledTime - shownAt;

        // The pause is owned by PauseService (it also keeps timeScale at 0 while held). Re-acquire if it was lost.
        if (pauseTime && enforcePause && !PauseService.IsHeldBy(this)) AcquirePause();

        AnimatePausedLabel();
        UpdateHole();
        HandleBackPress();
        AnimateAppear(t);
        AnimateButtons(t);
        AnimateActTone();

        if (deciding)
        {
            float since = Time.unscaledTime - decidedAt;
            float hold = outcomeShown ? Mathf.Max(decisionHold, outcomeHold) : decisionHold;
            bool skip = outcomeShown && since >= outcomeSkipDelay && AdvancePressed();
            if (since >= hold || skip) ShowNext();
            return;
        }

        UpdateTimer();
        if (numberKeyShortcuts)
        {
            TrackHeldDigits();
            if (t >= Mathf.Max(armDelay, keyboardArmDelay)) HandleNumberKeys();
        }
    }

    private static bool AdvancePressed()
    {
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        return (mouse != null && mouse.leftButton.wasPressedThisFrame)
               || (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame));
    }

    private void UpdateTimer()
    {
        if (timerText == null) return;
        float left = -1f;
        if (TimeRemainingProvider != null && current != null)
        {
            try { left = TimeRemainingProvider(current); }
            catch (Exception e) { Debug.LogException(e, this); left = -1f; }
        }
        if (left < 0f)
        {
            if (timerText.gameObject.activeSelf) timerText.gameObject.SetActive(false);
            return;
        }
        if (!timerText.gameObject.activeSelf) timerText.gameObject.SetActive(true);

        int def = -1;
        if (DefaultOptionProvider != null)
        {
            try { def = DefaultOptionProvider(current); }
            catch (Exception) { def = -1; }
        }
        int s = Mathf.CeilToInt(left);
        string clock = $"{s / 60}:{s % 60:00}";
        string opt = def >= 0 && def < 9 ? $"[{def + 1}]" : "it";
        int act = CurrentAct;
        timerText.text = act <= 1 ? $"No rush! If you're busy, Quality Assurance picks {opt} for you in {clock}."
                       : act == 2 ? $"No decision in {clock} = Quality Assurance applies {opt}."
                       : $"QA APPLIES {opt} IN {clock}.";
        timerText.color = left <= 10f ? stampColor : inkColor;
    }

    private void HandleExternalResolve(CrisisInfo info, int index)
    {
        if (current == info)
        {
            if (deciding) return;
            deciding = true;
            autoResolved = true;
            decidedAt = Time.unscaledTime;
            chosenIndex = Mathf.Clamp(index, 0, Mathf.Max(0, OptionCount(info) - 1));
            try { Resolved?.Invoke(info, chosenIndex); }
            catch (Exception e) { Debug.LogException(e, this); }
            ShowStamp(chosenIndex);
            Play(chooseClip);
            return;
        }
        RemoveFromQueue(info);
    }

    private void HandleWithdraw(CrisisInfo info)
    {
        if (current == info)
        {
            if (deciding) return; // already answered, let the stamp finish
            current = null;
            ShowNext();
            return;
        }
        RemoveFromQueue(info);
    }

    private void RemoveFromQueue(CrisisInfo info)
    {
        if (queue.Count == 0) return;
        var keep = new List<CrisisInfo>(queue);
        if (!keep.Remove(info)) return;
        queue.Clear();
        foreach (var c in keep) queue.Enqueue(c);
        RefreshMoreLabel();
    }

    private void ApplyOutcome()
    {
        if (outcomeText == null || current == null || outcomeInfo != current || string.IsNullOrEmpty(outcomeString)) return;
        string hint = CurrentAct >= 3 ? "CLICK TO CONTINUE" : "click to continue";
        outcomeText.text = outcomeString + $"\n<size=16><color=#{ColorUtility.ToHtmlStringRGB(inkColor)}><i>{hint}</i></color></size>";
        outcomeText.gameObject.SetActive(true);
        if (timerText != null) timerText.gameObject.SetActive(false);
        outcomeShown = true;
    }

    /// <summary>Follows the player's UI-scale setting (Pause menu) like the main HUD canvas does (F21).</summary>
    private void ApplyUiScale()
    {
        if (scaler == null) return;
        float k = Mathf.Max(0.01f, PauseMenuUI.StoredUiScale / 100f);
        scaler.referenceResolution = referenceResolution / k;
    }

    private static bool DigitDown(Keyboard kb, int i)
    {
        var key = kb[Key.Digit1 + i];
        var pad = kb[Key.Numpad1 + i];
        return (key != null && key.isPressed) || (pad != null && pad.isPressed);
    }

    /// <summary>Digits held down at the moment the memo opens (e.g. a build hotkey still pressed).</summary>
    private static int CaptureHeldDigits()
    {
        var kb = Keyboard.current;
        if (kb == null) return 0;
        int mask = 0;
        for (int i = 0; i < 9; i++) if (DigitDown(kb, i)) mask |= 1 << i;
        return mask;
    }

    /// <summary>Clears a held digit once it has been released, so the next press of it counts.</summary>
    private void TrackHeldDigits()
    {
        if (heldDigitMask == 0) return;
        var kb = Keyboard.current;
        if (kb == null) { heldDigitMask = 0; return; }
        for (int i = 0; i < 9; i++)
            if ((heldDigitMask & (1 << i)) != 0 && !DigitDown(kb, i)) heldDigitMask &= ~(1 << i);
    }

    private void HandleNumberKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        int count = Mathf.Min(OptionCount(current), 9);
        for (int i = 0; i < count; i++)
        {
            if ((heldDigitMask & (1 << i)) != 0) continue; // still held from before the memo opened
            var key = kb[Key.Digit1 + i];
            var pad = kb[Key.Numpad1 + i];
            if ((key != null && key.wasPressedThisFrame) || (pad != null && pad.wasPressedThisFrame))
            {
                Pick(i);
                return;
            }
        }
    }

    // ------------------------------------------------------------------ pause

    private void AcquirePause()
    {
        if (!pauseTime) return;
        PauseService.Acquire(this, "CrisisUI memo '" + (current != null ? current.Title : "?") + "'", IsMemoVisible, OnPauseForceReleased);
    }

    private void ReleasePause() => PauseService.Release(this);

    /// <summary>True when the memo is really on screen and answerable (watchdog predicate).</summary>
    private bool IsMemoVisible()
    {
        return this != null && isActiveAndEnabled && current != null && canvas != null &&
               canvas.isActiveAndEnabled && rootGroup != null && rootGroup.blocksRaycasts;
    }

    /// <summary>The watchdog found us pausing without a visible memo. Rebuild / re-show it; on a repeat, auto-resolve.</summary>
    private void OnPauseForceReleased()
    {
        if (this == null) return;
        bool repeat = Time.unscaledTime - lastForcedReleaseAt < 5f;
        lastForcedReleaseAt = Time.unscaledTime;
        if (current == null) { IsOpen = false; return; }

        if (!repeat)
        {
            Debug.LogWarning("[CrisisUI] Memo was not visible while pausing. Re-showing it.", this);
            if (canvas == null) BuildUI();
            CrisisInfo info = current;
            current = null;
            queue.Enqueue(info);
            // Put it back to the front of the queue.
            int n = queue.Count - 1;
            for (int i = 0; i < n; i++) queue.Enqueue(queue.Dequeue());
            ShowNext();
            return;
        }

        // Still broken: resolve it with the producer's default option so the run can continue.
        Debug.LogWarning("[CrisisUI] Memo still not visible. Quality Assurance applies the default option.", this);
        CrisisInfo stuck = current;
        int def = 0;
        if (DefaultOptionProvider != null)
        {
            try { def = Mathf.Max(0, DefaultOptionProvider(stuck)); } catch (Exception) { def = 0; }
        }
        current = null;
        deciding = false;
        if (stuck.Options != null && stuck.Options.Length > 0)
        {
            try { stuck.Choose?.Invoke(Mathf.Clamp(def, 0, stuck.Options.Length - 1)); }
            catch (Exception e) { Debug.LogException(e, this); }
        }
        ShowNext();
    }

    // ------------------------------------------------------------------ content

    private static int OptionCount(CrisisInfo info)
    {
        if (info == null) return 0;
        return info.Options != null && info.Options.Length > 0 ? info.Options.Length : 1; // 1 = fallback "Noted"
    }

    private static int CurrentAct => Mathf.Clamp(GameState.Act, 1, 3);

    private void Populate(CrisisInfo info)
    {
        int act = CurrentAct;
        headerRaw = string.Format(HeaderByAct[act - 1], incidentCounter);
        headerText.text = headerRaw;
        headerBand.color = act >= 3 ? headerColorAct3 : headerColor;

        titleText.text = string.IsNullOrEmpty(info.Title) ? "Operational irregularity" : info.Title;
        descriptionText.text = info.Description ?? "";
        footerText.text = MarblesByAct[act - 1];

        bool hasOptions = info.Options != null && info.Options.Length > 0;
        int count = OptionCount(info);
        EnsureButtons(count);
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            bool active = i < count;
            b.go.SetActive(active);
            if (!active) continue;
            string opt = hasOptions ? info.Options[i] : "Noted.";
            if (string.IsNullOrEmpty(opt)) opt = "...";
            b.label.text = (i < 9 ? $"<color=#C9D3DD>[{i + 1}]</color>  " : "") + TwoLine(opt);
            b.bg.color = buttonColor;
            b.group.alpha = 1f;
            b.hovered = false;
            b.button.interactable = true;
        }

        stampText.gameObject.SetActive(false);
        if (outcomeText != null) outcomeText.gameObject.SetActive(false);
        if (timerText != null) timerText.gameObject.SetActive(false);
        UpdateTimer();
        RefreshMoreLabel();
        nextGlitchAt = Time.unscaledTime + UnityEngine.Random.Range(0.6f, 1.4f);
    }

    /// <summary>Splits "Rehome the affected (3 units)" into the action and a second, smaller consequence line.</summary>
    private static string TwoLine(string opt)
    {
        if (string.IsNullOrEmpty(opt)) return opt;
        int cut = opt.IndexOf(" (", StringComparison.Ordinal);
        int dash = opt.IndexOf(" - INSUFFICIENT", StringComparison.Ordinal);
        if (dash > 0 && (cut < 0 || dash < cut)) cut = dash;
        if (cut <= 0) return opt;
        string head = opt.Substring(0, cut).TrimEnd();
        string tail = opt.Substring(cut).Trim();
        if (tail.StartsWith("- ", StringComparison.Ordinal)) tail = tail.Substring(2);
        return head + "\n<size=16><color=#C9D3DD>" + tail + "</color></size>";
    }

    private void RefreshMoreLabel()
    {
        if (moreText == null) return;
        int n = queue.Count;
        moreText.gameObject.SetActive(n > 0 && current != null);
        if (n > 0) moreText.text = string.Format(MoreByAct[CurrentAct - 1], n, n == 1 ? "" : "s");
    }

    private void ShowStamp(int index)
    {
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            if (!b.go.activeSelf) continue;
            b.button.interactable = false;
            if (i == index) b.bg.color = stampColor;
            else b.group.alpha = 0.35f;
        }
        stampText.text = autoResolved ? (CurrentAct >= 2 ? "AUTO-FILED" : "HANDLED BY QA")
                                      : (CurrentAct >= 2 ? "PROCESSED" : "APPROVED");
        stampText.gameObject.SetActive(true);
        stampText.rectTransform.localScale = Vector3.one * 1.6f;
        ApplyOutcome();
    }

    // ------------------------------------------------------------------ animation

    private void AnimatePausedLabel()
    {
        if (pausedText == null) return;
        int n = Mathf.Min(OptionCount(current), 9);
        string keys = n <= 1 ? "[1]" : $"[1]-[{n}]";
        int act = CurrentAct;
        string line = act <= 1 ? $"||  PAUSED - incident memo  ·  pick an option or press {keys}"
                    : act == 2 ? $"||  PAUSED - incident memo  ·  RESOLUTION REQUIRED {keys}"
                    : $"||  PAUSED. DECIDE. {keys}";
        if (pausedText.text != line)
        {
            pausedText.text = line;
            if (pausedChip != null) pausedChip.sizeDelta = new Vector2(pausedText.GetPreferredValues(line).x + 40f, 36f);
        }
        float a = deciding ? 0.5f : 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 4f);
        if (pausedChip != null) pausedChip.GetComponent<Image>().color = UITheme.WithAlpha(UITheme.Warn, a);
    }

    private void AnimateAppear(float t)
    {
        float k = appearDuration <= 0f ? 1f : Mathf.Clamp01(t / appearDuration);
        float ease = 1f - (1f - k) * (1f - k);
        rootGroup.alpha = ease;
        card.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, ease);

        Vector2 offset = Vector2.zero;
        if (CurrentAct >= 3 && t < 0.35f)
        {
            float a = (1f - t / 0.35f) * 7f;
            offset = new Vector2(UnityEngine.Random.Range(-a, a), UnityEngine.Random.Range(-a, a));
        }
        if (shakeUntil > Time.unscaledTime)
        {
            float sk = (shakeUntil - Time.unscaledTime) / 0.25f;
            offset.x += Mathf.Sin(Time.unscaledTime * 70f) * 8f * sk;
        }
        card.anchoredPosition = cardBasePos + offset;

        if (deciding && stampText.gameObject.activeSelf)
        {
            float s = Mathf.Clamp01((Time.unscaledTime - decidedAt) / 0.12f);
            stampText.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.6f, 1f, s);
        }
    }

    /// <summary>The pen this memo is about (null for crises without a pen).</summary>
    private PenCrises CurrentPen() =>
        current != null && PenCrises.OpenCrisis == current ? PenCrises.OpenCrisisOwner : null;

    /// <summary>Pans the camera (unscaled ease) so the affected pen sits left of the card, at reference x 560.</summary>
    private void FramePen()
    {
        PenCrises pen = CurrentPen();
        if (pen == null || CameraRig.Instance == null) return;
        try { CameraRig.Instance.JumpToScreen(pen.transform.position, new Vector2(560f, 540f), 0.4f); }
        catch (Exception e) { Debug.LogException(e, this); }
    }

    /// <summary>Lays the 4 backdrop rects around the pen's screen bounds (+48 px) and the bad ring on it.</summary>
    private void UpdateHole()
    {
        if (canvasRect == null || backdropParts[0] == null) return;
        Rect hole = default;
        bool hasHole = false;
        PenCrises pen = CurrentPen();
        Camera cam = Camera.main;
        if (pen != null && cam != null)
        {
            if (holePen != pen)
            {
                holePen = pen;
                Building b = pen.GetComponentInParent<Building>();
                holeRoot = b != null ? b.transform : pen.transform;
                holeRenderers = holeRoot.GetComponentsInChildren<Renderer>();
            }
            Bounds bounds = new Bounds(holeRoot.position, Vector3.one * 3f);
            bool first = true;
            foreach (Renderer r in holeRenderers)
            {
                if (r == null || r is ParticleSystemRenderer) continue;
                if (first) { bounds = r.bounds; first = false; }
                else bounds.Encapsulate(r.bounds);
            }
            Vector3 mn = bounds.min, mx = bounds.max;
            corners[0] = new Vector3(mn.x, mn.y, mn.z); corners[1] = new Vector3(mx.x, mn.y, mn.z);
            corners[2] = new Vector3(mn.x, mn.y, mx.z); corners[3] = new Vector3(mx.x, mn.y, mx.z);
            corners[4] = new Vector3(mn.x, mx.y, mn.z); corners[5] = new Vector3(mx.x, mx.y, mn.z);
            corners[6] = new Vector3(mn.x, mx.y, mx.z); corners[7] = new Vector3(mx.x, mx.y, mx.z);
            Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = new Vector2(float.MinValue, float.MinValue);
            bool ok = true;
            for (int i = 0; i < 8; i++)
            {
                Vector3 sp = cam.WorldToScreenPoint(corners[i]);
                if (sp.z <= 0f) { ok = false; break; }
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out Vector2 local)) { ok = false; break; }
                lo = Vector2.Min(lo, local);
                hi = Vector2.Max(hi, local);
            }
            if (ok)
            {
                const float pad = 48f;
                hole = Rect.MinMaxRect(lo.x - pad, lo.y - pad, hi.x + pad, hi.y + pad);
                hasHole = true;
            }
        }

        Rect full = canvasRect.rect;
        if (!hasHole) hole = new Rect(full.center, Vector2.zero);
        hole.xMin = Mathf.Clamp(hole.xMin, full.xMin, full.xMax);
        hole.xMax = Mathf.Clamp(hole.xMax, full.xMin, full.xMax);
        hole.yMin = Mathf.Clamp(hole.yMin, full.yMin, full.yMax);
        hole.yMax = Mathf.Clamp(hole.yMax, full.yMin, full.yMax);

        SetRect(backdropParts[0], Rect.MinMaxRect(full.xMin, hole.yMax, full.xMax, full.yMax));   // above
        SetRect(backdropParts[1], Rect.MinMaxRect(full.xMin, full.yMin, full.xMax, hole.yMin));   // below
        SetRect(backdropParts[2], Rect.MinMaxRect(full.xMin, hole.yMin, hole.xMin, hole.yMax));   // left
        SetRect(backdropParts[3], Rect.MinMaxRect(hole.xMax, hole.yMin, full.xMax, hole.yMax));   // right
        if (holeRing.gameObject.activeSelf != hasHole) holeRing.gameObject.SetActive(hasHole);
        if (hasHole)
        {
            SetRect(holeRing, hole);
            holeRing.color = UITheme.WithAlpha(UITheme.Bad, 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 3f));
        }
    }

    private static void SetRect(Image img, Rect r)
    {
        var rt = img.rectTransform;
        rt.anchoredPosition = r.center;
        rt.sizeDelta = new Vector2(Mathf.Max(0f, r.width), Mathf.Max(0f, r.height));
    }

    /// <summary>Esc / right-click: the memo cannot be dismissed (pillar) - shake and say so instead of doing nothing.</summary>
    private void HandleBackPress()
    {
        if (deciding) return;
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        bool back = kb != null && kb.escapeKey.wasPressedThisFrame;
        if (mouse != null)
        {
            if (mouse.rightButton.wasPressedThisFrame) { rightDown = true; rightDownPos = mouse.position.ReadValue(); }
            if (mouse.rightButton.wasReleasedThisFrame && rightDown)
            {
                rightDown = false;
                if ((mouse.position.ReadValue() - rightDownPos).sqrMagnitude <= 36f) back = true;
            }
        }
        if (back)
        {
            shakeUntil = Time.unscaledTime + 0.25f;
            requiredUntil = Time.unscaledTime + 2.5f;
        }
        bool show = requiredUntil > Time.unscaledTime;
        if (requiredText != null && requiredText.gameObject.activeSelf != show) requiredText.gameObject.SetActive(show);
    }

    private void AnimateButtons(float t)
    {
        bool armed = t >= armDelay && !deciding;
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            if (!b.go.activeSelf || deciding) continue;
            // Fade in while arming, so the delay reads as "memo still loading", not as a broken button.
            b.group.alpha = armed ? 1f : Mathf.Lerp(0.45f, 0.9f, Mathf.Clamp01(t / Mathf.Max(0.01f, armDelay)));
            b.bg.color = armed && b.hovered ? buttonHoverColor : buttonColor;
        }
    }

    private void AnimateActTone()
    {
        if (CurrentAct < 3 || deciding) return;
        if (Time.unscaledTime < nextGlitchAt) return;

        // Short glitch: corrupt a few header chars and flicker the portrait, then restore.
        bool glitching = headerText.text != headerRaw;
        if (glitching)
        {
            headerText.text = headerRaw;
            if (portraitImage != null) portraitImage.color = Color.white;
            if (portraitPlaceholder != null) portraitPlaceholder.color = inkColor;
            nextGlitchAt = Time.unscaledTime + UnityEngine.Random.Range(0.8f, 2.2f);
        }
        else
        {
            headerText.text = Corrupt(headerRaw, 3);
            if (portraitImage != null) portraitImage.color = new Color(1f, 0.55f, 0.55f, 0.8f);
            if (portraitPlaceholder != null) portraitPlaceholder.color = stampColor;
            nextGlitchAt = Time.unscaledTime + UnityEngine.Random.Range(0.06f, 0.14f);
        }
    }

    private static string Corrupt(string s, int count)
    {
        if (string.IsNullOrEmpty(s)) return s;
        const string junk = "#%&/\\|_=<>?01";
        var sb = new StringBuilder(s);
        for (int i = 0; i < count; i++)
        {
            int p = UnityEngine.Random.Range(0, sb.Length);
            if (sb[p] != ' ') sb[p] = junk[UnityEngine.Random.Range(0, junk.Length)];
        }
        return sb.ToString();
    }

    private void SetVisible(bool visible)
    {
        if (canvas == null) return;
        canvas.gameObject.SetActive(visible);
        if (visible)
        {
            rootGroup.alpha = 0f;
            card.localScale = Vector3.one * 0.92f;
        }
    }

    private void Play(AudioClip clip)
    {
        if (clip == null) return;
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.ignoreListenerPause = true;
            audioSource.spatialBlend = 0f;
        }
        audioSource.PlayOneShot(clip, volume);
    }

    // ------------------------------------------------------------------ UI construction

    /// <summary>Takes every colour from the UI kit (one visual grammar, audit B4-1). Status colours never change by act.</summary>
    private void ApplyTheme()
    {
        backdropColor = new Color(0.05f, 0.07f, 0.10f, 0.58f);
        cardColor = UITheme.Paper;
        headerColor = UITheme.Brand;
        headerColorAct3 = Color.Lerp(UITheme.Bad, UITheme.Brand, 0.35f);
        inkColor = UITheme.Ink;
        buttonColor = UITheme.Btn;
        buttonHoverColor = UITheme.BtnHover;
        stampColor = UITheme.BadInk;
        if (font == null) font = UITheme.Font;
    }

    private void BuildUI()
    {
        ApplyTheme();
        EnsureEventSystem();
        buttons.Clear();

        var canvasGo = new GameObject("CrisisCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
        canvasGo.transform.SetParent(transform, false);
        canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Always above every HUD / tutorial / shop canvas (they use 10..60); only the end screen (900) is higher.
        canvas.sortingOrder = Mathf.Max(canvasSortingOrder, 500);
        scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = referenceResolution;
        scaler.matchWidthOrHeight = 0.5f;
        rootGroup = canvasGo.GetComponent<CanvasGroup>();
        rootGroup.interactable = true;
        rootGroup.blocksRaycasts = true;
        rootGroup.ignoreParentGroups = true;

        canvasRect = (RectTransform)canvasGo.transform;

        // Click blocker: the memo is modal (clicks never reach the HUD / world), but it is invisible itself.
        var blocker = NewImage("Blocker", canvasGo.transform, Color.clear);
        Stretch(blocker.rectTransform);
        blocker.raycastTarget = true;

        // Backdrop: 4 dim rects around a hole over the affected pen, so the decision is made looking at the bodies.
        for (int i = 0; i < 4; i++)
        {
            var part = NewImage("Backdrop" + i, canvasGo.transform, backdropColor);
            part.raycastTarget = false;
            var r = part.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            backdropParts[i] = part;
        }
        holeRing = NewImage("PenRing", canvasGo.transform, UITheme.Bad);
        holeRing.sprite = UITheme.RoundedSprite(UITheme.RadiusLarge, 3);
        holeRing.type = Image.Type.Sliced;
        holeRing.raycastTarget = false;
        holeRing.rectTransform.anchorMin = holeRing.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        holeRing.gameObject.SetActive(false);

        // "PAUSED - incident memo" chip under the status bar: the frozen farm reads as a deliberate state, not a hang.
        var chipImg = NewImage("PausedChip", canvasGo.transform, UITheme.Warn);
        chipImg.sprite = UITheme.RoundedSprite(18);
        chipImg.type = Image.Type.Sliced;
        chipImg.raycastTarget = false;
        pausedChip = chipImg.rectTransform;
        pausedChip.anchorMin = pausedChip.anchorMax = new Vector2(0.5f, 1f);
        pausedChip.pivot = new Vector2(0.5f, 1f);
        pausedChip.anchoredPosition = new Vector2(0f, -72f);
        pausedChip.sizeDelta = new Vector2(520f, 36f);
        pausedText = NewText("Paused", pausedChip, "", UITheme.SizeBody, FontStyles.Bold, TextAlignmentOptions.Center);
        pausedText.color = UITheme.BrandInk;
        pausedText.textWrappingMode = TextWrappingModes.NoWrap;
        Stretch(pausedText.rectTransform);

        // Card
        var cardImg = NewImage("Card", canvasGo.transform, cardColor);
        cardImg.sprite = UITheme.RoundedSprite(UITheme.Radius(UITheme.RadiusMedium));
        cardImg.type = Image.Type.Sliced;
        card = cardImg.rectTransform;
        card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
        card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(cardWidth, 0f);
        cardBasePos = cardOffset;
        card.anchoredPosition = cardBasePos;
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(0, 0, 0, 22);
        vlg.spacing = 12f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Header band: portrait + "SUNNY ACRES PROVISIONS" + act header
        headerBand = NewImage("Header", card, headerColor);
        headerBand.sprite = UITheme.RoundedSprite(UITheme.Radius(UITheme.RadiusMedium));
        headerBand.type = Image.Type.Sliced;
        var hlg = headerBand.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(16, 16, 10, 10);
        hlg.spacing = 14f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        var portraitFrame = NewImage("Portrait", headerBand.transform, new Color(1f, 1f, 1f, marblesPortrait != null ? 1f : 0.35f));
        var ple = portraitFrame.gameObject.AddComponent<LayoutElement>();
        ple.preferredWidth = ple.minWidth = 64f;
        ple.preferredHeight = ple.minHeight = 64f;
        if (marblesPortrait != null)
        {
            portraitFrame.sprite = marblesPortrait;
            portraitFrame.preserveAspect = true;
            portraitImage = portraitFrame;
        }
        else
        {
            portraitPlaceholder = NewText("Placeholder", portraitFrame.transform, "(^o^)", UITheme.SizeBody, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(portraitPlaceholder.rectTransform);
        }

        var headerCol = new GameObject("HeaderText", typeof(RectTransform));
        headerCol.transform.SetParent(headerBand.transform, false);
        var hv = headerCol.AddComponent<VerticalLayoutGroup>();
        hv.childControlWidth = true; hv.childControlHeight = true;
        hv.childForceExpandWidth = true; hv.childForceExpandHeight = false;
        hv.spacing = 2f;
        headerCol.AddComponent<LayoutElement>().flexibleWidth = 1f;
        NewText("Company", headerCol.transform, "SUNNY ACRES PROVISIONS  ·  Every body was somebody", UITheme.SizeSmall, FontStyles.Bold, TextAlignmentOptions.Left).alpha = 0.75f;
        headerText = NewText("ActHeader", headerCol.transform, "", UITheme.SizeH2, FontStyles.Bold, TextAlignmentOptions.Left);

        // Body
        var body = new GameObject("Body", typeof(RectTransform));
        body.transform.SetParent(card, false);
        var bv = body.AddComponent<VerticalLayoutGroup>();
        bv.padding = new RectOffset(26, 26, 6, 0);
        bv.spacing = 10f;
        bv.childControlWidth = true; bv.childControlHeight = true;
        bv.childForceExpandWidth = true; bv.childForceExpandHeight = false;

        titleText = NewText("Title", body.transform, "", UITheme.SizeCrisisTitle, FontStyles.Bold, TextAlignmentOptions.Left);
        descriptionText = NewText("Description", body.transform, "", UITheme.SizeBody, FontStyles.Normal, TextAlignmentOptions.Left);
        descriptionText.lineSpacing = 4f;

        // Options
        var opts = new GameObject("Options", typeof(RectTransform));
        opts.transform.SetParent(body.transform, false);
        optionsRoot = (RectTransform)opts.transform;
        var ov = opts.AddComponent<VerticalLayoutGroup>();
        ov.padding = new RectOffset(0, 0, 8, 0);
        ov.spacing = 8f;
        ov.childControlWidth = true; ov.childControlHeight = true;
        ov.childForceExpandWidth = true; ov.childForceExpandHeight = false;

        timerText = NewText("Timer", body.transform, "", UITheme.SizeSmall, FontStyles.Italic, TextAlignmentOptions.Left);
        timerText.gameObject.SetActive(false);

        outcomeText = NewText("Outcome", body.transform, "", UITheme.SizeBody, FontStyles.Bold, TextAlignmentOptions.Left);
        outcomeText.color = stampColor;
        outcomeText.gameObject.SetActive(false);

        // Esc / right-click do not cancel (pillar), but the player is told why nothing happened.
        requiredText = NewText("Required", body.transform, "A decision is required.", UITheme.SizeSmall, FontStyles.Bold, TextAlignmentOptions.Left);
        requiredText.color = stampColor;
        requiredText.gameObject.SetActive(false);

        moreText = NewText("More", body.transform, "", UITheme.SizeSmall, FontStyles.Italic, TextAlignmentOptions.Right);
        moreText.color = UITheme.InkDim;

        footerText = NewText("Marbles", body.transform, "", UITheme.SizeSmall, FontStyles.Italic, TextAlignmentOptions.Left);
        footerText.color = UITheme.InkDim;

        // Stamp (overlays the card, ignored by layout)
        stampText = NewText("Stamp", card, "APPROVED", 64f, FontStyles.Bold, TextAlignmentOptions.Center);
        stampText.color = new Color(stampColor.r, stampColor.g, stampColor.b, 0.85f);
        stampText.raycastTarget = false;
        stampText.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var srt = stampText.rectTransform;
        srt.anchorMin = srt.anchorMax = new Vector2(0.72f, 0.62f);
        srt.sizeDelta = new Vector2(420f, 90f);
        srt.localRotation = Quaternion.Euler(0f, 0f, 14f);
        stampText.gameObject.SetActive(false);

        EnsureButtons(3);
    }

    private void EnsureButtons(int count)
    {
        while (buttons.Count < count)
        {
            int index = buttons.Count;
            var bg = NewImage("Option" + (index + 1), optionsRoot, buttonColor);
            bg.sprite = UITheme.RoundedSprite(UITheme.Radius(UITheme.RadiusMedium));
            bg.type = Image.Type.Sliced;
            var le = bg.gameObject.AddComponent<LayoutElement>();
            le.minHeight = UITheme.PrimaryHeight;
            var hl = bg.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.padding = new RectOffset(16, 16, 10, 10);
            hl.childControlWidth = true; hl.childControlHeight = true;
            hl.childForceExpandWidth = true; hl.childForceExpandHeight = false;
            var btn = bg.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.targetGraphic = bg;
            var nav = btn.navigation; nav.mode = Navigation.Mode.None; btn.navigation = nav;
            var label = NewText("Label", bg.transform, "", UITheme.SizeBody, FontStyles.Bold, TextAlignmentOptions.Left);
            label.color = Color.white;
            label.raycastTarget = false;

            var ob = new OptionButton
            {
                go = bg.gameObject, button = btn, bg = bg, label = label,
                group = bg.gameObject.AddComponent<CanvasGroup>()
            };
            btn.onClick.AddListener(() => Pick(index));

            var trigger = bg.gameObject.AddComponent<EventTrigger>();
            AddTrigger(trigger, EventTriggerType.PointerEnter, () => ob.hovered = true);
            AddTrigger(trigger, EventTriggerType.PointerExit, () => ob.hovered = false);

            buttons.Add(ob);
        }
    }

    private static void AddTrigger(EventTrigger trigger, EventTriggerType type, Action action)
    {
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }

    private Image NewImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        return img;
    }

    private TMP_Text NewText(string name, Transform parent, string text, float size, FontStyles style, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.text = text;
        t.fontSize = Mathf.Max(UITheme.SizeMin, size);
        t.fontStyle = style;
        t.alignment = align;
        t.color = inkColor;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.raycastTarget = false;
        return t;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    private static void EnsureEventSystem()
    {
        if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
        // Scene-local on purpose: a DontDestroyOnLoad EventSystem would duplicate the scene's one after a restart.
        new GameObject("EventSystem (CrisisUI)", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

    // ------------------------------------------------------------------ debug

    private void HandleDebugKeys()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!debugKeys) return;
        var kb = Keyboard.current;
        if (kb == null || !kb.ctrlKey.isPressed || !kb.altKey.isPressed) return;
        var single = kb[debugSingleKey];
        var burst = kb[debugBurstKey];
        if (single != null && single.wasPressedThisFrame) FireSample();
        if (burst != null && burst.wasPressedThisFrame) { FireSample(); FireSample(); FireSample(); }
#endif
    }

    private void FireSample()
    {
        var info = BuildSample(debugSampleIndex++ % 3);
        if (GameEvents.CrisisStarted != null) GameEvents.CrisisStarted.Invoke(info);
        else OnCrisisStarted(info);
    }

    private static CrisisInfo BuildSample(int which)
    {
        var info = new CrisisInfo();
        switch (which)
        {
            case 0:
                info.Title = "Social friction in Pen 2";
                info.Description = "Density optimization has led to some spirited disagreements. Bitsy has lost an ear. Productivity may be affected.";
                info.Options = new[] { "Behavioral correction  -$40", "Rehome the instigators (2 units)", "Increase wellness additive  -$25" };
                break;
            case 1:
                info.Title = "Wellness dip detected";
                info.Description = "Several units are coughing. Inspectors are scheduled for Thursday.";
                info.Options = new[] { "Wellness additive for the whole pen  -$60", "Rehome affected units (shrinkage)", "Quality assurance (cover up)" };
                break;
            default:
                info.Title = "Regional wellness event";
                info.Description = "Something is spreading between pens. The market does not need to know.";
                info.Options = new[] { "Rehome Pen 1 entirely", "Quality assurance  -$120" };
                break;
        }
        int w = which;
        info.Choose = i => Debug.Log($"[CrisisUI debug] Sample crisis {w} resolved with option {i}: {info.Options[i]}");
        return info;
    }
}
