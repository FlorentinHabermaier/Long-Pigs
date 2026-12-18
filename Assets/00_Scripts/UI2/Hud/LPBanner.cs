using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// UI 1.0 event banner (plan 1.8), module "Banner" on layer Banner, provider of <see cref="LPUI.Banner"/>. Replaces the
/// old alert feed / log: important events show as one big, short banner. Prefab layout: "Box" (Stretched_honey 9-slice,
/// border 24, centred at design (960, 400), 1000x130, baked inactive and transparent) with "Text" (style Banner 56 px).
/// The text is coloured by kind (Neutral ink, Good green, Bad red), always UPPERCASE.
///  * In: scale 0.6 -> 1.08 -> 1 of the baked scale (0.25 s); hold <c>seconds</c> (default 2.2); out: fade 0.3 s.
///    Unscaled time (works paused).
///  * One at a time, FIFO queue of max 4 waiting banners (a full queue drops its oldest entry). While others wait, the
///    current one holds at most 1.2 s.
///  * The same text again within 1 s (showing or queued) is merged (dropped).
///  * Never takes clicks (no raycast target, CanvasGroup blocks nothing).
/// </summary>
[DisallowMultipleComponent]
public class LPBanner : MonoBehaviour
{
    private const int MaxQueue = 4;
    private const float InSeconds = 0.25f, OutSeconds = 0.3f, MergeSeconds = 1f, BusyHold = 1.2f, DefaultSeconds = 2.2f;

    private struct Entry
    {
        public string Text;
        public LPBannerKind Kind;
        public float Seconds;
    }

    private enum Phase { Idle, In, Hold, Out }

    public static LPBanner Instance { get; private set; }

    [SerializeField] private RectTransform box;
    [SerializeField] private CanvasGroup group;
    [SerializeField] private TextMeshProUGUI label;

    private LPRestPose boxRest;
    private readonly Queue<Entry> queue = new Queue<Entry>();
    private Entry current;
    private Phase phase = Phase.Idle;
    private float phaseT;
    private string lastText;
    private float lastTextTime = -10f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ------------------------------------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()
    {
        boxRest = LPRestPose.Of(box);
        LPUI.BannerProvider = Show;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        // only clear the provider if it is still ours
        if (LPUI.BannerProvider == (Action<string, LPBannerKind, float>)Show) LPUI.BannerProvider = null;
    }

    // ------------------------------------------------------------------------------------------------ API

    /// <summary>LPUI.BannerProvider: queue a banner.</summary>
    public void Show(string text, LPBannerKind kind, float seconds)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        string t = text.Trim().ToUpperInvariant();
        float now = Time.unscaledTime;

        // same text within 1 s (or still waiting in the queue) merges
        if (t == lastText && now - lastTextTime < MergeSeconds) return;
        foreach (var q in queue) if (q.Text == t) return;
        lastText = t;
        lastTextTime = now;

        var e = new Entry { Text = t, Kind = kind, Seconds = seconds > 0f ? seconds : DefaultSeconds };
        if (phase == Phase.Idle && queue.Count == 0) { Begin(e); return; }
        while (queue.Count >= MaxQueue) queue.Dequeue();
        queue.Enqueue(e);
    }

    // ------------------------------------------------------------------------------------------------ animation

    private void Begin(Entry e)
    {
        current = e;
        label.text = e.Text;
        label.color = LPStyle.BannerColor(e.Kind);
        box.gameObject.SetActive(true);
        group.alpha = 1f;
        box.localScale = boxRest.Scale * 0.6f;
        phase = Phase.In;
        phaseT = 0f;
    }

    private void Update()
    {
        if (phase == Phase.Idle)
        {
            if (queue.Count > 0) Begin(queue.Dequeue());
            return;
        }

        phaseT += Time.unscaledDeltaTime;
        switch (phase)
        {
            case Phase.In:
            {
                float p = Mathf.Clamp01(phaseT / InSeconds);
                // 0.6 -> 1.08 over the first 65 %, then settle to 1 (factors of the baked scale)
                float s = p < 0.65f
                    ? Mathf.Lerp(0.6f, 1.08f, LPAnim.Evaluate(LPEase.OutQuad, p / 0.65f))
                    : Mathf.Lerp(1.08f, 1f, LPAnim.Evaluate(LPEase.InOutQuad, (p - 0.65f) / 0.35f));
                box.localScale = boxRest.Scale * s;
                if (p >= 1f) { box.localScale = boxRest.Scale; phase = Phase.Hold; phaseT = 0f; }
                break;
            }
            case Phase.Hold:
            {
                float hold = queue.Count > 0 ? Mathf.Min(current.Seconds, BusyHold) : current.Seconds;
                if (phaseT >= hold) { phase = Phase.Out; phaseT = 0f; }
                break;
            }
            case Phase.Out:
            {
                float p = Mathf.Clamp01(phaseT / OutSeconds);
                group.alpha = 1f - p;
                if (p >= 1f)
                {
                    phase = Phase.Idle;
                    group.alpha = 0f;
                    box.gameObject.SetActive(false);
                    if (queue.Count > 0) Begin(queue.Dequeue());
                }
                break;
            }
        }
    }
}
