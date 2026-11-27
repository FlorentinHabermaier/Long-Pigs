using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// End-of-run screen for both endings (T16).
/// Listens to <see cref="GameEvents.GameOver"/> and <see cref="GameEvents.Promoted"/> and shows a corporate memo:
/// headline (terminated / Regional Manager), the run tally from <see cref="RunSummary"/> - every euphemism is
/// followed a beat later by what it actually means - the first names of the dead, the slogan
/// "Every body was somebody" and a restart button that reloads the scene.
///
/// This is the only place where the full tally is shown (Show, don't score: there is no welfare meter in-game).
/// Builds its own overlay canvas at runtime, so it needs no manual UI wiring.
///
/// Input safety: skip input (click / Space / Enter) is ignored until the memo has fully faded in plus
/// <see cref="skipArmDelay"/>, so a click on a building at the moment of game over cannot skip the reveal.
/// After the reveal, restart (Enter / R / button) is locked for <see cref="restartLockout"/> while the button fades in.
/// Space never restarts.
///
/// Layout safety: the restart button is pinned to the bottom of the memo, outside the flowing content, and the
/// list of names is fitted into a fixed-height region (the rest folds into "and N others").
///
/// Debug: Ctrl+Shift+G = Game Over, Ctrl+Shift+H = Promoted (stub data). Add Alt for a large run (200 names, 150 bodies).
/// </summary>
[DefaultExecutionOrder(100)]
public class EndScreenUI : MonoBehaviour
{
    // ------------------------------------------------------------------ Inspector

    [Header("Behaviour")]
    [Tooltip("Set Time.timeScale = 0 while the end screen is up (restored on restart).")]
    [SerializeField] private bool pauseGameOnShow = true;
    [Tooltip("Delay before the memo starts to fade in, so the last moment of the farm is still visible (unscaled seconds).")]
    [SerializeField] private float showDelay = 0.6f;
    [SerializeField] private float fadeInSeconds = 0.8f;
    [Tooltip("Skip input is ignored until the fade-in has finished plus this many unscaled seconds.")]
    [SerializeField] private float skipArmDelay = 1.0f;
    [Tooltip("After the reveal, restart input is ignored for this many unscaled seconds while the button fades in.")]
    [SerializeField] private float restartLockout = 1.5f;
    [Tooltip("Pause between two tally lines.")]
    [SerializeField] private float lineInterval = 0.55f;
    [Tooltip("Pause between a euphemism and its plain meaning.")]
    [SerializeField] private float truthDelay = 0.45f;
    [Tooltip("Hard cap on listed first names; fewer are shown if they do not fit the names region. The rest becomes 'and N others'.")]
    [SerializeField] private int maxNamesShown = 120;
    [Tooltip("Maximum height of the names region (reference px at 1080p).")]
    [SerializeField] private float namesMaxHeight = 220f;
    [Tooltip("PlayerPrefs int key holding the body count over all runs (same string as RunTracker writes). Shown only if the key exists.")]
    [SerializeField] private string lifetimeBodiesPrefsKey = "LongPigs.BodyCount";

    [Header("Text - Game Over")]
    [SerializeField] private string gameOverHeadline = "Your contract has been terminated.";
    [SerializeField] private string gameOverSubline = "A replacement manager has been assigned.";
    [SerializeField, TextArea] private string gameOverMarbles = "Chin up, friend! Everybody gets processed eventually.";
    [SerializeField] private string gameOverButton = "Report to farm (next manager)";
    [Tooltip("Used when the manager number is known. {0} = the replacement's manager number.")]
    [SerializeField] private string gameOverButtonNumbered = "Report to farm as Manager #{0}";

    [Header("Text - Promoted")]
    [SerializeField] private string promotedHeadline = "Congratulations, Regional Manager.";
    [SerializeField] private string promotedSubline = "Your old farm has been reassigned. A fresh one awaits - same targets, same smile.";
    [SerializeField, TextArea] private string promotedMarbles = "Twelve farms! Just imagine all the harvests!";
    [SerializeField] private string promotedButton = "Report to your new farm";
    [Tooltip("Label of the quit button next to the restart button (same fade-in lockout).")]
    [SerializeField] private string quitButtonText = "Quit";

    [Header("Text - shared")]
    [SerializeField] private string memoHeader = "SUNNY ACRES PROVISIONS  ·  INTERNAL MEMO";
    [SerializeField] private string slogan = "Every body was somebody.";
    [SerializeField] private string skipHintText = "Click to acknowledge receipt";
    [SerializeField] private string restartHintText = "Press Enter to sign";

    [Header("Look (greyish-blue palette)")]
    [SerializeField] private TMP_FontAsset font;
    [SerializeField] private Color backdropColor = new Color(0.07f, 0.09f, 0.12f, 0.94f);
    [SerializeField] private Color paperColor = new Color(0.78f, 0.81f, 0.85f, 1f);
    [SerializeField] private Color inkColor = new Color(0.14f, 0.17f, 0.22f, 1f);
    [SerializeField] private Color mutedInkColor = new Color(0.38f, 0.42f, 0.48f, 1f);
    [SerializeField] private Color truthColor = new Color(0.55f, 0.12f, 0.12f, 1f);
    [SerializeField] private Color stampTerminatedColor = new Color(0.62f, 0.13f, 0.13f, 1f);
    [SerializeField] private Color stampPromotedColor = new Color(0.20f, 0.42f, 0.30f, 1f);
    [SerializeField] private int canvasSortingOrder = 900;

    [Header("Debug (editor / development builds only, off by default)")]
    [SerializeField] private bool debugKeys = false;
    [Tooltip("Pressed with Ctrl+Shift (add Alt for a large stub run). G and H are not used by any other task's debug keys.")]
    [SerializeField] private Key debugGameOverKey = Key.G;
    [SerializeField] private Key debugPromotedKey = Key.H;
    [Tooltip("Debug keys fire the real GameEvents (other systems react too) instead of only showing this screen.")]
    [SerializeField] private bool debugFiresGlobalEvent = false;

    // ------------------------------------------------------------------ Layout constants (reference px)

    private const float PaperMaxWidth = 1080f;
    private const float PaperMaxHeight = 1040f;
    private const float PaperMinHeight = 600f;
    private const float ScreenMargin = 40f;
    private const float PadX = 72f, PadTop = 48f, PadBottom = 16f;
    private const float FooterHeight = 120f; // button (64) + hint + padding, pinned to the paper bottom
    private const float NamesMinHeight = 60f;
    private const float NamesFontSize = 18f;

    // ------------------------------------------------------------------ State

    public static EndScreenUI Instance { get; private set; }
    public bool IsShowing { get; private set; }

    private Canvas canvas;
    private CanvasGroup rootGroup;
    private RectTransform content;
    private TextMeshProUGUI headerText, stampText, tallyHeaderText, headlineText, sublineText, slogText, namesText, marblesText, hintText;
    private LayoutElement namesLayout;
    private readonly List<TextMeshProUGUI> tallyRows = new List<TextMeshProUGUI>();
    private List<TallyLine> tally;
    private Button restartButton;
    private Button quitButton;
    private CanvasGroup restartGroup;
    private RunSummary summary;
    private bool skipRequested;
    private bool revealDone;
    private bool restarting;
    private float shownAt;
    private float revealDoneAt;
    private int stillOnSite;

    private static readonly string[] StubNames =
    {
        "Agnes", "Bertram", "Clara", "Dmitri", "Edith", "Farouk", "Greta", "Hamish", "Ines", "Jonah",
        "Kasia", "Lionel", "Mirela", "Nils", "Odette", "Pavel", "Quentin", "Rosa", "Samir", "Tilda",
        "Ulrich", "Vera", "Wendell"
    };

    // ------------------------------------------------------------------ Lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[EndScreenUI] A second EndScreenUI was found and destroyed.");
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void OnEnable()
    {
        GameEvents.GameOver += HandleGameOver;
        GameEvents.Promoted += HandlePromoted;
    }

    private void OnDisable()
    {
        GameEvents.GameOver -= HandleGameOver;
        GameEvents.Promoted -= HandlePromoted;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        // Never leave the game frozen if this object goes away while showing.
        PauseService.Release(this);
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        Mouse mouse = Mouse.current;
        bool ctrl = kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
        bool shift = kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (debugKeys && kb != null && !IsShowing && ctrl && shift)
        {
            bool large = kb.leftAltKey.isPressed || kb.rightAltKey.isPressed;
            if (debugGameOverKey != Key.None && kb[debugGameOverKey].wasPressedThisFrame) DebugTrigger(false, large);
            else if (debugPromotedKey != Key.None && kb[debugPromotedKey].wasPressedThisFrame) DebugTrigger(true, large);
        }
#endif

        if (!IsShowing || restarting) return;

        // The farm behind the memo stays frozen until the player signs (PauseService keeps timeScale at 0 while held;
        // re-acquire if the watchdog or a scene event dropped it).
        if (pauseGameOnShow && !PauseService.IsHeldBy(this)) AcquirePause();

        float now = Time.unscaledTime;

        if (!revealDone)
        {
            // Skip is armed only after the memo is fully visible plus a beat.
            bool armed = now >= shownAt + showDelay + fadeInSeconds + skipArmDelay;
            if (hintText != null) hintText.alpha = armed ? 0.8f : 0f;
            if (!armed) return;

            bool skip = (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))
                        || (mouse != null && mouse.leftButton.wasPressedThisFrame);
            if (skip) skipRequested = true;
            return;
        }

        // Restart lockout: the button fades in and cannot be used yet.
        float k = restartLockout <= 0f ? 1f : Mathf.Clamp01((now - revealDoneAt) / restartLockout);
        bool restartArmed = k >= 1f;
        if (restartGroup != null)
        {
            restartGroup.alpha = Mathf.Lerp(0.25f, 1f, k);
            restartGroup.interactable = restartArmed;
            restartGroup.blocksRaycasts = restartArmed;
        }
        if (hintText != null)
        {
            hintText.text = restartHintText;
            hintText.alpha = restartArmed ? 0.8f : 0f;
        }
        if (!restartArmed || kb == null) return;

        // Space is deliberately NOT a restart key (Space-Space must never wipe the run). Ctrl+R is left to debug tools.
        if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || (kb.rKey.wasPressedThisFrame && !ctrl))
            Restart();
    }

    // ------------------------------------------------------------------ Public API

    /// <summary>Shows the end screen. Only the first call per run has an effect.</summary>
    public void Show(RunSummary data)
    {
        if (IsShowing) return;
        IsShowing = true;
        summary = data;
        stillOnSite = CountLivingOnSite();
        shownAt = Time.unscaledTime;
        revealDone = false;
        skipRequested = false;

        EnsureEventSystem();
        BuildUI();
        if (pauseGameOnShow) AcquirePause();
        StartCoroutine(Reveal());
    }

    /// <summary>One memo-style button (ink fill, paper label). Lockout is handled by the shared CanvasGroup.</summary>
    private Button NewMemoButton(string name, RectTransform parent, string label, UnityEngine.Events.UnityAction onClick)
    {
        var rect = NewRect(name, parent);
        var img = rect.gameObject.AddComponent<Image>();
        img.sprite = UITheme.RoundedSprite(UITheme.Radius(UITheme.RadiusMedium));
        img.type = Image.Type.Sliced;
        img.color = inkColor;
        var btn = rect.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        ColorBlock cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(0.85f, 0.88f, 0.95f);
        cb.selectedColor = Color.white;
        cb.pressedColor = new Color(0.65f, 0.68f, 0.75f);
        cb.disabledColor = Color.white; // the lockout is shown through the CanvasGroup fade
        btn.colors = cb;
        btn.onClick.AddListener(onClick);
        var text = NewText("Label", label, 26f, paperColor, TextAlignmentOptions.Center, FontStyles.Bold, rect);
        text.alpha = 1f;
        text.enableAutoSizing = true; // long "Report to farm as Manager #12" shrinks instead of clipping
        text.fontSizeMin = 18f;
        text.fontSizeMax = 26f;
        Stretch(text.rectTransform);
        return btn;
    }

    /// <summary>Quits the game (stops play mode in the editor).</summary>
    public void Quit()
    {
        if (restarting) return;
        restarting = true;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
        Application.Quit();
    }

    /// <summary>Reloads the current scene (restart with the next manager).</summary>
    public void Restart()
    {
        if (restarting) return;
        restarting = true;
        IsShowing = false;
        PauseService.ReleaseAll("restart");
        PauseService.SetSpeed(1f);
        Scene scene = SceneManager.GetActiveScene();
        if (scene.buildIndex >= 0)
        {
            SceneManager.LoadScene(scene.buildIndex);
            return;
        }
#if UNITY_EDITOR
        // Scene not in Build Settings (e.g. an isolated test scene): load it by path in play mode.
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(scene.name);
#endif
    }

    private void AcquirePause()
    {
        PauseService.Acquire(this, "EndScreenUI", () => this != null && IsShowing && canvas != null && canvas.isActiveAndEnabled);
    }

    // ------------------------------------------------------------------ Events

    private void HandleGameOver(RunSummary s)
    {
        s.Promoted = false;
        Show(s);
    }

    private void HandlePromoted(RunSummary s)
    {
        s.Promoted = true;
        Show(s);
    }

    private void DebugTrigger(bool promoted, bool large)
    {
        RunSummary stub;
        if (large)
        {
            // Stress data: 200 names, 150 bodies (+ more names than bodies is clamped by BuildNames).
            var names = new string[200];
            for (int i = 0; i < names.Length; i++) names[i] = StubNames[i % StubNames.Length] + (i >= StubNames.Length ? " " + (char)('A' + (i / StubNames.Length) % 26) + "." : "");
            stub = new RunSummary
            {
                Processed = 120, Died = 30, CoveredUp = 14,
                OrdersMet = promoted ? 41 : 22, OrdersMissed = promoted ? 2 : 3,
                ManagerNumber = 23, FirstNames = names, Promoted = promoted
            };
        }
        else
        {
            stub = new RunSummary
            {
                Processed = promoted ? 64 : 31,
                Died = promoted ? 17 : 9,
                CoveredUp = promoted ? 6 : 3,
                OrdersMet = promoted ? 19 : 7,
                OrdersMissed = promoted ? 2 : 3,
                ManagerNumber = 7,
                FirstNames = StubNames,
                Promoted = promoted
            };
        }
        Debug.Log($"[EndScreenUI] Debug ending: {(promoted ? "Promoted" : "Game Over")}{(large ? " (large run)" : "")}");

        if (debugFiresGlobalEvent)
        {
            if (promoted) GameEvents.Promoted?.Invoke(stub);
            else GameEvents.GameOver?.Invoke(stub);
            if (!IsShowing) Show(stub); // in case this component was not subscribed
        }
        else
        {
            Show(stub);
        }
    }

    // ------------------------------------------------------------------ Reveal sequence

    private IEnumerator Reveal()
    {
        yield return WaitUnskippable(showDelay);

        // Fade in the memo. Not skippable: input is not armed yet.
        float t = 0f;
        while (t < fadeInSeconds)
        {
            t += Time.unscaledDeltaTime;
            rootGroup.alpha = Mathf.Clamp01(t / Mathf.Max(0.01f, fadeInSeconds));
            yield return null;
        }
        rootGroup.alpha = 1f;

        MakeVisible(headerText);
        yield return Wait(lineInterval);
        MakeVisible(stampText);
        yield return Wait(lineInterval * 0.6f);
        MakeVisible(headlineText);
        yield return Wait(lineInterval);
        MakeVisible(sublineText);
        yield return Wait(lineInterval * 1.4f);
        MakeVisible(tallyHeaderText);

        for (int i = 0; i < tally.Count; i++)
        {
            TextMeshProUGUI row = tallyRows[i];
            MakeVisible(row); // corporate line visible, truth line still transparent (layout does not jump)
            if (!string.IsNullOrEmpty(tally[i].truth))
            {
                yield return Wait(truthDelay);
                row.text = RowText(tally[i], true);
            }
            yield return Wait(lineInterval);
        }

        MakeVisible(marblesText);
        yield return Wait(lineInterval * 1.6f);

        MakeVisible(slogText);
        yield return Wait(lineInterval * 1.2f);
        MakeVisible(namesText);
        yield return Wait(lineInterval * 2f);

        FinishReveal();
    }

    private void FinishReveal()
    {
        // Make sure everything is visible, also after a skip.
        foreach (TextMeshProUGUI txt in new[] { headerText, stampText, headlineText, sublineText, tallyHeaderText, marblesText, slogText, namesText })
            MakeVisible(txt);
        for (int i = 0; i < tally.Count; i++)
        {
            tallyRows[i].text = RowText(tally[i], true);
            MakeVisible(tallyRows[i]);
        }

        rootGroup.alpha = 1f;
        restartGroup.gameObject.SetActive(true);
        restartGroup.alpha = 0.25f;
        restartGroup.interactable = false;
        restartGroup.blocksRaycasts = false;
        hintText.alpha = 0f;
        // Deliberately not selecting the button: a selected button would also restart on Space (UI submit).
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        revealDoneAt = Time.unscaledTime;
        revealDone = true;
    }

    /// <summary>Waits in unscaled time; returns early once the player asked to skip.</summary>
    private IEnumerator Wait(float seconds)
    {
        float t = 0f;
        while (t < seconds && !skipRequested)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private static IEnumerator WaitUnskippable(float seconds)
    {
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private static void MakeVisible(TextMeshProUGUI txt)
    {
        if (txt != null) txt.alpha = 1f;
    }

    /// <summary>Row text; the truth line is always present (for a stable layout) but transparent until revealed.</summary>
    private string RowText(TallyLine line, bool truthVisible)
    {
        if (string.IsNullOrEmpty(line.truth)) return line.corporate;
        string hex = ColorUtility.ToHtmlStringRGB(truthColor) + (truthVisible ? "FF" : "00");
        return line.corporate + "\n<size=82%><color=#" + hex + ">" + line.truth + "</color></size>";
    }

    private struct TallyLine
    {
        public string corporate, truth;
        public TallyLine(string c, string t) { corporate = c; truth = t; }
    }

    private int Bodies => Mathf.Max(0, summary.Processed) + Mathf.Max(0, summary.Died);

    private List<TallyLine> BuildTally()
    {
        int bodies = Bodies;
        var lines = new List<TallyLine>
        {
            new TallyLine(Row("Units processed", summary.Processed),
                Plural(summary.Processed, "person", "people") + " killed and sold as meat."),
            new TallyLine(Row("Shrinkage", summary.Died),
                Plural(summary.Died, "person", "people") + " died in your pens before they could be sold."),
            new TallyLine(Row("Quality assurance cases", summary.CoveredUp),
                summary.CoveredUp > 0 ? Plural(summary.CoveredUp, "death", "deaths") + " hidden from the inspector." : "Nothing needed hiding. This time."),
            new TallyLine(Row("Orders fulfilled", summary.OrdersMet), null),
            new TallyLine(Row("Orders missed", summary.OrdersMissed),
                summary.Promoted ? null : "Demand did not wait. It never does."),
            new TallyLine(Row("Total bodies", bodies), LifetimeLine(bodies))
        };
        if (stillOnSite > 0)
        {
            lines.Insert(2, new TallyLine(Row("Inventory on site", stillOnSite),
                Plural(stillOnSite, "person is", "people are") + (summary.Promoted
                    ? " still in your pens. They come with the promotion."
                    : " still in your pens. Your replacement will take it from here.")));
        }
        return lines;
    }

    /// <summary>Living beings still in any pen when the run ends (read once at Show).</summary>
    private static int CountLivingOnSite()
    {
        int n = 0;
        try
        {
            foreach (MonoBehaviour b in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (!(b is IPen pen) || pen.Pigs == null) continue;
                if (b is Pen real && real.IsPreview) continue;
                foreach (LongPigData p in pen.Pigs) if (p != null && p.Alive) n++;
            }
        }
        catch (Exception e) { Debug.LogException(e); }
        return n;
    }

    private string LifetimeLine(int bodies)
    {
        if (!string.IsNullOrEmpty(lifetimeBodiesPrefsKey) && PlayerPrefs.HasKey(lifetimeBodiesPrefsKey))
        {
            int lifetime = PlayerPrefs.GetInt(lifetimeBodiesPrefsKey);
            if (lifetime > bodies)
                return "Across every manager before you: " + lifetime.ToString("N0") + ".";
        }
        return bodies == 1 ? "One body. Somebody." : bodies.ToString("N0") + " bodies. Each one was somebody.";
    }

    private static string Row(string label, int value)
    {
        return "<b>" + label + "</b><pos=78%>" + Mathf.Max(0, value).ToString("N0");
    }

    private static string Plural(int n, string one, string many)
    {
        n = Mathf.Max(0, n);
        return n == 1 ? "1 " + one : n.ToString("N0") + " " + many;
    }

    private List<string> CleanNames()
    {
        string[] names = summary.FirstNames ?? Array.Empty<string>();
        var clean = new List<string>(names.Length);
        foreach (string n in names)
            if (!string.IsNullOrWhiteSpace(n)) clean.Add(n.Trim());
        return clean;
    }

    /// <summary>Names text with the first <paramref name="shown"/> names; everyone else folds into "and N others".</summary>
    private static string NamesText(List<string> clean, int shown, int bodies)
    {
        if (clean.Count == 0)
        {
            return bodies > 0
                ? "<i>" + bodies.ToString("N0") + " names were never written down.</i>"
                : "<i>No names on file.</i>";
        }

        shown = Mathf.Clamp(shown, 0, clean.Count);
        int total = Mathf.Max(clean.Count, bodies);
        int rest = total - shown;
        var sb = new StringBuilder();
        for (int i = 0; i < shown; i++)
        {
            if (i > 0) sb.Append(",  ");
            sb.Append(clean[i]);
        }
        if (rest > 0)
        {
            sb.Append(shown > 0 ? "  <i>and " : "<i>").Append(rest.ToString("N0"))
              .Append(shown > 0 ? (rest == 1 ? " other" : " others") : (rest == 1 ? " name" : " names")).Append(".</i>");
        }
        return sb.ToString();
    }

    /// <summary>Largest name list that fits <paramref name="maxHeight"/> at the given width (binary search).</summary>
    private string FitNames(float width, float maxHeight)
    {
        List<string> clean = CleanNames();
        int bodies = Bodies;
        int cap = Mathf.Min(clean.Count, Mathf.Max(1, maxNamesShown));
        string best = NamesText(clean, cap, bodies);
        if (clean.Count == 0 || Measure(namesText, best, width) <= maxHeight) return best;

        int lo = 0, hi = cap - 1;
        best = NamesText(clean, 0, bodies);
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            string candidate = NamesText(clean, mid, bodies);
            if (Measure(namesText, candidate, width) <= maxHeight) { best = candidate; lo = mid + 1; }
            else hi = mid - 1;
        }
        return best;
    }

    private static float Measure(TextMeshProUGUI txt, string text, float width)
    {
        return txt.GetPreferredValues(text, width, 0f).y;
    }

    // ------------------------------------------------------------------ UI construction

    private void EnsureEventSystem()
    {
        if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
        var go = new GameObject("EventSystem (EndScreen)", typeof(EventSystem), typeof(InputSystemUIInputModule));
        go.transform.SetParent(null);
    }

    /// <summary>Logical canvas size for CanvasScaler(1920x1080, match 0.5), computed directly from the screen.</summary>
    private static Vector2 LogicalCanvasSize()
    {
        float w = Mathf.Max(1f, Screen.width), h = Mathf.Max(1f, Screen.height);
        float logW = Mathf.Log(w / 1920f, 2f), logH = Mathf.Log(h / 1080f, 2f);
        float scale = Mathf.Pow(2f, Mathf.Lerp(logW, logH, 0.5f));
        return new Vector2(w / scale, h / scale);
    }

    private void BuildUI()
    {
        if (canvas != null) Destroy(canvas.gameObject);
        tallyRows.Clear();

        bool promoted = summary.Promoted;
        tally = BuildTally();

        // Canvas
        var canvasGo = new GameObject("EndScreenCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
        canvasGo.transform.SetParent(transform, false);
        canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = canvasSortingOrder;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        rootGroup = canvasGo.GetComponent<CanvasGroup>();
        rootGroup.alpha = 0f;
        rootGroup.blocksRaycasts = true; // the farm behind is no longer interactive
        rootGroup.interactable = true;

        ApplyTheme();
        Vector2 logical = LogicalCanvasSize();
        float paperW = Mathf.Min(PaperMaxWidth, logical.x - 2f * ScreenMargin);
        float paperMaxH = Mathf.Max(PaperMinHeight, Mathf.Min(PaperMaxHeight, logical.y - 2f * ScreenMargin));
        float textW = paperW - 2f * PadX;

        // Backdrop (blocks clicks into the game)
        var backdrop = NewRect("Backdrop", canvasGo.transform);
        Stretch(backdrop);
        var bdImg = backdrop.gameObject.AddComponent<Image>();
        bdImg.color = backdropColor;
        bdImg.raycastTarget = true;

        // Memo paper
        var paper = NewRect("Memo", backdrop);
        paper.anchorMin = paper.anchorMax = new Vector2(0.5f, 0.5f);
        paper.pivot = new Vector2(0.5f, 0.5f);
        paper.sizeDelta = new Vector2(paperW, paperMaxH);
        var paperImg = paper.gameObject.AddComponent<Image>();
        paperImg.sprite = UITheme.RoundedSprite(UITheme.Radius(UITheme.RadiusMedium));
        paperImg.type = Image.Type.Sliced;
        paperImg.color = paperColor;
        paperImg.raycastTarget = false;

        // Flowing content: everything above the footer. Clipped as a last resort, so it can never cover the button.
        content = NewRect("Content", paper);
        Stretch(content);
        content.offsetMin = new Vector2(0f, FooterHeight);
        content.gameObject.AddComponent<RectMask2D>();
        var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset((int)PadX, (int)PadX, (int)PadTop, (int)PadBottom);
        vlg.spacing = 10f;
        vlg.childAlignment = TextAnchor.UpperLeft;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        string managerLine = summary.ManagerNumber > 0 ? "TO: Manager #" + summary.ManagerNumber : "TO: Farm Manager";
        headerText = NewText("Header", memoHeader + "\n<size=80%>" + managerLine + "   ·   RE: " + (promoted ? "Annual performance review" : "Contract status") + "</size>", 20f, mutedInkColor, TextAlignmentOptions.Left);

        Color stampColor = promoted ? stampPromotedColor : stampTerminatedColor;
        stampText = NewText("Stamp", promoted ? "[ PROMOTED ]" : "[ TERMINATED ]", 30f, stampColor, TextAlignmentOptions.Right, FontStyles.Bold);
        stampText.characterSpacing = 8f;

        headlineText = NewText("Headline", promoted ? promotedHeadline : gameOverHeadline, 46f, inkColor, TextAlignmentOptions.Left, FontStyles.Bold);
        sublineText = NewText("Subline", promoted ? promotedSubline : gameOverSubline, 24f, inkColor, TextAlignmentOptions.Left);

        NewSpacer(10f);
        tallyHeaderText = NewText("TallyHeader", "<b>END-OF-TERM FIGURES</b>", 18f, mutedInkColor, TextAlignmentOptions.Left);
        for (int i = 0; i < tally.Count; i++)
            tallyRows.Add(NewText("Tally" + i, RowText(tally[i], false), 22f, inkColor, TextAlignmentOptions.Left));

        NewSpacer(6f);
        marblesText = NewText("Marbles", "<i>Marbles says:</i> \"" + (promoted ? promotedMarbles : gameOverMarbles) + "\"", 20f, mutedInkColor, TextAlignmentOptions.Left);

        NewSpacer(10f);
        slogText = NewText("Slogan", slogan, 34f, truthColor, TextAlignmentOptions.Center, FontStyles.Bold | FontStyles.Italic);

        namesText = NewText("Names", "", NamesFontSize, inkColor, TextAlignmentOptions.Top);
        namesText.lineSpacing = 6f;
        namesText.overflowMode = TextOverflowModes.Truncate; // safety net; FitNames keeps it inside (no ellipsis glyph in the font)
        namesLayout = namesText.gameObject.AddComponent<LayoutElement>();
        namesLayout.layoutPriority = 2;

        // Names region: fixed budget, shrunk further if the rest of the memo leaves less room.
        namesText.text = "";
        namesLayout.preferredHeight = 0f;
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        float othersHeight = LayoutUtility.GetPreferredHeight(content);
        float roomForNames = paperMaxH - FooterHeight - othersHeight;
        float namesBudget = Mathf.Clamp(roomForNames, NamesMinHeight, namesMaxHeight);

        string names = FitNames(textW, namesBudget);
        namesText.text = names;
        float namesH = Mathf.Min(Measure(namesText, names, textW), namesBudget);
        namesLayout.preferredHeight = namesH;
        namesLayout.minHeight = namesH;

        // Paper fits its content, never taller than the screen allows.
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        float h = Mathf.Clamp(LayoutUtility.GetPreferredHeight(content) + FooterHeight, PaperMinHeight, paperMaxH);
        paper.sizeDelta = new Vector2(paperW, h);

        // Footer pinned to the bottom of the paper (outside the flowing content).
        var footer = NewRect("Footer", paper);
        footer.anchorMin = new Vector2(0f, 0f);
        footer.anchorMax = new Vector2(1f, 0f);
        footer.pivot = new Vector2(0.5f, 0f);
        footer.offsetMin = new Vector2(PadX, 0f);
        footer.offsetMax = new Vector2(-PadX, FooterHeight);

        // Button row (restart + quit) shares one CanvasGroup, so both fade in and unlock together.
        var btnRow = NewRect("Buttons", footer);
        btnRow.anchorMin = new Vector2(0f, 1f);
        btnRow.anchorMax = new Vector2(1f, 1f);
        btnRow.pivot = new Vector2(0.5f, 1f);
        btnRow.offsetMin = new Vector2(0f, -76f);
        btnRow.offsetMax = new Vector2(0f, -12f);
        restartGroup = btnRow.gameObject.AddComponent<CanvasGroup>();

        const float quitWidth = 150f, buttonGap = 12f;
        string buttonText = promoted ? promotedButton
            : summary.ManagerNumber > 0 && !string.IsNullOrEmpty(gameOverButtonNumbered)
                ? string.Format(gameOverButtonNumbered, summary.ManagerNumber + 1)
                : gameOverButton;
        restartButton = NewMemoButton("RestartButton", btnRow, buttonText, Restart);
        var rr = (RectTransform)restartButton.transform;
        rr.anchorMin = new Vector2(0f, 0f);
        rr.anchorMax = new Vector2(1f, 1f);
        rr.offsetMin = Vector2.zero;
        rr.offsetMax = new Vector2(-(quitWidth + buttonGap), 0f);
        quitButton = NewMemoButton("QuitButton", btnRow, quitButtonText, Quit);
        var qr = (RectTransform)quitButton.transform;
        qr.anchorMin = new Vector2(1f, 0f);
        qr.anchorMax = new Vector2(1f, 1f);
        qr.pivot = new Vector2(1f, 0.5f);
        qr.offsetMin = new Vector2(-quitWidth, 0f);
        qr.offsetMax = Vector2.zero;
        btnRow.gameObject.SetActive(false);

        hintText = NewText("Hint", skipHintText, UITheme.SizeSmall, mutedInkColor, TextAlignmentOptions.Right, FontStyles.Italic, footer);
        var hintRect = hintText.rectTransform;
        hintRect.anchorMin = new Vector2(0f, 0f);
        hintRect.anchorMax = new Vector2(1f, 0f);
        hintRect.pivot = new Vector2(0.5f, 0f);
        hintRect.offsetMin = new Vector2(0f, 10f);
        hintRect.offsetMax = new Vector2(0f, 34f);
        hintText.alpha = 0f;
    }

    /// <summary>Paper, ink and stamp colours from the UI kit (one visual grammar). Bad stays bad in every act.</summary>
    private void ApplyTheme()
    {
        paperColor = UITheme.Paper;
        inkColor = UITheme.Ink;
        mutedInkColor = UITheme.InkDim;
        truthColor = UITheme.BadInk;
        stampTerminatedColor = UITheme.BadInk;
        stampPromotedColor = Color.Lerp(UITheme.Ok, UITheme.Ink, 0.55f);
    }

    private RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    private void NewSpacer(float height)
    {
        var r = NewRect("Spacer", content);
        r.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
    }

    private TextMeshProUGUI NewText(string name, string text, float size, Color color, TextAlignmentOptions align,
        FontStyles style = FontStyles.Normal, Transform parent = null)
    {
        var r = NewRect(name, parent != null ? parent : content);
        var t = r.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        else if (UITheme.Font != null) t.font = UITheme.Font;
        t.text = text;
        t.fontSize = Mathf.Max(UITheme.SizeMin, size);
        t.color = color;
        t.alignment = align;
        t.fontStyle = style;
        t.richText = true;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.raycastTarget = false;
        t.alpha = 0f; // revealed by the sequence
        return t;
    }
}
