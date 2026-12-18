using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Butch, the farm's mascot (plan 1.7). Pops in at the bottom right with his dialogue box (<c>boxes/Butch_Box</c>, the
/// "BUTCH" name tab is baked into the art) when there is something new, types the line, and leaves again.
///
/// Module "Butch" (layer Butch, prefab <c>Assets/03_Prefabs/UI/Butch.prefab</c>). Registers <see cref="LPUI.SayProvider"/>.
/// The root also carries <see cref="LPButchLines"/> (first-time lines).
/// Prefab layout: "Content" (CanvasGroup, bottom-right anchor) is the sliding group, baked at its SHOWN pose. It holds one
/// "Portrait &lt;Mood&gt;" image per <see cref="LPMood"/> (drawn under the box, only the current mood is active), "Box",
/// "Line", "CrisisTitle" / "CrisisBody" (inactive) and "ContinueMarker" (disabled).
///
/// Behaviour:
/// - Pop in: "Content" slides in from <see cref="hiddenOffset"/> px to the right of its baked pose (0.35 s, ease-out
///   back); typewriter 45 chars/s (unscaled, works while paused). Click on the box or Enter: finish the line, then next
///   line. A finished line also moves on by itself after max(4 s, 0.06 s x chars). After the last line Butch slides out
///   (0.3 s).
/// - Queue: ordered by priority (0 chatter .. 3 critical), max 5 lines, identical text is never queued twice and is
///   ignored for 20 s after it was shown. Chatter is dropped when Butch is busy. "||" splits a text into consecutive lines.
///   Priority 3 interrupts the current line.
/// - Sticky lines (tutorial): <see cref="ShowSticky"/> stays until <see cref="ClearSticky"/> or the next sticky line.
///   Normal lines that arrive meanwhile are shown in between, then the sticky line comes back.
/// - Crisis mode (<see cref="LPCrisisPrompt"/>): title + description instead of the line, option buttons on the left.
/// - Timers freeze while a menu or the end screen covers Butch. On run end Butch clears everything and leaves.
/// </summary>
[DefaultExecutionOrder(150)]
[DisallowMultipleComponent]
public class LPButch : MonoBehaviour
{
    public static LPButch Instance { get; private set; }

    /// <summary>
    /// Raised whenever the current line is done: the player clicked / pressed Enter on a fully shown line, or a normal
    /// line ran out of reading time. Used by the tutorial ("lines clicked through").
    /// </summary>
    public static event Action LineAdvanced;

    /// <summary>Pointer target id of the dialogue box (for the tutorial pointer).</summary>
    public const string TargetBox = "butch.box";

    // ------------------------------------------------------------------------------------------------ timing
    private const float CharsPerSecond = 45f;
    private const float MinReadSeconds = 4f, ReadSecondsPerChar = 0.06f;
    private const float StickyYieldSeconds = 1.5f;              // sticky line shown at least this long before queued lines
    private const float RepeatBlockSeconds = 20f;
    private const int MaxQueue = 5;
    private const float MarkerHz = 2f;

    private class Line
    {
        public string Text;
        public LPMood Mood;
        public int Priority;
        public bool Sticky;
        public bool ClickToContinue;
        public bool Acknowledged;
    }

    // ------------------------------------------------------------------------------------------------ baked views
    [SerializeField] private RectTransform content;            // sliding group, baked at the shown pose
    [SerializeField] private CanvasGroup group;
    [SerializeField] private Image[] portraits;                // index = (int)LPMood
    [SerializeField] private RectTransform box;
    [SerializeField] private TextMeshProUGUI lineText, titleText, bodyText;
    [SerializeField] private Image marker;
    [Tooltip("Slide distance to the right (design px) between the shown pose and the hidden pose.")]
    [SerializeField] private float hiddenOffset = 680f;        // plan: +640, a bit more for wide moods

    // ------------------------------------------------------------------------------------------------ state
    private readonly List<Line> queue = new List<Line>();
    private readonly Dictionary<string, float> recent = new Dictionary<string, float>();
    private Line current, sticky;
    private float shownChars;
    private int charCount;
    private bool complete;
    private float readTimer;
    private bool slidIn;
    private bool inCrisis;
    private bool runEnded;
    private LPMood shownMood;
    private float lastStickyNudge = -99f;
    private Action<string, LPMood, int> sayDelegate;
    private LPRestPose contentRest;                             // shown pose (baked)

    // ================================================================================================ static API

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        LineAdvanced = null;
    }

    /// <summary>Queues a line (same as <see cref="LPUI.Say"/>). Priority 0 chatter .. 3 critical.</summary>
    public static void Say(string text, LPMood mood = LPMood.Regular, int priority = 1)
    {
        if (Instance != null) Instance.Enqueue(text, mood, priority);
        else if (!string.IsNullOrEmpty(text)) Debug.Log("[Butch] " + text);
    }

    /// <summary>
    /// Shows a tutorial line that stays until <see cref="ClearSticky"/> or the next sticky line.
    /// <paramref name="clickToContinue"/> = show the blinking continue marker (the tutorial waits for
    /// <see cref="LineAdvanced"/>). Calling it again with the same text only nudges Butch (no re-typing).
    /// </summary>
    public static void ShowSticky(string text, LPMood mood = LPMood.Explaining, bool clickToContinue = false)
    {
        if (Instance != null) Instance.SetSticky(text, mood, clickToContinue);
        else if (!string.IsNullOrEmpty(text)) Debug.Log("[Butch sticky] " + text);
    }

    /// <summary>Removes the sticky line (Butch leaves when nothing else is queued).</summary>
    public static void ClearSticky()
    {
        if (Instance != null) Instance.RemoveSticky();
    }

    /// <summary>A sticky (tutorial) line is set.</summary>
    public static bool StickyActive => Instance != null && Instance.sticky != null;

    /// <summary>Butch is on screen (or sliding in) with a line or a crisis.</summary>
    public static bool IsShowing => Instance != null && Instance.slidIn;

    /// <summary>Butch shows a crisis (title, description; options by <see cref="LPCrisisPrompt"/>).</summary>
    public static bool InCrisis => Instance != null && Instance.inCrisis;

    /// <summary>The dialogue box rect (null without Butch).</summary>
    public static RectTransform BoxRect => Instance != null ? Instance.box : null;

    /// <summary>Crisis mode on: shows title + description right away (no typewriter). Current line comes back later.</summary>
    public static bool BeginCrisis(string title, string body, LPMood mood)
    {
        if (Instance == null) return false;
        Instance.EnterCrisis(title, body, mood);
        return true;
    }

    /// <summary>Crisis mode off: Butch continues with queued / sticky lines or leaves.</summary>
    public static void EndCrisis()
    {
        if (Instance != null) Instance.ExitCrisis();
    }

    // ================================================================================================ Unity

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[LPButch] A second LPButch was created; destroying it.", this);
            Destroy(gameObject);
            return;
        }
        Instance = this;
        Wire();
    }

    /// <summary>Binds behaviour to the baked layout: starts hidden (slid out), Regular mood, provider, events, target.</summary>
    private void Wire()
    {
        contentRest = LPRestPose.Of(content);
        content.anchoredPosition = HiddenPos();
        ShowMood(LPMood.Regular);

        sayDelegate = Enqueue;
        LPUI.SayProvider = sayDelegate;
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
        LPUI.RegisterTarget(TargetBox, box);
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        if (LPUI.SayProvider == sayDelegate) LPUI.SayProvider = null;
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;
        LPUI.UnregisterTarget(TargetBox);
        LPAnim.Stop(content);
    }

    private void OnRunEnded(RunSummary _)
    {
        runEnded = true;
        DropAll();
    }

    // ================================================================================================ slide / mood

    /// <summary>Off-screen pose: the baked (shown) pose moved <see cref="hiddenOffset"/> px to the right.</summary>
    private Vector2 HiddenPos() => contentRest.Position + new Vector2(hiddenOffset, 0f);

    private void SlideIn()
    {
        if (!slidIn)
        {
            slidIn = true;
            LPAnim.Slide(content, contentRest.Position, 0.35f, LPEase.OutBack);
        }
        group.blocksRaycasts = true;
    }

    private void SlideOut()
    {
        if (!slidIn) return;
        slidIn = false;
        group.blocksRaycasts = false;
        marker.enabled = false;
        LPAnim.Slide(content, HiddenPos(), 0.3f, LPEase.InBack);
    }

    /// <summary>Activates the portrait of <paramref name="mood"/> (punches it when Butch is already on screen).</summary>
    private void SetMood(LPMood mood, bool punch)
    {
        if (mood == shownMood) return;
        ShowMood(mood);
        if (punch && slidIn) PunchPortrait(1.05f, 0.2f);
    }

    private void ShowMood(LPMood mood)
    {
        shownMood = mood;
        Image shown = Portrait(mood);
        foreach (Image p in portraits)
            if (p != null) p.gameObject.SetActive(p == shown);
    }

    private void PunchPortrait(float amount, float seconds)
    {
        Image p = Portrait(shownMood);
        if (p != null) LPAnim.Punch(p.transform, amount, seconds);
    }

    /// <summary>Portrait of a mood (Regular when that mood has no baked portrait).</summary>
    private Image Portrait(LPMood mood)
    {
        int i = (int)mood;
        Image img = i >= 0 && i < portraits.Length ? portraits[i] : null;
        return img != null ? img : portraits[(int)LPMood.Regular];
    }

    // ================================================================================================ queue

    private void Enqueue(string text, LPMood mood, int priority)
    {
        if (string.IsNullOrEmpty(text) || runEnded) return;
        priority = Mathf.Clamp(priority, 0, 3);
        string[] parts = text.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries);
        bool interrupt = false;
        int insertAt = -1;
        for (int i = 0; i < parts.Length; i++)
        {
            string t = parts[i].Trim();
            if (t.Length == 0 || IsDuplicate(t)) continue;
            if (priority == 0 && (current != null || queue.Count > 0 || inCrisis)) continue; // chatter only when free

            var line = new Line { Text = t, Mood = mood, Priority = priority };
            if (insertAt < 0)
            {
                insertAt = queue.Count;
                for (int q = 0; q < queue.Count; q++)
                    if (queue[q].Priority < priority) { insertAt = q; break; }
            }
            else insertAt++;
            queue.Insert(Mathf.Min(insertAt, queue.Count), line);
            recent[t] = Time.unscaledTime;
            if (priority >= 3) interrupt = true;
        }

        while (queue.Count > MaxQueue)
        {
            int drop = queue.Count - 1;   // lowest priority sits at the end
            queue.RemoveAt(drop);
        }

        if (interrupt && current != null && !inCrisis && (current.Sticky || current.Priority < 3))
        {
            // Critical news: the current line gives way (a sticky line comes back afterwards).
            current = null;
        }
    }

    private bool IsDuplicate(string t)
    {
        if (current != null && current.Text == t) return true;
        if (sticky != null && sticky.Text == t) return true;
        for (int i = 0; i < queue.Count; i++) if (queue[i].Text == t) return true;
        return recent.TryGetValue(t, out float at) && Time.unscaledTime - at < RepeatBlockSeconds;
    }

    private void SetSticky(string text, LPMood mood, bool clickToContinue)
    {
        if (string.IsNullOrEmpty(text) || runEnded) return;
        text = text.Replace("||", " ").Trim();
        if (sticky != null && sticky.Text == text)
        {
            // Same step line again (tutorial nudge): bring Butch back, no re-typing.
            sticky.ClickToContinue = clickToContinue;
            sticky.Mood = mood;
            if (Time.unscaledTime - lastStickyNudge > 5f)
            {
                lastStickyNudge = Time.unscaledTime;
                if (!inCrisis && current != sticky) { RequeueCurrent(); Show(sticky); }
                else if (slidIn) PunchPortrait(1.06f, 0.25f);
            }
            return;
        }

        sticky = new Line { Text = text, Mood = mood, Priority = 3, Sticky = true, ClickToContinue = clickToContinue };
        lastStickyNudge = Time.unscaledTime;
        if (inCrisis) return;   // shown when the crisis is over
        RequeueCurrent();
        Show(sticky);
    }

    private void RemoveSticky()
    {
        if (sticky == null) return;
        if (current == sticky) current = null;
        sticky = null;
    }

    private void DropAll()
    {
        queue.Clear();
        sticky = null;
        current = null;
        if (!inCrisis) SlideOut();
    }

    /// <summary>An unfinished normal line goes back to the front of the queue (a sticky line is kept separately).</summary>
    private void RequeueCurrent()
    {
        if (current == null) return;
        if (!current.Sticky && !complete) queue.Insert(0, current);
        current = null;
    }

    // ================================================================================================ showing

    private void Show(Line line)
    {
        current = line;
        if (line == null) return;
        bool wasIn = slidIn;
        SetMood(line.Mood, wasIn);
        lineText.text = line.Text;
        lineText.maxVisibleCharacters = 0;
        lineText.ForceMeshUpdate();
        charCount = Mathf.Max(1, lineText.textInfo != null ? lineText.textInfo.characterCount : line.Text.Length);
        shownChars = 0f;
        complete = false;
        readTimer = 0f;
        marker.enabled = false;
        SlideIn();
    }

    private void Complete()
    {
        if (current == null) return;
        complete = true;
        shownChars = charCount;
        lineText.maxVisibleCharacters = 99999;
    }

    /// <summary>The current line is done (click / Enter on a complete line, or reading time over).</summary>
    private void Advance(bool byPlayer)
    {
        Line done = current;
        if (done == null) return;
        if (done.Sticky)
        {
            if (!byPlayer) return;
            done.Acknowledged = true;
            marker.enabled = false;
        }
        else
        {
            current = null;
        }
        var h = LineAdvanced;
        if (h != null) LPEvents.Each(h, d => d());
    }

    private void EnterCrisis(string title, string body, LPMood mood)
    {
        if (!inCrisis) RequeueCurrent();
        inCrisis = true;
        current = null;
        lineText.gameObject.SetActive(false);
        titleText.gameObject.SetActive(true);
        titleText.text = title ?? "";
        bodyText.gameObject.SetActive(true);
        bodyText.text = body ?? "";
        marker.enabled = false;
        SetMood(mood, slidIn);
        SlideIn();
    }

    private void ExitCrisis()
    {
        if (!inCrisis) return;
        inCrisis = false;
        titleText.gameObject.SetActive(false);
        bodyText.gameObject.SetActive(false);
        lineText.gameObject.SetActive(true);
        current = null;
        // Update picks the next line, the sticky line, or slides Butch out.
    }

    // ================================================================================================ update

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        bool frozen = InputGate.MenuOpen || LPUI.EndScreenShowing;

        // No slide running (e.g. stopped by LPAnim.StopAll): settle on the shown / hidden pose.
        if (!LPAnim.IsRunning(content))
        {
            Vector2 want = slidIn ? contentRest.Position : HiddenPos();
            if ((content.anchoredPosition - want).sqrMagnitude > 0.25f) content.anchoredPosition = want;
        }

        if (inCrisis) return;

        if (current == null)
        {
            if (queue.Count > 0)
            {
                Line next = queue[0];
                queue.RemoveAt(0);
                Show(next);
            }
            else if (sticky != null) Show(sticky);
            else SlideOut();
            if (current == null) return;
        }

        if (frozen) return;

        if (!complete)
        {
            shownChars += CharsPerSecond * dt;
            int visible = Mathf.FloorToInt(shownChars);
            if (visible >= charCount) Complete();
            else lineText.maxVisibleCharacters = visible;
        }
        else
        {
            readTimer += dt;
            bool showMarker = current.Sticky ? current.ClickToContinue && !current.Acknowledged : true;
            marker.enabled = showMarker && Mathf.Repeat(Time.unscaledTime * MarkerHz, 1f) < 0.6f;

            if (!current.Sticky)
            {
                if (readTimer >= Mathf.Max(MinReadSeconds, ReadSecondsPerChar * charCount)) Advance(false);
            }
            else if (queue.Count > 0 && readTimer >= StickyYieldSeconds && (current.Acknowledged || !current.ClickToContinue))
            {
                // Something new while the tutorial line waits: show it, the sticky line comes back afterwards.
                current = null;
                return;
            }
        }

        if (current != null) HandleInput();
    }

    private void HandleInput()
    {
        if (LPConfirm.IsOpen || InputGate.MenuOpen || !slidIn) return;

        bool press = false;
        Keyboard kb = Keyboard.current;
        if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) press = true;

        if (!press && PointerPressedThisFrame())
        {
            Vector2 p = LPUIRoot.PointerScreen;
            if (LPUIRoot.Contains(box, p) && LPUIRoot.TryGetLayerAt(p, out LPLayer layer) && layer == LPLayer.Butch)
                press = true;
        }
        if (!press) return;

        if (!complete) Complete();
        else Advance(true);
    }

    private static bool PointerPressedThisFrame()
    {
        Mouse m = Mouse.current;
        if (m != null && m.leftButton.wasPressedThisFrame) return true;
        Touchscreen ts = Touchscreen.current;
        return ts != null && ts.primaryTouch.press.wasPressedThisFrame;
    }
}
