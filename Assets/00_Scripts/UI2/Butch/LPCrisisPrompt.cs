using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Crisis presenter (plan 2.11, 1.7 crisis mode). Implements <see cref="ILPCrisisPresenter"/> for <see cref="LPCrisis"/>
/// (PenCrises talks only to the facade). Module "CrisisPrompt" (layer Butch, prefab
/// <c>Assets/03_Prefabs/UI/CrisisPrompt.prefab</c>), drawn above Butch.
///
/// A crisis (<see cref="GameEvents.CrisisStarted"/> or <see cref="LPCrisis.EnsureShown"/>) is shown by Butch: title and
/// description in his box, option buttons (<c>frames/Stretched_honey</c>) left of the box, option 1 on top, the last
/// option always in the baked slot, and the Quality Assurance timer (salmon LPBar + label) above the top button.
/// The game pauses while the prompt is open (<see cref="PauseService"/>, owner "Crisis"); Esc does nothing (LPUIRoot);
/// keys 1-4 pick an option. After the choice the outcome line from PenCrises (<see cref="ReportOutcome"/>) is said by
/// Butch. Crises arriving while one is open wait in a queue.
///
/// Prefab layout: "Options" (CanvasGroup, bottom-right anchor, inactive) holding "OptionTemplate" (inactive LPButton in the
/// LOWEST slot, 450x70 at x 880, top y 1000), "QaTimer" and "QaLabel" (inactive, placed for a single option). At runtime
/// one copy of the template per option is stacked upwards by <see cref="buttonStep"/>; timer and label move up with the
/// top button.
/// </summary>
[DefaultExecutionOrder(160)]
[DisallowMultipleComponent]
public class LPCrisisPrompt : MonoBehaviour, ILPCrisisPresenter
{
    // ------------------------------------------------------------------------------------------------ behaviour
    private const int MaxOptions = 4;
    private const float ArmDelay = 0.35f;            // ignore clicks / keys right after the prompt appeared
    private static readonly Key[] DigitKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4 };
    private static readonly Key[] NumpadKeys = { Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4 };

    // ------------------------------------------------------------------------------------------------ baked views
    [SerializeField] private GameObject options;                // shown while a crisis is open
    [SerializeField] private CanvasGroup group;
    [SerializeField] private LPButton optionTemplate;           // inactive, sits in the lowest slot
    [SerializeField] private LPBar timerBar;
    [SerializeField] private TextMeshProUGUI qaLabel;
    [Tooltip("Vertical distance (design px) between two stacked option buttons.")]
    [SerializeField] private float buttonStep = 78f;

    // ------------------------------------------------------------------------------------------------ state
    private readonly Queue<CrisisInfo> queue = new Queue<CrisisInfo>();
    private readonly Dictionary<CrisisInfo, string> outcomes = new Dictionary<CrisisInfo, string>();
    private readonly List<LPButton> buttons = new List<LPButton>();   // template copies, reused between crises
    private int optionCount;                                          // buttons in use for the current crisis
    private LPRestPose templateRest, timerRest, qaRest;
    private CrisisInfo current;
    private bool deciding;
    private float shownAt;
    private float maxRemaining;
    private float lastForcedRelease = -99f;
    private bool runEnded;

    // ================================================================================================ ILPCrisisPresenter

    public bool IsOpen => current != null;
    public CrisisInfo Current => current;

    public void EnsureShown(CrisisInfo info)
    {
        if (info == null || runEnded || info == current) return;
        if (!queue.Contains(info)) queue.Enqueue(info);
        if (current == null) ShowNext();
    }

    public void Withdraw(CrisisInfo info)
    {
        if (info == null) return;
        if (info == current)
        {
            if (deciding) return;   // already answered: Finish runs from NotifyResolved
            Finish(info, false);
            return;
        }
        RemoveFromQueue(info);
        outcomes.Remove(info);
    }

    public void ReportOutcome(CrisisInfo info, string outcome)
    {
        if (info == null || string.IsNullOrEmpty(outcome)) return;
        outcomes[info] = outcome;
    }

    public void NotifyResolved(CrisisInfo info, int index)
    {
        if (info == null) return;
        if (info == current) { Finish(info, true); return; }
        RemoveFromQueue(info);
        outcomes.Remove(info);
    }

    // ================================================================================================ Unity

    private void Awake()
    {
        Wire();
    }

    /// <summary>Binds behaviour: presenter registration, events, rest poses of the stacked parts.</summary>
    private void Wire()
    {
        templateRest = LPRestPose.Of((RectTransform)optionTemplate.transform);
        timerRest = LPRestPose.Of(timerBar.Rect);
        qaRest = LPRestPose.Of(qaLabel.rectTransform);

        LPCrisis.Presenter = this;
        GameEvents.CrisisStarted += OnCrisisStarted;
        GameEvents.GameOver += OnRunEnded;
        GameEvents.Promoted += OnRunEnded;
    }

    private void OnDisable()
    {
        // Never leave the game frozen behind a hidden prompt.
        PauseService.Release(this);
    }

    private void OnEnable()
    {
        if (current != null && !runEnded) AcquirePause();
    }

    private void OnDestroy()
    {
        GameEvents.CrisisStarted -= OnCrisisStarted;
        GameEvents.GameOver -= OnRunEnded;
        GameEvents.Promoted -= OnRunEnded;
        PauseService.Release(this);
        if (ReferenceEquals(LPCrisis.Presenter, this)) LPCrisis.Presenter = null;
        LPAnim.Stop(group);
    }

    private void OnCrisisStarted(CrisisInfo info) => EnsureShown(info);

    private void OnRunEnded(RunSummary _)
    {
        runEnded = true;
        queue.Clear();
        outcomes.Clear();
        if (current != null)
        {
            current = null;
            deciding = false;
            HideOptions();
            LPButch.EndCrisis();
        }
        PauseService.Release(this);
    }

    // ================================================================================================ options

    /// <summary>
    /// One button per option (template copies, created on demand and reused). Option 1 on top, the last option (Quality
    /// Assurance, the default) in the template's slot; timer bar and label sit above the top button.
    /// </summary>
    private void SetOptions(CrisisInfo info)
    {
        optionCount = info.Options != null ? Mathf.Clamp(info.Options.Length, 1, MaxOptions) : 1;
        while (buttons.Count < optionCount)
        {
            int index = buttons.Count;
            LPButton b = LPKit.CloneTemplate(optionTemplate, "Option" + (index + 1));
            b.OnClick = () => Pick(index);
            buttons.Add(b);
        }

        for (int i = 0; i < buttons.Count; i++)
        {
            LPButton b = buttons[i];
            bool used = i < optionCount;
            b.gameObject.SetActive(used);
            if (!used) continue;
            string text = info.Options != null && i < info.Options.Length && !string.IsNullOrEmpty(info.Options[i])
                ? info.Options[i] : "Noted.";
            b.Label.text = (i + 1) + ".  " + text;
            ((RectTransform)b.transform).anchoredPosition = templateRest.Position + Lift(optionCount - 1 - i);
        }

        Vector2 top = Lift(optionCount - 1);
        timerBar.Rect.anchoredPosition = timerRest.Position + top;
        qaLabel.rectTransform.anchoredPosition = qaRest.Position + top;
        timerBar.gameObject.SetActive(false);
        qaLabel.gameObject.SetActive(false);
    }

    /// <summary>Offset of the slot <paramref name="slots"/> steps above the lowest one.</summary>
    private Vector2 Lift(int slots) => new Vector2(0f, buttonStep * slots);

    private void ShowOptions()
    {
        options.SetActive(true);
        transform.SetAsLastSibling();   // above Butch on the shared layer
        group.blocksRaycasts = true;
        group.interactable = true;
        group.alpha = 0f;
        LPAnim.Fade(group, 1f, 0.2f);
    }

    private void HideOptions()
    {
        group.blocksRaycasts = false;
        group.interactable = false;
        LPAnim.Fade(group, 0f, 0.15f, () => { if (options != null && current == null) options.SetActive(false); });
    }

    // ================================================================================================ flow

    private void ShowNext()
    {
        if (current != null || runEnded) return;
        while (queue.Count > 0 && current == null)
        {
            CrisisInfo next = queue.Dequeue();
            if (next != null) current = next;
        }
        if (current == null) return;

        deciding = false;
        shownAt = Time.unscaledTime;
        maxRemaining = 0f;
        SetOptions(current);
        ShowOptions();
        LPButch.BeginCrisis(TitleOf(current), current.Description, MoodOf(current));
        AcquirePause();
        FramePen(current);
    }

    private void Pick(int index)
    {
        CrisisInfo info = current;
        if (info == null || deciding) return;
        if (Time.unscaledTime - shownAt < ArmDelay) return;
        int count = info.Options != null ? info.Options.Length : 0;
        if (count > 0 && (index < 0 || index >= count)) return;

        deciding = true;
        if (count > 0 && info.Choose != null)
        {
            // PenCrises applies the consequences, reports the outcome and calls LPCrisis.NotifyResolved -> Finish.
            try { info.Choose(index); }
            catch (Exception ex) { Debug.LogException(ex, this); }
        }
        // Producer did not notify (or there was nothing to choose): close it ourselves.
        if (current == info) LPCrisis.NotifyResolved(info, index);
        if (current == info) Finish(info, true);
    }

    private void Finish(CrisisInfo info, bool sayOutcome)
    {
        if (info == null || info != current) return;
        current = null;
        deciding = false;
        HideOptions();
        PauseService.Release(this);
        LPButch.EndCrisis();

        if (outcomes.TryGetValue(info, out string outcome))
        {
            outcomes.Remove(info);
            if (sayOutcome && !runEnded) LPUI.Say(outcome, LPMood.Thinking, 2);
        }
        // The next queued crisis is picked up by Update (next frame).
    }

    private void RemoveFromQueue(CrisisInfo info)
    {
        if (queue.Count == 0 || !queue.Contains(info)) return;
        var keep = new List<CrisisInfo>(queue);
        keep.Remove(info);
        queue.Clear();
        foreach (CrisisInfo c in keep) queue.Enqueue(c);
    }

    // ================================================================================================ update

    private void Update()
    {
        if (current == null)
        {
            if (queue.Count > 0 && !runEnded) ShowNext();
            return;
        }

        // Self-heal: Butch must show it and the game must stay paused while it waits.
        if (!LPButch.InCrisis) LPButch.BeginCrisis(TitleOf(current), current.Description, MoodOf(current));
        if (!deciding && !PauseService.IsHeldBy(this)) AcquirePause();
        if (!options.activeSelf) ShowOptions();

        UpdateTimer();
        HandleKeys();
    }

    private void UpdateTimer()
    {
        float remaining = LPCrisis.TimeRemaining(current);
        bool show = remaining >= 0f;
        if (timerBar.gameObject.activeSelf != show) timerBar.gameObject.SetActive(show);
        if (qaLabel.gameObject.activeSelf != show) qaLabel.gameObject.SetActive(show);
        if (!show) return;
        maxRemaining = Mathf.Max(maxRemaining, remaining);
        timerBar.Value = maxRemaining > 0f ? remaining / maxRemaining : 0f;
        int def = LPCrisis.DefaultOption(current);
        string which = def >= 0 ? " (option " + (def + 1) + ")" : "";
        qaLabel.text = "Quality Assurance decides in " + Mathf.CeilToInt(remaining) + "s" + which;
    }

    private void HandleKeys()
    {
        if (deciding || LPConfirm.IsOpen || InputGate.MenuOpen) return;
        Keyboard kb = Keyboard.current;
        if (kb == null) return;
        for (int i = 0; i < optionCount; i++)
        {
            if (!kb[DigitKeys[i]].wasPressedThisFrame && !kb[NumpadKeys[i]].wasPressedThisFrame) continue;
            buttons[i].Pulse();
            Pick(i);
            return;
        }
    }

    // ================================================================================================ helpers

    private void AcquirePause()
    {
        if (current == null) return;
        PauseService.Acquire(this, "Crisis '" + (current.Title ?? "?") + "'", IsVisible, OnForcedRelease);
    }

    private bool IsVisible()
    {
        return this != null && isActiveAndEnabled && current != null && LPButch.InCrisis && options.activeInHierarchy;
    }

    /// <summary>The watchdog found the prompt pausing without being visible: re-show it; on a repeat take the default.</summary>
    private void OnForcedRelease()
    {
        if (this == null || current == null) return;
        bool repeat = Time.unscaledTime - lastForcedRelease < 5f;
        lastForcedRelease = Time.unscaledTime;
        if (!repeat)
        {
            Debug.LogWarning("[LPCrisisPrompt] Prompt was not visible while pausing. Re-showing it.", this);
            ShowOptions();
            LPButch.BeginCrisis(TitleOf(current), current.Description, MoodOf(current));
            return;
        }
        Debug.LogWarning("[LPCrisisPrompt] Prompt still not visible. Quality Assurance takes the default option.", this);
        int def = Mathf.Max(0, LPCrisis.DefaultOption(current));
        shownAt = -99f;
        Pick(def);
    }

    private static string TitleOf(CrisisInfo info) =>
        string.IsNullOrEmpty(info.Title) ? "Operational irregularity" : info.Title;

    /// <summary>Fights make Butch annoyed, sickness makes him thoughtful.</summary>
    private static LPMood MoodOf(CrisisInfo info)
    {
        if (PenCrises.OpenCrisis == info)
            return PenCrises.OpenCrisisKind == PenCrises.Kind.Disease ? LPMood.Thinking : LPMood.Annoyed;
        return LPMood.Thinking;
    }

    /// <summary>Moves the camera to the pen of the crisis (CameraRig behaviour unchanged, FocusOn only).</summary>
    private static void FramePen(CrisisInfo info)
    {
        if (PenCrises.OpenCrisis != info) return;
        PenCrises owner = PenCrises.OpenCrisisOwner;
        if (owner == null || CameraRig.Instance == null) return;
        try { CameraRig.Instance.FocusOn(owner.transform.position); }
        catch (Exception ex) { Debug.LogException(ex); }
    }
}
